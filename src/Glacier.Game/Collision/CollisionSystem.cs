namespace Glacier.Game.Collision;

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;

/// <summary>
/// ECS system coordinating broadphase (SpatialGrid2D + DynamicBvh2D) and SIMD narrowphase intersection tests,
/// emitting zero-allocation contact manifolds across AABB2D and CircleCollider2D bodies.
/// </summary>
public sealed class CollisionSystem : IScheduledSystem, IDisposable
{
    private enum ShapeKind : byte
    {
        Aabb = 0,
        Circle = 1
    }

    private readonly SpatialGrid2D _grid;
    private readonly DynamicBvh2D _bvh;
    private int _collisionCount;
    private int _contactCount;

    private int[] _neighborBuffer = new int[512];
    private int[] _seenStamp = new int[1024];
    private int _stampCounter;

    // Flattened contiguous collider SoA cache per update (eliminates random world lookups in narrowphase)
    private int[] _entityIds = new int[1024];
    private float[] _posX = new float[1024];
    private float[] _posY = new float[1024];
    private float[] _minX = new float[1024];
    private float[] _maxX = new float[1024];
    private float[] _minY = new float[1024];
    private float[] _maxY = new float[1024];
    private float[] _radius = new float[1024];
    private ShapeKind[] _shapeKind = new ShapeKind[1024];
    private uint[] _layer = new uint[1024];
    private uint[] _mask = new uint[1024];
    private float[] _restitution = new float[1024];
    private float[] _friction = new float[1024];
    private int[] _entityIdToDenseIndex = new int[1024];

    private float[] _candMinX = new float[256];
    private float[] _candMaxX = new float[256];
    private float[] _candMinY = new float[256];
    private float[] _candMaxY = new float[256];
    private int[] _candDense = new int[256];
    private ushort[] _bitmask = new ushort[32];

    private ContactManifold2D[] _contacts = new ContactManifold2D[1024];
    private bool _disposed;

    public SpatialGrid2D Grid => _grid;
    public DynamicBvh2D Bvh => _bvh;
    public int CollisionCount => _collisionCount;
    public ReadOnlySpan<ContactManifold2D> Contacts => _contacts.AsSpan(0, _contactCount);
    public bool EmitManifolds { get; set; } = true;
    public bool UseBvhBroadphase { get; set; } = false;

    public CollisionSystem(float cellSize = 64f, int cellCount = 4096, int maxEntities = 300000)
    {
        _grid = new SpatialGrid2D(cellSize, cellCount, maxEntities);
        _bvh = new DynamicBvh2D(1024);
        Array.Fill(_entityIdToDenseIndex, -1);
    }

    public void Describe(ref SystemAccessBuilder access)
    {
        access.InStage(SystemStage.FixedUpdate)
              .Reads<Position2D>()
              .Reads<AABB2D>()
              .Reads<CircleCollider2D>()
              .Reads<CollisionFilter>()
              .Reads<PhysicsMaterial2D>();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Update(World world, float deltaTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _collisionCount = 0;
        _contactCount = 0;

        int totalBodies = 0;
        int maxEntityId = -1;

        var aabbQuery = world.Query<Position2D, AABB2D>();
        var circleQuery = world.Query<Position2D, CircleCollider2D>().Without<AABB2D>();
        if (aabbQuery.TotalCount == 0 && circleQuery.TotalCount == 0)
        {
            _grid.Clear();
            if (UseBvhBroadphase) _bvh.Clear();
            return;
        }

        int filterTypeId = ComponentType<CollisionFilter>.Id;
        int matTypeId = ComponentType<PhysicsMaterial2D>.Id;

        foreach (var chunk in aabbQuery)
        {
            var positions = chunk.Component1Span;
            var boxes = chunk.Component2Span;
            var entities = chunk.Entities;
            bool hasFilter = chunk.Table.Archetype.Mask.Has(filterTypeId);
            bool hasMat = chunk.Table.Archetype.Mask.Has(matTypeId);
            var filters = hasFilter ? chunk.Table.GetReadOnlySpan<CollisionFilter>() : ReadOnlySpan<CollisionFilter>.Empty;
            var mats = hasMat ? chunk.Table.GetReadOnlySpan<PhysicsMaterial2D>() : ReadOnlySpan<PhysicsMaterial2D>.Empty;

            for (int i = 0; i < chunk.Count; i++)
            {
                int eid = entities[i].Id;
                EnsureDenseCapacity(totalBodies + 1);
                if (eid > maxEntityId) maxEntityId = eid;

                ref readonly var pos = ref positions[i];
                ref readonly var box = ref boxes[i];

                _entityIds[totalBodies] = eid;
                _posX[totalBodies] = pos.X;
                _posY[totalBodies] = pos.Y;
                _minX[totalBodies] = pos.X + box.MinX;
                _maxX[totalBodies] = pos.X + box.MaxX;
                _minY[totalBodies] = pos.Y + box.MinY;
                _maxY[totalBodies] = pos.Y + box.MaxY;
                _radius[totalBodies] = 0f;
                _shapeKind[totalBodies] = ShapeKind.Aabb;
                _layer[totalBodies] = hasFilter ? filters[i].Layer : 1u;
                _mask[totalBodies] = hasFilter ? filters[i].Mask : uint.MaxValue;
                _restitution[totalBodies] = hasMat ? mats[i].Restitution : 0.3f;
                _friction[totalBodies] = hasMat ? mats[i].Friction : 0.4f;
                totalBodies++;
            }
        }

        foreach (var chunk in circleQuery)
        {
            var positions = chunk.Component1Span;
            var circles = chunk.Component2Span;
            var entities = chunk.Entities;
            bool hasFilter = chunk.Table.Archetype.Mask.Has(filterTypeId);
            bool hasMat = chunk.Table.Archetype.Mask.Has(matTypeId);
            var filters = hasFilter ? chunk.Table.GetReadOnlySpan<CollisionFilter>() : ReadOnlySpan<CollisionFilter>.Empty;
            var mats = hasMat ? chunk.Table.GetReadOnlySpan<PhysicsMaterial2D>() : ReadOnlySpan<PhysicsMaterial2D>.Empty;

            for (int i = 0; i < chunk.Count; i++)
            {
                int eid = entities[i].Id;
                EnsureDenseCapacity(totalBodies + 1);
                if (eid > maxEntityId) maxEntityId = eid;

                ref readonly var pos = ref positions[i];
                float r = circles[i].Radius;

                _entityIds[totalBodies] = eid;
                _posX[totalBodies] = pos.X;
                _posY[totalBodies] = pos.Y;
                _minX[totalBodies] = pos.X - r;
                _maxX[totalBodies] = pos.X + r;
                _minY[totalBodies] = pos.Y - r;
                _maxY[totalBodies] = pos.Y + r;
                _radius[totalBodies] = r;
                _shapeKind[totalBodies] = ShapeKind.Circle;
                _layer[totalBodies] = hasFilter ? filters[i].Layer : 1u;
                _mask[totalBodies] = hasFilter ? filters[i].Mask : uint.MaxValue;
                _restitution[totalBodies] = hasMat ? mats[i].Restitution : 0.3f;
                _friction[totalBodies] = hasMat ? mats[i].Friction : 0.4f;
                totalBodies++;
            }
        }

        if (maxEntityId >= _entityIdToDenseIndex.Length)
        {
            int oldLen = _entityIdToDenseIndex.Length;
            Array.Resize(ref _entityIdToDenseIndex, Math.Max(oldLen * 2, maxEntityId + 1));
            Array.Fill(_entityIdToDenseIndex, -1, oldLen, _entityIdToDenseIndex.Length - oldLen);
        }

        for (int i = 0; i < totalBodies; i++)
        {
            _entityIdToDenseIndex[_entityIds[i]] = i;
        }

        if (UseBvhBroadphase)
        {
            _bvh.Clear();
            for (int i = 0; i < totalBodies; i++)
            {
                _bvh.InsertOrUpdate(_entityIds[i], new AABB2D(_minX[i], _minY[i], _maxX[i], _maxY[i]), _layer[i]);
            }
        }
        else
        {
            _grid.Clear();
            for (int i = 0; i < totalBodies; i++)
            {
                _grid.InsertBounds(_entityIds[i], _minX[i], _maxX[i], _minY[i], _maxY[i]);
            }
        }

        for (int i = 0; i < totalBodies; i++)
        {
            float minXA = _minX[i], maxXA = _maxX[i];
            float minYA = _minY[i], maxYA = _maxY[i];

            int neighborCount = UseBvhBroadphase
                ? _bvh.QueryAabb(new AABB2D(minXA, minYA, maxXA, maxYA), ref _neighborBuffer)
                : _grid.QueryBounds(minXA, maxXA, minYA, maxYA, ref _neighborBuffer);

            if (neighborCount <= 1) continue;

            if (_stampCounter == int.MaxValue)
            {
                Array.Clear(_seenStamp);
                _stampCounter = 0;
            }
            int stamp = ++_stampCounter;
            int idA = _entityIds[i];
            uint layerA = _layer[i];
            uint maskA = _mask[i];
            int candCount = 0;

            for (int n = 0; n < neighborCount; n++)
            {
                int idB = _neighborBuffer[n];
                if (idB <= idA || (uint)idB >= (uint)_entityIdToDenseIndex.Length) continue;

                if (idB >= _seenStamp.Length)
                {
                    Array.Resize(ref _seenStamp, Math.Max(_seenStamp.Length * 2, idB + 1));
                }
                if (_seenStamp[idB] == stamp) continue;
                _seenStamp[idB] = stamp;

                int j = _entityIdToDenseIndex[idB];
                if (j < 0) continue;
                if ((layerA & _mask[j]) == 0 || (_layer[j] & maskA) == 0) continue;

                if (candCount >= _candMinX.Length)
                {
                    int newCap = _candMinX.Length * 2;
                    Array.Resize(ref _candMinX, newCap);
                    Array.Resize(ref _candMaxX, newCap);
                    Array.Resize(ref _candMinY, newCap);
                    Array.Resize(ref _candMaxY, newCap);
                    Array.Resize(ref _candDense, newCap);
                }

                _candMinX[candCount] = _minX[j];
                _candMaxX[candCount] = _maxX[j];
                _candMinY[candCount] = _minY[j];
                _candMaxY[candCount] = _maxY[j];
                _candDense[candCount] = j;
                candCount++;
            }

            if (candCount == 0) continue;

            if (candCount >= 16)
            {
                int wordCount = (candCount + 15) / 16;
                if (_bitmask.Length < wordCount) Array.Resize(ref _bitmask, wordCount);

                CollisionKernels.CheckCollisionsAvx512(
                    _candMinX.AsSpan(0, candCount),
                    _candMaxX.AsSpan(0, candCount),
                    _candMinY.AsSpan(0, candCount),
                    _candMaxY.AsSpan(0, candCount),
                    minXA, maxXA, minYA, maxYA,
                    _bitmask);

                for (int w = 0; w < wordCount; w++)
                {
                    uint word = _bitmask[w];
                    while (word != 0)
                    {
                        int bit = BitOperations.TrailingZeroCount(word);
                        word &= word - 1;
                        int candIdx = (w * 16) + bit;
                        if (candIdx < candCount)
                        {
                            TestAndRecordNarrowphase(i, _candDense[candIdx]);
                        }
                    }
                }
            }
            else
            {
                for (int c = 0; c < candCount; c++)
                {
                    if (minXA <= _candMaxX[c] && maxXA >= _candMinX[c] &&
                        minYA <= _candMaxY[c] && maxYA >= _candMinY[c])
                    {
                        TestAndRecordNarrowphase(i, _candDense[c]);
                    }
                }
            }
        }

        for (int i = 0; i < totalBodies; i++)
        {
            _entityIdToDenseIndex[_entityIds[i]] = -1;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void TestAndRecordNarrowphase(int idxA, int idxB)
    {
        ShapeKind kindA = _shapeKind[idxA];
        ShapeKind kindB = _shapeKind[idxB];

        if (kindA == ShapeKind.Aabb && kindB == ShapeKind.Aabb)
        {
            _collisionCount++;
            if (!EmitManifolds) return;

            float cxA = (_minX[idxA] + _maxX[idxA]) * 0.5f;
            float cyA = (_minY[idxA] + _maxY[idxA]) * 0.5f;
            float cxB = (_minX[idxB] + _maxX[idxB]) * 0.5f;
            float cyB = (_minY[idxB] + _maxY[idxB]) * 0.5f;

            float overlapX = MathF.Min(_maxX[idxA], _maxX[idxB]) - MathF.Max(_minX[idxA], _minX[idxB]);
            float overlapY = MathF.Min(_maxY[idxA], _maxY[idxB]) - MathF.Max(_minY[idxA], _minY[idxB]);
            if (overlapX < 0f || overlapY < 0f) return;

            float nx, ny, pen;
            if (overlapX < overlapY)
            {
                nx = cxB >= cxA ? 1f : -1f;
                ny = 0f;
                pen = overlapX;
            }
            else
            {
                nx = 0f;
                ny = cyB >= cyA ? 1f : -1f;
                pen = overlapY;
            }

            AddManifold(
                _entityIds[idxA], _entityIds[idxB],
                nx, ny, pen,
                (MathF.Max(_minX[idxA], _minX[idxB]) + MathF.Min(_maxX[idxA], _maxX[idxB])) * 0.5f,
                (MathF.Max(_minY[idxA], _minY[idxB]) + MathF.Min(_maxY[idxA], _maxY[idxB])) * 0.5f,
                idxA, idxB);
        }
        else if (kindA == ShapeKind.Circle && kindB == ShapeKind.Circle)
        {
            float dx = _posX[idxB] - _posX[idxA];
            float dy = _posY[idxB] - _posY[idxA];
            float sumR = _radius[idxA] + _radius[idxB];
            float distSq = dx * dx + dy * dy;
            if (distSq > sumR * sumR) return;

            _collisionCount++;
            if (!EmitManifolds) return;

            float dist = MathF.Sqrt(distSq);
            float nx = dist > 1e-6f ? dx / dist : 1f;
            float ny = dist > 1e-6f ? dy / dist : 0f;
            float pen = sumR - dist;
            AddManifold(
                _entityIds[idxA], _entityIds[idxB],
                nx, ny, pen,
                _posX[idxA] + nx * _radius[idxA],
                _posY[idxA] + ny * _radius[idxA],
                idxA, idxB);
        }
        else
        {
            bool aIsCircle = kindA == ShapeKind.Circle;
            int cIdx = aIsCircle ? idxA : idxB;
            int bIdx = aIsCircle ? idxB : idxA;

            float cx = _posX[cIdx], cy = _posY[cIdx], r = _radius[cIdx];
            float closestX = Math.Clamp(cx, _minX[bIdx], _maxX[bIdx]);
            float closestY = Math.Clamp(cy, _minY[bIdx], _maxY[bIdx]);
            float dx = closestX - cx;
            float dy = closestY - cy;
            float distSq = dx * dx + dy * dy;
            if (distSq > r * r) return;

            _collisionCount++;
            if (!EmitManifolds) return;

            float dist = MathF.Sqrt(distSq);
            float nx, ny, pen;
            if (dist > 1e-6f)
            {
                nx = dx / dist;
                ny = dy / dist;
                pen = r - dist;
            }
            else
            {
                float boxCx = (_minX[bIdx] + _maxX[bIdx]) * 0.5f;
                float boxCy = (_minY[bIdx] + _maxY[bIdx]) * 0.5f;
                float ox = (_maxX[bIdx] - _minX[bIdx]) * 0.5f - MathF.Abs(cx - boxCx);
                float oy = (_maxY[bIdx] - _minY[bIdx]) * 0.5f - MathF.Abs(cy - boxCy);
                if (ox < oy)
                {
                    nx = cx < boxCx ? 1f : -1f;
                    ny = 0f;
                    pen = r + ox;
                }
                else
                {
                    nx = 0f;
                    ny = cy < boxCy ? 1f : -1f;
                    pen = r + oy;
                }
            }

            if (!aIsCircle)
            {
                nx = -nx;
                ny = -ny;
            }

            AddManifold(_entityIds[idxA], _entityIds[idxB], nx, ny, pen, closestX, closestY, idxA, idxB);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AddManifold(int idA, int idB, float nx, float ny, float pen, float cx, float cy, int idxA, int idxB)
    {
        if (_contactCount >= _contacts.Length)
        {
            Array.Resize(ref _contacts, _contacts.Length * 2);
        }
        _contacts[_contactCount++] = new ContactManifold2D
        {
            EntityIdA = idA,
            EntityIdB = idB,
            NormalX = nx,
            NormalY = ny,
            Penetration = pen,
            ContactX = cx,
            ContactY = cy,
            Restitution = MathF.Max(_restitution[idxA], _restitution[idxB]),
            Friction = MathF.Sqrt(_friction[idxA] * _friction[idxB])
        };
    }

    private void EnsureDenseCapacity(int required)
    {
        if (required <= _entityIds.Length) return;
        int newCap = Math.Max(_entityIds.Length * 2, required);
        Array.Resize(ref _entityIds, newCap);
        Array.Resize(ref _posX, newCap);
        Array.Resize(ref _posY, newCap);
        Array.Resize(ref _minX, newCap);
        Array.Resize(ref _maxX, newCap);
        Array.Resize(ref _minY, newCap);
        Array.Resize(ref _maxY, newCap);
        Array.Resize(ref _radius, newCap);
        Array.Resize(ref _shapeKind, newCap);
        Array.Resize(ref _layer, newCap);
        Array.Resize(ref _mask, newCap);
        Array.Resize(ref _restitution, newCap);
        Array.Resize(ref _friction, newCap);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _grid.Dispose();
        _bvh.Dispose();
    }
}
