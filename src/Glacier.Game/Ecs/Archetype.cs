namespace Glacier.Game.Ecs;

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// A 256-bit bitmask identifying component compositions for an archetype.
/// Supports up to 256 distinct component types with zero heap allocation.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 8)]
public readonly struct ComponentMask : IEquatable<ComponentMask>
{
    public const int MaxComponents = 256;

    public readonly ulong W0;
    public readonly ulong W1;
    public readonly ulong W2;
    public readonly ulong W3;

    public ulong Low => W0;
    public ulong High => W1;

    public static readonly ComponentMask Empty = new(0, 0, 0, 0);

    public ComponentMask(ulong low, ulong high)
    {
        W0 = low;
        W1 = high;
        W2 = 0;
        W3 = 0;
    }

    public ComponentMask(ulong w0, ulong w1, ulong w2, ulong w3)
    {
        W0 = w0;
        W1 = w1;
        W2 = w2;
        W3 = w3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ComponentMask With(int typeId)
    {
        if ((uint)typeId >= MaxComponents)
            throw new ArgumentOutOfRangeException(nameof(typeId), $"Glacier.Game ECS supports up to {MaxComponents} component types.");

        int word = typeId >> 6;
        ulong bit = 1UL << (typeId & 63);
        return word switch
        {
            0 => new ComponentMask(W0 | bit, W1, W2, W3),
            1 => new ComponentMask(W0, W1 | bit, W2, W3),
            2 => new ComponentMask(W0, W1, W2 | bit, W3),
            _ => new ComponentMask(W0, W1, W2, W3 | bit)
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ComponentMask Without(int typeId)
    {
        if ((uint)typeId >= MaxComponents)
            throw new ArgumentOutOfRangeException(nameof(typeId), $"Glacier.Game ECS supports up to {MaxComponents} component types.");

        int word = typeId >> 6;
        ulong bit = ~(1UL << (typeId & 63));
        return word switch
        {
            0 => new ComponentMask(W0 & bit, W1, W2, W3),
            1 => new ComponentMask(W0, W1 & bit, W2, W3),
            2 => new ComponentMask(W0, W1, W2 & bit, W3),
            _ => new ComponentMask(W0, W1, W2, W3 & bit)
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Has(int typeId)
    {
        if ((uint)typeId >= MaxComponents)
            return false;

        int word = typeId >> 6;
        ulong bit = 1UL << (typeId & 63);
        return word switch
        {
            0 => (W0 & bit) != 0,
            1 => (W1 & bit) != 0,
            2 => (W2 & bit) != 0,
            _ => (W3 & bit) != 0
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsAll(in ComponentMask required)
    {
        return (W0 & required.W0) == required.W0 &&
               (W1 & required.W1) == required.W1 &&
               (W2 & required.W2) == required.W2 &&
               (W3 & required.W3) == required.W3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Overlaps(in ComponentMask other)
    {
        return ((W0 & other.W0) | (W1 & other.W1) | (W2 & other.W2) | (W3 & other.W3)) != 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ComponentMask Union(in ComponentMask other) =>
        new(W0 | other.W0, W1 | other.W1, W2 | other.W2, W3 | other.W3);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ComponentMask Intersect(in ComponentMask other) =>
        new(W0 & other.W0, W1 & other.W1, W2 & other.W2, W3 & other.W3);

    public bool IsEmpty => (W0 | W1 | W2 | W3) == 0;

    public int ComponentCount =>
        BitOperations.PopCount(W0) + BitOperations.PopCount(W1) +
        BitOperations.PopCount(W2) + BitOperations.PopCount(W3);

    public bool Equals(ComponentMask other) =>
        W0 == other.W0 && W1 == other.W1 && W2 == other.W2 && W3 == other.W3;

    public override bool Equals(object? obj) => obj is ComponentMask other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(W0, W1, W2, W3);

    public static bool operator ==(ComponentMask left, ComponentMask right) => left.Equals(right);
    public static bool operator !=(ComponentMask left, ComponentMask right) => !left.Equals(right);
}

/// <summary>
/// Represents a unique combination of component types in Glacier.Game ECS.
/// </summary>
public sealed class Archetype : IEquatable<Archetype>
{
    public int Id { get; }
    public ComponentMask Mask { get; }
    public int[] ComponentTypeIds { get; }
    public int ComponentCount => ComponentTypeIds.Length;

    public Archetype(int id, ComponentMask mask)
    {
        Id = id;
        Mask = mask;

        int count = mask.ComponentCount;
        var ids = count > 0 ? new int[count] : Array.Empty<int>();
        int idx = 0;

        AppendWordBits(mask.W0, 0, ids, ref idx);
        AppendWordBits(mask.W1, 64, ids, ref idx);
        AppendWordBits(mask.W2, 128, ids, ref idx);
        AppendWordBits(mask.W3, 192, ids, ref idx);

        ComponentTypeIds = ids;
    }

    private static void AppendWordBits(ulong word, int baseId, int[] dst, ref int idx)
    {
        while (word != 0)
        {
            int tz = BitOperations.TrailingZeroCount(word);
            dst[idx++] = baseId + tz;
            word &= word - 1;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Matches(in ComponentMask queryMask) => Mask.ContainsAll(queryMask);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Matches(in ComponentMask requiredMask, in ComponentMask excludedMask) =>
        Mask.ContainsAll(requiredMask) && !Mask.Overlaps(excludedMask);

    public bool Equals(Archetype? other) => other is not null && Id == other.Id;
    public override bool Equals(object? obj) => Equals(obj as Archetype);
    public override int GetHashCode() => Id;
}
