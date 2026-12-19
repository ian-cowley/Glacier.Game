namespace Glacier.Game.Collision;

using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;

public readonly record struct RaycastHit3D(
    int EntityId,
    float Distance,
    Vector3 Point,
    Vector3 Normal);

/// <summary>
/// Unmanaged cache-friendly 3D Dynamic AABB Tree (BVH) supporting broadphase overlap queries,
/// raycasts, and sphere shapecasts.
/// </summary>
public sealed unsafe class DynamicBvh3D : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Node
    {
        public AABB3D Box;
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
    private int _freeList;
    private int _root = NullNode;
    private int[] _entityToLeaf = new int[1024];
    private bool _disposed;

    public int LeafCount { get; private set; }

    public DynamicBvh3D(int initialCapacity = 1024, float fatMargin = 0.25f)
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
        LeafCount = 0;
        InitializeFreeList(0, _capacity);
        Array.Fill(_entityToLeaf, NullNode);
    }

    public int InsertOrUpdate(int entityId, in AABB3D tightBox, uint layer = uint.MaxValue)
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
            if (_nodes[existing].Box.Contains(tightBox)) return existing;
            RemoveLeaf(existing);
            FreeNode(existing);
            LeafCount--;
        }

        int leaf = AllocateNode();
        Vector3 margin = new(_fatMargin);
        _nodes[leaf].Box = new AABB3D(tightBox.Min - margin, tightBox.Max + margin);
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

    public int QueryAabb(in AABB3D queryBox, Span<int> entityIdsOut)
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

    public bool Raycast3D(Vector3 origin, Vector3 direction, float maxDistance, uint layerMask, out RaycastHit3D hit, World? world = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        hit = default;
        if (_root == NullNode || maxDistance <= 0f) return false;

        float lenSq = direction.LengthSquared();
        if (lenSq < 1e-12f) return false;
        Vector3 dir = direction / MathF.Sqrt(lenSq);
        Vector3 invDir = new(
            dir.X != 0f ? 1f / dir.X : float.PositiveInfinity,
            dir.Y != 0f ? 1f / dir.Y : float.PositiveInfinity,
            dir.Z != 0f ? 1f / dir.Z : float.PositiveInfinity);

        Span<int> stack = stackalloc int[256];
        int[]? rented = null;
        int sp = 0;
        stack[sp++] = _root;
        float bestDist = maxDistance;
        bool found = false;
        RaycastHit3D bestHit = default;

        try
        {
            while (sp > 0)
            {
                int nodeId = stack[--sp];
                ref readonly Node n = ref _nodes[nodeId];
                if (!IntersectRayBox(origin, invDir, bestDist, n.Box, out _, out _)) continue;

                if (n.IsLeaf)
                {
                    if ((n.Layer & layerMask) == 0) continue;

                    if (world != null && world.TryGetEntityRecord(n.EntityId, out var tbl, out int row) && tbl != null &&
                        tbl.Archetype.Mask.Has(ComponentType<Transform3D>.Id))
                    {
                        Vector3 pos = tbl.GetComponent<Transform3D>(row).Position;
                        if (tbl.Archetype.Mask.Has(ComponentType<SphereCollider3D>.Id))
                        {
                            float r = tbl.GetComponent<SphereCollider3D>(row).Radius;
                            if (IntersectRaySphere(origin, dir, bestDist, pos, r, out float d, out Vector3 norm))
                            {
                                bestDist = d;
                                bestHit = new RaycastHit3D(n.EntityId, d, origin + dir * d, norm);
                                found = true;
                            }
                            continue;
                        }
                        if (tbl.Archetype.Mask.Has(ComponentType<AABB3D>.Id))
                        {
                            var box = tbl.GetComponent<AABB3D>(row).Translated(pos);
                            if (IntersectRayBox(origin, invDir, bestDist, box, out float d, out Vector3 norm))
                            {
                                bestDist = d;
                                bestHit = new RaycastHit3D(n.EntityId, d, origin + dir * d, norm);
                                found = true;
                            }
                            continue;
                        }
                    }
                    else if (IntersectRayBox(origin, invDir, bestDist, n.Box, out float d, out Vector3 norm))
                    {
                        bestDist = d;
                        bestHit = new RaycastHit3D(n.EntityId, d, origin + dir * d, norm);
                        found = true;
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

    private static bool IntersectRayBox(Vector3 origin, Vector3 invDir, float maxDist, in AABB3D box, out float dist, out Vector3 normal)
    {
        Vector3 t1 = (box.Min - origin) * invDir;
        Vector3 t2 = (box.Max - origin) * invDir;
        Vector3 tminV = Vector3.Min(t1, t2);
        Vector3 tmaxV = Vector3.Max(t1, t2);

        float tmin = MathF.Max(tminV.X, MathF.Max(tminV.Y, tminV.Z));
        float tmax = MathF.Min(tmaxV.X, MathF.Min(tmaxV.Y, tmaxV.Z));

        if (tmin > tmax || tmax < 0f || tmin > maxDist)
        {
            dist = 0f;
            normal = Vector3.Zero;
            return false;
        }

        dist = MathF.Max(tmin, 0f);
        if (tminV.X > tminV.Y && tminV.X > tminV.Z) normal = new Vector3(invDir.X > 0 ? -1f : 1f, 0f, 0f);
        else if (tminV.Y > tminV.Z) normal = new Vector3(0f, invDir.Y > 0 ? -1f : 1f, 0f);
        else normal = new Vector3(0f, 0f, invDir.Z > 0 ? -1f : 1f);
        return true;
    }

    private static bool IntersectRaySphere(Vector3 origin, Vector3 dir, float maxDist, Vector3 center, float radius, out float dist, out Vector3 normal)
    {
        Vector3 oc = origin - center;
        float b = Vector3.Dot(oc, dir);
        float c = Vector3.Dot(oc, oc) - radius * radius;
        if (c <= 0f)
        {
            dist = 0f;
            normal = oc.LengthSquared() > 1e-10f ? Vector3.Normalize(oc) : -dir;
            return true;
        }
        if (b > 0f) { dist = 0f; normal = Vector3.Zero; return false; }
        float disc = b * b - c;
        if (disc < 0f) { dist = 0f; normal = Vector3.Zero; return false; }
        float t = MathF.Max(0f, -b - MathF.Sqrt(disc));
        if (t > maxDist) { dist = 0f; normal = Vector3.Zero; return false; }
        dist = t;
        Vector3 diff = (origin + dir * t) - center;
        normal = diff.LengthSquared() > 1e-10f ? Vector3.Normalize(diff) : -dir;
        return true;
    }

    private void InsertLeaf(int leaf)
    {
        if (_root == NullNode)
        {
            _root = leaf;
            _nodes[_root].ParentOrNext = NullNode;
            return;
        }

        AABB3D leafBox = _nodes[leaf].Box;
        int index = _root;
        while (!_nodes[index].IsLeaf)
        {
            int c1 = _nodes[index].Child1;
            int c2 = _nodes[index].Child2;
            float area = _nodes[index].Box.SurfaceArea;
            float combinedArea = AABB3D.Union(_nodes[index].Box, leafBox).SurfaceArea;
            float cost = 2f * combinedArea;
            float inherit = 2f * (combinedArea - area);

            float c1Cost = AABB3D.Union(leafBox, _nodes[c1].Box).SurfaceArea - (_nodes[c1].IsLeaf ? 0f : _nodes[c1].Box.SurfaceArea) + inherit;
            float c2Cost = AABB3D.Union(leafBox, _nodes[c2].Box).SurfaceArea - (_nodes[c2].IsLeaf ? 0f : _nodes[c2].Box.SurfaceArea) + inherit;
            if (cost < c1Cost && cost < c2Cost) break;
            index = c1Cost < c2Cost ? c1 : c2;
        }

        int sibling = index;
        int oldParent = _nodes[sibling].ParentOrNext;
        int newParent = AllocateNode();
        _nodes[newParent].ParentOrNext = oldParent;
        _nodes[newParent].Box = AABB3D.Union(leafBox, _nodes[sibling].Box);
        _nodes[newParent].Height = _nodes[sibling].Height + 1;
        _nodes[newParent].EntityId = -1;

        if (oldParent != NullNode)
        {
            if (_nodes[oldParent].Child1 == sibling) _nodes[oldParent].Child1 = newParent;
            else _nodes[oldParent].Child2 = newParent;
        }
        else _root = newParent;

        _nodes[newParent].Child1 = sibling;
        _nodes[newParent].Child2 = leaf;
        _nodes[sibling].ParentOrNext = newParent;
        _nodes[leaf].ParentOrNext = newParent;

        int walk = newParent;
        while (walk != NullNode)
        {
            walk = Balance(walk);
            int c1 = _nodes[walk].Child1;
            int c2 = _nodes[walk].Child2;
            _nodes[walk].Height = 1 + Math.Max(_nodes[c1].Height, _nodes[c2].Height);
            _nodes[walk].Box = AABB3D.Union(_nodes[c1].Box, _nodes[c2].Box);
            walk = _nodes[walk].ParentOrNext;
        }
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
                _nodes[iA].Box = AABB3D.Union(_nodes[iB].Box, _nodes[iG].Box);
                _nodes[iC].Box = AABB3D.Union(_nodes[iA].Box, _nodes[iF].Box);
                _nodes[iA].Height = 1 + Math.Max(_nodes[iB].Height, _nodes[iG].Height);
                _nodes[iC].Height = 1 + Math.Max(_nodes[iA].Height, _nodes[iF].Height);
            }
            else
            {
                _nodes[iC].Child2 = iG;
                _nodes[iA].Child2 = iF;
                _nodes[iF].ParentOrNext = iA;
                _nodes[iA].Box = AABB3D.Union(_nodes[iB].Box, _nodes[iF].Box);
                _nodes[iC].Box = AABB3D.Union(_nodes[iA].Box, _nodes[iG].Box);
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
                _nodes[iA].Box = AABB3D.Union(_nodes[iC].Box, _nodes[iE].Box);
                _nodes[iB].Box = AABB3D.Union(_nodes[iA].Box, _nodes[iD].Box);
                _nodes[iA].Height = 1 + Math.Max(_nodes[iC].Height, _nodes[iE].Height);
                _nodes[iB].Height = 1 + Math.Max(_nodes[iA].Height, _nodes[iD].Height);
            }
            else
            {
                _nodes[iB].Child2 = iE;
                _nodes[iA].Child1 = iD;
                _nodes[iD].ParentOrNext = iA;
                _nodes[iA].Box = AABB3D.Union(_nodes[iC].Box, _nodes[iD].Box);
                _nodes[iB].Box = AABB3D.Union(_nodes[iA].Box, _nodes[iE].Box);
                _nodes[iA].Height = 1 + Math.Max(_nodes[iC].Height, _nodes[iD].Height);
                _nodes[iB].Height = 1 + Math.Max(_nodes[iA].Height, _nodes[iE].Height);
            }
            return iB;
        }

        return iA;
    }

    private void RemoveLeaf(int leaf)
    {
        if (leaf == _root) { _root = NullNode; return; }
        int parent = _nodes[leaf].ParentOrNext;
        int grandParent = _nodes[parent].ParentOrNext;
        int sibling = _nodes[parent].Child1 == leaf ? _nodes[parent].Child2 : _nodes[parent].Child1;

        if (grandParent != NullNode)
        {
            if (_nodes[grandParent].Child1 == parent) _nodes[grandParent].Child1 = sibling;
            else _nodes[grandParent].Child2 = sibling;
            _nodes[sibling].ParentOrNext = grandParent;
            FreeNode(parent);
            int walk = grandParent;
            while (walk != NullNode)
            {
                int c1 = _nodes[walk].Child1;
                int c2 = _nodes[walk].Child2;
                _nodes[walk].Height = 1 + Math.Max(_nodes[c1].Height, _nodes[c2].Height);
                _nodes[walk].Box = AABB3D.Union(_nodes[c1].Box, _nodes[c2].Box);
                walk = _nodes[walk].ParentOrNext;
            }
        }
        else
        {
            _root = sibling;
            _nodes[sibling].ParentOrNext = NullNode;
            FreeNode(parent);
        }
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
        int id = _freeList;
        _freeList = _nodes[id].ParentOrNext;
        _nodes[id].ParentOrNext = NullNode;
        _nodes[id].Child1 = NullNode;
        _nodes[id].Child2 = NullNode;
        _nodes[id].Height = 0;
        return id;
    }

    private void FreeNode(int id)
    {
        _nodes[id].ParentOrNext = _freeList;
        _nodes[id].Height = -1;
        _freeList = id;
    }

    ~DynamicBvh3D() => Dispose();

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
