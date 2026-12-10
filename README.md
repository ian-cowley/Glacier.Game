![Glacier.Game](assets/banner.jpg)

# Glacier.Game

[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)](https://dotnet.microsoft.com/)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)

**AOT-compatible 2D game, physics, and simulation engine for .NET 10+ with archetype ECS, AVX-512 SIMD kernels, spatial hash collision, and direct GPU/tensor interop.**

*Part of **[Glacier Software](https://github.com/ian-cowley/Glacier.Game)** (`v1.2.1` | Zero-Allocation SoA ECS | `Glacier.Desktop` + `Glacier.Graphics` HAL)*

## Overview

`Glacier.Game` combines an archetype Structure-of-Arrays (SoA) Entity Component System with explicit AVX-512/AVX2 physics and AABB collision kernels, sub-3 ms audio mixing and windowing from `Glacier.Desktop`, and direct render presentation through `Glacier.Graphics`. Simulation state moves directly between `World` archetypes, `Glacier.Polaris` DataFrames, `Glacier.Tensor` arrays, and `Glacier.Gpu` buffers without serialization layers.

### Key Capabilities

- **64-Byte Aligned Archetype ECS**: `World` and `ArchetypeTable` group entities by component signature into contiguous, 64-byte aligned unmanaged arrays with `ObjectDisposedException` guards and zero-allocation `Query<T1, ...>()` chunk iteration.
- **SIMD Physics & Collision Kernels**: `PhysicsKernels.IntegrateEuler` and `SimdPhysicsSystem` integrate position, velocity, and boundary bounce across contiguous component arrays, while `CollisionSystem` pairs `SpatialGrid2D` broadphase hashing with `CollisionKernels.CheckCollisionsAvx512`.
- **Native Windowing, Input & Audio**: `GameEngine` wires `Glacier.Desktop` windows, swapchains, input state (`Input`, `MousePosition`, `IsLeftMouseDown`, `IsRightMouseDown`, `KeyDown`), and 48 kHz stereo `AudioManager` mixing with `Glacier.Graphics` sprite batching (`SpriteBatch`).
- **Telemetry & RL Interop**: `PolarisExtensions` exports/imports `[EntityId, X, Y, Vx, Vy]` state to/from `DataFrame`, and `TensorExtensions` exposes `[N, 4]` observation tensors and `[N, 2]` action tensors backed by `Glacier.Tensor` and `Glacier.Gpu` (`GpuGameBridge`).

## Visual Showcase

| Particle Vortex Stress Simulation | Spatial Hash Broadphase & SIMD Narrowphase |
| :---: | :---: |
| ![Particle Vortex Demo](docs/images/demo_particle_vortex.png) | ![Spatial Collision Demo](docs/images/demo_spatial_collision.png) |

## Quick Start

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

For headless stepping or automated tests, construct `GameEngine` with `Headless = true` in `WindowConfig` and advance frames with `engine.Step(1f / 60f)`.

## Measured Performance

Measured on Windows 11 (`AMD Ryzen AI 9 HX 370`, `.NET 10.0.15` Release x64) via `Glacier.Game.Benchmarks --standalone`:

| Workload | Entities / Targets | Time / Step | Throughput |
| :--- | :---: | :---: | :---: |
| AVX-512 Euler Integration (`PhysicsKernels.IntegrateEuler`) | 250,000 | `0.0545 ms` | `4,590.31M entities/s` |
| 64-Byte Aligned ECS Archetype Physics (`SimdPhysicsSystem`) | 250,000 | `0.0768 ms` | `3,254.10M entities/s` |
| ECS SoA Multi-Archetype `Query` Traversal | 250,000 | `0.1571 ms` | `1,591.46M entities/s` |
| AVX-512 16-Wide AABB Collision (`CollisionKernels.CheckCollisionsAvx512`) | 100,000 | `0.0123 ms` | `8,153.15M targets/s` |

See [docs/benchmarks.md](docs/benchmarks.md) for the exact command and full output.

## Building & Testing

```bash
dotnet build Glacier.Game.slnx -c Release
dotnet test Glacier.Game.slnx -c Release
dotnet run --project benchmarks/Glacier.Game.Benchmarks/Glacier.Game.Benchmarks.csproj -c Release -- --standalone
```

The Release test suite verifies 83 tests across ECS archetypes, SIMD physics, spatial collision, Polaris/Tensor interop, headless `GameEngine` lifecycle, and post-dispose guards.

## Documentation

- [User Manual](docs/manual.md) — `GameEngine`, ECS queries, physics/collision setup, input/audio, and Polaris/Tensor interop.
- [Architecture](docs/architecture.md) — Archetype memory layout, spatial grid broadphase, SIMD kernels, and HAL wiring.
- [Benchmarks](docs/benchmarks.md) — Reproducible Release benchmark methodology and hardware measurements.
- [Changelog](CHANGELOG.md) — Release history.

## Credits & License

Developed by Ian Cowley, Antigravity (Google DeepMind) and Claude.

Licensed under the [MIT License](LICENSE).
