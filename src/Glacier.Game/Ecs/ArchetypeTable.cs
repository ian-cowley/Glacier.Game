namespace Glacier.Game.Ecs;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// Contiguous unmanaged Struct of Arrays (SoA) table for a specific Archetype.
/// Backed by 64-byte aligned NativeMemory buffers with per-column change ticks and zero GC heap allocations.
/// </summary>
public sealed unsafe class ArchetypeTable : IDisposable
{
    private const int DefaultInitialCapacity = 1024;

    private readonly int[] _typeIdToColumnIndex;
    private readonly int[] _columnSizes;
    private byte** _columns;
    private uint* _columnChangeTicks;
    private uint* _columnAddedTicks;
    private Entity* _entities;
    private int _capacity;
    private bool _disposed;

    public Archetype Archetype { get; }
    public int Count { get; private set; }
    public int Capacity => _capacity;
    public uint LastStructureTick { get; private set; }

    public ArchetypeTable(Archetype archetype, int initialCapacity = DefaultInitialCapacity)
    {
        Archetype = archetype;
        _capacity = Math.Max(16, initialCapacity);

        int maxTypeId = 0;
        foreach (int typeId in archetype.ComponentTypeIds)
        {
            if (typeId > maxTypeId) maxTypeId = typeId;
        }

        _typeIdToColumnIndex = new int[maxTypeId + 1];
        Array.Fill(_typeIdToColumnIndex, -1);

        int colCount = Math.Max(1, archetype.ComponentCount);
        _columnSizes = new int[archetype.ComponentCount];
        _columns = (byte**)NativeMemory.AllocZeroed(checked((nuint)sizeof(byte*) * (nuint)(uint)colCount));
        _columnChangeTicks = (uint*)NativeMemory.AllocZeroed(checked((nuint)sizeof(uint) * (nuint)(uint)colCount));
        _columnAddedTicks = (uint*)NativeMemory.AllocZeroed(checked((nuint)sizeof(uint) * (nuint)(uint)colCount));

        nuint entityBytes = checked((nuint)sizeof(Entity) * (nuint)(uint)_capacity);
        _entities = (Entity*)NativeMemory.AlignedAlloc(entityBytes, 64);
        NativeMemory.Clear(_entities, entityBytes);

        for (int i = 0; i < archetype.ComponentCount; i++)
        {
            int typeId = archetype.ComponentTypeIds[i];
            _typeIdToColumnIndex[typeId] = i;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int AddEntity(Entity entity, uint worldTick = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureCapacity(Count + 1);
        int index = Count++;
        _entities[index] = entity;
        LastStructureTick = worldTick;
        for (int i = 0; i < Archetype.ComponentCount; i++)
        {
            _columnAddedTicks[i] = worldTick;
            _columnChangeTicks[i] = worldTick;
        }
        return index;
    }

    /// <summary>
    /// Removes an entity at the specified row using swap-with-last in O(1).
    /// Returns the entity that was moved into 'row' (or Entity.Null if row was the last element).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Entity RemoveAt(int row, uint worldTick = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)row >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(row));

        int lastIndex = Count - 1;
        Entity movedEntity = Entity.Null;

        if (row != lastIndex)
        {
            _entities[row] = _entities[lastIndex];
            movedEntity = _entities[row];

            for (int col = 0; col < Archetype.ComponentCount; col++)
            {
                int elemSize = _columnSizes[col];
                if (elemSize > 0 && _columns[col] != null)
                {
                    byte* dst = _columns[col] + ((nuint)(uint)row * (nuint)(uint)elemSize);
                    byte* src = _columns[col] + ((nuint)(uint)lastIndex * (nuint)(uint)elemSize);
                    Buffer.MemoryCopy(src, dst, elemSize, elemSize);
                }
            }
        }

        Count--;
        LastStructureTick = worldTick;
        return movedEntity;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref T GetComponent<T>(int row) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)row >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(row));
        int typeId = ComponentType<T>.Id;
        int col = GetColumnIndex(typeId);
        EnsureColumnAllocated<T>(col);
        if (_columnSizes[col] != sizeof(T))
            throw new InvalidOperationException($"Component column size mismatch for {typeof(T).Name}: expected {_columnSizes[col]}, got {sizeof(T)}.");
        return ref Unsafe.AsRef<T>(_columns[col] + checked((nuint)(uint)row * (nuint)sizeof(T)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetComponent<T>(int row, in T value, uint worldTick = 1) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)row >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(row));
        int typeId = ComponentType<T>.Id;
        int col = GetColumnIndex(typeId);
        EnsureColumnAllocated<T>(col);
        if (_columnSizes[col] != sizeof(T))
            throw new InvalidOperationException($"Component column size mismatch for {typeof(T).Name}: expected {_columnSizes[col]}, got {sizeof(T)}.");
        Unsafe.AsRef<T>(_columns[col] + checked((nuint)(uint)row * (nuint)sizeof(T))) = value;
        _columnChangeTicks[col] = worldTick;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetRawComponent(int typeId, int row, ReadOnlySpan<byte> payload, uint worldTick = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)row >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(row));
        if (payload.IsEmpty)
            throw new ArgumentException("Component payload must be non-empty.", nameof(payload));
        int col = GetColumnIndex(typeId);
        EnsureColumnAllocatedWithSize(col, payload.Length);
        int expectedSize = _columnSizes[col];
        if (payload.Length != expectedSize)
            throw new ArgumentException($"Payload length {payload.Length} does not match component column size {expectedSize}.", nameof(payload));
        byte* dst = _columns[col] + checked((nuint)(uint)row * (nuint)(uint)expectedSize);
        payload.CopyTo(new Span<byte>(dst, expectedSize));
        _columnChangeTicks[col] = worldTick;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Span<T> GetSpan<T>() where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int typeId = ComponentType<T>.Id;
        int col = GetColumnIndex(typeId);
        EnsureColumnAllocated<T>(col);
        return new Span<T>(_columns[col], Count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Span<T> GetWritableSpan<T>(uint worldTick) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int typeId = ComponentType<T>.Id;
        int col = GetColumnIndex(typeId);
        EnsureColumnAllocated<T>(col);
        _columnChangeTicks[col] = worldTick;
        return new Span<T>(_columns[col], Count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<T> GetReadOnlySpan<T>() where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int typeId = ComponentType<T>.Id;
        int col = GetColumnIndex(typeId);
        EnsureColumnAllocated<T>(col);
        return new ReadOnlySpan<T>(_columns[col], Count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkColumnChanged<T>(uint worldTick) where T : unmanaged
    {
        MarkColumnChangedById(ComponentType<T>.Id, worldTick);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkColumnChangedById(int typeId, uint worldTick)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)typeId < (uint)_typeIdToColumnIndex.Length)
        {
            int col = _typeIdToColumnIndex[typeId];
            if (col >= 0)
            {
                _columnChangeTicks[col] = worldTick;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint GetColumnChangeTick<T>() where T : unmanaged => GetColumnChangeTickById(ComponentType<T>.Id);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint GetColumnChangeTickById(int typeId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int col = GetColumnIndex(typeId);
        return _columnChangeTicks[col];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasColumnChangedSince(int typeId, uint sinceTick)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)typeId >= (uint)_typeIdToColumnIndex.Length) return false;
        int col = _typeIdToColumnIndex[typeId];
        if (col < 0) return false;
        return IsTickNewer(_columnChangeTicks[col], sinceTick);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsTickNewer(uint tick, uint sinceTick)
    {
        return unchecked((int)(tick - sinceTick)) > 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<Entity> GetEntities()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new ReadOnlySpan<Entity>(_entities, Count);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CopyComponentTo(int srcRow, ArchetypeTable dstTable, int dstRow, int typeId, uint worldTick = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(dstTable);
        ObjectDisposedException.ThrowIf(dstTable._disposed, dstTable);
        if ((uint)srcRow >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(srcRow));
        if ((uint)dstRow >= (uint)dstTable.Count)
            throw new ArgumentOutOfRangeException(nameof(dstRow));
        int srcCol = GetColumnIndex(typeId);
        int dstCol = dstTable.GetColumnIndex(typeId);
        int size = _columnSizes[srcCol];
        if (size > 0 && _columns[srcCol] != null)
        {
            dstTable.EnsureColumnAllocatedWithSize(dstCol, size);
            byte* src = _columns[srcCol] + checked((nuint)(uint)srcRow * (nuint)(uint)size);
            byte* dst = dstTable._columns[dstCol] + checked((nuint)(uint)dstRow * (nuint)(uint)size);
            Buffer.MemoryCopy(src, dst, size, size);
            dstTable._columnChangeTicks[dstCol] = worldTick;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void EnsureColumnAllocatedWithSize(int col, int size)
    {
        if (size <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), "Component column size must be positive.");
        if (_columnSizes[col] == 0)
        {
            _columnSizes[col] = size;
            nuint bytes = checked((nuint)(uint)size * (nuint)(uint)_capacity);
            _columns[col] = (byte*)NativeMemory.AlignedAlloc(bytes, 64);
            NativeMemory.Clear(_columns[col], bytes);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int GetColumnIndex(int typeId)
    {
        if ((uint)typeId >= (uint)_typeIdToColumnIndex.Length || _typeIdToColumnIndex[typeId] < 0)
        {
            throw new InvalidOperationException($"Archetype {Archetype.Id} does not contain component type ID {typeId}");
        }
        return _typeIdToColumnIndex[typeId];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EnsureColumnAllocated<T>(int col) where T : unmanaged
    {
        if (_columnSizes[col] == 0)
        {
            _columnSizes[col] = sizeof(T);
            nuint bytes = checked((nuint)sizeof(T) * (nuint)(uint)_capacity);
            _columns[col] = (byte*)NativeMemory.AlignedAlloc(bytes, 64);
            NativeMemory.Clear(_columns[col], bytes);
        }
    }

    /// <summary>
    /// Checks whether the specified component column pointer is aligned to a 64-byte boundary.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsColumnAligned<T>(nuint alignment = 64) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int typeId = ComponentType<T>.Id;
        int col = GetColumnIndex(typeId);
        EnsureColumnAllocated<T>(col);
        return ((nuint)_columns[col] & (alignment - 1)) == 0;
    }

    /// <summary>
    /// Checks whether the entity ID buffer pointer is aligned to a 64-byte boundary.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsEntitiesAligned(nuint alignment = 64)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ((nuint)_entities & (alignment - 1)) == 0;
    }

    public void Clear(uint worldTick = 1)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Count = 0;
        LastStructureTick = worldTick;
    }

    private void EnsureCapacity(int required)
    {
        if (required <= _capacity) return;

        int newCapacity = Math.Max(_capacity * 2, required);
        nuint oldEntityBytes = checked((nuint)sizeof(Entity) * (nuint)(uint)_capacity);
        nuint newEntityBytes = checked((nuint)sizeof(Entity) * (nuint)(uint)newCapacity);
        _entities = (Entity*)NativeMemory.AlignedRealloc(_entities, newEntityBytes, 64);
        NativeMemory.Clear((byte*)_entities + oldEntityBytes, newEntityBytes - oldEntityBytes);

        for (int col = 0; col < Archetype.ComponentCount; col++)
        {
            int elemSize = _columnSizes[col];
            if (elemSize > 0 && _columns[col] != null)
            {
                nuint oldColBytes = checked((nuint)(uint)elemSize * (nuint)(uint)_capacity);
                nuint newColBytes = checked((nuint)(uint)elemSize * (nuint)(uint)newCapacity);
                _columns[col] = (byte*)NativeMemory.AlignedRealloc(_columns[col], newColBytes, 64);
                NativeMemory.Clear(_columns[col] + oldColBytes, newColBytes - oldColBytes);
            }
        }

        _capacity = newCapacity;
    }

    ~ArchetypeTable() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);

        if (_entities != null)
        {
            NativeMemory.AlignedFree(_entities);
            _entities = null;
        }

        if (_columns != null)
        {
            for (int col = 0; col < Archetype.ComponentCount; col++)
            {
                if (_columns[col] != null)
                {
                    NativeMemory.AlignedFree(_columns[col]);
                    _columns[col] = null;
                }
            }
            NativeMemory.Free(_columns);
            _columns = null;
        }

        if (_columnChangeTicks != null)
        {
            NativeMemory.Free(_columnChangeTicks);
            _columnChangeTicks = null;
        }

        if (_columnAddedTicks != null)
        {
            NativeMemory.Free(_columnAddedTicks);
            _columnAddedTicks = null;
        }
    }
}
