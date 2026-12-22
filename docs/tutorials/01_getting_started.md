# Tutorial: Getting Started with Glacier.Game

This tutorial walks through building `Glacier.Game` (`v2.1.0` with `Glacier.Desktop 2.0.0`, `Glacier.Gpu 2.1.0`, `Glacier.Graphics 2.1.0`, and `Glacier.Tensor 2.1.0`), running the particle/collision sample in headless or interactive mode, and stepping an ECS physics simulation.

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

- Read [Tutorial 02: Glacier.Game v2.1.0 Deep Dive](02_v2_deep_dive.md) for parallel ECS DAG scheduling, `DynamicBvh2D`/`XpbdSolver2D` physics, `GpuSpriteRenderer`, lock-free `AudioMixer`, and `GpuGameBridge` VRAM / Shared-UMA RL pipelines.
- Read [`docs/manual.md`](../manual.md) for `SystemScheduler`, `EntityCommandBuffer`, `DynamicBvh2D`/`3D`, `XpbdSolver2D`/`3D`, `GpuSpriteRenderer`, `AudioMixer`, and `PolarisExtensions` / `TensorExtensions` / `GpuGameBridge`.
- Read [`docs/architecture.md`](../architecture.md) for 64-byte aligned 256-bit archetype layouts, spatial grid broadphase hashing, and GPU compute/render pipelines.
- Read [`docs/benchmarks.md`](../benchmarks.md) for `v2.1.0` Release measurements across AVX-512, CUDA, HIP, Vulkan, and Apple Silicon Metal 4.
