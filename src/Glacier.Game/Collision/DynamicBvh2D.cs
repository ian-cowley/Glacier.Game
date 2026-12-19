namespace Glacier.Game.Collision;

using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;

public readonly record struct RaycastHit2D(
    int EntityId,
    float Distance,
    Vector2 Point,
    Vector2 Normal);

public readonly record struct ShapeCastHit2D(
    int EntityId,
    float Fraction,
    Vector2 Point,
    Vector2 Normal);

/// <summary>
/// Unmanaged cache-friendly Dynamic AABB Tree (BVH) supporting O(log N) incremental refit,
/// broadphase overlap queries, raycasts, and swept circle/AABB shapecasts with zero managed heap churn.
/// </summary>
public sealed unsafe class DynamicBvh2D : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Node
    {
        public AABB2D Box;
        public int ParentOrNext;
        public int Child1;
        public int Child2;
        public int Height;
        public int EntityId;
        public uint Layer;
        public bool IsLeaf => Child1 == NullNode;
    }

    private const int NullNode = -1;
    private readonly float _fatMargin;

    private Node* _nodes;
    private int _capacity;
    private int _nodeCount;
    private int _freeList;
    private int _root = NullNode;

    private int[] _entityToLeaf = new int[1024];
    private bool _disposed;

    public int LeafCount { get; private set; }

    public DynamicBvh2D(int initialCapacity = 1024, float fatMargin = 2.0f)
    {
        _capacity = Math.Max(16, initialCapacity);
        _fatMargin = Math.Max(0f, fatMargin);
        _nodes = (Node*)NativeMemory.AllocZeroed(checked((nuint)sizeof(Node) * (nuint)_capacity));
        InitializeFreeList(0, _capacity);
        Array.Fill(_entityToLeaf, NullNode);
    }

    public void Clear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _root = NullNode;
        _nodeCount = 0;
        LeafCount = 0;
        InitializeFreeList(0, _capacity);
        Array.Fill(_entityToLeaf, NullNode);
    }

    public int InsertOrUpdate(int entityId, in AABB2D tightBox, uint layer = uint.MaxValue, float dispX = 0f, float dispY = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (entityId < 0) throw new ArgumentOutOfRangeException(nameof(entityId));

        if (entityId >= _entityToLeaf.Length)
        {
            int oldLen = _entityToLeaf.Length;
            Array.Resize(ref _entityToLeaf, Math.Max(oldLen * 2, entityId + 1));
            Array.Fill(_entityToLeaf, NullNode, oldLen, _entityToLeaf.Length - oldLen);
        }

        int existing = _entityToLeaf[entityId];
        if (existing != NullNode)
        {
            _nodes[existing].Layer = layer;
            if (_nodes[existing].Box.Contains(tightBox))
            {
                return existing;
            }
            RemoveLeafNode(existing);
            FreeNode(existing);
            LeafCount--;
        }

        int leaf = AllocateNode();
        _nodes[leaf].Box = Fatten(in tightBox, dispX, dispY);
        _nodes[leaf].EntityId = entityId;
        _nodes[leaf].Layer = layer;
        _nodes[leaf].Height = 0;
        _nodes[leaf].Child1 = NullNode;
        _nodes[leaf].Child2 = NullNode;

        InsertLeaf(leaf);
        _entityToLeaf[entityId] = leaf;
        LeafCount++;
        return leaf;
    }

    public bool Remove(int entityId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)entityId >= (uint)_entityToLeaf.Length) return false;
        int leaf = _entityToLeaf[entityId];
        if (leaf == NullNode) return false;

        RemoveLeafNode(leaf);
        FreeNode(leaf);
        _entityToLeaf[entityId] = NullNode;
        LeafCount--;
        return true;
    }

    public int QueryAabb(in AABB2D queryBox, Span<int> entityIdsOut)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_root == NullNode || entityIdsOut.IsEmpty) return 0;

        Span<int> stack = stackalloc int[256];
        int[]? rented = null;
        int sp = 0;
        stack[sp++] = _root;
        int written = 0;

        try
        {
            while (sp > 0 && written < entityIdsOut.Length)
            {
                int nodeId = stack[--sp];
                ref readonly Node n = ref _nodes[nodeId];
                if (!n.Box.Overlaps(queryBox)) continue;

                if (n.IsLeaf)
                {
                    entityIdsOut[written++] = n.EntityId;
                }
                else
                {
                    if (sp + 2 > stack.Length) stack = GrowStack(stack, sp, ref rented);
                    if (n.Child1 != NullNode) stack[sp++] = n.Child1;
                    if (n.Child2 != NullNode) stack[sp++] = n.Child2;
                }
            }
        }
        finally
        {
            if (rented != null) ArrayPool<int>.Shared.Return(rented);
        }
        return written;
    }

    public int QueryAabb(in AABB2D queryBox, ref int[] buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_root == NullNode) return 0;

        Span<int> stack = stackalloc int[256];
        int[]? rented = null;
        int sp = 0;
        stack[sp++] = _root;
        int written = 0;

        try
        {
            while (sp > 0)
            {
                int nodeId = stack[--sp];
                ref readonly Node n = ref _nodes[nodeId];
                if (!n.Box.Overlaps(queryBox)) continue;

                if (n.IsLeaf)
                {
                    if (written >= buffer.Length) Array.Resize(ref buffer, Math.Max(64, buffer.Length * 2));
                    buffer[written++] = n.EntityId;
                }
                else
                {
                    if (sp + 2 > stack.Length) stack = GrowStack(stack, sp, ref rented);
                    if (n.Child1 != NullNode) stack[sp++] = n.Child1;
                    if (n.Child2 != NullNode) stack[sp++] = n.Child2;
                }
            }
        }
        finally
        {
            if (rented != null) ArrayPool<int>.Shared.Return(rented);
        }
        return written;
    }

    /// <summary>
    /// Casts a ray against BVH leaf AABBs (or precise World colliders when <paramref name="world"/> is supplied).
    /// </summary>
    public bool Raycast2D(
        Vector2 origin,
        Vector2 direction,
        float maxDistance,
        uint layerMask,
        out RaycastHit2D hit,
        World? world = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        hit = default;
        if (_root == NullNode || maxDistance <= 0f) return false;

        float lenSq = direction.LengthSquared();
        if (lenSq < 1e-12f) return false;
        Vector2 dir = direction / MathF.Sqrt(lenSq);
        float invDx = dir.X != 0f ? 1f / dir.X : float.PositiveInfinity;
        float invDy = dir.Y != 0f ? 1f / dir.Y : float.PositiveInfinity;

        Span<int> stack = stackalloc int[256];
        int[]? rented = null;
        int sp = 0;
        stack[sp++] = _root;

        float bestDist = maxDistance;
        bool found = false;
        RaycastHit2D bestHit = default;

        try
        {
            while (sp > 0)
            {
                int nodeId = stack[--sp];
                ref readonly Node n = ref _nodes[nodeId];
                if (!IntersectRayBox(origin, invDx, invDy, bestDist, n.Box, out _, out _))
                    continue;

                if (n.IsLeaf)
                {
                    if ((n.Layer & layerMask) == 0) continue;

                    if (world != null && world.TryGetEntityRecord(n.EntityId, out var tbl, out int row) && tbl != null)
                    {
                        if (tbl.Archetype.Mask.Has(ComponentType<Position2D>.Id))
                        {
                            var pos = tbl.GetComponent<Position2D>(row);
                            if (tbl.Archetype.Mask.Has(ComponentType<CircleCollider2D>.Id))
                            {
                                float r = tbl.GetComponent<CircleCollider2D>(row).Radius;
                                if (IntersectRayCircle(origin, dir, bestDist, new Vector2(pos.X, pos.Y), r, out float d, out Vector2 norm))
                                {
                                    bestDist = d;
                                    bestHit = new RaycastHit2D(n.EntityId, d, origin + dir * d, norm);
                                    found = true;
                                }
                                continue;
                            }
                            if (tbl.Archetype.Mask.Has(ComponentType<AABB2D>.Id))
                            {
                                var box = tbl.GetComponent<AABB2D>(row).Translated(pos.X, pos.Y);
                                if (IntersectRayBox(origin, invDx, invDy, bestDist, box, out float d, out Vector2 norm))
                                {
                                    bestDist = d;
                                    bestHit = new RaycastHit2D(n.EntityId, d, origin + dir * d, norm);
                                    found = true;
                                }
                                continue;
                            }
                        }
                    }
                    else
                    {
                        if (IntersectRayBox(origin, invDx, invDy, bestDist, n.Box, out float d, out Vector2 norm))
                        {
                            bestDist = d;
                            bestHit = new RaycastHit2D(n.EntityId, d, origin + dir * d, norm);
                            found = true;
                        }
                    }
                }
                else
                {
                    if (sp + 2 > stack.Length) stack = GrowStack(stack, sp, ref rented);
                    if (n.Child1 != NullNode) stack[sp++] = n.Child1;
                    if (n.Child2 != NullNode) stack[sp++] = n.Child2;
                }
            }
        }
        finally
        {
            if (rented != null) ArrayPool<int>.Shared.Return(rented);
        }

        hit = bestHit;
        return found;
    }

    /// <summary>
    /// Sweeps a circle of <paramref name="radius"/> from <paramref name="origin"/> along <paramref name="delta"/>
    /// against BVH leaves (and precise World colliders when supplied).
    /// </summary>
    public int ShapeCastCircle2D(
        Vector2 origin,
        float radius,
        Vector2 delta,
        uint layerMask,
        Span<ShapeCastHit2D> hitsOut,
        World? world = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_root == NullNode || hitsOut.IsEmpty) return 0;

        float minX = MathF.Min(origin.X, origin.X + delta.X) - radius;
        float maxX = MathF.Max(origin.X, origin.X + delta.X) + radius;
        float minY = MathF.Min(origin.Y, origin.Y + delta.Y) - radius;
        float maxY = MathF.Max(origin.Y, origin.Y + delta.Y) + radius;
        var sweepBox = new AABB2D(minX, minY, maxX, maxY);

        float deltaLen = delta.Length();
        Vector2 dir = deltaLen > 1e-8f ? delta / deltaLen : new Vector2(1f, 0f);
        float invDx = dir.X != 0f ? 1f / dir.X : float.PositiveInfinity;
        float invDy = dir.Y != 0f ? 1f / dir.Y : float.PositiveInfinity;

        Span<int> stack = stackalloc int[256];
        int[]? rented = null;
        int sp = 0;
        stack[sp++] = _root;
        int count = 0;

        try
        {
            while (sp > 0 && count < hitsOut.Length)
            {
                int nodeId = stack[--sp];
                ref readonly Node n = ref _nodes[nodeId];
                if (!n.Box.Overlaps(sweepBox)) continue;

                if (n.IsLeaf)
                {
                    if ((n.Layer & layerMask) == 0) continue;

                    if (world != null && world.TryGetEntityRecord(n.EntityId, out var tbl, out int row) && tbl != null &&
                        tbl.Archetype.Mask.Has(ComponentType<Position2D>.Id))
                    {
                        var pos = tbl.GetComponent<Position2D>(row);
                        if (tbl.Archetype.Mask.Has(ComponentType<CircleCollider2D>.Id))
                        {
                            float rB = tbl.GetComponent<CircleCollider2D>(row).Radius;
                            if (deltaLen <= 1e-8f)
                            {
                                Vector2 dVec = new Vector2(pos.X, pos.Y) - origin;
                                float sumR = radius + rB;
                                if (dVec.LengthSquared() <= sumR * sumR)
                                {
                                    Vector2 norm = dVec.LengthSquared() > 1e-10f ? Vector2.Normalize(dVec) : new Vector2(1f, 0f);
                                    hitsOut[count++] = new ShapeCastHit2D(n.EntityId, 0f, origin + norm * radius, norm);
                                }
                            }
                            else if (IntersectRayCircle(origin, dir, deltaLen, new Vector2(pos.X, pos.Y), radius + rB, out float dist, out Vector2 norm))
                            {
                                float frac = Math.Clamp(dist / deltaLen, 0f, 1f);
                                hitsOut[count++] = new ShapeCastHit2D(n.EntityId, frac, origin + delta * frac - norm * radius, norm);
                            }
                            continue;
                        }

                        if (tbl.Archetype.Mask.Has(ComponentType<AABB2D>.Id))
                        {
                            var box = tbl.GetComponent<AABB2D>(row).Translated(pos.X, pos.Y);
                            var expanded = new AABB2D(box.MinX - radius, box.MinY - radius, box.MaxX + radius, box.MaxY + radius);
                            if (deltaLen <= 1e-8f)
                            {
                                if (expanded.MinX <= origin.X && expanded.MaxX >= origin.X &&
                                    expanded.MinY <= origin.Y && expanded.MaxY >= origin.Y)
                                {
                                    hitsOut[count++] = new ShapeCastHit2D(n.EntityId, 0f, origin, new Vector2(0f, -1f));
                                }
                            }
                            else if (IntersectRayBox(origin, invDx, invDy, deltaLen, expanded, out float dist, out Vector2 norm))
                            {
                                float frac = Math.Clamp(dist / deltaLen, 0f, 1f);
                                hitsOut[count++] = new ShapeCastHit2D(n.EntityId, frac, origin + delta * frac - norm * radius, norm);
                            }
                            continue;
                        }
                    }
                    else
                    {
                        var expanded = new AABB2D(n.Box.MinX - radius, n.Box.MinY - radius, n.Box.MaxX + radius, n.Box.MaxY + radius);
                        if (deltaLen <= 1e-8f)
                        {
                            if (expanded.MinX <= origin.X && expanded.MaxX >= origin.X &&
                                expanded.MinY <= origin.Y && expanded.MaxY >= origin.Y)
                            {
                                hitsOut[count++] = new ShapeCastHit2D(n.EntityId, 0f, origin, new Vector2(0f, -1f));
                            }
                        }
                        else if (IntersectRayBox(origin, invDx, invDy, deltaLen, expanded, out float dist, out Vector2 norm))
                        {
                            float frac = Math.Clamp(dist / deltaLen, 0f, 1f);
                            hitsOut[count++] = new ShapeCastHit2D(n.EntityId, frac, origin + delta * frac - norm * radius, norm);
                        }
                    }
                }
                else
                {
                    if (sp + 2 > stack.Length) stack = GrowStack(stack, sp, ref rented);
                    if (n.Child1 != NullNode) stack[sp++] = n.Child1;
                    if (n.Child2 != NullNode) stack[sp++] = n.Child2;
                }
            }
        }
        finally
        {
            if (rented != null) ArrayPool<int>.Shared.Return(rented);
        }

        return count;
    }

    private static bool IntersectRayBox(Vector2 origin, float invDx, float invDy, float maxDist, in AABB2D box, out float dist, out Vector2 normal)
    {
        float tx1 = (box.MinX - origin.X) * invDx;
        float tx2 = (box.MaxX - origin.X) * invDx;
        float tminX = MathF.Min(tx1, tx2);
        float tmaxX = MathF.Max(tx1, tx2);

        float ty1 = (box.MinY - origin.Y) * invDy;
        float ty2 = (box.MaxY - origin.Y) * invDy;
        float tminY = MathF.Min(ty1, ty2);
        float tmaxY = MathF.Max(ty1, ty2);

        float tmin = MathF.Max(tminX, tminY);
        float tmax = MathF.Min(tmaxX, tmaxY);

        if (tmin > tmax || tmax < 0f || tmin > maxDist)
        {
            dist = 0f;
            normal = Vector2.Zero;
            return false;
        }

        dist = MathF.Max(tmin, 0f);
        if (tminX > tminY)
            normal = new Vector2(invDx > 0f ? -1f : 1f, 0f);
        else
            normal = new Vector2(0f, invDy > 0f ? -1f : 1f);
        return true;
    }

    private static bool IntersectRayCircle(Vector2 origin, Vector2 dir, float maxDist, Vector2 center, float radius, out float dist, out Vector2 normal)
    {
        Vector2 oc = origin - center;
        float b = Vector2.Dot(oc, dir);
        float c = Vector2.Dot(oc, oc) - radius * radius;
        if (c <= 0f)
        {
            dist = 0f;
            normal = oc.LengthSquared() > 1e-10f ? Vector2.Normalize(oc) : -dir;
            return true;
        }
        if (b > 0f)
        {
            dist = 0f;
            normal = Vector2.Zero;
            return false;
        }
        float disc = b * b - c;
        if (disc < 0f)
        {
            dist = 0f;
            normal = Vector2.Zero;
            return false;
        }
        float t = -b - MathF.Sqrt(disc);
        if (t < 0f) t = 0f;
        if (t > maxDist)
        {
            dist = 0f;
            normal = Vector2.Zero;
            return false;
        }
        dist = t;
        Vector2 hitPt = origin + dir * t;
        Vector2 diff = hitPt - center;
        normal = diff.LengthSquared() > 1e-10f ? Vector2.Normalize(diff) : -dir;
        return true;
    }

    private AABB2D Fatten(in AABB2D tight, float dispX, float dispY)
    {
        float minX = tight.MinX - _fatMargin + MathF.Min(0f, dispX * 2f);
        float maxX = tight.MaxX + _fatMargin + MathF.Max(0f, dispX * 2f);
        float minY = tight.MinY - _fatMargin + MathF.Min(0f, dispY * 2f);
        float maxY = tight.MaxY + _fatMargin + MathF.Max(0f, dispY * 2f);
        return new AABB2D(minX, minY, maxX, maxY);
    }

    private void InsertLeaf(int leaf)
    {
        if (_root == NullNode)
        {
            _root = leaf;
            _nodes[_root].ParentOrNext = NullNode;
            return;
        }

        AABB2D leafBox = _nodes[leaf].Box;
        int index = _root;
        while (!_nodes[index].IsLeaf)
        {
            int c1 = _nodes[index].Child1;
            int c2 = _nodes[index].Child2;

            float area = _nodes[index].Box.HalfPerimeter;
            AABB2D combined = AABB2D.Union(_nodes[index].Box, leafBox);
            float combinedArea = combined.HalfPerimeter;
            float cost = 2.0f * combinedArea;
            float inheritanceCost = 2.0f * (combinedArea - area);

            float cost1 = ComputeChildCost(c1, leafBox, inheritanceCost);
            float cost2 = ComputeChildCost(c2, leafBox, inheritanceCost);

            if (cost < cost1 && cost < cost2) break;
            index = cost1 < cost2 ? c1 : c2;
        }

        int sibling = index;
        int oldParent = _nodes[sibling].ParentOrNext;
        int newParent = AllocateNode();
        _nodes[newParent].ParentOrNext = oldParent;
        _nodes[newParent].Box = AABB2D.Union(leafBox, _nodes[sibling].Box);
        _nodes[newParent].Height = _nodes[sibling].Height + 1;
        _nodes[newParent].EntityId = -1;

        if (oldParent != NullNode)
        {
            if (_nodes[oldParent].Child1 == sibling) _nodes[oldParent].Child1 = newParent;
            else _nodes[oldParent].Child2 = newParent;
        }
        else
        {
            _root = newParent;
        }

        _nodes[newParent].Child1 = sibling;
        _nodes[newParent].Child2 = leaf;
        _nodes[sibling].ParentOrNext = newParent;
        _nodes[leaf].ParentOrNext = newParent;

        RefitUpwards(newParent);
    }

    private static int[] GrowStack(ReadOnlySpan<int> current, int sp, ref int[]? rented)
    {
        int newCap = Math.Max(current.Length * 2, sp + 2);
        int[] next = ArrayPool<int>.Shared.Rent(newCap);
        current[..sp].CopyTo(next);
        if (rented != null) ArrayPool<int>.Shared.Return(rented);
        rented = next;
        return next;
    }

    private float ComputeChildCost(int child, in AABB2D leafBox, float inheritanceCost)
    {
        AABB2D combined = AABB2D.Union(leafBox, _nodes[child].Box);
        if (_nodes[child].IsLeaf)
            return combined.HalfPerimeter + inheritanceCost;
        return (combined.HalfPerimeter - _nodes[child].Box.HalfPerimeter) + inheritanceCost;
    }

    private void RemoveLeafNode(int leaf)
    {
        if (leaf == _root)
        {
            _root = NullNode;
            return;
        }

        int parent = _nodes[leaf].ParentOrNext;
        int grandParent = _nodes[parent].ParentOrNext;
        int sibling = _nodes[parent].Child1 == leaf ? _nodes[parent].Child2 : _nodes[parent].Child1;

        if (grandParent != NullNode)
        {
            if (_nodes[grandParent].Child1 == parent) _nodes[grandParent].Child1 = sibling;
            else _nodes[grandParent].Child2 = sibling;
            _nodes[sibling].ParentOrNext = grandParent;
            FreeNode(parent);
            RefitUpwards(grandParent);
        }
        else
        {
            _root = sibling;
            _nodes[sibling].ParentOrNext = NullNode;
            FreeNode(parent);
        }
    }

    private void RefitUpwards(int index)
    {
        while (index != NullNode)
        {
            index = Balance(index);
            int c1 = _nodes[index].Child1;
            int c2 = _nodes[index].Child2;
            _nodes[index].Height = 1 + Math.Max(_nodes[c1].Height, _nodes[c2].Height);
            _nodes[index].Box = AABB2D.Union(_nodes[c1].Box, _nodes[c2].Box);
            index = _nodes[index].ParentOrNext;
        }
    }

    private int Balance(int iA)
    {
        if (_nodes[iA].IsLeaf || _nodes[iA].Height < 2) return iA;

        int iB = _nodes[iA].Child1;
        int iC = _nodes[iA].Child2;
        int balance = _nodes[iC].Height - _nodes[iB].Height;

        if (balance > 1)
        {
            int iF = _nodes[iC].Child1;
            int iG = _nodes[iC].Child2;
            _nodes[iC].Child1 = iA;
            _nodes[iC].ParentOrNext = _nodes[iA].ParentOrNext;
            _nodes[iA].ParentOrNext = iC;
            if (_nodes[iC].ParentOrNext != NullNode)
            {
                if (_nodes[_nodes[iC].ParentOrNext].Child1 == iA) _nodes[_nodes[iC].ParentOrNext].Child1 = iC;
                else _nodes[_nodes[iC].ParentOrNext].Child2 = iC;
            }
            else _root = iC;

            if (_nodes[iF].Height > _nodes[iG].Height)
            {
                _nodes[iC].Child2 = iF;
                _nodes[iA].Child2 = iG;
                _nodes[iG].ParentOrNext = iA;
                _nodes[iA].Box = AABB2D.Union(_nodes[iB].Box, _nodes[iG].Box);
                _nodes[iC].Box = AABB2D.Union(_nodes[iA].Box, _nodes[iF].Box);
                _nodes[iA].Height = 1 + Math.Max(_nodes[iB].Height, _nodes[iG].Height);
                _nodes[iC].Height = 1 + Math.Max(_nodes[iA].Height, _nodes[iF].Height);
            }
            else
            {
                _nodes[iC].Child2 = iG;
                _nodes[iA].Child2 = iF;
                _nodes[iF].ParentOrNext = iA;
                _nodes[iA].Box = AABB2D.Union(_nodes[iB].Box, _nodes[iF].Box);
                _nodes[iC].Box = AABB2D.Union(_nodes[iA].Box, _nodes[iG].Box);
                _nodes[iA].Height = 1 + Math.Max(_nodes[iB].Height, _nodes[iF].Height);
                _nodes[iC].Height = 1 + Math.Max(_nodes[iA].Height, _nodes[iG].Height);
            }
            return iC;
        }

        if (balance < -1)
        {
            int iD = _nodes[iB].Child1;
            int iE = _nodes[iB].Child2;
            _nodes[iB].Child1 = iA;
            _nodes[iB].ParentOrNext = _nodes[iA].ParentOrNext;
            _nodes[iA].ParentOrNext = iB;
            if (_nodes[iB].ParentOrNext != NullNode)
            {
                if (_nodes[_nodes[iB].ParentOrNext].Child1 == iA) _nodes[_nodes[iB].ParentOrNext].Child1 = iB;
                else _nodes[_nodes[iB].ParentOrNext].Child2 = iB;
            }
            else _root = iB;

            if (_nodes[iD].Height > _nodes[iE].Height)
            {
                _nodes[iB].Child2 = iD;
                _nodes[iA].Child1 = iE;
                _nodes[iE].ParentOrNext = iA;
                _nodes[iA].Box = AABB2D.Union(_nodes[iC].Box, _nodes[iE].Box);
                _nodes[iB].Box = AABB2D.Union(_nodes[iA].Box, _nodes[iD].Box);
                _nodes[iA].Height = 1 + Math.Max(_nodes[iC].Height, _nodes[iE].Height);
                _nodes[iB].Height = 1 + Math.Max(_nodes[iA].Height, _nodes[iD].Height);
            }
            else
            {
                _nodes[iB].Child2 = iE;
                _nodes[iA].Child1 = iD;
                _nodes[iD].ParentOrNext = iA;
                _nodes[iA].Box = AABB2D.Union(_nodes[iC].Box, _nodes[iD].Box);
                _nodes[iB].Box = AABB2D.Union(_nodes[iA].Box, _nodes[iE].Box);
                _nodes[iA].Height = 1 + Math.Max(_nodes[iC].Height, _nodes[iD].Height);
                _nodes[iB].Height = 1 + Math.Max(_nodes[iA].Height, _nodes[iE].Height);
            }
            return iB;
        }

        return iA;
    }

    private void InitializeFreeList(int start, int end)
    {
        for (int i = start; i < end - 1; i++)
        {
            _nodes[i].ParentOrNext = i + 1;
            _nodes[i].Height = -1;
            _nodes[i].Child1 = NullNode;
        }
        _nodes[end - 1].ParentOrNext = NullNode;
        _nodes[end - 1].Height = -1;
        _nodes[end - 1].Child1 = NullNode;
        _freeList = start;
    }

    private int AllocateNode()
    {
        if (_freeList == NullNode)
        {
            int oldCap = _capacity;
            int newCap = oldCap * 2;
            _nodes = (Node*)NativeMemory.Realloc(_nodes, checked((nuint)sizeof(Node) * (nuint)newCap));
            InitializeFreeList(oldCap, newCap);
            _capacity = newCap;
        }

        int nodeId = _freeList;
        _freeList = _nodes[nodeId].ParentOrNext;
        _nodes[nodeId].ParentOrNext = NullNode;
        _nodes[nodeId].Child1 = NullNode;
        _nodes[nodeId].Child2 = NullNode;
        _nodes[nodeId].Height = 0;
        _nodeCount++;
        return nodeId;
    }

    private void FreeNode(int nodeId)
    {
        _nodes[nodeId].ParentOrNext = _freeList;
        _nodes[nodeId].Height = -1;
        _freeList = nodeId;
        _nodeCount--;
    }

    ~DynamicBvh2D() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);
        if (_nodes != null)
        {
            NativeMemory.Free(_nodes);
            _nodes = null;
        }
    }
}
