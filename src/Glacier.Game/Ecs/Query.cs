namespace Glacier.Game.Ecs;

using System;
using System.Collections.Generic;

/// <summary>
/// Contiguous SoA slice for a single matching archetype table in a 1-component query.
/// </summary>
public readonly ref struct ArchetypeChunk<T1> where T1 : unmanaged
{
    public readonly Span<T1> Component1Span;
    public readonly ReadOnlySpan<Entity> Entities;
    internal readonly ArchetypeTable Table;
    public int Count => Entities.Length;

    internal ArchetypeChunk(ArchetypeTable table, Span<T1> c1, ReadOnlySpan<Entity> entities)
    {
        Table = table;
        Component1Span = c1;
        Entities = entities;
    }

    public void MarkChanged<T>(uint worldTick) where T : unmanaged => Table.MarkColumnChanged<T>(worldTick);
}

public readonly ref struct ArchetypeChunk<T1, T2>
    where T1 : unmanaged
    where T2 : unmanaged
{
    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly ReadOnlySpan<Entity> Entities;
    internal readonly ArchetypeTable Table;
    public int Count => Entities.Length;

    internal ArchetypeChunk(ArchetypeTable table, Span<T1> c1, Span<T2> c2, ReadOnlySpan<Entity> entities)
    {
        Table = table;
        Component1Span = c1;
        Component2Span = c2;
        Entities = entities;
    }

    public void MarkChanged<T>(uint worldTick) where T : unmanaged => Table.MarkColumnChanged<T>(worldTick);
}

public readonly ref struct ArchetypeChunk<T1, T2, T3>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
{
    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly Span<T3> Component3Span;
    public readonly ReadOnlySpan<Entity> Entities;
    internal readonly ArchetypeTable Table;
    public int Count => Entities.Length;

    internal ArchetypeChunk(ArchetypeTable table, Span<T1> c1, Span<T2> c2, Span<T3> c3, ReadOnlySpan<Entity> entities)
    {
        Table = table;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Entities = entities;
    }

    public void MarkChanged<T>(uint worldTick) where T : unmanaged => Table.MarkColumnChanged<T>(worldTick);
}

public readonly ref struct ArchetypeChunk<T1, T2, T3, T4>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
    where T4 : unmanaged
{
    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly Span<T3> Component3Span;
    public readonly Span<T4> Component4Span;
    public readonly ReadOnlySpan<Entity> Entities;
    internal readonly ArchetypeTable Table;
    public int Count => Entities.Length;

    internal ArchetypeChunk(ArchetypeTable table, Span<T1> c1, Span<T2> c2, Span<T3> c3, Span<T4> c4, ReadOnlySpan<Entity> entities)
    {
        Table = table;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Component4Span = c4;
        Entities = entities;
    }

    public void MarkChanged<T>(uint worldTick) where T : unmanaged => Table.MarkColumnChanged<T>(worldTick);
}

public readonly ref struct ArchetypeChunk<T1, T2, T3, T4, T5>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
    where T4 : unmanaged
    where T5 : unmanaged
{
    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly Span<T3> Component3Span;
    public readonly Span<T4> Component4Span;
    public readonly Span<T5> Component5Span;
    public readonly ReadOnlySpan<Entity> Entities;
    internal readonly ArchetypeTable Table;
    public int Count => Entities.Length;

    internal ArchetypeChunk(ArchetypeTable table, Span<T1> c1, Span<T2> c2, Span<T3> c3, Span<T4> c4, Span<T5> c5, ReadOnlySpan<Entity> entities)
    {
        Table = table;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Component4Span = c4;
        Component5Span = c5;
        Entities = entities;
    }

    public void MarkChanged<T>(uint worldTick) where T : unmanaged => Table.MarkColumnChanged<T>(worldTick);
}

public readonly ref struct ArchetypeChunk<T1, T2, T3, T4, T5, T6>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
    where T4 : unmanaged
    where T5 : unmanaged
    where T6 : unmanaged
{
    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly Span<T3> Component3Span;
    public readonly Span<T4> Component4Span;
    public readonly Span<T5> Component5Span;
    public readonly Span<T6> Component6Span;
    public readonly ReadOnlySpan<Entity> Entities;
    internal readonly ArchetypeTable Table;
    public int Count => Entities.Length;

    internal ArchetypeChunk(ArchetypeTable table, Span<T1> c1, Span<T2> c2, Span<T3> c3, Span<T4> c4, Span<T5> c5, Span<T6> c6, ReadOnlySpan<Entity> entities)
    {
        Table = table;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Component4Span = c4;
        Component5Span = c5;
        Component6Span = c6;
        Entities = entities;
    }

    public void MarkChanged<T>(uint worldTick) where T : unmanaged => Table.MarkColumnChanged<T>(worldTick);
}

internal static class QueryFilterHelper
{
    public static bool MatchesTable(ArchetypeTable tbl, in ComponentMask req, in ComponentMask exc, int changedTypeId, uint sinceTick)
    {
        if (tbl.Count <= 0) return false;
        if (!tbl.Archetype.Matches(req, exc)) return false;
        if (changedTypeId >= 0 && !tbl.HasColumnChangedSince(changedTypeId, sinceTick)) return false;
        return true;
    }

    public static ArchetypeTable? FindFirstMatching(
        ReadOnlySpan<ArchetypeTable> tables,
        in ComponentMask req,
        in ComponentMask exc,
        int changedTypeId,
        uint sinceTick,
        out int totalCount)
    {
        ArchetypeTable? best = null;
        int maxCount = -1;
        totalCount = 0;
        for (int i = 0; i < tables.Length; i++)
        {
            var tbl = tables[i];
            if (MatchesTable(tbl, req, exc, changedTypeId, sinceTick))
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
}

public readonly ref struct Query<T1> where T1 : unmanaged
{
    private readonly ReadOnlySpan<ArchetypeTable> _tables;
    private readonly ComponentMask _mask;
    private readonly ComponentMask _excludeMask;
    private readonly int _changedTypeId;
    private readonly uint _sinceTick;

    public readonly Span<T1> Component1Span;
    public readonly ReadOnlySpan<Entity> Entities;
    public int Count => Entities.Length;
    public int TotalCount { get; }

    public Query(Span<T1> c1, ReadOnlySpan<Entity> entities)
    {
        _tables = ReadOnlySpan<ArchetypeTable>.Empty;
        _mask = default;
        _excludeMask = ComponentMask.Empty;
        _changedTypeId = -1;
        _sinceTick = 0;
        Component1Span = c1;
        Entities = entities;
        TotalCount = entities.Length;
    }

    internal Query(Span<T1> c1, ReadOnlySpan<Entity> entities, ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick, int totalCount)
    {
        _tables = tables;
        _mask = mask;
        _excludeMask = excludeMask;
        _changedTypeId = changedTypeId;
        _sinceTick = sinceTick;
        Component1Span = c1;
        Entities = entities;
        TotalCount = totalCount;
    }

    public Query<T1> With<TTag>() where TTag : unmanaged
    {
        var req = _mask.With(ComponentType<TTag>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, req, _excludeMask, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1>(Span<T1>.Empty, ReadOnlySpan<Entity>.Empty, _tables, req, _excludeMask, _changedTypeId, _sinceTick, 0)
            : new Query<T1>(best.GetSpan<T1>(), best.GetEntities(), _tables, req, _excludeMask, _changedTypeId, _sinceTick, total);
    }

    public Query<T1> Without<TExclude>() where TExclude : unmanaged
    {
        var exc = _excludeMask.With(ComponentType<TExclude>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, exc, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1>(Span<T1>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, exc, _changedTypeId, _sinceTick, 0)
            : new Query<T1>(best.GetSpan<T1>(), best.GetEntities(), _tables, _mask, exc, _changedTypeId, _sinceTick, total);
    }

    public Query<T1> ChangedSince<TChanged>(uint sinceTick) where TChanged : unmanaged
    {
        int cid = ComponentType<TChanged>.Id;
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, _excludeMask, cid, sinceTick, out int total);
        return best == null
            ? new Query<T1>(Span<T1>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, _excludeMask, cid, sinceTick, 0)
            : new Query<T1>(best.GetSpan<T1>(), best.GetEntities(), _tables, _mask, _excludeMask, cid, sinceTick, total);
    }

    public Enumerator GetEnumerator() => new(_tables, _mask, _excludeMask, _changedTypeId, _sinceTick);

    public ref struct Enumerator
    {
        private readonly ReadOnlySpan<ArchetypeTable> _tables;
        private readonly ComponentMask _mask;
        private readonly ComponentMask _excludeMask;
        private readonly int _changedTypeId;
        private readonly uint _sinceTick;
        private int _index;
        public ArchetypeChunk<T1> Current { get; private set; }

        internal Enumerator(ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick)
        {
            _tables = tables;
            _mask = mask;
            _excludeMask = excludeMask;
            _changedTypeId = changedTypeId;
            _sinceTick = sinceTick;
            _index = -1;
            Current = default;
        }

        public bool MoveNext()
        {
            while (++_index < _tables.Length)
            {
                var tbl = _tables[_index];
                if (QueryFilterHelper.MatchesTable(tbl, _mask, _excludeMask, _changedTypeId, _sinceTick))
                {
                    Current = new ArchetypeChunk<T1>(tbl, tbl.GetSpan<T1>(), tbl.GetEntities());
                    return true;
                }
            }
            return false;
        }
    }
}

public readonly ref struct Query<T1, T2>
    where T1 : unmanaged
    where T2 : unmanaged
{
    private readonly ReadOnlySpan<ArchetypeTable> _tables;
    private readonly ComponentMask _mask;
    private readonly ComponentMask _excludeMask;
    private readonly int _changedTypeId;
    private readonly uint _sinceTick;

    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly ReadOnlySpan<Entity> Entities;
    public int Count => Entities.Length;
    public int TotalCount { get; }

    public Query(Span<T1> c1, Span<T2> c2, ReadOnlySpan<Entity> entities)
    {
        _tables = ReadOnlySpan<ArchetypeTable>.Empty;
        _mask = default;
        _excludeMask = ComponentMask.Empty;
        _changedTypeId = -1;
        _sinceTick = 0;
        Component1Span = c1;
        Component2Span = c2;
        Entities = entities;
        TotalCount = entities.Length;
    }

    internal Query(Span<T1> c1, Span<T2> c2, ReadOnlySpan<Entity> entities, ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick, int totalCount)
    {
        _tables = tables;
        _mask = mask;
        _excludeMask = excludeMask;
        _changedTypeId = changedTypeId;
        _sinceTick = sinceTick;
        Component1Span = c1;
        Component2Span = c2;
        Entities = entities;
        TotalCount = totalCount;
    }

    public Query<T1, T2> With<TTag>() where TTag : unmanaged
    {
        var req = _mask.With(ComponentType<TTag>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, req, _excludeMask, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1, T2>(Span<T1>.Empty, Span<T2>.Empty, ReadOnlySpan<Entity>.Empty, _tables, req, _excludeMask, _changedTypeId, _sinceTick, 0)
            : new Query<T1, T2>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetEntities(), _tables, req, _excludeMask, _changedTypeId, _sinceTick, total);
    }

    public Query<T1, T2> Without<TExclude>() where TExclude : unmanaged
    {
        var exc = _excludeMask.With(ComponentType<TExclude>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, exc, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1, T2>(Span<T1>.Empty, Span<T2>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, exc, _changedTypeId, _sinceTick, 0)
            : new Query<T1, T2>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetEntities(), _tables, _mask, exc, _changedTypeId, _sinceTick, total);
    }

    public Query<T1, T2> ChangedSince<TChanged>(uint sinceTick) where TChanged : unmanaged
    {
        int cid = ComponentType<TChanged>.Id;
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, _excludeMask, cid, sinceTick, out int total);
        return best == null
            ? new Query<T1, T2>(Span<T1>.Empty, Span<T2>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, _excludeMask, cid, sinceTick, 0)
            : new Query<T1, T2>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetEntities(), _tables, _mask, _excludeMask, cid, sinceTick, total);
    }

    public Enumerator GetEnumerator() => new(_tables, _mask, _excludeMask, _changedTypeId, _sinceTick);

    public ref struct Enumerator
    {
        private readonly ReadOnlySpan<ArchetypeTable> _tables;
        private readonly ComponentMask _mask;
        private readonly ComponentMask _excludeMask;
        private readonly int _changedTypeId;
        private readonly uint _sinceTick;
        private int _index;
        public ArchetypeChunk<T1, T2> Current { get; private set; }

        internal Enumerator(ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick)
        {
            _tables = tables;
            _mask = mask;
            _excludeMask = excludeMask;
            _changedTypeId = changedTypeId;
            _sinceTick = sinceTick;
            _index = -1;
            Current = default;
        }

        public bool MoveNext()
        {
            while (++_index < _tables.Length)
            {
                var tbl = _tables[_index];
                if (QueryFilterHelper.MatchesTable(tbl, _mask, _excludeMask, _changedTypeId, _sinceTick))
                {
                    Current = new ArchetypeChunk<T1, T2>(tbl, tbl.GetSpan<T1>(), tbl.GetSpan<T2>(), tbl.GetEntities());
                    return true;
                }
            }
            return false;
        }
    }
}

public readonly ref struct Query<T1, T2, T3>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
{
    private readonly ReadOnlySpan<ArchetypeTable> _tables;
    private readonly ComponentMask _mask;
    private readonly ComponentMask _excludeMask;
    private readonly int _changedTypeId;
    private readonly uint _sinceTick;

    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly Span<T3> Component3Span;
    public readonly ReadOnlySpan<Entity> Entities;
    public int Count => Entities.Length;
    public int TotalCount { get; }

    public Query(Span<T1> c1, Span<T2> c2, Span<T3> c3, ReadOnlySpan<Entity> entities)
    {
        _tables = ReadOnlySpan<ArchetypeTable>.Empty;
        _mask = default;
        _excludeMask = ComponentMask.Empty;
        _changedTypeId = -1;
        _sinceTick = 0;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Entities = entities;
        TotalCount = entities.Length;
    }

    internal Query(Span<T1> c1, Span<T2> c2, Span<T3> c3, ReadOnlySpan<Entity> entities, ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick, int totalCount)
    {
        _tables = tables;
        _mask = mask;
        _excludeMask = excludeMask;
        _changedTypeId = changedTypeId;
        _sinceTick = sinceTick;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Entities = entities;
        TotalCount = totalCount;
    }

    public Query<T1, T2, T3> With<TTag>() where TTag : unmanaged
    {
        var req = _mask.With(ComponentType<TTag>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, req, _excludeMask, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, ReadOnlySpan<Entity>.Empty, _tables, req, _excludeMask, _changedTypeId, _sinceTick, 0)
            : new Query<T1, T2, T3>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetEntities(), _tables, req, _excludeMask, _changedTypeId, _sinceTick, total);
    }

    public Query<T1, T2, T3> Without<TExclude>() where TExclude : unmanaged
    {
        var exc = _excludeMask.With(ComponentType<TExclude>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, exc, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, exc, _changedTypeId, _sinceTick, 0)
            : new Query<T1, T2, T3>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetEntities(), _tables, _mask, exc, _changedTypeId, _sinceTick, total);
    }

    public Query<T1, T2, T3> ChangedSince<TChanged>(uint sinceTick) where TChanged : unmanaged
    {
        int cid = ComponentType<TChanged>.Id;
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, _excludeMask, cid, sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, _excludeMask, cid, sinceTick, 0)
            : new Query<T1, T2, T3>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetEntities(), _tables, _mask, _excludeMask, cid, sinceTick, total);
    }

    public Enumerator GetEnumerator() => new(_tables, _mask, _excludeMask, _changedTypeId, _sinceTick);

    public ref struct Enumerator
    {
        private readonly ReadOnlySpan<ArchetypeTable> _tables;
        private readonly ComponentMask _mask;
        private readonly ComponentMask _excludeMask;
        private readonly int _changedTypeId;
        private readonly uint _sinceTick;
        private int _index;
        public ArchetypeChunk<T1, T2, T3> Current { get; private set; }

        internal Enumerator(ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick)
        {
            _tables = tables;
            _mask = mask;
            _excludeMask = excludeMask;
            _changedTypeId = changedTypeId;
            _sinceTick = sinceTick;
            _index = -1;
            Current = default;
        }

        public bool MoveNext()
        {
            while (++_index < _tables.Length)
            {
                var tbl = _tables[_index];
                if (QueryFilterHelper.MatchesTable(tbl, _mask, _excludeMask, _changedTypeId, _sinceTick))
                {
                    Current = new ArchetypeChunk<T1, T2, T3>(tbl, tbl.GetSpan<T1>(), tbl.GetSpan<T2>(), tbl.GetSpan<T3>(), tbl.GetEntities());
                    return true;
                }
            }
            return false;
        }
    }
}

public readonly ref struct Query<T1, T2, T3, T4>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
    where T4 : unmanaged
{
    private readonly ReadOnlySpan<ArchetypeTable> _tables;
    private readonly ComponentMask _mask;
    private readonly ComponentMask _excludeMask;
    private readonly int _changedTypeId;
    private readonly uint _sinceTick;

    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly Span<T3> Component3Span;
    public readonly Span<T4> Component4Span;
    public readonly ReadOnlySpan<Entity> Entities;
    public int Count => Entities.Length;
    public int TotalCount { get; }

    public Query(Span<T1> c1, Span<T2> c2, Span<T3> c3, Span<T4> c4, ReadOnlySpan<Entity> entities)
    {
        _tables = ReadOnlySpan<ArchetypeTable>.Empty;
        _mask = default;
        _excludeMask = ComponentMask.Empty;
        _changedTypeId = -1;
        _sinceTick = 0;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Component4Span = c4;
        Entities = entities;
        TotalCount = entities.Length;
    }

    internal Query(Span<T1> c1, Span<T2> c2, Span<T3> c3, Span<T4> c4, ReadOnlySpan<Entity> entities, ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick, int totalCount)
    {
        _tables = tables;
        _mask = mask;
        _excludeMask = excludeMask;
        _changedTypeId = changedTypeId;
        _sinceTick = sinceTick;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Component4Span = c4;
        Entities = entities;
        TotalCount = totalCount;
    }

    public Query<T1, T2, T3, T4> With<TTag>() where TTag : unmanaged
    {
        var req = _mask.With(ComponentType<TTag>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, req, _excludeMask, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3, T4>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, ReadOnlySpan<Entity>.Empty, _tables, req, _excludeMask, _changedTypeId, _sinceTick, 0)
            : new Query<T1, T2, T3, T4>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetSpan<T4>(), best.GetEntities(), _tables, req, _excludeMask, _changedTypeId, _sinceTick, total);
    }

    public Query<T1, T2, T3, T4> Without<TExclude>() where TExclude : unmanaged
    {
        var exc = _excludeMask.With(ComponentType<TExclude>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, exc, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3, T4>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, exc, _changedTypeId, _sinceTick, 0)
            : new Query<T1, T2, T3, T4>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetSpan<T4>(), best.GetEntities(), _tables, _mask, exc, _changedTypeId, _sinceTick, total);
    }

    public Query<T1, T2, T3, T4> ChangedSince<TChanged>(uint sinceTick) where TChanged : unmanaged
    {
        int cid = ComponentType<TChanged>.Id;
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, _excludeMask, cid, sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3, T4>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, _excludeMask, cid, sinceTick, 0)
            : new Query<T1, T2, T3, T4>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetSpan<T4>(), best.GetEntities(), _tables, _mask, _excludeMask, cid, sinceTick, total);
    }

    public Enumerator GetEnumerator() => new(_tables, _mask, _excludeMask, _changedTypeId, _sinceTick);

    public ref struct Enumerator
    {
        private readonly ReadOnlySpan<ArchetypeTable> _tables;
        private readonly ComponentMask _mask;
        private readonly ComponentMask _excludeMask;
        private readonly int _changedTypeId;
        private readonly uint _sinceTick;
        private int _index;
        public ArchetypeChunk<T1, T2, T3, T4> Current { get; private set; }

        internal Enumerator(ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick)
        {
            _tables = tables;
            _mask = mask;
            _excludeMask = excludeMask;
            _changedTypeId = changedTypeId;
            _sinceTick = sinceTick;
            _index = -1;
            Current = default;
        }

        public bool MoveNext()
        {
            while (++_index < _tables.Length)
            {
                var tbl = _tables[_index];
                if (QueryFilterHelper.MatchesTable(tbl, _mask, _excludeMask, _changedTypeId, _sinceTick))
                {
                    Current = new ArchetypeChunk<T1, T2, T3, T4>(tbl, tbl.GetSpan<T1>(), tbl.GetSpan<T2>(), tbl.GetSpan<T3>(), tbl.GetSpan<T4>(), tbl.GetEntities());
                    return true;
                }
            }
            return false;
        }
    }
}

public readonly ref struct Query<T1, T2, T3, T4, T5>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
    where T4 : unmanaged
    where T5 : unmanaged
{
    private readonly ReadOnlySpan<ArchetypeTable> _tables;
    private readonly ComponentMask _mask;
    private readonly ComponentMask _excludeMask;
    private readonly int _changedTypeId;
    private readonly uint _sinceTick;

    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly Span<T3> Component3Span;
    public readonly Span<T4> Component4Span;
    public readonly Span<T5> Component5Span;
    public readonly ReadOnlySpan<Entity> Entities;
    public int Count => Entities.Length;
    public int TotalCount { get; }

    internal Query(Span<T1> c1, Span<T2> c2, Span<T3> c3, Span<T4> c4, Span<T5> c5, ReadOnlySpan<Entity> entities, ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick, int totalCount)
    {
        _tables = tables;
        _mask = mask;
        _excludeMask = excludeMask;
        _changedTypeId = changedTypeId;
        _sinceTick = sinceTick;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Component4Span = c4;
        Component5Span = c5;
        Entities = entities;
        TotalCount = totalCount;
    }

    public Query<T1, T2, T3, T4, T5> Without<TExclude>() where TExclude : unmanaged
    {
        var exc = _excludeMask.With(ComponentType<TExclude>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, exc, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3, T4, T5>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, Span<T5>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, exc, _changedTypeId, _sinceTick, 0)
            : new Query<T1, T2, T3, T4, T5>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetSpan<T4>(), best.GetSpan<T5>(), best.GetEntities(), _tables, _mask, exc, _changedTypeId, _sinceTick, total);
    }

    public Query<T1, T2, T3, T4, T5> ChangedSince<TChanged>(uint sinceTick) where TChanged : unmanaged
    {
        int cid = ComponentType<TChanged>.Id;
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, _excludeMask, cid, sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3, T4, T5>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, Span<T5>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, _excludeMask, cid, sinceTick, 0)
            : new Query<T1, T2, T3, T4, T5>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetSpan<T4>(), best.GetSpan<T5>(), best.GetEntities(), _tables, _mask, _excludeMask, cid, sinceTick, total);
    }

    public Enumerator GetEnumerator() => new(_tables, _mask, _excludeMask, _changedTypeId, _sinceTick);

    public ref struct Enumerator
    {
        private readonly ReadOnlySpan<ArchetypeTable> _tables;
        private readonly ComponentMask _mask;
        private readonly ComponentMask _excludeMask;
        private readonly int _changedTypeId;
        private readonly uint _sinceTick;
        private int _index;
        public ArchetypeChunk<T1, T2, T3, T4, T5> Current { get; private set; }

        internal Enumerator(ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick)
        {
            _tables = tables;
            _mask = mask;
            _excludeMask = excludeMask;
            _changedTypeId = changedTypeId;
            _sinceTick = sinceTick;
            _index = -1;
            Current = default;
        }

        public bool MoveNext()
        {
            while (++_index < _tables.Length)
            {
                var tbl = _tables[_index];
                if (QueryFilterHelper.MatchesTable(tbl, _mask, _excludeMask, _changedTypeId, _sinceTick))
                {
                    Current = new ArchetypeChunk<T1, T2, T3, T4, T5>(tbl, tbl.GetSpan<T1>(), tbl.GetSpan<T2>(), tbl.GetSpan<T3>(), tbl.GetSpan<T4>(), tbl.GetSpan<T5>(), tbl.GetEntities());
                    return true;
                }
            }
            return false;
        }
    }
}

public readonly ref struct Query<T1, T2, T3, T4, T5, T6>
    where T1 : unmanaged
    where T2 : unmanaged
    where T3 : unmanaged
    where T4 : unmanaged
    where T5 : unmanaged
    where T6 : unmanaged
{
    private readonly ReadOnlySpan<ArchetypeTable> _tables;
    private readonly ComponentMask _mask;
    private readonly ComponentMask _excludeMask;
    private readonly int _changedTypeId;
    private readonly uint _sinceTick;

    public readonly Span<T1> Component1Span;
    public readonly Span<T2> Component2Span;
    public readonly Span<T3> Component3Span;
    public readonly Span<T4> Component4Span;
    public readonly Span<T5> Component5Span;
    public readonly Span<T6> Component6Span;
    public readonly ReadOnlySpan<Entity> Entities;
    public int Count => Entities.Length;
    public int TotalCount { get; }

    internal Query(Span<T1> c1, Span<T2> c2, Span<T3> c3, Span<T4> c4, Span<T5> c5, Span<T6> c6, ReadOnlySpan<Entity> entities, ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick, int totalCount)
    {
        _tables = tables;
        _mask = mask;
        _excludeMask = excludeMask;
        _changedTypeId = changedTypeId;
        _sinceTick = sinceTick;
        Component1Span = c1;
        Component2Span = c2;
        Component3Span = c3;
        Component4Span = c4;
        Component5Span = c5;
        Component6Span = c6;
        Entities = entities;
        TotalCount = totalCount;
    }

    public Query<T1, T2, T3, T4, T5, T6> Without<TExclude>() where TExclude : unmanaged
    {
        var exc = _excludeMask.With(ComponentType<TExclude>.Id);
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, exc, _changedTypeId, _sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3, T4, T5, T6>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, Span<T5>.Empty, Span<T6>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, exc, _changedTypeId, _sinceTick, 0)
            : new Query<T1, T2, T3, T4, T5, T6>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetSpan<T4>(), best.GetSpan<T5>(), best.GetSpan<T6>(), best.GetEntities(), _tables, _mask, exc, _changedTypeId, _sinceTick, total);
    }

    public Query<T1, T2, T3, T4, T5, T6> ChangedSince<TChanged>(uint sinceTick) where TChanged : unmanaged
    {
        int cid = ComponentType<TChanged>.Id;
        var best = QueryFilterHelper.FindFirstMatching(_tables, _mask, _excludeMask, cid, sinceTick, out int total);
        return best == null
            ? new Query<T1, T2, T3, T4, T5, T6>(Span<T1>.Empty, Span<T2>.Empty, Span<T3>.Empty, Span<T4>.Empty, Span<T5>.Empty, Span<T6>.Empty, ReadOnlySpan<Entity>.Empty, _tables, _mask, _excludeMask, cid, sinceTick, 0)
            : new Query<T1, T2, T3, T4, T5, T6>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetSpan<T3>(), best.GetSpan<T4>(), best.GetSpan<T5>(), best.GetSpan<T6>(), best.GetEntities(), _tables, _mask, _excludeMask, cid, sinceTick, total);
    }

    public Enumerator GetEnumerator() => new(_tables, _mask, _excludeMask, _changedTypeId, _sinceTick);

    public ref struct Enumerator
    {
        private readonly ReadOnlySpan<ArchetypeTable> _tables;
        private readonly ComponentMask _mask;
        private readonly ComponentMask _excludeMask;
        private readonly int _changedTypeId;
        private readonly uint _sinceTick;
        private int _index;
        public ArchetypeChunk<T1, T2, T3, T4, T5, T6> Current { get; private set; }

        internal Enumerator(ReadOnlySpan<ArchetypeTable> tables, ComponentMask mask, ComponentMask excludeMask, int changedTypeId, uint sinceTick)
        {
            _tables = tables;
            _mask = mask;
            _excludeMask = excludeMask;
            _changedTypeId = changedTypeId;
            _sinceTick = sinceTick;
            _index = -1;
            Current = default;
        }

        public bool MoveNext()
        {
            while (++_index < _tables.Length)
            {
                var tbl = _tables[_index];
                if (QueryFilterHelper.MatchesTable(tbl, _mask, _excludeMask, _changedTypeId, _sinceTick))
                {
                    Current = new ArchetypeChunk<T1, T2, T3, T4, T5, T6>(tbl, tbl.GetSpan<T1>(), tbl.GetSpan<T2>(), tbl.GetSpan<T3>(), tbl.GetSpan<T4>(), tbl.GetSpan<T5>(), tbl.GetSpan<T6>(), tbl.GetEntities());
                    return true;
                }
            }
            return false;
        }
    }
}

/// <summary>
/// Reusable cached archetype table matcher that eliminates linear archetype scans across frames
/// until <see cref="World.ArchetypeGraphVersion"/> changes.
/// </summary>
public sealed class CachedQuery<T1, T2>
    where T1 : unmanaged
    where T2 : unmanaged
{
    private readonly World _world;
    private readonly ComponentMask _requiredMask;
    private readonly ComponentMask _excludeMask;
    private int _cachedVersion = -1;
    private ArchetypeTable[] _matchingTables = Array.Empty<ArchetypeTable>();

    public CachedQuery(World world, ComponentMask excludeMask = default)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _requiredMask = ComponentMask.Empty.With(ComponentType<T1>.Id).With(ComponentType<T2>.Id);
        _excludeMask = excludeMask;
    }

    public ReadOnlySpan<ArchetypeTable> MatchingTables
    {
        get
        {
            if (_cachedVersion != _world.ArchetypeGraphVersion)
            {
                _matchingTables = _world.CollectMatchingTables(_requiredMask, _excludeMask);
                _cachedVersion = _world.ArchetypeGraphVersion;
            }
            return _matchingTables;
        }
    }

    public Query<T1, T2> GetQuery()
    {
        var tables = MatchingTables;
        var best = QueryFilterHelper.FindFirstMatching(tables, _requiredMask, _excludeMask, -1, 0, out int total);
        return best == null
            ? new Query<T1, T2>(Span<T1>.Empty, Span<T2>.Empty, ReadOnlySpan<Entity>.Empty, tables, _requiredMask, _excludeMask, -1, 0, 0)
            : new Query<T1, T2>(best.GetSpan<T1>(), best.GetSpan<T2>(), best.GetEntities(), tables, _requiredMask, _excludeMask, -1, 0, total);
    }
}
