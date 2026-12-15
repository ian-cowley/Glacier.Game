namespace Glacier.Game.Physics;

using System;
using System.Numerics;
using Glacier.Game.Collision;
using Glacier.Game.Ecs;

/// <summary>
/// 3D Extended Position Based Dynamics (XPBD) solver for <see cref="Transform3D"/>,
/// <see cref="Velocity3D"/>, <see cref="RigidBody3D"/>, and <see cref="SphereCollider3D"/> / <see cref="AABB3D"/>.
/// </summary>
public sealed class XpbdSolver3D : IScheduledSystem, IDisposable
{
    private readonly DynamicBvh3D _bvh = new(1024);
    private Vector3[] _prevPositions = new Vector3[1024];
    private Entity[] _denseEntities = new Entity[1024];
    private bool _disposed;

    public DynamicBvh3D Bvh => _bvh;
    public int Substeps { get; set; } = 4;
    public Vector3 Gravity { get; set; } = new(0f, -9.81f, 0f);
    public float FloorY { get; set; } = float.NegativeInfinity;

    public void Describe(ref SystemAccessBuilder access)
    {
        access.InStage(SystemStage.FixedUpdate)
              .Writes<Transform3D>()
              .Writes<Velocity3D>()
              .Reads<RigidBody3D>()
              .Reads<SphereCollider3D>()
              .Reads<AABB3D>();
    }

    public void Update(World world, float deltaTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (deltaTime <= 0f) return;

        float subDt = deltaTime / Math.Max(1, Substeps);
        int sphereTypeId = ComponentType<SphereCollider3D>.Id;
        int rbTypeId = ComponentType<RigidBody3D>.Id;
        uint tick = world.Tick;

        Span<int> cands = stackalloc int[64];
        for (int step = 0; step < Substeps; step++)
        {
            int denseCount = 0;
            _bvh.Clear();

            foreach (var chunk in world.Query<Transform3D, Velocity3D, RigidBody3D>())
            {
                var xforms = chunk.Component1Span;
                var vels = chunk.Component2Span;
                var bodies = chunk.Component3Span;
                var ents = chunk.Entities;
                bool hasSphere = chunk.Table.Archetype.Mask.Has(sphereTypeId);
                var spheres = hasSphere ? chunk.Table.GetReadOnlySpan<SphereCollider3D>() : ReadOnlySpan<SphereCollider3D>.Empty;

                for (int i = 0; i < chunk.Count; i++)
                {
                    if (denseCount >= _prevPositions.Length)
                    {
                        int newCap = _prevPositions.Length * 2;
                        Array.Resize(ref _prevPositions, newCap);
                        Array.Resize(ref _denseEntities, newCap);
                    }
                    _prevPositions[denseCount] = xforms[i].Position;
                    _denseEntities[denseCount] = ents[i];
                    denseCount++;

                    if (bodies[i].IsStatic == 0 && bodies[i].InvMass > 0f)
                    {
                        vels[i].Value += Gravity * subDt;
                        vels[i].Value *= Math.Clamp(1f - bodies[i].Drag * subDt, 0f, 1f);
                        xforms[i].Position += vels[i].Value * subDt;
                    }

                    if (hasSphere)
                    {
                        float r = spheres[i].Radius;
                        if (float.IsFinite(FloorY) && xforms[i].Position.Y - r < FloorY)
                        {
                            xforms[i].Position.Y = FloorY + r;
                        }
                        _bvh.InsertOrUpdate(ents[i].Id, AABB3D.FromCenterAndExtents(xforms[i].Position, new Vector3(r)));
                    }
                }

                chunk.MarkChanged<Transform3D>(tick);
                chunk.MarkChanged<Velocity3D>(tick);
            }

            // Solve 3D sphere-sphere positional XPBD contacts via DynamicBvh3D
            for (int d = 0; d < denseCount; d++)
            {
                Entity eA = _denseEntities[d];
                if (!world.TryGetEntityRecord(eA.Id, out var tblA, out int rowA) || tblA == null) continue;
                if (!tblA.Archetype.Mask.Has(sphereTypeId)) continue;

                float rA = tblA.GetComponent<SphereCollider3D>(rowA).Radius;
                Vector3 posA = tblA.GetComponent<Transform3D>(rowA).Position;
                float wA = tblA.GetComponent<RigidBody3D>(rowA).InvMass;

                int nCount = _bvh.QueryAabb(AABB3D.FromCenterAndExtents(posA, new Vector3(rA)), cands);
                for (int n = 0; n < nCount; n++)
                {
                    int idB = cands[n];
                    if (idB <= eA.Id) continue;
                    if (!world.TryGetEntityRecord(idB, out var tblB, out int rowB) || tblB == null) continue;
                    if (!tblB.Archetype.Mask.Has(sphereTypeId)) continue;

                    float wB = tblB.Archetype.Mask.Has(rbTypeId) ? tblB.GetComponent<RigidBody3D>(rowB).InvMass : 0f;
                    float wSum = wA + wB;
                    if (wSum <= 0f) continue;

                    float rB = tblB.GetComponent<SphereCollider3D>(rowB).Radius;
                    Vector3 posB = tblB.GetComponent<Transform3D>(rowB).Position;
                    Vector3 delta = posB - posA;
                    float distSq = delta.LengthSquared();
                    float sumR = rA + rB;
                    if (distSq >= sumR * sumR) continue;

                    float dist = MathF.Sqrt(distSq);
                    Vector3 normal = dist > 1e-6f ? delta / dist : Vector3.UnitY;
                    float pen = sumR - dist;
                    float corr = pen / wSum;

                    if (wA > 0f) tblA.GetComponent<Transform3D>(rowA).Position -= normal * (corr * wA);
                    if (wB > 0f) tblB.GetComponent<Transform3D>(rowB).Position += normal * (corr * wB);
                }
            }

            // Derive post-solve velocities
            float invSubDt = 1f / subDt;
            for (int d = 0; d < denseCount; d++)
            {
                Entity e = _denseEntities[d];
                if (!world.TryGetEntityRecord(e.Id, out var tbl, out int row) || tbl == null) continue;
                ref readonly var rb = ref tbl.GetComponent<RigidBody3D>(row);
                if (rb.IsStatic != 0 || rb.InvMass <= 0f) continue;

                Vector3 curPos = tbl.GetComponent<Transform3D>(row).Position;
                tbl.GetComponent<Velocity3D>(row).Value = (curPos - _prevPositions[d]) * invSubDt;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _bvh.Dispose();
    }
}
