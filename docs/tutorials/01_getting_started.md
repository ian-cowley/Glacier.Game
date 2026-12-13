# Tutorial: Getting Started with Glacier.Game

This tutorial walks through building `Glacier.Game`, running the particle/collision sample in headless or interactive mode, and stepping an ECS physics simulation.

## Prerequisites

- **.NET 10 SDK** installed on Windows, Linux, or macOS.
- Repository cloned locally (or `dotnet add package Glacier.Game`).

## Step 1: Build and Test the Solution

From the `Glacier.Game` root directory:

```powershell
dotnet build Glacier.Game.slnx -c Release
dotnet test Glacier.Game.slnx -c Release
```

## Step 2: Run the Sample Simulation

Launch `Glacier.Game.Sample` in `--headless` benchmark mode or with a live interactive window:

```powershell
# Headless mode (CI / SSH friendly)
dotnet run --project samples/Glacier.Game.Sample/Glacier.Game.Sample.csproj -c Release -- --headless

# Interactive GPU window
dotnet run --project samples/Glacier.Game.Sample/Glacier.Game.Sample.csproj -c Release
```

## Step 3: Step a Headless ECS World

Use `Headless = true` in `WindowConfig` when writing deterministic simulations, tests, or RL rollouts:

```csharp
using Glacier.Desktop.Windowing;
using Glacier.Game.Core;
using Glacier.Game.Physics;

using var engine = new GameEngine(new WindowConfig
{
    Width = 800,
    Height = 600,
    FixedTimeStepHz = 60,
    Headless = true
});

for (int i = 0; i < 1_000; i++)
{
    engine.World.CreateEntity(
        new Position2D(50f + (i % 50) * 12f, 50f + (i / 50) * 12f),
        new Velocity2D(30f, -20f));
}

engine.AddSystem(new SimdPhysicsSystem(0f, 800f, 0f, 600f, restitution: 0.95f));

for (int frame = 0; frame < 120; frame++)
    engine.Step(1f / 60f);
```

## Step 4: Next Stops

- Read [`docs/manual.md`](../manual.md) for `Query<T1, ...>()`, `CollisionSystem`, `SpriteBatch`, `AudioManager`, and `PolarisExtensions` / `TensorExtensions`.
- Read [`docs/architecture.md`](../architecture.md) for 64-byte aligned archetype layouts and spatial grid broadphase hashing.
