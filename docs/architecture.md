# Glacier.Game Architecture

`Glacier.Game` is structured around data-oriented SoA storage so that every system—physics integration, broadphase collision, rendering, and tensor export—reads contiguous unmanaged memory blocks with minimal cache misses or GC pressure.

## Module Map

```text
Glacier.Game
├── Core/         GameEngine loop, WindowConfig, GameTime, InputState
├── Ecs/          World, ArchetypeTable (256-bit masks, ChangeTicks), SystemScheduler (DAG), EntityCommandBuffer, Query<T1..T6>, TransformHierarchySystem
├── Physics/      2D/3D components, PhysicsKernels (AVX-512/AVX2/NEON), ContinuousCollision2D, XpbdSolver2D/3D
├── Collision/    SpatialGrid2D, DynamicBvh2D/3D (SAH/AVL + ray/shapecasts), CollisionKernels, CollisionSystem
├── Audio/        WavDecoder, AudioManager, AudioMixer (SIMD voices), SpatialAudioSystem (2D/3D Doppler)
├── Animation/    SpriteSheetAtlas, SpriteAnimatorSystem, AnimationCurve*, Skeleton2D/3D
├── Tilemap/      TilemapChunk (greedy collider merging & instanced sprite emission)
├── Assets/       AssetServer (generational handles, PNG/JPEG/WAV, debounced hot-reload)
├── Rendering/    GpuSpriteRenderer (D3D12 DXIL & Vulkan SPIR-V), GlacierGraphicsGameRenderer (UV fallback), SpriteBatch, Texture2D, Mesh3D
├── Kernels/      CUDA PTX, ROCm/HIP COv5 HSACO, DXIL, and SPIR-V shader/compute blobs
└── Interop/      PolarisExtensions (DataFrame), TensorExtensions (host & CUDA DeviceResidentTensor), GpuGameBridge
```

## 1. Archetype SoA Storage (`World` & `ArchetypeTable`)

Entities sharing the same sorted `ComponentId` set belong to one `ArchetypeTable`. Each component column is stored in a dedicated 64-byte aligned buffer (`NativeMemory.AlignedAlloc`), enabling direct `Vector512<float>` and `Vector256<float>` loads across contiguous fields such as `Position2D` and `Velocity2D`.

- **Direct Multi-Component Spawn**: `World.CreateEntity<T1, T2>(...)` through `<T1, T2, T3, T4>` resolves the target archetype signature in one lookup and appends directly to its columns.
- **Chunk Iteration**: `World.Query<T1, ...>()` walks matching archetypes and yields typed `Span<T>` slices for each column without boxing or reflection.
- **Deterministic Cleanup**: `ArchetypeTable.Dispose()` releases native buffers and guards subsequent accesses with `ObjectDisposedException`.

## 2. Physics & Collision Pipeline

### `SimdPhysicsSystem` & `PhysicsKernels`

`SimdPhysicsSystem` iterates over matching archetypes containing `(Position2D, Velocity2D)` and executes vectorized position/velocity updates plus world-bounds restitution. Standalone hot paths can invoke `PhysicsKernels.IntegrateEuler(...)` directly over raw `float` spans.

### `CollisionSystem` (`SpatialGrid2D` + `CollisionKernels`)

`CollisionSystem` avoids quadratic $O(N^2)$ pair scans through a three-stage pass:

1. **Grid Population**: World-space bounds (`Position2D + AABB2D`) are hashed into `SpatialGrid2D` buckets (`cellSize` / `cellCount` / `maxEntities` configurable).
2. **Stamped Deduplication**: Neighboring cells are queried with a per-entity stamp array to inspect each candidate pair at most once.
3. **Narrowphase Check**: Candidate overlaps run through SIMD AABB checks (`AABB2D.Overlaps` / `CollisionKernels.CheckCollisionsAvx512` for batched target arrays).

## 3. Windowing, Input & Rendering (`Glacier.Desktop` + `Glacier.Graphics`)

`GameEngine` delegates OS window creation (`GlacierGameWindowFactory`), event polling, mouse/keyboard input translation, swapchain presentation (`SwapchainDescription`), and 48 kHz audio output (`AudioFactory`) to `Glacier.Desktop`, while 2D batch drawing is handled by `SpriteBatch` over `Glacier.Graphics`. Running with `WindowConfig.Headless = true` uses a headless window handle and allows deterministic stepping via `GameEngine.Step(dt)` without an interactive display.

## 4. Ecosystem Interop

- **`PolarisExtensions`**: Zero-copy-friendly column extraction/ingestion between `World` entities and `Glacier.Polaris.DataFrame` (`EntityId`, `X`, `Y`, `Vx`, `Vy`).
- **`TensorExtensions` & `GpuGameBridge`**: Packs entity observations into `[N, 4]` `Tensor<float>` batches and scatters `[N, 2]` action deltas back into `Velocity2D` components for batched policy evaluation or `Glacier.Gpu` acceleration.
