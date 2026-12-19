namespace Glacier.Game.Ecs;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Glacier.Game.Physics;

internal struct EntityRecord
{
    public ArchetypeTable? Table;
    public int Row;
}

/// <summary>
/// High-performance data-oriented ECS World managing entity lifecycles,
/// 64-byte aligned SoA component tables, change ticks, deferred command buffers,
/// zero-allocation queries, and parallel DAG system execution.
/// </summary>
public sealed unsafe class World : IDisposable
{
    private const int InitialEntityCapacity = 65536;

    private struct StagedEntry
    {
        public int TypeId;
        public int Offset;
        public int Size;
    }

    private int[] _versions;
    private byte[] _alive;
    private EntityRecord[] _records;
    private readonly Stack<int> _recycledIds = new();
    private int _nextId;
    private int _activeEntityCount;

    private readonly Dictionary<ComponentMask, ArchetypeTable> _tables = new();
    private readonly List<ArchetypeTable> _tableList = new();
    private readonly List<ISystem> _systems = new();
    private readonly SystemScheduler _scheduler = new();

    // Single-placement EntityBuilder staging scratch (zero managed allocations per entity)
    private byte* _builderScratch;
    private int _builderScratchCap;
    private int _builderScratchOffset;
    private StagedEntry[] _stagedEntries = new StagedEntry[32];
    private int _stagedCount;
    private int _stagedToken;
    private ComponentMask _stagedMask;

    private bool _disposed;

    public int EntityCount => _activeEntityCount;
    public uint Tick { get; private set; } = 1;
    public int ArchetypeGraphVersion { get; private set; }
    public IReadOnlyList<ISystem> Systems => _systems;
    public SystemScheduler Scheduler => _scheduler;

    public World(int initialCapacity = InitialEntityCapacity)
    {
        int cap = Math.Max(1024, initialCapacity);
        _versions = new int[cap];
        _alive = new byte[cap];
        _records = new EntityRecord[cap];
        _builderScratchCap = 4096;
        _builderScratch = (byte*)NativeMemory.Alloc((nuint)_builderScratchCap);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Entity CreateEntity()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int id;
        if (_recycledIds.Count > 0)
        {
            id = _recycledIds.Pop();
        }
        else
        {
            id = _nextId++;
            EnsureEntityCapacity(id + 1);
        }

        int version = _versions[id];
        _alive[id] = 1;
        _activeEntityCount++;
        _records[id] = new EntityRecord { Table = null, Row = -1 };
        return new Entity(id, version);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Entity CreateEntity<T1, T2>(in T1 component1, in T2 component2)
        where T1 : unmanaged
        where T2 : unmanaged
    {
        Entity e = CreateEntity();
        var mask = ComponentMask.Empty.With(ComponentType<T1>.Id).With(ComponentType<T2>.Id);
        var table = GetOrCreateTable(mask);
        int row = table.AddEntity(e, Tick);
        table.SetComponent(row, component1, Tick);
        table.SetComponent(row, component2, Tick);
        _records[e.Id] = new EntityRecord { Table = table, Row = row };
        return e;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Entity CreateEntity<T1, T2, T3>(in T1 component1, in T2 component2, in T3 component3)
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
    {
        Entity e = CreateEntity();
        var mask = ComponentMask.Empty
            .With(ComponentType<T1>.Id)
            .With(ComponentType<T2>.Id)
            .With(ComponentType<T3>.Id);
        var table = GetOrCreateTable(mask);
        int row = table.AddEntity(e, Tick);
        table.SetComponent(row, component1, Tick);
        table.SetComponent(row, component2, Tick);
        table.SetComponent(row, component3, Tick);
        _records[e.Id] = new EntityRecord { Table = table, Row = row };
        return e;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Entity CreateEntity<T1, T2, T3, T4>(in T1 component1, in T2 component2, in T3 component3, in T4 component4)
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
        where T4 : unmanaged
    {
        Entity e = CreateEntity();
        var mask = ComponentMask.Empty
            .With(ComponentType<T1>.Id)
            .With(ComponentType<T2>.Id)
            .With(ComponentType<T3>.Id)
            .With(ComponentType<T4>.Id);
        var table = GetOrCreateTable(mask);
        int row = table.AddEntity(e, Tick);
        table.SetComponent(row, component1, Tick);
        table.SetComponent(row, component2, Tick);
        table.SetComponent(row, component3, Tick);
        table.SetComponent(row, component4, Tick);
        _records[e.Id] = new EntityRecord { Table = table, Row = row };
        return e;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int BeginStagedEntity(Entity entity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _stagedToken++;
        _stagedCount = 0;
        _builderScratchOffset = 0;
        _stagedMask = ComponentMask.Empty;
        return _stagedToken;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void StageComponent<T>(int token, in T component) where T : unmanaged
    {
        if (token != _stagedToken)
            throw new InvalidOperationException("EntityBuilder cannot be reused after Build() or interleaved across builders.");

        int typeId = ComponentType<T>.Id;
        int size = sizeof(T);
        if (checked(_builderScratchOffset + size) > _builderScratchCap)
        {
            _builderScratchCap = checked(Math.Max(_builderScratchCap * 2, _builderScratchOffset + size));
            _builderScratch = (byte*)NativeMemory.Realloc(_builderScratch, (nuint)_builderScratchCap);
        }

        fixed (T* pComp = &component)
        {
            Buffer.MemoryCopy(pComp, _builderScratch + _builderScratchOffset, size, size);
        }

        for (int i = 0; i < _stagedCount; i++)
        {
            if (_stagedEntries[i].TypeId == typeId)
            {
                _stagedEntries[i].Offset = _builderScratchOffset;
                _stagedEntries[i].Size = size;
                _builderScratchOffset += size;
                return;
            }
        }

        if (_stagedCount >= _stagedEntries.Length)
        {
            Array.Resize(ref _stagedEntries, _stagedEntries.Length * 2);
        }

        _stagedEntries[_stagedCount++] = new StagedEntry
        {
            TypeId = typeId,
            Offset = _builderScratchOffset,
            Size = size
        };
        _stagedMask = _stagedMask.With(typeId);
        _builderScratchOffset += size;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Entity CommitStagedEntity(int token, Entity entity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (token != _stagedToken)
            return entity; // Already committed via Build() or implicit conversion

        _stagedToken++;
        if (_stagedCount == 0)
            return entity;

        var table = GetOrCreateTable(_stagedMask);
        int row = table.AddEntity(entity, Tick);
        for (int i = 0; i < _stagedCount; i++)
        {
            var entry = _stagedEntries[i];
            table.SetRawComponent(entry.TypeId, row, new ReadOnlySpan<byte>(_builderScratch + entry.Offset, entry.Size), Tick);
        }
        _records[entity.Id] = new EntityRecord { Table = table, Row = row };
        _stagedCount = 0;
        _builderScratchOffset = 0;
        return entity;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DestroyEntity(Entity entity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateEntity(entity);

        ref EntityRecord record = ref _records[entity.Id];
        if (record.Table != null)
        {
            Entity moved = record.Table.RemoveAt(record.Row, Tick);
            if (!moved.IsNull)
            {
                _records[moved.Id].Row = record.Row;
            }
            record.Table = null;
            record.Row = -1;
        }

        _versions[entity.Id]++;
        _alive[entity.Id] = 0;
        _recycledIds.Push(entity.Id);
        _activeEntityCount--;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsAlive(Entity entity)
    {
        if (_disposed) return false;
        return (uint)entity.Id < (uint)_nextId && _alive[entity.Id] != 0 && _versions[entity.Id] == entity.Version;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasComponent<T>(Entity entity) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateEntity(entity);
        var table = _records[entity.Id].Table;
        return table != null && table.Archetype.Mask.Has(ComponentType<T>.Id);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T GetComponent<T>(Entity entity) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateEntity(entity);
        ref EntityRecord record = ref _records[entity.Id];
        if (record.Table == null || !record.Table.Archetype.Mask.Has(ComponentType<T>.Id))
        {
            throw new InvalidOperationException($"Entity {entity} does not have component {typeof(T).Name}");
        }
        return ref record.Table.GetComponent<T>(record.Row);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T GetComponentMut<T>(Entity entity) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateEntity(entity);
        ref EntityRecord record = ref _records[entity.Id];
        if (record.Table == null || !record.Table.Archetype.Mask.Has(ComponentType<T>.Id))
        {
            throw new InvalidOperationException($"Entity {entity} does not have component {typeof(T).Name}");
        }
        record.Table.MarkColumnChanged<T>(Tick);
        return ref record.Table.GetComponent<T>(record.Row);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddComponent<T>(Entity entity, in T component) where T : unmanaged
    {
        SetComponent(entity, in component);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetComponent<T>(Entity entity, in T component) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateEntity(entity);
        ref EntityRecord record = ref _records[entity.Id];

        if (record.Table == null)
        {
            var mask = ComponentMask.Empty.With(ComponentType<T>.Id);
            var table = GetOrCreateTable(mask);
            int row = table.AddEntity(entity, Tick);
            table.SetComponent(row, component, Tick);
            record.Table = table;
            record.Row = row;
            return;
        }

        int typeId = ComponentType<T>.Id;
        if (record.Table.Archetype.Mask.Has(typeId))
        {
            record.Table.SetComponent(record.Row, component, Tick);
            return;
        }

        var newMask = record.Table.Archetype.Mask.With(typeId);
        var newTable = GetOrCreateTable(newMask);

        int newRow = newTable.AddEntity(entity, Tick);
        foreach (int existingTypeId in record.Table.Archetype.ComponentTypeIds)
        {
            CopyComponentData(record.Table, record.Row, newTable, newRow, existingTypeId, Tick);
        }
        newTable.SetComponent(newRow, component, Tick);

        Entity moved = record.Table.RemoveAt(record.Row, Tick);
        if (!moved.IsNull)
        {
            _records[moved.Id].Row = record.Row;
        }

        record.Table = newTable;
        record.Row = newRow;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RemoveComponent<T>(Entity entity) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateEntity(entity);
        ref EntityRecord record = ref _records[entity.Id];
        if (record.Table == null || !record.Table.Archetype.Mask.Has(ComponentType<T>.Id))
            return;

        int typeId = ComponentType<T>.Id;
        var newMask = record.Table.Archetype.Mask.Without(typeId);

        if (newMask == ComponentMask.Empty)
        {
            Entity moved = record.Table.RemoveAt(record.Row, Tick);
            if (!moved.IsNull) _records[moved.Id].Row = record.Row;
            record.Table = null;
            record.Row = -1;
            return;
        }

        var newTable = GetOrCreateTable(newMask);
        int newRow = newTable.AddEntity(entity, Tick);
        foreach (int existingTypeId in newTable.Archetype.ComponentTypeIds)
        {
            CopyComponentData(record.Table, record.Row, newTable, newRow, existingTypeId, Tick);
        }

        Entity movedEntity = record.Table.RemoveAt(record.Row, Tick);
        if (!movedEntity.IsNull)
        {
            _records[movedEntity.Id].Row = record.Row;
        }

        record.Table = newTable;
        record.Row = newRow;
    }

    public EntityCommandBuffer CreateCommandBuffer(int initialCapacityBytes = 16384)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new EntityCommandBuffer(initialCapacityBytes);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Query<T1> Query<T1>() where T1 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mask = ComponentMask.Empty.With(ComponentType<T1>.Id);
        var tables = CollectionsMarshal.AsSpan(_tableList);
        var table = FindPrimaryTable(mask, out int totalCount);
        if (table == null || table.Count == 0)
        {
            return new Query<T1>(Span<T1>.Empty, ReadOnlySpan<Entity>.Empty, tables, mask, ComponentMask.Empty, -1, 0, 0);
        }
        return new Query<T1>(table.GetSpan<T1>(), table.GetEntities(), tables, mask, ComponentMask.Empty, -1, 0, totalCount);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Query<T1, T2> Query<T1, T2>()
        where T1 : unmanaged
        where T2 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mask = ComponentMask.Empty.With(ComponentType<T1>.Id).With(ComponentType<T2>.Id);
        var tables = CollectionsMarshal.AsSpan(_tableList);
        var table = FindPrimaryTable(mask, out int totalCount);
        if (table == null || table.Count == 0)
        {
            return new Query<T1, T2>(Span<T1>.Empty, Span<T2>.Empty, ReadOnlySpan<Entity>.Empty, tables, mask, ComponentMask.Empty, -1, 0, 0);
        }
        return new Query<T1, T2>(table.GetSpan<T1>(), table.GetSpan<T2>(), table.GetEntities(), tables, mask, ComponentMask.Empty, -1, 0, totalCount);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Query<T1, T2, T3> Query<T1, T2, T3>()
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mask = ComponentMask.Empty
            .With(ComponentType<T1>.Id)
            .With(ComponentType<T2>.Id)
            .With(ComponentType<T3>.Id);
        var tables = CollectionsMarshal.AsSpan(_tableList);
        var table = FindPrimaryTable(mask, out int totalCount);
        if (table == null || table.Count == 0)
        {
            return new Query<T1, T2, T3>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, ReadOnlySpan<Entity>.Empty, tables, mask, ComponentMask.Empty, -1, 0, 0);
        }
        return new Query<T1, T2, T3>(table.GetSpan<T1>(), table.GetSpan<T2>(), table.GetSpan<T3>(), table.GetEntities(), tables, mask, ComponentMask.Empty, -1, 0, totalCount);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Query<T1, T2, T3, T4> Query<T1, T2, T3, T4>()
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
        where T4 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mask = ComponentMask.Empty
            .With(ComponentType<T1>.Id)
            .With(ComponentType<T2>.Id)
            .With(ComponentType<T3>.Id)
            .With(ComponentType<T4>.Id);
        var tables = CollectionsMarshal.AsSpan(_tableList);
        var table = FindPrimaryTable(mask, out int totalCount);
        if (table == null || table.Count == 0)
        {
            return new Query<T1, T2, T3, T4>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, ReadOnlySpan<Entity>.Empty, tables, mask, ComponentMask.Empty, -1, 0, 0);
        }
        return new Query<T1, T2, T3, T4>(table.GetSpan<T1>(), table.GetSpan<T2>(), table.GetSpan<T3>(), table.GetSpan<T4>(), table.GetEntities(), tables, mask, ComponentMask.Empty, -1, 0, totalCount);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Query<T1, T2, T3, T4, T5> Query<T1, T2, T3, T4, T5>()
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
        where T4 : unmanaged
        where T5 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mask = ComponentMask.Empty
            .With(ComponentType<T1>.Id)
            .With(ComponentType<T2>.Id)
            .With(ComponentType<T3>.Id)
            .With(ComponentType<T4>.Id)
            .With(ComponentType<T5>.Id);
        var tables = CollectionsMarshal.AsSpan(_tableList);
        var table = FindPrimaryTable(mask, out int totalCount);
        if (table == null || table.Count == 0)
        {
            return new Query<T1, T2, T3, T4, T5>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, Span<T5>.Empty, ReadOnlySpan<Entity>.Empty, tables, mask, ComponentMask.Empty, -1, 0, 0);
        }
        return new Query<T1, T2, T3, T4, T5>(table.GetSpan<T1>(), table.GetSpan<T2>(), table.GetSpan<T3>(), table.GetSpan<T4>(), table.GetSpan<T5>(), table.GetEntities(), tables, mask, ComponentMask.Empty, -1, 0, totalCount);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Query<T1, T2, T3, T4, T5, T6> Query<T1, T2, T3, T4, T5, T6>()
        where T1 : unmanaged
        where T2 : unmanaged
        where T3 : unmanaged
        where T4 : unmanaged
        where T5 : unmanaged
        where T6 : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var mask = ComponentMask.Empty
            .With(ComponentType<T1>.Id)
            .With(ComponentType<T2>.Id)
            .With(ComponentType<T3>.Id)
            .With(ComponentType<T4>.Id)
            .With(ComponentType<T5>.Id)
            .With(ComponentType<T6>.Id);
        var tables = CollectionsMarshal.AsSpan(_tableList);
        var table = FindPrimaryTable(mask, out int totalCount);
        if (table == null || table.Count == 0)
        {
            return new Query<T1, T2, T3, T4, T5, T6>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, Span<T5>.Empty, Span<T6>.Empty, ReadOnlySpan<Entity>.Empty, tables, mask, ComponentMask.Empty, -1, 0, 0);
        }
        return new Query<T1, T2, T3, T4, T5, T6>(table.GetSpan<T1>(), table.GetSpan<T2>(), table.GetSpan<T3>(), table.GetSpan<T4>(), table.GetSpan<T5>(), table.GetSpan<T6>(), table.GetEntities(), tables, mask, ComponentMask.Empty, -1, 0, totalCount);
    }

    internal ArchetypeTable[] CollectMatchingTables(in ComponentMask required, in ComponentMask excluded)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var list = new List<ArchetypeTable>();
        for (int i = 0; i < _tableList.Count; i++)
        {
            var tbl = _tableList[i];
            if (tbl.Archetype.Matches(required, excluded))
            {
                list.Add(tbl);
            }
        }
        return list.ToArray();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetPositionAndBounds(int entityId, out Position2D pos, out AABB2D bounds)
    {
        if ((uint)entityId < (uint)_records.Length)
        {
            ref readonly EntityRecord rec = ref _records[entityId];
            var table = rec.Table;
            if (table != null &&
                table.Archetype.Mask.Has(ComponentType<Position2D>.Id) &&
                table.Archetype.Mask.Has(ComponentType<AABB2D>.Id))
            {
                pos = table.GetComponent<Position2D>(rec.Row);
                bounds = table.GetComponent<AABB2D>(rec.Row);
                return true;
            }
        }

        pos = default;
        bounds = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryGetEntityRecord(int entityId, out ArchetypeTable? table, out int row)
    {
        if ((uint)entityId < (uint)_records.Length)
        {
            ref readonly EntityRecord rec = ref _records[entityId];
            if (rec.Table != null)
            {
                table = rec.Table;
                row = rec.Row;
                return true;
            }
        }
        table = null;
        row = -1;
        return false;
    }

    public void AddSystem(ISystem system)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(system);
        _systems.Add(system);
        _scheduler.Add(system);
    }

    public void RunSystems(float dt)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Tick++;
        _scheduler.RunAll(this, dt);
    }

    public void RunStage(SystemStage stage, float dt)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _scheduler.RunStage(this, stage, dt);
    }

    public void AdvanceTick()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Tick++;
    }

    public void RunSystem<TSystem>(float dt) where TSystem : ISystem, new()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var sys = new TSystem();
        sys.Update(this, dt);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ArchetypeTable? FindPrimaryTable(in ComponentMask mask, out int totalCount)
    {
        ArchetypeTable? best = null;
        int maxCount = -1;
        totalCount = 0;
        for (int i = 0; i < _tableList.Count; i++)
        {
            var tbl = _tableList[i];
            if (tbl.Archetype.Mask.ContainsAll(mask))
            {
                totalCount += tbl.Count;
                if (tbl.Count > maxCount)
                {
                    best = tbl;
                    maxCount = tbl.Count;
                }
            }
        }
        return best;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ArchetypeTable GetOrCreateTable(in ComponentMask mask)
    {
        if (_tables.TryGetValue(mask, out var existing))
            return existing;

        var archetype = new Archetype(_tables.Count, mask);
        var table = new ArchetypeTable(archetype);
        _tables[mask] = table;
        _tableList.Add(table);
        ArchetypeGraphVersion++;
        return table;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyComponentData(ArchetypeTable src, int srcRow, ArchetypeTable dst, int dstRow, int typeId, uint worldTick)
    {
        src.CopyComponentTo(srcRow, dst, dstRow, typeId, worldTick);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ValidateEntity(Entity entity)
    {
        if (!IsAlive(entity))
        {
            throw new InvalidOperationException($"Entity {entity} is invalid or destroyed.");
        }
    }

    private void EnsureEntityCapacity(int required)
    {
        if (required <= _versions.Length) return;

        int newCap = Math.Max(_versions.Length * 2, required);
        Array.Resize(ref _versions, newCap);
        Array.Resize(ref _alive, newCap);
        Array.Resize(ref _records, newCap);
    }

    ~World() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);

        _scheduler.Dispose();

        for (int i = 0; i < _tableList.Count; i++)
        {
            _tableList[i].Dispose();
        }
        _tableList.Clear();
        _tables.Clear();

        if (_builderScratch != null)
        {
            NativeMemory.Free(_builderScratch);
            _builderScratch = null;
        }
    }
}
