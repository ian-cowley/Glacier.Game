namespace Glacier.Game.Ecs;

using System.Runtime.CompilerServices;

/// <summary>
/// Fluent, zero-allocation builder that stages components and materializes the entity
/// directly into its final ArchetypeTable in a single placement on <see cref="Build"/>.
/// </summary>
public readonly ref struct EntityBuilder
{
    public readonly World World;
    public readonly Entity Entity;
    private readonly int _sessionToken;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityBuilder(World world, Entity entity)
    {
        World = world;
        Entity = entity;
        _sessionToken = world.BeginStagedEntity(entity);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public EntityBuilder With<T>(in T component) where T : unmanaged
    {
        World.StageComponent(_sessionToken, in component);
        return this;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Entity Build() => World.CommitStagedEntity(_sessionToken, Entity);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static implicit operator Entity(EntityBuilder builder) => builder.Build();
}

public static class WorldEntityExtensions
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static EntityBuilder BuildEntity(this World world)
    {
        var entity = world.CreateEntity();
        return new EntityBuilder(world, entity);
    }
}
