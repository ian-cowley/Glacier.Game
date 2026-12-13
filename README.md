![Glacier.Game Banner](assets/banner.jpg)

# Glacier.Game

[![NuGet CI](https://github.com/ian-cowley/Glacier.Game/actions/workflows/publish-nuget.yml/badge.svg)](https://github.com/ian-cowley/Glacier.Game/actions/workflows/publish-nuget.yml)
[![NuGet Version](https://img.shields.io/nuget/v/Glacier.Game.svg)](https://www.nuget.org/packages/Glacier.Game/)
[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)](https://dotnet.microsoft.com/)
[![Native AOT](https://img.shields.io/badge/Native%20AOT-Ready-brightgreen.svg)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)
[![Glacier Ecosystem](https://img.shields.io/badge/Glacier-Ecosystem-0891b2.svg)](https://github.com/ian-cowley/Glacier.Ecosystem)

`Glacier.Game` is a Native AOT-compatible 2D game, physics, and simulation engine for `.NET 10+`. It pairs a 64-byte aligned Structure-of-Arrays (SoA) Entity Component System with AVX-512/AVX2 physics and spatial hash collision kernels, using `Glacier.Desktop` for windowing/audio and `Glacier.Graphics` for sprite rendering.

Simulation state stays in contiguous unmanaged buffers, moving directly between `World` archetypes, `Glacier.Polaris` DataFrames, `Glacier.Tensor` observation/action arrays, and `Glacier.Gpu` compute buffers without serialization overhead.

![Glacier.Game Overview](assets/overview.jpg)

| Particle Vortex Stress Simulation | Spatial Hash Broadphase & SIMD Narrowphase |
| :---: | :---: |
| ![Particle Vortex Demo](docs/images/demo_particle_vortex.png) | ![Spatial Collision Demo](docs/images/demo_spatial_collision.png) |

## Quick Start

```powershell
dotnet add package Glacier.Game
```

```csharp
using Glacier.Desktop.Windowing;
using Glacier.Game.Core;
using Glacier.Game.Physics;

using var engine = new GameEngine(new WindowConfig
{
    Title = "Glacier.Game Simulation",
    Width = 1280,
    Height = 720,
    FixedTimeStepHz = 60
});

for (int i = 0; i < 10_000; i++)
{
    engine.World.CreateEntity(
        new Position2D(100f + (i % 100) * 8f, 100f + (i / 100) * 5f),
        new Velocity2D(40f, -25f));
}

engine.AddSystem(new SimdPhysicsSystem(0f, 1280f, 0f, 720f, restitution: 0.95f));
engine.Run();
```

Set `Headless = true` in `WindowConfig` and call `engine.Step(1f / 60f)` for CI tests or batch RL rollouts.

## Key Capabilities

| Area | Core Types | Engineering Edge |
| :--- | :--- | :--- |
| **Archetype SoA ECS** | `World`, `ArchetypeTable`, `Query<T1, ...>()` | 64-byte aligned unmanaged component chunks with `ObjectDisposedException` guards |
| **SIMD Physics & Collision** | `PhysicsKernels`, `SimdPhysicsSystem`, `SpatialGrid2D`, `CollisionKernels` | 16-wide AVX-512 Euler integration and AABB narrowphase checks |
| **Windowing, Input & Audio** | `GameEngine`, `SpriteBatch`, `AudioManager` | Fixed-timestep loop wired to `Glacier.Desktop` windows and 48 kHz audio mixing |
| **Data & RL Interop** | `PolarisExtensions`, `TensorExtensions`, `GpuGameBridge` | Zero-copy `[N, 4]` observation and `[N, 2]` action tensors over `Glacier.Tensor` / `Glacier.Gpu` |

## Benchmarks

Measured on Windows 11 (`AMD Ryzen AI 9 HX 370`, `.NET 10.0.15` Release x64) via `Glacier.Game.Benchmarks --standalone`:

| Workload | Entities / Targets | Time / Step | Throughput |
| :--- | :---: | :---: | :---: |
| AVX-512 Euler Integration (`PhysicsKernels.IntegrateEuler`) | 250,000 | `0.0545 ms` | `4,590.31M entities/s` |
| 64-Byte Aligned ECS Physics (`SimdPhysicsSystem`) | 250,000 | `0.0768 ms` | `3,254.10M entities/s` |
| ECS SoA Multi-Archetype `Query` Traversal | 250,000 | `0.1571 ms` | `1,591.46M entities/s` |
| AVX-512 16-Wide AABB Collision (`CheckCollisionsAvx512`) | 100,000 | `0.0123 ms` | `8,153.15M targets/s` |

## Go Deeper

- [Tutorial 01: Getting Started](docs/tutorials/01_getting_started.md) — run the headless/interactive sample and step your first ECS world
- [User Manual](docs/manual.md) — `GameEngine`, ECS queries, physics/collision setup, input/audio, and Polaris/Tensor interop
- [Architecture](docs/architecture.md) — archetype memory layout, spatial grid broadphase, SIMD kernels, and HAL wiring
- [Benchmarks](docs/benchmarks.md) and [Changelog](CHANGELOG.md) — full measurements (`83` passing tests) and release history
- [Sample Simulation](samples/Glacier.Game.Sample/Program.cs) — runnable interactive and `--headless` particle/collision demo

## Part of the Glacier Ecosystem

`Glacier.Game` connects real-time simulation loops directly to the compute and UI layers of the [Glacier Ecosystem](https://github.com/ian-cowley/Glacier.Ecosystem):

- [Glacier.Desktop](https://github.com/ian-cowley/Glacier.Desktop) — native windowing, swapchains, input polling, and 48 kHz audio HAL
- [Glacier.Graphics](https://github.com/ian-cowley/Glacier.Graphics) — software/GPU sprite rasterization and font rendering
- [Glacier.Tensor](https://github.com/ian-cowley/Glacier.Tensor) — exports simulation states directly into tensor buffers for RL training
- [Glacier.Polaris](https://github.com/ian-cowley/Glacier.Polaris) — imports and exports entity trajectories as columnar DataFrames

## Credits & Support

Created by **Ian Cowley** — **[Glacier Software](https://glaciersoftware.dev/)** · MIT License ([LICENSE](LICENSE))  
Developed with Antigravity (Google DeepMind) and Claude.

- **Website & Docs:** [glaciersoftware.dev](https://glaciersoftware.dev/)
- **All Repositories:** [github.com/ian-cowley](https://github.com/ian-cowley)
- **GitHub Sponsors:** [github.com/sponsors/ian-cowley](https://github.com/sponsors/ian-cowley)
- **Buy Me a Coffee:** [buymeacoffee.com/glaciersoftware](https://buymeacoffee.com/glaciersoftware)
