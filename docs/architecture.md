# Glacier.Game Architecture

`Glacier.Game` (`v2.1.0`) is structured around data-oriented SoA storage so that parallel ECS scheduling, broadphase/BVH collision, XPBD/CCD physics, GPU-driven sprite rendering, and tensor/compute interop read contiguous unmanaged memory blocks with minimal cache misses or GC pressure. It integrates `Glacier.Desktop 2.0.0`, `Glacier.Gpu 2.1.0`, `Glacier.Graphics 2.1.0`, `Glacier.Tensor 2.1.0`, and `Glacier.Polaris`.

## Module Map

```text
Glacier.Game
├── Core/         GameEngine loop, WindowConfig, GameTime, InputState
├── Ecs/          World, ArchetypeTable (256-bit ComponentMask, ChangeTicks), SystemScheduler (DAG), EntityCommandBuffer, Query<T1..T6>, TransformHierarchySystem
├── Physics/      2D/3D components, PhysicsKernels (AVX-512/AVX2/NEON), ContinuousCollision2D, XpbdSolver2D/3D
├── Collision/    SpatialGrid2D, DynamicBvh2D/3D (SAH/AVL + ray/shapecasts), CollisionKernels, CollisionSystem
├── Audio/        WavDecoder, AudioManager, AudioMixer (SIMD voices), SpatialAudioSystem (2D/3D Doppler)
├── Animation/    SpriteSheetAtlas, SpriteAnimatorSystem, AnimationCurve*, Skeleton2D/3D
├── Tilemap/      TilemapChunk (greedy collider merging & instanced sprite emission)
├── Assets/       AssetServer (generational handles, PNG/JPEG/WAV, debounced hot-reload)
├── Rendering/    GpuSpriteRenderer (D3D12 DXIL & Vulkan SPIR-V over IGpuSwapchain), GlacierGraphicsGameRenderer (UV fallback), SpriteBatch, Texture2D, Mesh3D
├── Kernels/      CUDA PTX, ROCm/HIP COv5 HSACO, DXIL, and SPIR-V shader/compute blobs
└── Interop/      PolarisExtensions (DataFrame), TensorExtensions (host & DeviceResidentTensor), GpuGameBridge, MetalGameBackend
```

## 1. Parallel Archetype SoA ECS (`World`, `ArchetypeTable`, `SystemScheduler`)

Entities sharing the same sorted `ComponentId` set belong to one `ArchetypeTable` (256-bit `ComponentMask` `W0..W3`). Each component column is stored in a 64-byte aligned buffer (`NativeMemory.AlignedAlloc`), enabling direct `Vector512<float>` and `Vector256<float>` loads across contiguous fields such as `Position2D` and `Velocity2D`:

- **Direct Multi-Component Spawn & Builders**: `World.CreateEntity<T1, ...>(...)` and `EntityBuilder` place entities directly into the target archetype without transitional copies.
- **Chunk Iteration & Filters**: `World.Query<T1..T6>()` and `CachedQuery<T1, T2>` yield typed `Span<T>` slices with `.With<T>()`, `.Without<T>()`, and `.ChangedSince<T>(uint)` column change-detection without boxing or reflection.
- **DAG Scheduling & Structural Buffers**: `SystemScheduler` executes `IScheduledSystem` stages in parallel across disjoint component accesses; `EntityCommandBuffer` records deferred spawns/destroys/adds cleanly without heap churn; `TransformHierarchySystem` propagates parent-child transforms.
- **Deterministic Cleanup**: `ArchetypeTable.Dispose()` and `World.Dispose()` release native buffers and guard subsequent accesses with `ObjectDisposedException`.

## 2. Physics, BVH & Collision Pipeline

- **Vectorized Euler & XPBD/CCD Solvers**: `SimdPhysicsSystem` and `PhysicsKernels.IntegrateEuler` run AVX-512/AVX2 updates (`8,814.52M entities/sec` at `250k` entities); `ContinuousCollision2D` computes swept TOI; `XpbdSolver2D` and `XpbdSolver3D` solve compliance-based contacts and `DistanceJoint2D` constraints across `Transform3D`, `RigidBody3D`, and `SphereCollider3D`.
- **Spatial Hash & Dynamic BVH**: `CollisionSystem` pairs `SpatialGrid2D` stamped deduplication with `CollisionKernels.CheckCollisionsAvx512` (`8,308.48M targets/sec`), while `DynamicBvh2D` and `DynamicBvh3D` provide flat-array SAH trees for `QueryAabb`, `Raycast2D`/`3D` (`6.496 us/ray`), and `ShapeCastCircle2D`.

## 3. Windowing, GPU Rendering, Audio & Assets (`Glacier.Desktop` + `Glacier.Graphics 2.1.0`)

- **Presentation**: `GameEngine` delegates OS window creation (`GlacierGameWindowFactory`), event polling, input, swapchains, and 48 kHz audio to `Glacier.Desktop 2.0.0`. `GpuSpriteRenderer` draws instanced sprites directly onto `Glacier.Desktop.IGpuSwapchain` (Direct3D 12 DXIL and Vulkan 1.2 SPIR-V), while `GlacierGraphicsGameRenderer` and `SpriteBatch` provide `Glacier.Graphics 2.1.0` CPU scanline UV sampling and headless stepping (`WindowConfig.Headless = true`).
- **Audio, Animation, Tilemaps & Assets**: `WavDecoder`, SIMD `AudioMixer` (`545x` real-time for 32 voices), and `SpatialAudioSystem` handle audio; `SpriteSheetAtlas`, `SpriteAnimatorSystem`, and `Skeleton2D`/`Skeleton3D` drive animation; `TilemapChunk` merges tile colliders; `AssetServer` manages generational handles and debounced hot-reload.

## 4. Ecosystem Interop (`Glacier.Polaris`, `Glacier.Tensor 2.1.0`, `Glacier.Gpu 2.1.0`)

- **`PolarisExtensions`**: Zero-boxing chunk-sequential extraction/ingestion between `World` entities and `Glacier.Polaris.DataFrame` (`EntityId`, `X`, `Y`, `Vx`, `Vy`).
- **`TensorExtensions`, `GpuGameBridge` & `MetalGameBackend`**: Packs entity observations into `[N, 4]` `Tensor<float>` (`Glacier.Tensor 2.1.0`) or `DeviceResidentTensor<float>` buffers and applies `[N, 2]` actions back into `Velocity2D`. `GpuGameBridge` dispatches `Auto`, `CpuSimd`, `Cuda`, `Hip`, `Vulkan`, and `Metal` kernels over `Glacier.Gpu 2.1.0` (CUDA PTX, ROCm/HIP COv5 HSACO Warp32/64, Vulkan SPIR-V, and Apple Silicon Metal 4 MSL over zero-copy `MTLResourceStorageModeShared` UMA).
