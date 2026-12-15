namespace Glacier.Game.Ecs;

/// <summary>
/// Execution phase within a single simulation step.
/// </summary>
public enum SystemStage : byte
{
    First = 0,
    PreUpdate = 1,
    FixedUpdate = 2,
    Update = 3,
    PostUpdate = 4,
    RenderExtract = 5
}

/// <summary>
/// Contract for an ECS system executing over World data.
/// </summary>
public interface ISystem
{
    void Update(World world, float deltaTime);
}

/// <summary>
/// Optional contract for ECS systems declaring component read/write masks and DAG ordering constraints
/// so <see cref="SystemScheduler"/> can execute non-conflicting systems concurrently.
/// </summary>
public interface IScheduledSystem : ISystem
{
    void Describe(ref SystemAccessBuilder access);
}
