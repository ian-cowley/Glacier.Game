namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Numerics;
using Glacier.Game.Collision;
using Glacier.Game.Physics;

/// <summary>
/// Spatial clearance and overlap checker combining SpatialGrid2D (roads) and DynamicBvh3D (3D AABBs).
/// </summary>
public sealed class CollisionFreeScatterer : IDisposable
{
    private readonly SpatialGrid2D _roadGrid;
    private readonly DynamicBvh3D _bvh;
    private readonly List<RoadSegment> _roads = [];
    private readonly List<float> _roadHalfClearances = [];
    private int[] _queryBuffer = new int[128];
    private bool _disposed;

    public CollisionFreeScatterer(float roadCellSize = 24f, int bvhCapacity = 2048)
    {
        _roadGrid = new SpatialGrid2D(roadCellSize, cellCount: 4096, maxEntities: 65536);
        _bvh = new DynamicBvh3D(bvhCapacity, fatMargin: 0f);
    }

    public void AddRoadSegment(in RoadSegment seg, float extraClearance = 0.2f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int idx = _roads.Count;
        float halfClearance = seg.Width * 0.5f + extraClearance;
        _roads.Add(seg);
        _roadHalfClearances.Add(halfClearance);

        float minX = MathF.Min(seg.StartX, seg.EndX) - halfClearance;
        float maxX = MathF.Max(seg.StartX, seg.EndX) + halfClearance;
        float minY = MathF.Min(seg.StartY, seg.EndY) - halfClearance;
        float maxY = MathF.Max(seg.StartY, seg.EndY) + halfClearance;
        _roadGrid.InsertBounds(idx, minX, maxX, minY, maxY);
    }

    public bool OverlapsAnyRoad(in AABB3D box)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int count = _roadGrid.QueryBounds(box.Min.X, box.Max.X, box.Min.Y, box.Max.Y, ref _queryBuffer);
        for (int i = 0; i < count; i++)
        {
            int idx = _queryBuffer[i];
            if (idx < 0 || idx >= _roads.Count) continue;
            RoadSegment seg = _roads[idx];
            float halfClear = _roadHalfClearances[idx];
            if (SegmentIntersectsRect2D(seg.StartX, seg.StartY, seg.EndX, seg.EndY, halfClear, box.Min.X, box.Min.Y, box.Max.X, box.Max.Y))
                return true;
        }
        return false;
    }

    public bool TryReserveFootprint(int id, in AABB3D box, bool checkRoads = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (checkRoads && OverlapsAnyRoad(box))
            return false;

        Span<int> hits = stackalloc int[4];
        if (_bvh.QueryAabb(in box, hits) > 0)
            return false;

        _bvh.InsertOrUpdate(id, in box);
        return true;
    }

    public void ForceReserve(int id, in AABB3D box)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _bvh.InsertOrUpdate(id, in box);
    }

    /// <summary>
    /// Verifies using a fresh DynamicBvh3D that zero building AABBs overlap each other.
    /// </summary>
    public static int VerifyZeroBuildingOverlaps(CityData city)
    {
        ArgumentNullException.ThrowIfNull(city);
        using var bvh = new DynamicBvh3D(Math.Max(64, city.Buildings.Count + 16), fatMargin: 0f);
        Span<int> hits = stackalloc int[8];
        int overlaps = 0;

        for (int i = 0; i < city.Buildings.Count; i++)
        {
            BuildingRecord b = city.Buildings[i];
            AABB3D box = BuildingToWorldAabb(in b, shrink: 0f);
            int n = bvh.QueryAabb(in box, hits);
            if (n > 0) overlaps += n;
            bvh.InsertOrUpdate(b.Id, in box);
        }
        return overlaps;
    }

    public static AABB3D BuildingToWorldAabb(in BuildingRecord b, float shrink = 0.02f)
    {
        float c = MathF.Abs(MathF.Cos(b.YawRadians));
        float s = MathF.Abs(MathF.Sin(b.YawRadians));
        float hx = MathF.Max(0.1f, (b.WidthX * c + b.DepthY * s) * 0.5f - shrink);
        float hy = MathF.Max(0.1f, (b.WidthX * s + b.DepthY * c) * 0.5f - shrink);
        return new AABB3D(
            new Vector3(b.CenterX - hx, b.CenterY - hy, b.Z0),
            new Vector3(b.CenterX + hx, b.CenterY + hy, b.Z0 + b.HeightZ));
    }

    private static bool SegmentIntersectsRect2D(
        float ax, float ay, float bx, float by, float radius,
        float minX, float minY, float maxX, float maxY)
    {
        // Expand rectangle by road half-width + clearance and test segment distance to rect.
        float exMinX = minX - radius;
        float exMinY = minY - radius;
        float exMaxX = maxX + radius;
        float exMaxY = maxY + radius;

        // Quick reject by bounding box.
        if (MathF.Max(ax, bx) < exMinX || MathF.Min(ax, bx) > exMaxX ||
            MathF.Max(ay, by) < exMinY || MathF.Min(ay, by) > exMaxY)
            return false;

        // Sample segment endpoints + midpoint + slab intersection.
        if (ax >= exMinX && ax <= exMaxX && ay >= exMinY && ay <= exMaxY) return true;
        if (bx >= exMinX && bx <= exMaxX && by >= exMinY && by <= exMaxY) return true;

        float dx = bx - ax;
        float dy = by - ay;
        float tMin = 0f;
        float tMax = 1f;

        if (MathF.Abs(dx) < 1e-6f)
        {
            if (ax < exMinX || ax > exMaxX) return false;
        }
        else
        {
            float inv = 1f / dx;
            float t1 = (exMinX - ax) * inv;
            float t2 = (exMaxX - ax) * inv;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return false;
        }

        if (MathF.Abs(dy) < 1e-6f)
        {
            if (ay < exMinY || ay > exMaxY) return false;
        }
        else
        {
            float inv = 1f / dy;
            float t1 = (exMinY - ay) * inv;
            float t2 = (exMaxY - ay) * inv;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return false;
        }

        return tMin <= tMax;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _roadGrid.Dispose();
        _bvh.Dispose();
    }
}
