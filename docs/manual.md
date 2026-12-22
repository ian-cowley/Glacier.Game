# Glacier.Game User Manual (`v2.1.0`)

`Glacier.Game` is a Native AOT-compatible 2D/3D game engine built on an archetype Structure-of-Arrays (SoA) ECS, parallel DAG scheduler, SAH BVH / CCD / XPBD physics, `Glacier.Desktop 2.0.0` windowing and `IGpuSwapchain` presentation, `Glacier.Graphics 2.1.0` rendering, `Glacier.Tensor 2.1.0` interop, and `Glacier.Gpu 2.1.0` multi-vendor compute.

## 1. Engine Lifecycle (`GameEngine`)

`GameEngine` coordinates the `World`, fixed-timestep simulation loop, window swapchain, input tracking, sprite/GPU rendering, `AssetServer` hot-reload, and spatial audio mixing.

```csharp
using Glacier.Desktop.Windowing;
using Glacier.Game.Core;

var config = new WindowConfig
{
    Title = "My Simulation",
    Width = 1280,
    Height = 720,
    FixedTimeStepHz = 60,
    Headless = false
};

using var engine = new GameEngine(config);

engine.Load += () =>
{
    // Spawn initial entities or load textures/audio via engine.Assets
};

engine.Update += time =>
{
    // Per-fixed-step hook executed after registered ISystem instances
};

engine.KeyDown += key =>
{
    // Escape automatically stops engine.Run()
};

engine.Run();
```

### Headless Execution

Set `Headless = true` on `WindowConfig` and call `engine.Step(dt)` directly in tests, reinforcement-learning rollouts, or batch simulations:

```csharp
using var engine = new GameEngine(new WindowConfig { Width = 800, Height = 600, Headless = true });
engine.AddSystem(new SimdPhysicsSystem(0f, 800f, 0f, 600f));

for (int frame = 0; frame < 600; frame++)
{
    engine.Step(1f / 60f);
}
```

### Core `GameEngine` Properties & Events

| Member | Description |
| :--- | :--- |
| `World` | The primary archetype ECS `World` instance (default capacity `65536`). |
| `Assets` | `AssetServer` providing generational handles and debounced hot-reloading. |
| `Renderer` / `Swapchain` | Active `IRenderer` (`GlacierGraphicsGameRenderer` or `GpuSpriteRenderer`) and `ISwapchain` / `IGpuSwapchain`. |
| `Input` / `MousePosition` / `IsLeftMouseDown` / `IsRightMouseDown` | Input state populated from window events. |
| `AudioDevice` / `AudioStream` / `Audio` | 48 kHz stereo `AudioManager` from `Glacier.Desktop` (nullable if no audio device exists). |
| `Time` / `Config` / `IsRunning` | Fixed-timestep clock, window config, and run flag. |
| `Load`, `Update`, `RenderFrame`, `KeyDown` | Lifecycle and input events. |

## 2. Parallel Archetype ECS (`World`, `SystemScheduler`, `EntityCommandBuffer`)

### Creating Entities & Components

`World` accepts 2-, 3-, or 4-component generic spawn helpers and `EntityBuilder` so entities go directly into the matching 256-bit `ComponentMask` archetype table without transitional allocations:

```csharp
using Glacier.Game.Ecs;
using Glacier.Game.Physics;

using var world = new World(initialCapacity: 65_536);

Entity e1 = world.CreateEntity(
    new Position2D(10f, 20f),
    new Velocity2D(5f, -2f));

Entity e2 = world.CreateEntity(
    new Position2D(50f, 60f),
    new Velocity2D(0f, 0f),
    new AABB2D(-8f, -8f, 8f, 8f),
    RigidBody2D.Dynamic(mass: 2.0f, restitution: 0.8f));
```

Disposing `World` releases all underlying 64-byte aligned `ArchetypeTable` buffers; calling mutating/query methods after disposal throws `ObjectDisposedException`.

### Contiguous SoA Queries & Change Detection

`world.Query<T1, ...>()` (up to arity 6, plus `CachedQuery<T1, T2>`) iterates over matching archetype chunks with `.With<T>()`, `.Without<T>()`, and `.ChangedSince<T>(uint)` filters:

```csharp
foreach (var chunk in world.Query<Position2D, Velocity2D>())
{
    Span<Position2D> positions = chunk.Component1Span;
    Span<Velocity2D> velocities = chunk.Component2Span;

    for (int i = 0; i < chunk.Entities.Length; i++)
    {
        positions[i].X += velocities[i].X * 0.016f;
    }
}
```

### Parallel DAG Scheduling & Deferred Structural Changes

Implement `IScheduledSystem` (`Reads<T>()`, `Writes<T>()`, `SystemStage`) and execute systems through `SystemScheduler`, queueing structural mutations via `EntityCommandBuffer.Playback(world)`.

## 3. Physics, BVH & Collision

### Built-In Physics Components

- 2D: `Position2D`, `Velocity2D`, `Acceleration2D`, `AABB2D`, `CircleCollider2D`, `RigidBody2D`, `DistanceJoint2D`
- 3D: `Transform3D`, `LocalToWorld3D`, `Parent`, `Velocity3D`, `AABB3D`, `SphereCollider3D`, `RigidBody3D`

### `SimdPhysicsSystem`, `CollisionSystem`, `DynamicBvh2D`/`3D` & `XpbdSolver2D`/`3D`

Add systems to `engine.AddSystem(...)` or `world.AddSystem(...)`:

```csharp
using Glacier.Game.Collision;
using Glacier.Game.Physics;

engine.AddSystem(new SimdPhysicsSystem(
    minX: 0f, maxX: 1280f,
    minY: 0f, maxY: 720f,
    restitution: 0.95f));

engine.AddSystem(new CollisionSystem(
    cellSize: 64f,
    cellCount: 4096,
    maxEntities: 300_000));
```

- Use `DynamicBvh2D` / `DynamicBvh3D` for O(log N) `QueryAabb`, `Raycast2D`/`3D`, and `ShapeCastCircle2D`.
- Use `ContinuousCollision2D` for swept-TOI checks and `XpbdSolver2D` / `XpbdSolver3D` for compliance-based constraints.
- Call `PhysicsKernels.IntegrateEuler(...)` and `CollisionKernels.CheckCollisionsAvx512(...)` directly on `Span<float>` arrays in custom loops.

## 4. `Glacier.Polaris`, `Glacier.Tensor 2.1.0` & `Glacier.Gpu 2.1.0` Interop

### Exporting/Importing State to DataFrames

`PolarisExtensions` snapshots `Position2D` and `Velocity2D` into a 5-column `DataFrame` (`EntityId`, `X`, `Y`, `Vx`, `Vy`) and writes updated coordinates back into `World` using zero-boxing chunk traversal:

```csharp
using Glacier.Game.Interop;

var df = world.ExportToDataFrame(entitiesSpan);
world.ImportFromDataFrame(df);
```

### RL Observation, Action Tensors & `GpuGameBridge`

`TensorExtensions` and `GpuGameBridge` connect ECS simulations to `Glacier.Tensor 2.1.0` and `Glacier.Gpu 2.1.0` (`Auto`, `CpuSimd`, `Cuda`, `Hip`, `Vulkan`, `Metal`), including device-resident `DeviceResidentTensor<float>` and zero-copy Apple Metal `MTLBuffer` pipelines (`SimulateParticlesResident`, `PackDeviceObservations`, `ApplyDeviceActions`):

```csharp
using Glacier.Game.Interop;

// Shape [N, 4]: (X, Y, Vx, Vy)
var observations = world.ToObservationTensor(entitiesSpan);

// Compute [N, 2] actions (deltaVx, deltaVy) and apply in bulk
world.ApplyActionTensor(entitiesSpan, actionsTensor);
```

## 5. GPU Rendering, Spatial Audio, Animation, Tilemaps & Assets

- **GPU-Driven Instanced Sprites (`GpuSpriteRenderer`)**: Enable `UseGpuSpriteRenderer = true` in `WindowConfig` (or instantiate `new GpuSpriteRenderer(gpuSwapchain)`) to draw instanced quads on Direct3D 12 (DXIL) or Vulkan (SPIR-V) via `IGpuSwapchain`; `GlacierGraphicsGameRenderer` provides CPU scanline UV sampling over `Glacier.Graphics 2.1.0` (`Texture2D`, `SpriteBatch`, `Mesh3D`).
- **Audio, Animation & Tilemaps**: Load WAVs via `WavDecoder`, mix 32+ voices in real time with SIMD `AudioMixer` + 2D/3D `SpatialAudioSystem`, animate sprite sheets/skeletons via `SpriteSheetAtlas`, `SpriteAnimatorSystem`, and `Skeleton2D`/`Skeleton3D`, and build greedy-merged colliders from `TilemapChunk`.

## 6. Building & Running Benchmarks

```bash
dotnet build Glacier.Game.slnx -c Release
dotnet test Glacier.Game.slnx -c Release

# Quick physical hardware benchmark
dotnet run --project benchmarks/Glacier.Game.Benchmarks/Glacier.Game.Benchmarks.csproj -c Release -- --standalone

# Full BenchmarkDotNet suite
dotnet run --project benchmarks/Glacier.Game.Benchmarks/Glacier.Game.Benchmarks.csproj -c Release
```
