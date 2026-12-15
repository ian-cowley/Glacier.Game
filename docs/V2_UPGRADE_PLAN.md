# Glacier.Game v2.0.0 Upgrade Blueprint

**Target Repository:** `Glacier.Game` (`v1.2.4` -> `v2.0.0`)  
**Target Runtime:** `.NET 10+` (`net10.0`, `IsAotCompatible=true`, `TreatWarningsAsErrors=true`, `AllowUnsafeBlocks=true`)  
**Hardware Targets:** AMD Ryzen AI 9 HX 370 (Zen 5 AVX-512), NVIDIA RTX 4060 (CUDA/Vulkan/D3D12), AMD Radeon 890M (RDNA 3.5 ROCm/HIP/Vulkan/D3D12)  
**Status:** Phase 1 Research & Architecture Blueprint (No `src/` mutations performed)

---

## 1. Executive Summary

`Glacier.Game` already has a fast 2D data-oriented foundation: a 64-byte aligned unmanaged SoA ECS (`ArchetypeTable`), three-tier SIMD kinematics (`PhysicsKernels` supporting AVX-512F, AVX2/FMA, and ARM64 AdvSimd), an unmanaged spatial hash (`SpatialGrid2D`), and clean zero-third-party-native wiring to `Glacier.Desktop`, `Glacier.Graphics`, `Glacier.Polaris`, and `Glacier.Tensor`. On Zen 5 AVX-512, its standalone microbenchmarks sustain `4,590.31M entities/sec` on Euler integration (`0.0545 ms` per 250k entities) and `8,153.15M targets/sec` on 16-wide AABB tests (`docs/benchmarks.md` L24-27).

Beyond those microkernels, five structural gaps block `Glacier.Game` from 2026 production-grade 2D/3D game and RL simulation workloads:

1. **CPU-only untextured rendering with host-staging blits:** `GlacierGraphicsGameRenderer.DrawBatch` (`Rendering/GlacierGraphicsGameRenderer.cs` L62-90) silently discards `textureId` and `Vertex2D.TexCoord`, rasterizes triangles single-threaded on the CPU, and `Present()` (`L205-218`) copies the entire `LinearFramebuffer` onto `Swapchain.CurrentBackBuffer` byte-by-byte.
2. **Kinematics without dynamics or spatial queries:** `RigidBody2D`, `Acceleration2D`, and `CircleCollider2D` (`Physics/Components.cs` L39-129) are defined as components with zero systems reading them. `CollisionSystem` (`Collision/CollisionSystem.cs` L12-161) only increments `_collisionCount`—it emits no contact manifolds, resolves no impulses or XPBD constraints, performs no Continuous Collision Detection (CCD), and has no BVH or ray/shapecast API.
3. **Single-threaded ECS without change detection or deferred commands:** `World.RunSystems` (`Ecs/World.cs` L377-383) and `GameEngine.Step` (`Core/GameEngine.cs` L257-262) execute systems sequentially across two separate lists. Queries cap at 4 components, scan `_tableList` on every call, lack `Without<T>` or tick-based change detection, and lack an `EntityCommandBuffer` for safe structural mutation during iteration.
4. **No actual GPU compute path in `GpuGameBridge` or `TensorExtensions`:** `GpuGameBridge.IsGpuAccelerated` is hardcoded `false` (`Interop/GpuGameBridge.cs` L17), despite `Glacier.Game.csproj` referencing `Glacier.Gpu`. `TensorExtensions` (`Interop/TensorExtensions.cs` L21-90) performs per-entity scalar scatter/gather into newly allocated host `Tensor<float>` objects, and `PolarisExtensions.ImportFromDataFrame` (`Interop/PolarisExtensions.cs` L67-70) boxes every cell via `Convert.ToSingle(col.Get(i))`.
5. **Direct-play audio and missing engine ergonomics:** `AudioManager.PlayClip` (`Audio/AudioManager.cs` L58-86) pushes scaled clips straight to `IAudioDevice.Play` without a polyphonic mixer, 2D/3D spatial panning, attenuation, or DSP effects; `AudioSystem` (`Audio/AudioSystem.cs` L19) keys loop cooldowns by raw `entityId` instead of generational `Entity`. There is no 3D transform/mesh/PBR pipeline, sprite/skeletal animation, tilemap chunking, or asset hot-reload server.

This blueprint defines a staged **P0 / P1 / P2** upgrade to close those gaps while preserving `.NET 10` Native AOT compatibility, zero-allocation hot paths, and honest hardware capability reporting.

---

## 2. Deep Current-State Audit

### 2.1 Project Configuration & Packaging

| File | Verified State | Findings / Gaps |
| :--- | :--- | :--- |
| `src/Glacier.Game/Glacier.Game.csproj` (L1-50) | `net10.0`, `IsAotCompatible=true`, `TreatWarningsAsErrors=true`, `AllowUnsafeBlocks=true`, `TieredPGO=true`, `ServerGarbageCollection=true`. Version `1.2.4`. Conditional `ProjectReference`/`PackageReference` to `Glacier.Desktop`, `Glacier.Graphics`, `Glacier.Polaris`, `Glacier.Tensor`, `Glacier.Gpu`. | `PackageReleaseNotes` (L18) cites `Glacier.Tensor 1.3.0`, whereas `Directory.Packages.props` (L17) pins `1.4.1`; `CHANGELOG.md` ends at `1.2.3`; `docs/manual.md` L1 says `v1.2.1`. `NoWarn` suppresses `CS1591;CS8981`. |
| `Directory.Packages.props` (L1-23) | Imports parent `Directory.Packages.props`; fallback pins `BenchmarkDotNet 0.15.8`, `Glacier.Desktop 1.2.6`, `Glacier.Gpu 1.5.0`, `Glacier.Graphics 1.3.0`, `Glacier.Polaris 1.2.7`, `Glacier.Tensor 1.4.1`, `xunit 2.9.3`. | Clean central package management; ready for `Glacier.Gpu` / `Glacier.Desktop` contract consumption. |
| `tests/Glacier.Game.Tests/Glacier.Game.Tests.csproj` (L1-27) & `AssemblyInfo.cs` (L1-5) | `DisableTestParallelization = true` because `Challenger1StressTests` measures process-wide `GC.GetTotalMemory`. | 10 test classes across `EcsTests`, `PhysicsTests`, `CollisionTests`, `EngineTests`, `RenderingTests`, `InteropTests`, `GameHardeningTests`, `NativeHalAndAudioTests`, `Challenger1StressTests`, `Challenger2BoundaryTests`. Baseline documented in `docs/benchmarks.md` L54 is `83 passed, 0 failed, 0 skipped` (live verification owned by `@verifier`). |
| `benchmarks/Glacier.Game.Benchmarks/Program.cs` (L1-238) | Supports `--standalone` quick hardware timing and BenchmarkDotNet (`MemoryDiagnoser`, `DisassemblyDiagnoser`). | Covers only `IntegrateEuler`, `SimdPhysicsSystem`, `Query<Position2D, Velocity2D>`, and `CheckCollisionsAvx512`. No benchmarks for `CollisionSystem`, `SpriteBatch`, `GlacierGraphicsGameRenderer`, `TensorExtensions`, or `AudioSystem`. |
| `samples/Glacier.Game.Sample/Program.cs` (L1-639) | Interactive particle vortex (`15,000` entities) + `--headless` benchmark (`250,000` entities) + PNG snapshot generator (`demo_particle_vortex.png`, `demo_spatial_collision.png`). | Lines 136 and 142 allocate `query.Entities.ToArray()` to destroy entities because no `EntityCommandBuffer` exists; line 350 bypasses `GameEngine.Render()` and draws circles directly on `LinearFramebuffer`. |

### 2.2 Subsystem-by-Subsystem Code Audit

#### Core Engine (`src/Glacier.Game/Core/`)
- `WindowConfig.cs` (L6-16): `record` defaulting to `1280x720`, `TargetFps = 240`, `FixedTimeStepHz = 240`, `IsVsync = false`, `Headless = false`. Lacks DPI scaling policy, HDR toggle, preferred swapchain backend (`SwapchainBackend`), or multi-threading/scheduler options.
- `GameTime.cs` (L8-62): Tracks `TotalTime`, `ElapsedTime`, `DeltaTime`, `FrameCount`, and 500 ms smoothed `FramesPerSecond`. Lacks `FixedDeltaTime`, `InterpolationAlpha` (for render smoothing between fixed ticks), and `FrameTimeMs` diagnostics.
- `GameEngine.cs` (L22-399):
  - Fixed-timestep accumulator (`L280-297`) clamps `frameTime <= 0.25s`, steps `fixedDt`, calls `Render()`, and updates `win.Title` every `0.25s` (`L305-311`).
  - **Dual system lists:** `GameEngine.Step` (`L257-262`) invokes `World.RunSystems(dt)` AND `GameEngine._systems[i].Update(World, dt)`.
  - **Hardcoded rendering query:** `GameEngine.Render()` (`L321-364`) calls `EnsureSwapchainCreated()`, begins `_spriteBatch`, and iterates `World.Query<Position2D, AABB2D>()` + optional `Color32` (`L330-355`). Entities without `AABB2D` or using textures/sprites/3D transforms are invisible to `GameEngine.Render()`.
  - **Hardcoded swapchain options:** `EnsureSwapchainCreated()` (`L173-178`) hardcodes `BufferCount: 2, EnableHdr: false, LowLatencyWaitable: true`.
  - **Input handling:** `OnInputReceived` (`L194-228`) feeds `InputState` (`Glacier.Desktop.Windowing.Input`) and tracks `MousePosition`, `IsLeftMouseDown`, `IsRightMouseDown`, and `KeyDown`. `Escape` unconditionally calls `Stop()` (`L204-207`)—problematic for games wanting pause menus on Escape.
- `Key.cs` (L7-78): Maps standard Win32/ASCII-aligned virtual keys (`A-Z`, `D0-D9`, `F1-F12`, arrows, modifiers). Missing `LeftShift`/`RightShift`, `LeftControl`/`RightControl`, gamepad action bindings, and input action maps.

#### Archetype SoA ECS (`src/Glacier.Game/Ecs/`)
- `Entity.cs` (L10-42): 8-byte `readonly struct` (`int Id`, `int Version`) with `Pack = 4` and `Entity.Null = new(-1, 0)`.
- `ComponentType.cs` (L10-31): `ComponentTypeRegistry` assigns monotonic IDs via `ConcurrentDictionary<Type, int>`. `ComponentType<T>` constrains `where T : unmanaged`, caches `Id`, `Size`, `Name` statically—AOT-safe with zero runtime reflection after static init.
- `Archetype.cs` (L13-103): `ComponentMask` stores `ulong Low, High` (128-bit cap; `With`/`Without` throw `ArgumentOutOfRangeException` if `typeId >= 128` at L33, L43). `Archetype` allocates `int[] ComponentTypeIds` via `List<int>` on creation.
- `ArchetypeTable.cs` (L12-268):
  - Backed by 64-byte aligned `NativeMemory.AlignedAlloc` (`L44`, `L164`, `L186`) and `NativeMemory.AlignedRealloc` (`L221`, `L231`), preserving AVX-512 alignment across growth.
  - Lazy column allocation (`EnsureColumnAllocated<T>` at L180-189) means unused columns stay `null` until accessed.
  - `RemoveAt` (`L70-100`) performs O(1) swap-with-last and returns the moved `Entity` so `World` updates its `EntityRecord.Row`.
  - Enforces `ObjectDisposedException.ThrowIf(_disposed, this)` across all accessors (`L58`, `L72`, `L105`, `L115`, `L125`, `L135`, `L142`, `L197`, `L210`).
  - **Gaps:** No per-column or per-chunk version/change ticks; no chunk partitioning (single monolithic buffer per archetype grows monotonically and never shrinks); no `Clear()` method.
- `Query.cs` (L8-383): Zero-allocation `ref struct` enumerators (`Query<T1>` through `Query<T1, T2, T3, T4>`). Exposes primary/largest matching table directly (`Component1Span`..`Component4Span`) and iterates all matching tables via `foreach`.
  - **Gaps:** Capped at 4 components; no `Without<T>` exclusion mask; no `Changed<T>` / `Added<T>` filter; no cached matching-table list (scans `_tableList` every call); `Query<T>` directly accesses `CollectionsMarshal.AsSpan(_tableList)` which breaks if a system adds a new archetype mid-iteration.
- `World.cs` (L22-462):
  - Fast `CreateEntity<T1, T2>` through `<T1..T4>` (`L72-130`) bypass intermediate archetype migrations.
  - `SetComponent`/`RemoveComponent` (`L190-270`) migrate entities cleanly across archetype tables.
  - **Gaps:** No `ObjectDisposedException` checks on `World` methods (`CreateEntity`, `Query`, `RunSystems`) after `Dispose()`. No `EntityCommandBuffer` for deferred spawn/destroy/add/remove. `RunSystems` (`L377-383`) is strictly single-threaded sequential. No parent-child hierarchy or spatial/scene graph relations.
- `EntityBuilder.cs` (L8-42): Fluent `ref struct` builder. Each `.With<T>()` call migrates the entity to a new archetype (`World.SetComponent`), causing $O(K^2)$ component copies when spawning $K$-component entities via builder.
- `ISystem.cs` (L6-9): Single method `void Update(World world, float deltaTime);`. No dependency declaration, phase tagging (`FixedUpdate`, `Update`, `RenderExtract`), or read/write component access masks.

#### Physics (`src/Glacier.Game/Physics/`)
- `Components.cs` (L6-129): `Position2D` (8B), `Velocity2D` (8B), `Acceleration2D` (8B), `AABB2D` (16B), `CircleCollider2D` (4B), `RigidBody2D` (17B unmanaged—note `Pack = 4` puts `byte IsStatic` at offset 16, total size 20B padded).
  - **Unused components:** `Acceleration2D`, `CircleCollider2D`, and `RigidBody2D` have zero consumers in any `ISystem` in `src/`.
- `PhysicsKernels.cs` (L13-576):
  - `IntegrateEuler(Span<float> posX, posY, velX, velY, dt)` (`L16-107`): AVX-512F (`LoadAligned`/`StoreAligned` when 64B aligned, unaligned fallback), AVX2 (`Fma.MultiplyAdd`), AdvSimd (`FusedMultiplyAdd`), scalar tail.
  - `IntegrateEuler(Span<Position2D>, ReadOnlySpan<Velocity2D>, dt)` (`L110-173`): Vectorizes `floatCount = count * 2` on AVX-512F and AVX2 (missing AdvSimd branch!).
  - `ApplyAcceleration` (`L176-182`): Delegates to `IntegrateEuler`.
  - `ApplyGravity` (`L185-230`) & `ApplyGravityY` (`L233-275`): Split-SoA lacks AdvSimd; interleaved lacks aligned load/store fast path.
  - `ApplyDamping` (`L278-324`, `L539-575`) & `ClampAndBounce` (`L331-536`): Clean SIMD + scalar parity. `ClampAndBounce` on `Position2D`/`Velocity2D` omits `LoadAligned`/`StoreAligned`.
- `SimdPhysicsSystem.cs` (L10-61): Iterates `World.Query<Position2D, Velocity2D>()` sequentially; executes `ApplyGravityY` -> `IntegrateEuler` -> `ClampAndBounce` -> `ApplyDamping`. No rigid-body mass, rotation, impulse resolution, joints, or XPBD constraints.

#### Collision (`src/Glacier.Game/Collision/`)
- `SpatialGrid2D.cs` (L12-424): Unmanaged uniform hash grid (`_cellHeads`, `_entryEntityIds`, `_entryNext`). Deduplicates multi-cell bounds via `stackalloc int[64]` (`L85`, `L230`, `L317`) or `ArrayPool<byte>.Shared` (`L110`, `L260`, `L341`). Auto-grows entry arrays (`L156-172`). **Gaps:** No `ObjectDisposedException` guards after `Dispose()`; 2D uniform hash suffers bucket aliasing when entity sizes span orders of magnitude; no BVH, no raycast/shapecast, no swept-AABB / TOI CCD.
- `CollisionKernels.cs` (L14-314):
  - `CheckCollisionsAvx512` (`L17-143`): 16-wide AABB vs single target with AVX-512F, AVX2, AdvSimd, and scalar remainder bitmask packing.
  - `CheckCollisions(ReadOnlySpan<AABB2D>, in AABB2D, Span<ushort>)` (`L149-192`): Purely scalar loop!
  - `CheckCircleCollisions` (`L240-313`): AVX2 + scalar only (no AVX-512F, no AdvSimd).
- `CollisionSystem.cs` (L12-161):
  - Inserts `Position2D + AABB2D` into `SpatialGrid2D` (`L43-60`), then queries neighbors per entity (`L63-154`), performs random-access `world.TryGetPositionAndBounds(otherId, ...)` (`L102`) into scratch arrays `_candMinX.._candMaxY`, dispatches `CheckCollisionsAvx512` when `candCount >= 16` (`L121-141`), and increments `_collisionCount`.
  - **Gaps:** Produces only a scalar integer `CollisionCount`. No contact pairs, normals, penetration depths, trigger events, collision layers/masks, or solver integration.

#### Rendering (`src/Glacier.Game/Rendering/`)
- `Color32.cs` (L10-63): Explicit 4-byte RGBA layout (`Rgba` `uint` at offset 0, `R, G, B, A` bytes).
- `Vertex2D.cs` (L10-35): 20-byte struct (`Vector2 Position`, `Vector2 TexCoord`, `Color32 Color`).
- `IRenderer.cs` (L9-23): `Initialize`, `Begin(in Matrix3x2)`, `DrawBatch(vertices, indices, textureId)`, `End`, `Present`. No texture management, shader/material, instanced draw, 3D camera, or depth buffer methods.
- `SpriteBatch.cs` (L12-142): Native-allocated `_vertices` and `_indices`, flushes on `textureId` change (`L81-84`) or capacity overflow (`L87-90`). Axis-aligned quads only (no rotation, scale, pivot, tint gradients, or sprite sorting).
- `GlacierGraphicsGameRenderer.cs` (L16-274):
  - CPU scanline triangle rasterizer (`L92-185`) onto `LinearFramebuffer`.
  - **Textured sprites broken/unimplemented:** `DrawBatch(..., int textureId)` (`L62-90`) ignores `textureId` and `TexCoord`.
  - **Host-staging blit:** `Present()` (`L205-218`) performs a CPU `Span<byte>.CopyTo` into `Swapchain.CurrentBackBuffer`.
  - Single-threaded triangle loop; `GlacierGraphicsRenderer` in `Glacier.Desktop` uses the same host-staging pattern, and `D3D12Swapchain`/`VulkanSwapchain` in `Glacier.Desktop` currently operate in host-staging mode unless an external GPU device/queue is attached (`D3D12Swapchain.cs` L7-10, `VulkanSwapchain.cs` L58-66).
- `SilkRenderer.cs` (L10-30): Obsolete wrapper forwarding to `GlacierGraphicsGameRenderer`.
- `HeadlessRenderer.cs` (L10-70): Counter-only test/CI renderer.

#### Audio (`src/Glacier.Game/Audio/`)
- `AudioClip.cs` (L8-79): Wraps `float[] _samples`; includes procedural `CreateSineWave` and `CreateNoise` (`Random(42)`). No file decoding (WAV/OGG/FLAC), no streaming chunks.
- `AudioManager.cs` (L11-144): Wraps `IAudioDevice` and optional `IAudioStream`. `PlayClip(clip, volume)` (`L58-86`) rents a temporary `ArrayPool<float>` buffer to multiply volume and immediately pushes to `_device.Play(scaled)`. No voice mixer, no concurrent clip blending beyond what the backend driver tolerates, no pitch shifting, no 2D/3D panning/HRTF/attenuation.
- `AudioSystem.cs` (L11-68): `AudioEmitter` unmanaged struct (`ClipId`, `PlayOnSpawn`, `Loop`, `Volume`). Uses `Dictionary<int, float> _loopCooldowns` keyed by raw `Entity.Id` (`L19`)—leaks entries on destroyed entities and suffers ID-reuse collisions.

#### Interop (`src/Glacier.Game/Interop/`)
- `GpuGameBridge.cs` (L10-50): Explicitly honest CPU SIMD wrapper (`IsGpuAccelerated => false`, `BackendName => "CPU SIMD Vectorization..."`). Does not allocate `GpuBuffer<T>` or dispatch any CUDA/HIP/Vulkan/D3D12 kernel via `Glacier.Gpu`.
- `TensorExtensions.cs` (L13-91): `ToObservationTensor` (`L21-54`) and `ApplyActionTensor` (`L62-90`) loop over `ReadOnlySpan<Entity>` doing per-entity `HasComponent`/`GetComponent` lookups into a newly allocated host `Tensor<float>`. No chunked SIMD copy, no pre-allocated destination tensor overload, no `DeviceResidentTensor<float>` zero-copy GPU path.
- `PolarisExtensions.cs` (L14-77): `ExportToDataFrame` (`L19-49`) does per-entity `HasComponent`/`GetComponent` lookups; `ImportFromDataFrame` (`L54-76`) calls `Convert.ToSingle(xCol.Get(i))` (`L67-70`), boxing every float cell on the managed heap.

---

## 3. 2026 State-of-the-Art (SOTA) Analysis

| Domain | 2025–2026 Industry SOTA | Specific Gaps in `Glacier.Game v1.2.4` |
| :--- | :--- | :--- |
| **ECS Scheduler & Change Detection** | **Bevy 0.15/0.16** & **Flecs v4**: Automatic DAG scheduling from query/resource read-write access masks (`&T` vs `&mut T`); deferred command buffers (`Commands`); tick-based component change detection (`Changed<T>`, `Added<T>`, `.set_if_neq()`); table/archetype dirty bitmaps to skip unchanged tables; entity relationships/hierarchies; `Extract` schedule separating simulation from render extraction [[Bevy 0.16](https://bevy.org/), [Flecs](https://www.flecs.dev/)]. | Sequential `for` loops in `World` and `GameEngine`; 4-component query cap; 128-component mask ceiling; no `EntityCommandBuffer`; no change ticks; no query caching; no hierarchy propagation. |
| **Rigid-Body & XPBD Physics + Spatial Queries** | **Jolt Physics** (default 3D module in **Godot 4.4+**), **Rapier 0.35**, and **XPBD**: Dynamic BVH / LBVH broadphase supporting fast raycasts, shapecasts, and overlap queries; speculative/swept Continuous Collision Detection (CCD) eliminating tunneling; compliance-based XPBD solvers handling high mass ratios, joints, and stacking without explosion; cross-platform deterministic SIMD solvers [[Godot Jolt](https://godotengine.org/), [Rapier](https://rapier.rs/), [XPBD](https://matthias-research.github.io/pages/publications/XPBD.pdf)]. | Only Euler integration + world-bounds bounce (`SimdPhysicsSystem`). Unused `RigidBody2D`/`CircleCollider2D`. Uniform `SpatialGrid2D` only; no BVH, no CCD, no raycast/shapecast, no contact manifolds or constraints. |
| **GPU-Driven Bindless Rendering (2D & 3D)** | **Bevy 0.16 Bindless (`#[bindless]`)**, **Vulkan 1.3** (`VK_EXT_descriptor_indexing` + `VK_KHR_buffer_device_address` + `vkCmdDrawIndexedIndirectCount` / DGC), **D3D12** (SM 6.6+ dynamic descriptor heaps + `ExecuteIndirect`), **WebGPU** compute culling: Global texture/material descriptor slabs indexed by uint IDs, GPU frustum/occlusion culling in compute shaders writing indirect draw buffers, instanced textured sprites, PBR metallic-roughness + shadow maps + post-processing [[Bevy Bindless](https://bevy.org/), [vkguide.dev](https://vkguide.dev/), [Vulkan DGC](https://www.vulkan.org/)]. | CPU single-threaded scanline rasterizer that drops `textureId`/`TexCoord` and blits RGBA bytes over PCIe/RAM to `Swapchain.CurrentBackBuffer`. Zero GPU command submission, zero 3D transforms/lighting/PBR. |
| **Animation, Tilemaps & Hot-Reload** | **Bevy 0.15/0.16** `Curve` traits, animation graphs with additive blending/masks, `Sprite` atlas + `SpriteImageMode::Tiled`, chunked sparse-set tilemaps (`bevy_ecs_tilemap`), and file-watching `AssetServer` hot-reloading textures, shaders, scenes, and audio live without restarting [[Bevy 0.15](https://bevy.org/), [Bevy Assets](https://bevy.org/)]. | None of these subsystems exist in `Glacier.Game`. |
| **Spatial Audio & Mixing Graph** | **Steam Audio** / **miniaudio** node graphs: Real-time lock-free audio mixing graph (buses, gain/pan, biquad filters, reverb), 2D/3D distance attenuation, Doppler shift, and optional HRTF binauralization + geometry occlusion driven by raycasts [[Steam Audio](https://valvesoftware.github.io/steam-audio/), [miniaudio](https://miniaud.io/)]. | Direct synchronous `IAudioDevice.Play` per clip with `ArrayPool` temporary scaling; no polyphonic software mixer, no spatial panning/attenuation, raw ID loop map bug. |
| **GPU-Resident RL & Multi-Env Simulation** | **NVIDIA Isaac Lab / PhysX 5**, **Newton / MuJoCo Warp**, **MuJoCo MJX**, and **Genesis**: Thousands of parallel environments stepped entirely in VRAM using compiled GPU kernels (`Warp` / CUDA graphs / compute shaders), keeping observation/reward/action tensors GPU-resident (`DeviceResidentTensor`) with zero PCIe round-trips per step [[NVIDIA Newton](https://developer.nvidia.com/), [MJX](https://mujoco.readthedocs.io/), [Genesis](https://genesis-embodied-ai.github.io/)]. | `GpuGameBridge` runs only CPU SIMD; `TensorExtensions` allocates host `Tensor<float>` via scalar loops; no batched multi-world / `env_id` stepping in VRAM. |

---

## 4. Target Architecture

### 4.1 High-Level Module & Dataflow Topology

```mermaid
flowchart LR
    subgraph "Application & Simulation (FixedUpdate / Update)"
        GE["GameEngine + AssetServer (Hot-Reload)"]
        DAG["Parallel ECS DAG Scheduler (Read/Write Masks)"]
        ECB["EntityCommandBuffer (Thread-Local)"]
        W["World (Chunked 64B-Aligned SoA + Change Ticks)"]
        PHYS["SimdPhysics2D/3D + XPBD Solver + CCD"]
        COL["Dynamic BVH + SpatialGrid + Raycast/Shapecast"]
        ANIM["Animation + Tilemap + Audio Mixer Graph"]
        GE --> DAG
        DAG --> W
        DAG --> ECB
        ECB -->|Sync Point| W
        DAG --> PHYS
        DAG --> COL
        DAG --> ANIM
    end

    subgraph "Render Extraction & GPU-Driven Pipeline"
        EXT["ExtractSchedule (Changed<T> Snapshot)"]
        GPUCULL["Compute Frustum Culling + Indirect Args"]
        BINDLESS["Bindless Texture/Material Slabs (VK/D3D12)"]
        SWAP["Glacier.Desktop Native Swapchain (Zero Host Blit)"]
        W --> EXT
        EXT --> GPUCULL
        GPUCULL --> BINDLESS
        BINDLESS --> SWAP
    end

    subgraph "Compute, RL & Analytics Bridges"
        GPU_SIM["Glacier.Gpu Batch Physics (CUDA / HIP / VK / D3D12)"]
        TENSOR["Glacier.Tensor (Host + DeviceResidentTensor)"]
        POLARIS["Glacier.Polaris (Zero-Box Typed Columnar IO)"]
        W <--> POLARIS
        W <--> TENSOR
        GPU_SIM <--> TENSOR
    end
```

### 4.2 Frame Execution & Parallel ECS DAG Lifecycle

```mermaid
sequenceDiagram
    participant App as "GameEngine Loop"
    participant Assets as "AssetServer Watcher"
    participant Sched as "ParallelSystemScheduler"
    participant World as "ECS World (Tick N)"
    participant GpuSim as "GpuBatchSimulation"
    participant Render as "GpuRenderPipeline"

    App->>Assets: Poll hot-reload queue (non-blocking)
    loop Fixed Timestep Accumulator
        App->>Sched: RunPhase(FixedUpdate, fixedDt)
        par Disjoint Component Access
            Sched->>Physics: Write(Position, Velocity) Read(RigidBody)
            Sched->>Audio: Read(Position, AudioListener) Write(AudioEmitter)
        end
        Sched->>Collision: Read(Position, Collider) Write(ContactBuffer)
        Sched->>Solver: Write(Position, Velocity) Read(ContactBuffer, Joint)
        Sched->>World: Flush thread-local EntityCommandBuffers
        Sched->>World: Advance ChangeTick (Tick N+1)
    end
    opt GPU-Resident RL Rollout Mode
        App->>GpuSim: StepBatch(dt) in VRAM
        GpuSim-->>Tensor: Zero-copy DeviceResidentTensor<float> obs
    end
    App->>Render: ExtractChanged(World, lastRenderTick)
    Render->>Render: Upload dirty instance/transform slabs
    Render->>Render: Dispatch compute cull + indirect draw (D3D12/Vulkan)
    Render->>App: Swapchain.Present(vsync)
```

---

## 5. Prioritized P0 / P1 / P2 Workstreams

All workstreams must preserve `<IsAotCompatible>true</IsAotCompatible>`, zero runtime reflection/dynamic IL, `[LibraryImport]` for any native P/Invoke, and zero per-frame managed heap allocations on hot paths.

### Workstream P0 — Critical Correctness, Real GPU Rendering, & Core Engine Foundations

#### P0.1 Textured GPU-Driven Renderer & Elimination of Host-Staging Blit
- **Problem:** `GlacierGraphicsGameRenderer` ignores `textureId`/`TexCoord`, rasterizes on CPU, and copies `LinearFramebuffer` bytes to `Swapchain.CurrentBackBuffer`.
- **Target Files:**
  - `src/Glacier.Game/Rendering/IRenderer.cs` (extend with texture/material/camera/instanced batch contracts or add `IGpuRenderer : IRenderer`)
  - `src/Glacier.Game/Rendering/Texture2D.cs` (new: `TextureHandle`, `TextureFormat`, sampler modes, mipmaps, PNG/JPEG load via `Glacier.Graphics.Codecs`)
  - `src/Glacier.Game/Rendering/SpriteBatch.cs` (add rotation/origin/scale/flip/layer-depth sorting, `DrawInstancedSprites`, UV atlas rect support)
  - `src/Glacier.Game/Rendering/GpuSpriteRenderer.cs` (new: Vulkan / D3D12 GPU-backed renderer using `Glacier.Gpu` + `Glacier.Desktop` swapchain native surface handles)
  - `src/Glacier.Game/Rendering/GlacierGraphicsGameRenderer.cs` (fix CPU fallback so it actually samples bound `Texture2D` bilinear/nearest with `Vertex2D.TexCoord`, and SIMD-accelerate triangle scanlines for headless/software environments)
- **Public APIs:**
  - `TextureHandle LoadTexture(ReadOnlySpan<byte> rgba8, int width, int height, SamplerDesc sampler = default)`
  - `void DrawSprite(TextureHandle texture, in Transform2D transform, in RectF uvRect, Color32 tint, float sortKey = 0f)`
  - `void DrawInstanced(TextureHandle texture, ReadOnlySpan<SpriteInstanceData> instances)` (`SpriteInstanceData`: 32B/48B unmanaged blittable struct for GPU structured buffer upload).
- **GPU/AOT Spec:**
  - Precompiled SPIR-V 1.6 (via `Glacier.Gpu.Compilation.GlacierComputeBridge`) and precompiled DXBC/DXIL embedded shader binaries (no runtime `d3dcompiler` dependency for AOT, or explicit `GlacierComputeBridge.CompileSpirVWords`).
  - Bindless descriptor array (`textureId` indexed in fragment shader) + GPU-writable indirect draw buffer (`vkCmdDrawIndexedIndirect` / D3D12 `ExecuteIndirect`) when hardware adapter supports descriptor indexing / SM 6.6; batched texture-array fallback otherwise.
  - **Honest Hardware Contract:** If no hardware D3D12/Vulkan graphics device is available (e.g., CI headless), select `GlacierGraphicsGameRenderer` (CPU) or `HeadlessRenderer` transparently and expose `bool IsGpuAccelerated` + `string BackendName` honestly.

#### P0.2 Parallel ECS DAG Scheduler, Change Detection, `EntityCommandBuffer`, & Query Caching
- **Problem:** Sequential systems, 4-component query cap, 128-component cap, `_tableList` scan per query, no `Changed<T>`, no deferred structural commands, `World` lacks `ObjectDisposedException` checks.
- **Target Files:**
  - `src/Glacier.Game/Ecs/Archetype.cs` (expand `ComponentMask` to 256-bit `Vector256<ulong>` or configurable 4x`ulong` with AVX2 `And`/`CompareEqual`, removing the 128-component bottleneck while staying 32-byte value type)
  - `src/Glacier.Game/Ecs/ArchetypeTable.cs` (add `uint* _columnChangeTicks` and `uint TableChangedTick` per column/table; `GetWritableSpan<T>(uint worldTick)` stamps `worldTick` in $O(1)$ without per-entity overhead, plus optional per-entity dirty bitset for sparse updates)
  - `src/Glacier.Game/Ecs/Query.cs` (add `Query<T1..T6>`, `Without<T>`, `Changed<T>`, and `CachedQuery<...>` caching matching `ArchetypeTable` pointers invalidated only when `World.ArchetypeGraphVersion` increments)
  - `src/Glacier.Game/Ecs/EntityCommandBuffer.cs` (new: unmanaged slab-backed per-thread command stream recording `Create`, `Destroy`, `Add<T>`, `Set<T>`, `Remove<T>`, played back at sync points with zero managed allocations)
  - `src/Glacier.Game/Ecs/SystemScheduler.cs` (new: `SystemDescriptor`, `AccessSet` (`ReadMask`, `WriteMask`, `ExclusiveWorld`), topological DAG builder partitioning non-conflicting systems into parallel `Task`/`ThreadPool` waves using pre-allocated worker barriers)
  - `src/Glacier.Game/Ecs/World.cs` & `src/Glacier.Game/Core/GameEngine.cs` (unify system execution under `SystemScheduler`; add `ObjectDisposedException.ThrowIf(_disposed, this)` to all `World` public methods; add `World.Tick` monotonic `uint`).
- **Public APIs:**
  - `public interface IScheduledSystem : ISystem { void Describe(ref SystemAccessBuilder access); }`
  - `public ref struct EntityCommandBuffer` / `World.CreateCommandBuffer()`
  - `world.Query<Position2D, Velocity2D>().Without<FrozenTag>().Changed<Position2D>(lastTick)`
  - `EntityBuilder` optimization: stage component payloads in `stackalloc` buffer and resolve target `ArchetypeTable` once on `.Build()` (eliminating $O(K^2)$ archetype migrations).

#### P0.3 Real 2D Rigid-Body Dynamics, Contact Manifolds, Spatial BVH, & Raycasts/Shapecasts
- **Problem:** `RigidBody2D` and `CircleCollider2D` are unused; `CollisionSystem` emits only a scalar count; `SpatialGrid2D` cannot raycast, shapecast, or handle huge size variance; `CollisionKernels.CheckCollisions(ReadOnlySpan<AABB2D>)` is scalar.
- **Target Files:**
  - `src/Glacier.Game/Physics/Components.cs` (add `Rotation2D`, `AngularVelocity2D`, `PhysicsMaterial2D`, `CollisionFilter` (`Layer`, `Mask`), `Contact2D` manifold struct)
  - `src/Glacier.Game/Collision/DynamicBvh2D.cs` (new: cache-friendly flat unmanaged array-backed SAH/insertion dynamic AABB tree with fat-AABB margin, refit on small moves, `Raycast`, `CircleCast`, `AabbCast`, `QueryAabb`)
  - `src/Glacier.Game/Collision/CollisionKernels.cs` (vectorize `CheckCollisions(ReadOnlySpan<AABB2D>, ...)` via AVX-512/AVX2 shuffles; add AVX-512F + AdvSimd paths to `CheckCircleCollisions`; add SIMD batched ray-AABB slab intersection `IntersectRaysAabbAvx512`)
  - `src/Glacier.Game/Collision/CollisionSystem.cs` (output contiguous unmanaged `ContactManifold2D` buffer + `TriggerEvent` ring; add layer-mask filtering; parallelize broadphase/narrowphase across chunks; add `ObjectDisposedException` guards to `SpatialGrid2D`)
  - `src/Glacier.Game/Physics/XpbdSolver2D.cs` & `src/Glacier.Game/Physics/ContinuousCollision2D.cs` (new: XPBD position-level solver supporting `RigidBody2D` mass/inertia, restitution, Coulomb friction, distance/revolute/spring joints with `Compliance`, and swept-TOI CCD for fast bodies).
- **Public APIs:**
  - `bool Raycast2D(Vector2 origin, Vector2 direction, float maxDistance, uint layerMask, out RaycastHit2D hit)`
  - `int ShapeCastCircle2D(Vector2 origin, float radius, Vector2 delta, uint layerMask, Span<ShapeCastHit2D> hits)`
  - `ReadOnlySpan<ContactManifold2D> CollisionSystem.Contacts { get; }`

#### P0.4 Real `Glacier.Gpu` Compute Bridge & Zero-Copy `Glacier.Tensor` / `Glacier.Polaris` Interop
- **Problem:** `GpuGameBridge` only runs CPU SIMD; `TensorExtensions` allocates host tensors with scalar loops; `PolarisExtensions.ImportFromDataFrame` boxes floats via `Convert.ToSingle`.
- **Target Files:**
  - `src/Glacier.Game/Interop/GpuGameBridge.cs` (wire `GpuEngineFactory.CreateOptimalEngine()`, `NvidiaSassEngine`, `AmdRdnaEngine`, `VulkanEngine`, `D3D12ComputeEngine` from `Glacier.Gpu`; compile/load real PTX / HSACO / SPIR-V particle + batched physics kernels; allocate `GpuBuffer<T>` in VRAM; keep honest `IsGpuAccelerated` reporting if no GPU driver exists)
  - `src/Glacier.Game/Interop/TensorExtensions.cs` (add zero-alloc `FillObservationTensor(this World, Span<float> / Tensor<float> dest)` using chunked SIMD copy; add `ToDeviceObservationTensor(GpuBuffer<float>)` / `ApplyDeviceActionTensor(DeviceResidentTensor<float>)` for zero-PCIe-roundtrip GPU RL)
  - `src/Glacier.Game/Interop/PolarisExtensions.cs` (replace `Convert.ToSingle(xCol.Get(i))` with typed `Float32Series`/`Float64Series` span extraction `AsSpan()`, zero boxing, Native AOT clean).

---

### Workstream P1 — 3D Engine Core, Spatial Audio, Animation, Tilemaps, & Asset Hot-Reload

#### P1.1 3D Transform Hierarchy, PBR Mesh Pipeline, & Camera/Lighting
- **Scope:** Extend `Glacier.Game` from 2D-only to unified 2D/3D simulation & rendering.
- **Target Files:**
  - `src/Glacier.Game/Physics/Components3D.cs` (new: `Transform3D` (`Vector3 Position`, `Quaternion Rotation`, `Vector3 Scale`), `LocalToWorld3D` (`Matrix4x4`), `Parent`, `Velocity3D`, `AABB3D`, `SphereCollider3D`, `RigidBody3D`)
  - `src/Glacier.Game/Ecs/TransformHierarchySystem.cs` (new: SIMD `Matrix4x4` hierarchy propagation sorted by depth + `Changed<Transform3D>` pruning)
  - `src/Glacier.Game/Rendering/Mesh3D.cs`, `MaterialPbr.cs`, `Light3D.cs`, `Camera3D.cs` (new: vertex/index `GpuBuffer` upload, metallic-roughness PBR, directional/point/spot lights, frustum culling, shadow map pass on Vulkan/D3D12 backend)
  - `src/Glacier.Game/Collision/DynamicBvh3D.cs` & `Physics/XpbdSolver3D.cs` (new: 3D BVH, raycast/shapecast, capsule/box/sphere narrowphase, 3D XPBD constraints).

#### P1.2 Lock-Free Polyphonic & Spatial Audio Graph
- **Scope:** Replace synchronous `IAudioDevice.Play` calls with a real-time 48 kHz lock-free mixing graph.
- **Target Files:**
  - `src/Glacier.Game/Audio/AudioMixer.cs` (new: lock-free command queue from ECS -> audio pump thread, SIMD `Vector512`/`Vector256` voice mixing, voice pooling with priority stealing, pitch resampling, soft-clipping limiter)
  - `src/Glacier.Game/Audio/SpatialAudioSystem.cs` (new: `AudioListener` component, 2D/3D `AudioEmitter` with inverse-square/logarithmic attenuation, stereo panning / ITD / optional HRTF convolution, Doppler velocity shift, and `AudioSystem` fix keying active voices by generational `Entity` instead of raw `int Entity.Id`!)
  - `src/Glacier.Game/Audio/WavDecoder.cs` (new: zero-external-dep pure C# WAV PCM/IEEE-float decoder).

#### P1.3 Sprite & Skeletal Animation + Chunked Tilemaps
- **Scope:** Native 2D/3D animation curves and high-entity-count tilemaps.
- **Target Files:**
  - `src/Glacier.Game/Animation/SpriteAnimation.cs` (new: `SpriteSheetAtlas`, `SpriteAnimator` component, timer/frame state machine)
  - `src/Glacier.Game/Animation/AnimationClip.cs` (new: typed keyframe `Curve<float>`, `Curve<Vector3>`, `Curve<Quaternion>`, `Skeleton2D`/`Skeleton3D` bone matrix palette buffer for GPU skinning)
  - `src/Glacier.Game/Tilemap/TilemapChunk.cs` (new: 16x16 / 32x32 unmanaged chunked tile grid with auto-merged static collider AABBs and single-draw-call instanced tile rendering).

#### P1.4 Asset Pipeline & File-Watcher Hot-Reload
- **Scope:** Deterministic handle-based asset store with live disk hot-reload during development.
- **Target Files:**
  - `src/Glacier.Game/Assets/AssetServer.cs` (new: generational `AssetHandle<T>`, async background decoding via `ThreadPool`, `FileSystemWatcher` debounced dirty queue polled safely at frame start in `GameEngine.Run()`, live swap of `Texture2D`, `Shader`, `AudioClip`, and `Tilemap` without dropping entity references).

---

### Workstream P2 — Multi-World GPU RL Arena, Advanced Physics, & Tooling

- **P2.1 Massively Parallel Multi-World GPU RL (`GpuRolloutArena`):** Step `4,096–65,536` independent 2D/3D environments concurrently in VRAM via `Glacier.Gpu` (`NvidiaSassEngine` CUDA graphs / `AmdRdnaEngine` HSACO / `VulkanEngine` compute), exposing `[NumEnvs, ObsDim]` `DeviceResidentTensor<float>` directly to `Glacier.Tensor` / `Glacier.Onnx` policies with zero CPU readback.
- **P2.2 Soft-Body / Cloth / Particle Fluids (XPBD + PBF):** Unified XPBD particle constraints for 2D/3D cloth, ropes, and Position Based Fluids coupled with rigid bodies.
- **P2.3 Deterministic Fixed-Point / Cross-ISA Replay Mode:** Deterministic math mode (`DeterministicMath`) + frame input journal serialization (`Glacier.Polaris` Parquet/IPC trajectory logs) for lockstep networking and RL debugging.
- **P2.4 Audio Occlusion & Reverb Zones:** Wire `DynamicBvh2D`/`DynamicBvh3D` raycasts into `SpatialAudioSystem` for real-time wall occlusion low-pass filtering.
- **P2.5 `Glacier.Desktop` Editor/Inspector Overlay:** Expose `World` archetype metrics, frame-time DAG breakdown, and live entity inspector to `Glacier.Desktop` UI panels.

---

## 6. Cross-Repo Contracts

`Glacier.Game` must integrate with the five sibling repositories using their verified contracts without breaking external consumers.

| Sibling Repo | Verified Existing Contracts | Required Integration / Upstream Contract Needs |
| :--- | :--- | :--- |
| **`Glacier.Desktop`** | `IWindow` (`NativeHandle`, `PollEvents`, `CreateSwapchain`, `Resized`, `InputReceived`, `Closing`), `ISwapchain` (`Width`, `Height`, `CurrentBackBuffer`, `Present(bool)`, `Resize(int, int)`), `SwapchainDescription` (`EnableHdr`, `LowLatencyWaitable`), `InputState`, `IAudioDevice`, `IAudioStream`, `AudioFactory` (`Glacier.Desktop/src/Glacier.Desktop/Windowing/`, `Audio/`). | **Blocker/Contract Gap:** `D3D12Swapchain` and `VulkanSwapchain` in `Glacier.Desktop` currently operate in host-staging mode when created via `IWindow.CreateSwapchain(desc)` (`D3D12Swapchain.cs` L7-10, `VulkanSwapchain.cs` L58-66). To eliminate the CPU blit in `Glacier.Game` P0.1, `Glacier.Desktop` Wave 1 must expose native GPU device/command-queue/swapchain-image binding (`ID3D12Swapchain` / `IVulkanSwapchain` or `BindExternalQueue` / `AcquireNextImage` + `GetNativeBackBufferResource`) so `Glacier.Game`'s `GpuSpriteRenderer` renders directly into swapchain RTVs/VkImages. Also expose `AudioFactory` callback-driven pull mode (`IAudioStream` or audio render callback) for `AudioMixer` glitch-free mixing. |
| **`Glacier.Graphics`** | `LinearFramebuffer`, `CpuGraphicsCanvas`, `IGraphicsCanvas`, `TileComputeRasterizer`, `PngEncoder`, `PngDecoder`, `JpegDecoder`, `Font`, `GlyphAtlas`, `VectorPath` (`Glacier.Graphics/src/Glacier.Graphics/`). | Use `PngDecoder` / `JpegDecoder` in `AssetServer` to decode image assets into `Rgba32` spans with zero third-party native libs. Use `TileComputeRasterizer` and `GlyphAtlas` for in-game HUD/vector UI texture atlas generation and software fallback rendering. |
| **`Glacier.Gpu`** | `IGpuEngine`, `GpuEngineFactory` (`CreateOptimalEngine`, `TryCreateNvidiaEngine`, `TryCreateAmdEngine`), `GpuBuffer<T>` (`AllocateCuda`, `AllocateD3D12`, `CopyFromHost`, `CopyToHost`, `DevicePointer`, `GpuVirtualAddress`), `NvidiaSassEngine`, `AmdRdnaEngine`, `D3D12ComputeEngine`, `VulkanEngine`, `GlacierComputeBridge` (`CompileSpirVWords`, `CompilePtx`). | `GpuGameBridge` (P0.4) and `GpuSpriteRenderer` (P0.1) bind directly to `GpuEngineFactory` + `GpuBuffer<T>` + `VulkanEngine` / `D3D12ComputeEngine` / `NvidiaSassEngine` / `AmdRdnaEngine`. **Contract check:** `GpuBuffer<T>.CopyFromHost`/`CopyToHost` (`GpuBuffer.cs` L169-235) currently supports CUDA and Apple Metal directly; AMD HIP (`AllocateHip`/HIP memcpy) and Vulkan/D3D12 upload staging helpers must be used via their respective engines or extended cleanly in `Glacier.Gpu`. |
| **`Glacier.Tensor`** | `Tensor<float>` (`DataPointer`, `Shape`), `DeviceResidentTensor<T>` (`Buffer`, `DevicePointer`, `GpuVirtualAddress`, `Shape8`, `Strides8`) (`Glacier.Tensor/src/Glacier.Tensor/Core/`). | `TensorExtensions` adds `FillObservationTensor(Span<float>)`, `ApplyActionTensor(ReadOnlySpan<float>)`, and `ToDeviceObservationTensor` / `ApplyDeviceActionTensor` wrapping `DeviceResidentTensor<float>` backed by `GpuGameBridge`'s `GpuBuffer<float>`—zero host copy during RL training loops. |
| **`Glacier.Polaris`** | `DataFrame`, `LazyFrame`, `Int32Series`, `Float32Series`, `Float64Series`, `ISeries` (`Glacier.Polaris/src/Glacier.Polaris/`). | `PolarisExtensions.ImportFromDataFrame` must read typed `Float32Series` / `Float64Series` spans directly instead of calling `Convert.ToSingle(col.Get(i))`, and `ExportToDataFrame` must iterate `World.Query<...>()` archetype chunks sequentially rather than random-access `GetComponent` per entity. |

---

## 7. Verification & Benchmark Contracts

All performance and hardware claims must pass empirical checks on physical hardware with **zero fake GPU fallbacks**.

### 7.1 Mandatory Correctness & Safety Gates
1. **Unit & Integration Suite (`dotnet test Glacier.Game.slnx -c Release`):**
   - Retain all existing parity, boundary (`1x1` / `4096x4096`), stress (`250k` entities, entity churn), and zero-third-party-DLL (`Silk.NET`, `glfw`, `SDL2`) assertions.
   - Add deterministic tests for: parallel DAG conflict detection (verifying disjoint systems run concurrently and conflicting systems serialize), `EntityCommandBuffer` replay ordering, `ChangeTick` wrap-around and dirty skipping, `DynamicBvh2D` raycast/shapecast vs brute-force parity, XPBD joint/stacking stability over 5,000 steps, CCD anti-tunneling at `10,000 px/sec`, textured `GlacierGraphicsGameRenderer` UV sampling parity, and `AudioMixer` polyphony clipping/spatial attenuation.
2. **Native AOT & Trimming Gate:**
   - Run `dotnet publish` on a sample Native AOT console app referencing `Glacier.Game` with `<PublishAot>true</PublishAot>` and verify zero `IL2026`/`IL3050` warnings and successful native binary execution (`Headless = true`).
3. **Honest Hardware Capability Reporting:**
   - Tests asserting `GpuGameBridge.IsGpuAccelerated` and `GpuSpriteRenderer.IsGpuAccelerated` must verify real device handles (`CuDriver`, `HipDriver`, `VulkanContext`, or `ID3D12Device`) exist before returning `true`; on headless VMs without GPU drivers, `IsGpuAccelerated` must report `false` rather than masking CPU execution as GPU.
4. **Security Gate:**
   - `python scripts/security_check.py Glacier.Game` must exit `0` before every commit/PR.

### 7.2 Hardware Benchmark Targets (Zen 5 AVX-512 + RTX 4060 + Radeon 890M)

| Benchmark Workload | Hardware Target | Baseline (`v1.2.4`) | Target (`v2.0.0`) |
| :--- | :--- | :--- | :--- |
| `PhysicsKernels.IntegrateEuler` (250k SoA) | Zen 5 AVX-512 | `0.0545 ms` (`4.59B/s`) | Maintain `<= 0.055 ms` + `0 B` heap alloc |
| Parallel ECS DAG + `SimdPhysicsSystem` (250k entities, multi-archetype) | Zen 5 12C/24T | `0.0768 ms` (single-thread) | `<= 0.035 ms` across parallel chunks, `0 B` alloc |
| `CollisionSystem` Broadphase + Manifolds (100k moving AABBs) | Zen 5 AVX-512 | Unbenchmarked (scalar scatter) | `<= 1.50 ms` with BVH/Grid + SIMD gather + manifolds |
| `GpuGameBridge.SimulateParticles` (1M particles) | RTX 4060 CUDA / Radeon 890M HIP or Vulkan | CPU fallback (`~0.22 ms` / 1M est.) | Real VRAM kernel `<= 0.05 ms` compute + zero host copy across multi-step rollouts |
| `GpuSpriteRenderer` (100k textured instanced sprites @ 1080p) | RTX 4060 / Radeon 890M D3D12 & Vulkan | CPU untextured + `CopyTo` blit | `>= 240 FPS` (`<= 1.0 ms` GPU submit, `0` CPU pixel rasterization) |
| `PolarisExtensions` Export/Import (250k entities) | Zen 5 | Boxing `Convert.ToSingle` | `0` boxing allocations, `<= 1.2 ms` |

---

## 8. Risks & Mitigations

| Risk | Severity | Impact | Mitigation |
| :--- | :---: | :--- | :--- |
| **`Glacier.Desktop` swapchain lacks native RTV/VkImage attachment hook** | High | Blocks zero-blit GPU presentation in P0.1 if `ISwapchain` only exposes `IntPtr CurrentBackBuffer` host memory. | Coordinate Wave 1 contract in `Glacier.Desktop` (`ID3D12Swapchain` / `IVulkanSwapchain` queue binding + acquire/present hooks). Keep `GlacierGraphicsGameRenderer` (with new texture sampling) working on `CurrentBackBuffer` until the Wave 1 swapchain hook lands. |
| **Shader compilation & Native AOT compatibility** | High | Runtime HLSL/GLSL compilation via `d3dcompiler_47.dll` or managed reflection breaks Native AOT or adds native DLL dependencies. | Precompile embedded DXBC/DXIL + SPIR-V shader blobs at build time or emit SPIR-V 1.6 via AOT-safe `GlacierComputeBridge.CompileSpirVWords`. |
| **Thread safety in `World` & `ArchetypeTable` during parallel DAG runs** | High | Concurrent structural changes or overlapping `Span<T>` writes cause memory corruption in unmanaged buffers. | Enforce strict `SystemAccessBuilder` read/write conflict validation when constructing the DAG; disallow direct `World.CreateEntity`/`DestroyEntity` inside parallel systems by routing structural changes exclusively through thread-local `EntityCommandBuffer`. |
| **Radeon 890M (RDNA 3.5) vs RTX 4060 CUDA divergence** | Medium | Wave32 HIP/Vulkan vs CUDA PTX differences or missing `amdhip64.dll` on some Windows driver installs. | Route graphics/compute rendering through Vulkan 1.3 / D3D12 as the primary cross-vendor GPU path, and use `Glacier.Gpu`'s `NvidiaSassEngine` / `AmdRdnaEngine` with Wave32-safe kernels and explicit capability probing for RL compute. |
| **SIMD alignment regression on non-64-byte slice offsets** | Medium | `Vector512.LoadAligned` faults (`AccessViolationException`) if called on sub-spans or unaligned user arrays. | Retain runtime `(((nuint)ptr) & 63) == 0` guard in every `PhysicsKernels` and `CollisionKernels` path, tested with unaligned `Slice(1)` boundary tests. |
| **Audio thread underruns during GC pauses or clip allocation** | Medium | Crackles/dropouts in 48 kHz WASAPI/CoreAudio/ALSA streams. | Allocate `AudioMixer` mixing buffers in unmanaged `NativeMemory`, pass commands via lock-free SPSC ring buffer, and keep zero managed allocations on the audio callback/pump path. |
