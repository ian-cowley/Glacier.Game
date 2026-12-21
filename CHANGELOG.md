# Changelog

All notable changes to `Glacier.Game` are documented in this file.

## [2.1.0] - 2026-12-21

- **Apple Silicon Metal 4 Backend:** Added `MetalGameBackend.cs` with MSL particle physics kernels (`simulate_particles_2d`, `simulate_particles_bounded_2d`), wired into `GpuGameBridge.cs`, with `MetalGameBackendTests.cs`.
- **NuGet Dependency Bumps:** `Glacier.Gpu` `2.0.0 -> 2.1.0`, `Glacier.Graphics` `2.0.0 -> 2.1.0`, `Glacier.Polaris` `1.2.7 -> 1.2.11`, `Glacier.Tensor` `2.0.0 -> 2.1.0`.
- **Verified Apple M6 Benchmarks** (`MTLGPUFamilyApple11`, `macOS 27.3.0`, `.NET 10.0.16`, Release, `N=262144`, `DOTNET_GCHeapHardLimit=0x200000000`):
  - `simulate_particles_2d_resident` (zero-copy resident `MTLBuffer`): `1,736.6 M particles/s` (median `0.1510 ms`).
  - `simulate_particles_2d_span` (includes span copy into/out of UMA): `599.46 M particles/s` (median `0.4373 ms`).
  - `simulate_particles_bounded_2d` (includes span copy into/out of UMA): `608.29 M particles/s` (median `0.4309 ms`).

## [2.0.1]

- Updated upstream `Glacier.Gpu`, `Glacier.Graphics`, and `Glacier.Tensor` NuGet dependencies to `2.0.0`.
- Refreshed `docs/architecture.md`, `docs/manual.md`, and `docs/tutorials/01_getting_started.md` for `v2.0` parallel ECS scheduling, BVH/CCD/XPBD physics, `GpuSpriteRenderer`, spatial audio, and `2.0.0` dependencies.

## [2.0.0]

- **Parallel ECS Engine**: Expanded `ComponentMask` to 256 bits (`W0..W3`), added `SystemScheduler` multi-stage parallel DAG execution (`IScheduledSystem`, `SystemStage`), unmanaged zero-alloc `EntityCommandBuffer`, arity-5/6 queries, `.With<T>()` / `.Without<T>()` / `.ChangedSince<T>(uint)` column change-detection, single-placement `EntityBuilder`, `CachedQuery<T1, T2>`, `TransformHierarchySystem`, and post-dispose `World` / `SpatialGrid2D` guards.
- **BVH, CCD, & XPBD Physics (2D + 3D)**: Added unmanaged flat-array SAH `DynamicBvh2D` and `DynamicBvh3D` (`QueryAabb`, `Raycast2D`/`3D`, `ShapeCastCircle2D`), swept-TOI `ContinuousCollision2D`, compliance-based `XpbdSolver2D` & `XpbdSolver3D`, `Transform3D`/`LocalToWorld3D`/`Parent`/`Velocity3D`/`AABB3D`/`SphereCollider3D`/`RigidBody3D`, `CollisionFilter`, `ContactManifold2D`, and `DistanceJoint2D`.
- **GPU-Driven Instanced Rendering & CPU UV Sampling**: Added `GpuSpriteRenderer` targeting `Glacier.Desktop.IGpuSwapchain` with embedded Direct3D 12 (DXIL) and Vulkan 1.2 (SPIR-V) instanced sprite pipelines, `Texture2D` (PNG/JPEG/nearest/bilinear), upgraded `SpriteBatch`, CPU scanline UV sampling in `GlacierGraphicsGameRenderer`, and `Mesh3D` PBR transform data.
- **Real GPU Compute & ML Bridges**: Upgraded `GpuGameBridge` (`Auto`, `CpuSimd`, `Cuda`, `Hip`, `Vulkan`) over `Glacier.Gpu` with compiled NVIDIA CUDA PTX, AMD ROCm/HIP COv5 HSACO (dual-wave Warp32/64), and Vulkan SPIR-V compute kernels, zero-allocation `TensorExtensions` + `DeviceResidentTensor<float>` CUDA VRAM pack/apply, and zero-boxing chunk-sequential `PolarisExtensions`.
- **Audio, Animation, Tilemaps, & Hot-Reload**: Added pure C# `WavDecoder`, SIMD `AudioMixer`, 2D/3D `SpatialAudioSystem` (attenuation, stereo pan, Doppler), `SpriteSheetAtlas` + `SpriteAnimatorSystem`, `Skeleton3D`/`2D` pose evaluation, greedy-merged `TilemapChunk`, and debounced `AssetServer` hot-reloading.
- **Native AOT Analyzer Enforcement**: Enabled `EnableTrimAnalyzer` and `EnableAotAnalyzer` with zero warnings across `Glacier.Game.slnx` and verified Native AOT `win-x64` publishing.

## [1.2.3]

- Aligned `Glacier.Desktop` (`1.2.5`) and `Glacier.Tensor` (`1.2.0`) package dependencies.

## [1.2.2]

- Aligned `Glacier.Desktop` (`1.2.4`), `Glacier.Gpu` (`1.3.0`), `Glacier.Polaris` (`1.2.7`), and `Glacier.Tensor` (`1.1.4`) package dependencies.

## [1.2.1]

- Added post-dispose `ObjectDisposedException` guards on `ArchetypeTable` methods and corresponding unit tests.
- Extended `Glacier.Game.Benchmarks --standalone` with `CollisionKernels.CheckCollisionsAvx512` throughput verification.
- Standardized repository documentation (`README.md`, `docs/manual.md`, `docs/architecture.md`, `docs/benchmarks.md`) to reflect `Glacier.Desktop` HAL wiring and verified Release benchmarks.

## [1.2.0]

- Adopted `Glacier.Desktop` for windowing, input, swapchain presentation, and audio device abstraction.
- Added `PolarisExtensions` (`ExportToDataFrame` / `ImportFromDataFrame`), `TensorExtensions` (`ToObservationTensor` / `ApplyActionTensor`), and `GpuGameBridge` interop.

## [1.1.0]

- Added `CollisionSystem` with `SpatialGrid2D` broadphase hashing, stamped neighbor deduplication, and `CollisionKernels.CheckCollisionsAvx512`.
- Added `PhysicsKernels` and `SimdPhysicsSystem` with 64-byte aligned `ArchetypeTable` storage.
