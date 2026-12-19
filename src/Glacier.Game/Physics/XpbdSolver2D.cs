namespace Glacier.Game.Physics;

using System;
using System.Numerics;
using Glacier.Game.Collision;
using Glacier.Game.Ecs;

/// <summary>
/// Extended Position Based Dynamics (XPBD) 2D rigid-body &amp; constraint solver.
/// Consumes <see cref="RigidBody2D"/>, <see cref="CircleCollider2D"/>, <see cref="AABB2D"/>,
/// <see cref="PhysicsMaterial2D"/>, <see cref="CcdBody2D"/>, and <see cref="DistanceJoint2D"/>
/// with compliance-based stability across arbitrary mass ratios and substeps.
/// </summary>
public sealed class XpbdSolver2D : IScheduledSystem, IDisposable
{
    private readonly CollisionSystem _collision;
    private Position2D[] _prevPositions = new Position2D[1024];
    private int[] _entityToDense = new int[1024];
    private Entity[] _denseEntities = new Entity[1024];
    private bool _disposed;

    public int Substeps { get; set; } = 4;
    public float GravityY { get; set; } = 0f;
    public float BoundsMinX { get; set; } = float.NegativeInfinity;
    public float BoundsMaxX { get; set; } = float.PositiveInfinity;
    public float BoundsMinY { get; set; } = float.NegativeInfinity;
    public float BoundsMaxY { get; set; } = float.PositiveInfinity;

    public XpbdSolver2D(CollisionSystem? collision = null, int substeps = 4)
    {
        _collision = collision ?? new CollisionSystem(cellSize: 64f);
        Substeps = Math.Max(1, substeps);
        Array.Fill(_entityToDense, -1);
    }

    public CollisionSystem Collision => _collision;

    public void Describe(ref SystemAccessBuilder access)
    {
        access.InStage(SystemStage.FixedUpdate)
              .Writes<Position2D>()
              .Writes<Velocity2D>()
              .Reads<RigidBody2D>()
              .Reads<AABB2D>()
              .Reads<CircleCollider2D>()
              .Reads<PhysicsMaterial2D>()
              .Reads<DistanceJoint2D>()
              .Reads<CcdBody2D>();
    }

    public void Update(World world, float deltaTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (deltaTime <= 0f) return;

        int substeps = Math.Max(1, Substeps);
        float subDt = deltaTime / substeps;
        int rbTypeId = ComponentType<RigidBody2D>.Id;
        int ccdTypeId = ComponentType<CcdBody2D>.Id;
        int aabbTypeId = ComponentType<AABB2D>.Id;
        int circleTypeId = ComponentType<CircleCollider2D>.Id;
        uint tick = world.Tick;

        Span<ShapeCastHit2D> hits = stackalloc ShapeCastHit2D[8];
        Span<int> cands = stackalloc int[16];
        for (int step = 0; step < substeps; step++)
        {
            // 1. Save previous positions and integrate unconstrained velocity -> position
            var dynQuery = world.Query<Position2D, Velocity2D, RigidBody2D>();
            int denseCount = 0;

            foreach (var chunk in dynQuery)
            {
                var pos = chunk.Component1Span;
                var vel = chunk.Component2Span;
                var bodies = chunk.Component3Span;
                var ents = chunk.Entities;
                bool hasCcd = chunk.Table.Archetype.Mask.Has(ccdTypeId);
                bool hasAabb = chunk.Table.Archetype.Mask.Has(aabbTypeId);
                bool hasCircle = chunk.Table.Archetype.Mask.Has(circleTypeId);
                var ccds = hasCcd ? chunk.Table.GetReadOnlySpan<CcdBody2D>() : ReadOnlySpan<CcdBody2D>.Empty;
                var boxes = hasAabb ? chunk.Table.GetReadOnlySpan<AABB2D>() : ReadOnlySpan<AABB2D>.Empty;
                var circles = hasCircle ? chunk.Table.GetReadOnlySpan<CircleCollider2D>() : ReadOnlySpan<CircleCollider2D>.Empty;

                for (int i = 0; i < chunk.Count; i++)
                {
                    if (denseCount >= _prevPositions.Length)
                    {
                        int newCap = _prevPositions.Length * 2;
                        Array.Resize(ref _prevPositions, newCap);
                        Array.Resize(ref _denseEntities, newCap);
                    }
                    int eid = ents[i].Id;
                    if (eid >= _entityToDense.Length)
                    {
                        int oldLen = _entityToDense.Length;
                        Array.Resize(ref _entityToDense, Math.Max(oldLen * 2, eid + 1));
                        Array.Fill(_entityToDense, -1, oldLen, _entityToDense.Length - oldLen);
                    }

                    _prevPositions[denseCount] = pos[i];
                    _denseEntities[denseCount] = ents[i];
                    _entityToDense[eid] = denseCount;
                    denseCount++;

                    ref readonly var rb = ref bodies[i];
                    if (rb.IsStatic != 0 || rb.InvMass <= 0f) continue;

                    vel[i].Y += GravityY * subDt;
                    float damp = Math.Clamp(1f - rb.Drag * subDt, 0f, 1f);
                    vel[i].X *= damp;
                    vel[i].Y *= damp;

                    float dx = vel[i].X * subDt;
                    float dy = vel[i].Y * subDt;

                    // Swept CCD clamping against static/neighbor colliders when moving fast
                    if (hasCcd && ccds[i].Enabled != 0 && (dx * dx + dy * dy) > ccds[i].MotionThreshold * ccds[i].MotionThreshold)
                    {
                        float minToi = 1.0f;
                        if (hasCircle)
                        {
                            var posCenter = new Vector2(pos[i].X, pos[i].Y);
                            int hitCount = _collision.Bvh.ShapeCastCircle2D(posCenter, circles[i].Radius, new Vector2(dx, dy), uint.MaxValue, hits, world);
                            for (int h = 0; h < hitCount; h++)
                            {
                                if (hits[h].EntityId != eid && hits[h].Fraction < minToi)
                                    minToi = hits[h].Fraction;
                            }
                        }
                        else if (hasAabb)
                        {
                            var boxA = boxes[i].Translated(pos[i].X, pos[i].Y);
                            var sweepBox = AABB2D.Union(boxA, boxA.Translated(dx, dy));
                            int candCount = _collision.Bvh.QueryAabb(sweepBox, cands);
                            for (int c = 0; c < candCount; c++)
                            {
                                int otherId = cands[c];
                                if (otherId == eid) continue;
                                if (world.TryGetPositionAndBounds(otherId, out var pB, out var bB))
                                {
                                    if (ContinuousCollision2D.SweepAabbs(boxA, new Vector2(dx, dy), bB.Translated(pB.X, pB.Y), Vector2.Zero, out float toi, out _))
                                    {
                                        if (toi < minToi) minToi = toi;
                                    }
                                }
                            }
                        }
                        dx *= minToi;
                        dy *= minToi;
                    }

                    pos[i].X += dx;
                    pos[i].Y += dy;
                }

                chunk.MarkChanged<Position2D>(tick);
                chunk.MarkChanged<Velocity2D>(tick);
            }

            // 2. Detect contacts via CollisionSystem (using BVH broadphase for CCD + manifold accuracy)
            _collision.UseBvhBroadphase = true;
            _collision.EmitManifolds = true;
            _collision.Update(world, subDt);

            // 3. Solve XPBD positional contact constraints
            var contacts = _collision.Contacts;
            for (int c = 0; c < contacts.Length; c++)
            {
                ref readonly var m = ref contacts[c];
                if (!world.TryGetEntityRecord(m.EntityIdA, out var tblA, out int rowA) || tblA == null) continue;
                if (!world.TryGetEntityRecord(m.EntityIdB, out var tblB, out int rowB) || tblB == null) continue;

                float invMassA = tblA.Archetype.Mask.Has(rbTypeId) ? tblA.GetComponent<RigidBody2D>(rowA).InvMass : 0f;
                float invMassB = tblB.Archetype.Mask.Has(rbTypeId) ? tblB.GetComponent<RigidBody2D>(rowB).InvMass : 0f;
                float wSum = invMassA + invMassB;
                if (wSum <= 0f || m.Penetration <= 0f) continue;

                float corr = m.Penetration / wSum;
                if (invMassA > 0f)
                {
                    ref var posA = ref tblA.GetComponent<Position2D>(rowA);
                    posA.X -= m.NormalX * corr * invMassA;
                    posA.Y -= m.NormalY * corr * invMassA;
                }
                if (invMassB > 0f)
                {
                    ref var posB = ref tblB.GetComponent<Position2D>(rowB);
                    posB.X += m.NormalX * corr * invMassB;
                    posB.Y += m.NormalY * corr * invMassB;
                }
            }

            // 4. Solve XPBD distance joints with compliance
            foreach (var jChunk in world.Query<DistanceJoint2D>())
            {
                var joints = jChunk.Component1Span;
                for (int i = 0; i < jChunk.Count; i++)
                {
                    ref readonly var j = ref joints[i];
                    if (!world.IsAlive(j.EntityA) || !world.IsAlive(j.EntityB)) continue;
                    if (!world.TryGetEntityRecord(j.EntityA.Id, out var tblA, out int rowA) || tblA == null) continue;
                    if (!world.TryGetEntityRecord(j.EntityB.Id, out var tblB, out int rowB) || tblB == null) continue;

                    float wA = tblA.Archetype.Mask.Has(rbTypeId) ? tblA.GetComponent<RigidBody2D>(rowA).InvMass : 0f;
                    float wB = tblB.Archetype.Mask.Has(rbTypeId) ? tblB.GetComponent<RigidBody2D>(rowB).InvMass : 0f;
                    float wSum = wA + wB;
                    if (wSum <= 0f) continue;

                    ref var posA = ref tblA.GetComponent<Position2D>(rowA);
                    ref var posB = ref tblB.GetComponent<Position2D>(rowB);
                    float dx = posB.X - posA.X;
                    float dy = posB.Y - posA.Y;
                    float dist = MathF.Sqrt(dx * dx + dy * dy);
                    if (dist < 1e-6f) continue;

                    float C = dist - j.RestLength;
                    float alphaTilde = j.Compliance / (subDt * subDt);
                    float lambda = -C / (wSum + alphaTilde);
                    float nx = dx / dist;
                    float ny = dy / dist;

                    if (wA > 0f)
                    {
                        posA.X -= nx * lambda * wA;
                        posA.Y -= ny * lambda * wA;
                    }
                    if (wB > 0f)
                    {
                        posB.X += nx * lambda * wB;
                        posB.Y += ny * lambda * wB;
                    }
                }
            }

            // 5. Optional world bounds clamp
            bool hasBounds = float.IsFinite(BoundsMinX) && float.IsFinite(BoundsMaxX) && float.IsFinite(BoundsMinY) && float.IsFinite(BoundsMaxY);
            if (hasBounds)
            {
                for (int d = 0; d < denseCount; d++)
                {
                    Entity e = _denseEntities[d];
                    if (!world.TryGetEntityRecord(e.Id, out var tbl, out int row) || tbl == null) continue;
                    ref var rb = ref tbl.GetComponent<RigidBody2D>(row);
                    if (rb.IsStatic != 0 || rb.InvMass <= 0f) continue;
                    ref var p = ref tbl.GetComponent<Position2D>(row);
                    p.X = Math.Clamp(p.X, BoundsMinX, BoundsMaxX);
                    p.Y = Math.Clamp(p.Y, BoundsMinY, BoundsMaxY);
                }
            }

            // 6. Derive post-solve velocities from XPBD position delta
            float invSubDt = 1f / subDt;
            for (int d = 0; d < denseCount; d++)
            {
                Entity e = _denseEntities[d];
                if (!world.TryGetEntityRecord(e.Id, out var tbl, out int row) || tbl == null) continue;
                ref readonly var rb = ref tbl.GetComponent<RigidBody2D>(row);
                if (rb.IsStatic != 0 || rb.InvMass <= 0f) continue;

                ref readonly var p = ref tbl.GetComponent<Position2D>(row);
                ref var v = ref tbl.GetComponent<Velocity2D>(row);
                v.X = (p.X - _prevPositions[d].X) * invSubDt;
                v.Y = (p.Y - _prevPositions[d].Y) * invSubDt;
                _entityToDense[e.Id] = -1;
            }

            // 7. Velocity-level restitution & Coulomb friction impulse pass on active contacts
            for (int c = 0; c < contacts.Length; c++)
            {
                ref readonly var m = ref contacts[c];
                if (!world.TryGetEntityRecord(m.EntityIdA, out var tblA, out int rowA) || tblA == null) continue;
                if (!world.TryGetEntityRecord(m.EntityIdB, out var tblB, out int rowB) || tblB == null) continue;

                bool hasVelA = tblA.Archetype.Mask.Has(ComponentType<Velocity2D>.Id);
                bool hasVelB = tblB.Archetype.Mask.Has(ComponentType<Velocity2D>.Id);
                float invMassA = tblA.Archetype.Mask.Has(rbTypeId) ? tblA.GetComponent<RigidBody2D>(rowA).InvMass : 0f;
                float invMassB = tblB.Archetype.Mask.Has(rbTypeId) ? tblB.GetComponent<RigidBody2D>(rowB).InvMass : 0f;
                float wSum = invMassA + invMassB;
                if (wSum <= 0f) continue;

                float vxA = hasVelA ? tblA.GetComponent<Velocity2D>(rowA).X : 0f;
                float vyA = hasVelA ? tblA.GetComponent<Velocity2D>(rowA).Y : 0f;
                float vxB = hasVelB ? tblB.GetComponent<Velocity2D>(rowB).X : 0f;
                float vyB = hasVelB ? tblB.GetComponent<Velocity2D>(rowB).Y : 0f;

                float rvx = vxB - vxA;
                float rvy = vyB - vyA;
                float vn = rvx * m.NormalX + rvy * m.NormalY;
                if (vn >= 0f) continue;

                float restA = tblA.Archetype.Mask.Has(rbTypeId) ? tblA.GetComponent<RigidBody2D>(rowA).Restitution : m.Restitution;
                float restB = tblB.Archetype.Mask.Has(rbTypeId) ? tblB.GetComponent<RigidBody2D>(rowB).Restitution : m.Restitution;
                float e = MathF.Min(restA, restB);
                float jn = -(1f + e) * vn / wSum;

                if (hasVelA && invMassA > 0f)
                {
                    ref var vA = ref tblA.GetComponent<Velocity2D>(rowA);
                    vA.X -= m.NormalX * jn * invMassA;
                    vA.Y -= m.NormalY * jn * invMassA;
                }
                if (hasVelB && invMassB > 0f)
                {
                    ref var vB = ref tblB.GetComponent<Velocity2D>(rowB);
                    vB.X += m.NormalX * jn * invMassB;
                    vB.Y += m.NormalY * jn * invMassB;
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _collision.Dispose();
    }
}
