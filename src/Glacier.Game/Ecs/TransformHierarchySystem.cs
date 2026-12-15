namespace Glacier.Game.Ecs;

using System;
using System.Collections.Generic;
using System.Numerics;
using Glacier.Game.Physics;

/// <summary>
/// Propagates <see cref="Transform3D"/> hierarchies connected via <see cref="Parent"/>
/// into world-space <see cref="LocalToWorld3D"/> matrices in topological depth order.
/// </summary>
public sealed class TransformHierarchySystem : IScheduledSystem
{
    private readonly List<Entity> _pendingChildren = new();
    private readonly HashSet<int> _resolvedIds = new();

    public void Describe(ref SystemAccessBuilder access)
    {
        access.InStage(SystemStage.PostUpdate)
              .Reads<Transform3D>()
              .Reads<Parent>()
              .Writes<LocalToWorld3D>();
    }

    public void Update(World world, float deltaTime)
    {
        _pendingChildren.Clear();
        _resolvedIds.Clear();

        uint tick = world.Tick;

        // 1. Roots: entities with Transform3D + LocalToWorld3D and WITHOUT Parent
        foreach (var chunk in world.Query<Transform3D, LocalToWorld3D>().Without<Parent>())
        {
            var local = chunk.Component1Span;
            var ltw = chunk.Component2Span;
            var ents = chunk.Entities;
            for (int i = 0; i < chunk.Count; i++)
            {
                ltw[i].Value = local[i].ToMatrix();
                _resolvedIds.Add(ents[i].Id);
            }
            chunk.MarkChanged<LocalToWorld3D>(tick);
        }

        // 2. Collect child entities
        foreach (var chunk in world.Query<Transform3D, LocalToWorld3D, Parent>())
        {
            var ents = chunk.Entities;
            for (int i = 0; i < chunk.Count; i++)
            {
                _pendingChildren.Add(ents[i]);
            }
        }

        // 3. Iteratively resolve children whose parent LocalToWorld3D is resolved
        int maxPasses = Math.Max(1, _pendingChildren.Count);
        for (int pass = 0; pass < maxPasses && _pendingChildren.Count > 0; pass++)
        {
            bool progressed = false;
            for (int i = _pendingChildren.Count - 1; i >= 0; i--)
            {
                Entity e = _pendingChildren[i];
                if (!world.IsAlive(e))
                {
                    _pendingChildren.RemoveAt(i);
                    continue;
                }

                Entity p = world.GetComponent<Parent>(e).Entity;
                if (!world.IsAlive(p) || !world.HasComponent<LocalToWorld3D>(p))
                {
                    // Orphaned child falls back to local matrix
                    ref readonly var loc = ref world.GetComponent<Transform3D>(e);
                    world.GetComponentMut<LocalToWorld3D>(e).Value = loc.ToMatrix();
                    _resolvedIds.Add(e.Id);
                    _pendingChildren.RemoveAt(i);
                    progressed = true;
                    continue;
                }

                if (_resolvedIds.Contains(p.Id))
                {
                    Matrix4x4 parentMat = world.GetComponent<LocalToWorld3D>(p).Value;
                    Matrix4x4 localMat = world.GetComponent<Transform3D>(e).ToMatrix();
                    world.GetComponentMut<LocalToWorld3D>(e).Value = localMat * parentMat;
                    _resolvedIds.Add(e.Id);
                    _pendingChildren.RemoveAt(i);
                    progressed = true;
                }
            }
            if (!progressed) break;
        }
    }
}
