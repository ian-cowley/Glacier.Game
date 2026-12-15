namespace Glacier.Game.Physics;

using System.Runtime.CompilerServices;
using Glacier.Game.Ecs;

/// <summary>
/// High-performance ECS physics system executing AVX-512 / AVX2 Euler integration
/// and boundary reflection over contiguous SoA entity buffers.
/// </summary>
public sealed class SimdPhysicsSystem : IScheduledSystem
{
    public float BoundsMinX { get; set; } = 0f;
    public float BoundsMaxX { get; set; } = 1920f;
    public float BoundsMinY { get; set; } = 0f;
    public float BoundsMaxY { get; set; } = 1080f;

    public float Restitution { get; set; } = 0.95f;
    public float GravityY { get; set; } = 0f;
    public float Drag { get; set; } = 0f;

    public SimdPhysicsSystem() { }

    public SimdPhysicsSystem(float minX, float maxX, float minY, float maxY, float restitution = 0.95f)
    {
        BoundsMinX = minX;
        BoundsMaxX = maxX;
        BoundsMinY = minY;
        BoundsMaxY = maxY;
        Restitution = restitution;
    }

    public void Describe(ref SystemAccessBuilder access)
    {
        access.InStage(SystemStage.FixedUpdate)
              .Writes<Position2D>()
              .Writes<Velocity2D>();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Update(World world, float deltaTime)
    {
        var query = world.Query<Position2D, Velocity2D>();
        if (query.TotalCount == 0) return;

        uint tick = world.Tick;
        foreach (var chunk in query)
        {
            var posSpan = chunk.Component1Span;
            var velSpan = chunk.Component2Span;

            if (GravityY != 0f)
            {
                PhysicsKernels.ApplyGravityY(velSpan, GravityY, deltaTime);
            }

            PhysicsKernels.IntegrateEuler(posSpan, velSpan, deltaTime);
            PhysicsKernels.ClampAndBounce(posSpan, velSpan, BoundsMinX, BoundsMaxX, BoundsMinY, BoundsMaxY, Restitution);

            if (Drag > 0f)
            {
                PhysicsKernels.ApplyDamping(velSpan, Drag, deltaTime);
            }

            chunk.MarkChanged<Position2D>(tick);
            chunk.MarkChanged<Velocity2D>(tick);
        }
    }
}
