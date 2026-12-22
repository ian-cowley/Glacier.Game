![Glacier.Game Banner](assets/banner.jpg)

# Glacier.Game

[![NuGet CI](https://github.com/ian-cowley/Glacier.Game/actions/workflows/publish-nuget.yml/badge.svg)](https://github.com/ian-cowley/Glacier.Game/actions/workflows/publish-nuget.yml)
[![NuGet Version](https://img.shields.io/nuget/v/Glacier.Game.svg)](https://www.nuget.org/packages/Glacier.Game/)
[![License: MIT](https://img.shields.io/badge/License-MIT-0891b2.svg)](LICENSE)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512bd4.svg)](https://dotnet.microsoft.com/)
[![Native AOT](https://img.shields.io/badge/Native%20AOT-Ready-brightgreen.svg)](https://learn.microsoft.com/dotnet/core/deploying/native-aot/)
[![Website](https://img.shields.io/badge/Website-glaciersoftware.dev-06b6d4.svg)](https://glaciersoftware.dev/)
[![Glacier Ecosystem](https://img.shields.io/badge/Glacier-Ecosystem-0891b2.svg)](https://github.com/ian-cowley/Glacier.Ecosystem)

`Glacier.Game` (`v2.1.0`) is a Native AOT-compatible 2D/3D game, physics, and simulation engine for `.NET 10+`. It pairs a 64-byte aligned Structure-of-Arrays (SoA) Entity Component System (`256`-component masks, parallel DAG scheduler, change-detection, unmanaged `EntityCommandBuffer`) with AVX-512/AVX2/NEON physics, SAH `DynamicBvh2D`/`3D` raycasts/shapecasts, swept CCD + XPBD constraint solvers, GPU-driven Direct3D 12 (DXIL) & Vulkan (SPIR-V) instanced sprite rendering, SIMD spatial audio, sprite/skeletal animation, greedy-merged tilemaps, asset hot-reloading, and native CUDA / ROCm HIP / Vulkan / Apple Metal 4 (`Apple11`) RL compute bridges.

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
| **Parallel Archetype ECS** | `World`, `SystemScheduler`, `EntityCommandBuffer`, `Query<T1..T6>`, `CachedQuery<T1, T2>` | `256`-component masks, lock-free DAG waves (`0 B` steady-state), `.Without<T>()`, `.ChangedSince<T>()`, single-table `BuildEntity()` |
| **SIMD + XPBD + BVH Physics** | `PhysicsKernels`, `CollisionKernels`, `DynamicBvh2D`/`3D`, `ContinuousCollision2D`, `XpbdSolver2D`/`3D` | Aligned AVX-512/AVX2/NEON integration, SAH BVH raycasts/shapecasts, swept-TOI anti-tunneling, compliance-based 2D/3D constraints |
| **Direct3D 12 & Vulkan Rendering** | `GpuSpriteRenderer`, `SpriteBatch`, `Texture2D`, `GlacierGraphicsGameRenderer`, `Mesh3D` | Native D3D12 (DXIL) & Vulkan (SPIR-V) instanced sprite pipelines over `Glacier.Desktop.IGpuSwapchain` + CPU UV raster fallback |
| **Audio, Animation, Tilemaps, Assets** | `AudioMixer`, `SpatialAudioSystem`, `WavDecoder`, `SpriteAnimatorSystem`, `Skeleton3D`, `TilemapChunk`, `AssetServer` | Real-time 32+ voice SIMD mixer, 2D/3D spatial attenuation/Doppler, greedy-merged tilemap colliders, debounced hot-reload |
| **GPU Compute & ML Interop** | `GpuGameBridge`, `MetalGameBackend`, `TensorExtensions`, `PolarisExtensions` | Native NVIDIA CUDA PTX, AMD ROCm/HIP COv5 HSACO, Vulkan SPIR-V, Apple Metal 4 zero-copy `MTLBuffer` UMA, `DeviceResidentTensor<float>`, zero-boxing `DataFrame` |

## Benchmarks (`v2.1.0`)

Measured on Windows 11 (`AMD Ryzen AI 9 HX 370`, `NVIDIA GeForce RTX 4060 Laptop GPU`, `AMD Radeon 890M Graphics`, `.NET 10.0.16` Release x64) via `Glacier.Game.Benchmarks --standalone` and macOS 27.3 (`Apple M6` 12C ARM64, Metal 4 `Apple11`, `32 GiB` UMA):

| Workload | Entities / Targets | Time / Step | Throughput |
| :--- | :---: | :---: | :---: |
| AVX-512 Euler Integration (`PhysicsKernels.IntegrateEuler`) | 250,000 | `0.0284 ms` | `8,814.52M entities/s` |
| 64-Byte Aligned ECS Physics (`SimdPhysicsSystem`) | 250,000 | `0.0660 ms` | `3,789.91M entities/s` |
| ECS SoA Multi-Archetype `Query` Traversal | 250,000 | `0.3167 ms` | `789.46M entities/s` |
| AVX-512 16-Wide AABB Collision (`CheckCollisionsAvx512`) | 100,000 | `0.0120 ms` | `8,308.48M targets/s` |
| `DynamicBvh2D` SAH Raycasts | 10,000 bodies | `6.496 us/ray` | `153.9k rays/s` |
| `AudioMixer` 32-Voice Stereo SIMD Mix (48 kHz) | 512 frames | `0.0196 ms/buf` | `545x` real-time |
| `GpuGameBridge` Particle Step (Apple M6 Metal 4, zero-copy resident `MTLBuffer`) | 262,144 | **`0.158 ms`** | **`1,655.47M particles/s`** |
| `GpuGameBridge` Particle Step (Apple M6 Metal 4, 2D / bounded span copy) | 262,144 | `0.590 / 0.573 ms` | `444.61 / 457.89M particles/s` |
| `GpuGameBridge` Particle Step (CUDA RTX 4060, w/ PCIe round-trip) | 100,000 | `0.820 ms` | `122.02M particles/s` |
| `GpuGameBridge` Particle Step (ROCm/HIP Radeon 890M COv5) | 100,000 | `16.482 ms` | `6.07M particles/s` |
| `GpuGameBridge` Particle Step (Vulkan SPIR-V) | 100,000 | `42.040 ms` | `2.38M particles/s` |

## Go Deeper

- [Tutorial 01: Getting Started](docs/tutorials/01_getting_started.md) — run the headless/interactive sample and step your first ECS world
- [User Manual](docs/manual.md) — `GameEngine`, ECS queries, physics/collision setup, input/audio, and Polaris/Tensor interop
- [Architecture](docs/architecture.md) — archetype memory layout, spatial grid broadphase, SIMD kernels, and HAL wiring
- [Benchmarks](docs/benchmarks.md) and [Changelog](CHANGELOG.md) — full measurements (`102` passing tests) and release history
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
