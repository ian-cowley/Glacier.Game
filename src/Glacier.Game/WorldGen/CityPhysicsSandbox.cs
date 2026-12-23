namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Numerics;
using Glacier.Game.Collision;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;
using Glacier.Game.Rendering;

/// <summary>
/// Interactive 3D XPBD rigid-body &amp; wave-buoyancy physics sandbox layered directly over Malé.
/// Uses <see cref="World"/>, <see cref="XpbdSolver3D"/>, and a static <see cref="DynamicBvh3D"/>
/// of city buildings alongside <see cref="CityTrafficSystem.SampleOceanWave"/> Archimedes buoyancy.
/// </summary>
public sealed class CityPhysicsSandbox : IDisposable
{
    private readonly int _maxBodies;
    private readonly World _world;
    private readonly XpbdSolver3D _solver;
    private readonly DynamicBvh3D _buildingBvh;
    private readonly AABB3D[] _buildingBoxes;
    private readonly Point2F[] _coastPoly;
    private readonly float _seawallY;
    private readonly CityRng _rng;

    private readonly Entity[] _entities;
    private readonly uint[] _colors;
    private readonly float[] _radii;
    private readonly Vector3[] _spins;
    private readonly Quaternion[] _rots;
    private int _count;
    private int _nextSlot;
    private bool _disposed;

    private static readonly uint[] CoastalPalette =
    [
        0xFF286BFFu, // rescue orange-red
        0xFF22D4FFu, // buoy yellow
        0xFFFFD028u, // marine cyan
        0xFF5252FFu, // signal coral
        0xFF66EE38u, // coast lime
        0xFFF8F4F0u  // lifeboat white
    ];

    public int ActiveBodyCount => _count;
    public int MaxBodies => _maxBodies;

    public CityPhysicsSandbox(CityData city, int maxBodies = 256, int seed = 2026)
    {
        ArgumentNullException.ThrowIfNull(city);
        _maxBodies = Math.Max(8, maxBodies);
        _rng = new CityRng(seed);
        _seawallY = city.Blueprint.SeawallElevationZ;
        _coastPoly = city.Coastline.ToArray();

        _world = new World();
        _solver = new XpbdSolver3D
        {
            Substeps = 2,
            Gravity = new Vector3(0f, -15.0f, 0f),
            FloorY = float.NegativeInfinity
        };

        // Build static Y-up building AABB BVH for fast bounce collisions.
        _buildingBvh = new DynamicBvh3D(Math.Max(64, city.Buildings.Count));
        _buildingBoxes = new AABB3D[city.Buildings.Count];
        for (int i = 0; i < city.Buildings.Count; i++)
        {
            BuildingRecord b = city.Buildings[i];
            Vector3 basePos = CityCoordinateFrame.ToGamePosition(new Vector3(b.CenterX, b.CenterY, b.Z0));
            float hx = MathF.Abs(MathF.Cos(b.YawRadians)) * (b.WidthX * 0.5f) + MathF.Abs(MathF.Sin(b.YawRadians)) * (b.DepthY * 0.5f);
            float hz = MathF.Abs(MathF.Sin(b.YawRadians)) * (b.WidthX * 0.5f) + MathF.Abs(MathF.Cos(b.YawRadians)) * (b.DepthY * 0.5f);
            var box = new AABB3D(
                new Vector3(basePos.X - hx, basePos.Y, basePos.Z - hz),
                new Vector3(basePos.X + hx, basePos.Y + b.HeightZ, basePos.Z + hz));
            _buildingBoxes[i] = box;
            _buildingBvh.InsertOrUpdate(i, box);
        }

        _entities = new Entity[_maxBodies];
        _colors = new uint[_maxBodies];
        _radii = new float[_maxBodies];
        _spins = new Vector3[_maxBodies];
        _rots = new Quaternion[_maxBodies];
    }

    public void SpawnCluster(Vector3 origin, Vector3 forwardDir, int count = 5, float speed = 26f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Vector3 dir = forwardDir.LengthSquared() > 1e-6f ? Vector3.Normalize(forwardDir) : new Vector3(0, -0.25f, 1);

        for (int i = 0; i < count; i++)
        {
            int slot = _nextSlot;
            _nextSlot = (_nextSlot + 1) % _maxBodies;
            if (_count < _maxBodies) _count++;

            float radius = _rng.NextFloat(1.05f, 1.85f);
            Vector3 jitter = new(_rng.NextFloat(-2.6f, 2.6f), _rng.NextFloat(-1.2f, 2.2f), _rng.NextFloat(-2.6f, 2.6f));
            Vector3 pos = origin + jitter;
            Vector3 vel = dir * (speed * _rng.NextFloat(0.75f, 1.25f)) + new Vector3(_rng.NextFloat(-4f, 4f), _rng.NextFloat(2.5f, 7.5f), _rng.NextFloat(-4f, 4f));
            Quaternion rot = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(_rng.NextFloat(0, 6.28f), _rng.NextFloat(-1f, 1f), _rng.NextFloat(-1f, 1f)));

            var tr = new Transform3D(pos, rot, new Vector3(radius * 2f));
            var v = new Velocity3D(vel);
            var rb = RigidBody3D.Dynamic(mass: radius * radius * 2.0f, restitution: 0.44f, drag: 0.08f);
            var sc = new SphereCollider3D(radius);

            if (_entities[slot].Id != 0 && _world.TryGetEntityRecord(_entities[slot].Id, out var tbl, out int row) && tbl != null)
            {
                tbl.GetComponent<Transform3D>(row) = tr;
                tbl.GetComponent<Velocity3D>(row) = v;
                tbl.GetComponent<RigidBody3D>(row) = rb;
                tbl.GetComponent<SphereCollider3D>(row) = sc;
            }
            else
            {
                Entity e = _world.CreateEntity();
                _world.AddComponent(e, in tr);
                _world.AddComponent(e, in v);
                _world.AddComponent(e, in rb);
                _world.AddComponent(e, in sc);
                _entities[slot] = e;
            }

            _colors[slot] = CoastalPalette[_rng.NextInt(0, CoastalPalette.Length)];
            _radii[slot] = radius;
            _spins[slot] = new Vector3(_rng.NextFloat(-3.2f, 3.2f), _rng.NextFloat(-3.2f, 3.2f), _rng.NextFloat(-3.2f, 3.2f));
            _rots[slot] = rot;
        }
    }

    public int Step(float dtSeconds, float timeSeconds, Span<MeshInstance3D> outInstances)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_count == 0) return 0;

        float dt = Math.Clamp(dtSeconds, 0.001f, 0.05f);
        _solver.Update(_world, dt);

        Span<int> cands = stackalloc int[24];
        int written = Math.Min(_count, outInstances.Length);

        for (int s = 0; s < written; s++)
        {
            Entity e = _entities[s];
            if (!_world.TryGetEntityRecord(e.Id, out var tbl, out int row) || tbl == null) continue;

            ref Transform3D tr = ref tbl.GetComponent<Transform3D>(row);
            ref Velocity3D vel = ref tbl.GetComponent<Velocity3D>(row);
            float r = _radii[s];

            // 1. Static building AABB collision bounce via DynamicBvh3D.
            AABB3D q = AABB3D.FromCenterAndExtents(tr.Position, new Vector3(r));
            int hits = _buildingBvh.QueryAabb(q, cands);
            for (int h = 0; h < hits; h++)
            {
                AABB3D b = _buildingBoxes[cands[h]];
                Vector3 closest = Vector3.Clamp(tr.Position, b.Min, b.Max);
                Vector3 diff = tr.Position - closest;
                float dSq = diff.LengthSquared();
                if (dSq >= r * r) continue;

                Vector3 n;
                float pen;
                if (dSq > 1e-6f)
                {
                    float d = MathF.Sqrt(dSq);
                    n = diff / d;
                    pen = r - d;
                }
                else
                {
                    n = Vector3.UnitY;
                    pen = (b.Max.Y - tr.Position.Y) + r;
                }
                tr.Position += n * pen;
                float vn = Vector3.Dot(vel.Value, n);
                if (vn < 0f)
                {
                    vel.Value -= n * (1.42f * vn);
                    vel.Value *= 0.86f;
                    _spins[s] += new Vector3(vel.Value.Z, 0f, -vel.Value.X) * 0.08f;
                }
            }

            // 2. Island seawall bounce OR animated Gerstner ocean Archimedes buoyancy.
            if (IsInsideIsland(tr.Position.X, -tr.Position.Z))
            {
                if (tr.Position.Y - r < _seawallY)
                {
                    tr.Position.Y = _seawallY + r;
                    if (vel.Value.Y < 0f) vel.Value.Y = -vel.Value.Y * 0.44f;
                    vel.Value.X *= 0.90f;
                    vel.Value.Z *= 0.90f;
                    _spins[s] *= 0.92f;
                }
            }
            else
            {
                CityTrafficSystem.SampleOceanWave(tr.Position.X, tr.Position.Z, timeSeconds, out float waveY, out Vector3 waveN);
                float depth = (waveY + r * 0.35f) - (tr.Position.Y - r);
                if (depth > 0f)
                {
                    float submerge = Math.Clamp(depth / (r * 2f), 0f, 1.5f);
                    // Upward Archimedes buoyancy + wave slope drift + fluid drag.
                    vel.Value.Y += (34.0f * submerge) * dt;
                    vel.Value.X += waveN.X * 6.5f * submerge * dt;
                    vel.Value.Z += waveN.Z * 6.5f * submerge * dt;
                    float damp = MathF.Exp(-2.8f * submerge * dt);
                    vel.Value *= damp;
                    _spins[s] *= MathF.Exp(-2.2f * submerge * dt);
                    if (tr.Position.Y < waveY - r * 0.45f) tr.Position.Y = waveY - r * 0.45f;
                }
            }

            // 3. Spin quaternion integration.
            Vector3 sp = _spins[s];
            float spLen = sp.Length();
            if (spLen > 1e-4f)
            {
                Quaternion dq = Quaternion.CreateFromAxisAngle(sp / spLen, spLen * dt);
                _rots[s] = Quaternion.Normalize(dq * _rots[s]);
            }
            tr.Rotation = _rots[s];

            outInstances[s] = new MeshInstance3D(
                tr.Position,
                _rots[s],
                new Vector3(r * 2f),
                _colors[s],
                0);
        }

        return written;
    }

    private bool IsInsideIsland(float xZup, float yZup)
    {
        bool inside = false;
        int n = _coastPoly.Length;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            Point2F pi = _coastPoly[i];
            Point2F pj = _coastPoly[j];
            bool intersect = ((pi.Y > yZup) != (pj.Y > yZup)) &&
                             (xZup < (pj.X - pi.X) * (yZup - pi.Y) / ((pj.Y - pi.Y) + 1e-6f) + pi.X);
            if (intersect) inside = !inside;
        }
        return inside;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _solver.Dispose();
        _buildingBvh.Dispose();
    }
}
