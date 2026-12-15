# Glacier.Game User Manual (`v1.2.1`)

`Glacier.Game` is a Native-AOT-compatible 2D engine built on an archetype Structure-of-Arrays (SoA) ECS, AVX-512/AVX2 physics and collision kernels, `Glacier.Desktop` windowing and audio, and `Glacier.Graphics` rendering.

## 1. Engine Lifecycle (`GameEngine`)

`GameEngine` coordinates the `World`, fixed-timestep simulation loop, window swapchain, input tracking, sprite rendering, and audio mixing.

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
    // Spawn initial entities or load sprites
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
| `Renderer` / `Swapchain` | Active `IRenderer` (`GlacierGraphicsGameRenderer` by default) and `ISwapchain`. |
| `Input` / `MousePosition` / `IsLeftMouseDown` / `IsRightMouseDown` | Input state populated from window events. |
| `AudioDevice` / `AudioStream` / `Audio` | 48 kHz stereo `AudioManager` from `Glacier.Desktop` (nullable if no audio device exists). |
| `Time` / `Config` / `IsRunning` | Fixed-timestep clock, window config, and run flag. |
| `Load`, `Update`, `RenderFrame`, `KeyDown` | Lifecycle and input events. |

## 2. Archetype ECS (`World`, `ArchetypeTable`, `Query`)

### Creating Entities & Components

`World` accepts 2-, 3-, or 4-component generic spawn helpers so entities go directly into the matching archetype table without transitional allocations:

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

Empty entities can be created via `world.CreateEntity()`. Disposing `World` disposes all underlying native-aligned `ArchetypeTable` buffers; calling mutating/query methods after disposal throws `ObjectDisposedException`.

### Contiguous SoA Queries

`world.Query<T1, ...>()` iterates over matching archetype chunks, exposing flat `Span<T>` views for each component alongside `Entities`:

```csharp
foreach (var chunk in world.Query<Position2D, Velocity2D>())
{
    Span<Position2D> positions = chunk.Component1Span;
    Span<Velocity2D> velocities = chunk.Component2Span;

    for (int i = 0; i < chunk.Entities.Length; i++)
    {
        positions[i].X += velocities[i].Vx * 0.016f;
    }
}
```

## 3. Physics & Collision

### Built-In Physics Components

- `Position2D(float X, float Y)` and `Velocity2D(float Vx, float Vy)` and `Acceleration2D(float Ax, float Ay)`
- `AABB2D(float MinX, float MinY, float MaxX, float MaxY)` with `AABB2D.FromCenterAndExtents(...)` and `Overlaps(...)`
- `CircleCollider2D(float Radius)`
- `RigidBody2D` (`Mass`, `InvMass`, `Restitution`, `Drag`, `IsStatic`, plus `RigidBody2D.Dynamic(...)` and `RigidBody2D.Static(...)`)

### `SimdPhysicsSystem` & `CollisionSystem`

Add systems either to `engine.AddSystem(...)` or directly to `world.AddSystem(...)`:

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

For custom tight loops outside `ISystem`, `PhysicsKernels.IntegrateEuler(...)` and `CollisionKernels.CheckCollisionsAvx512(...)` can be called directly on `Span<float>` arrays.

## 4. `Glacier.Polaris` & `Glacier.Tensor` Interop

### Exporting/Importing State to DataFrames

`PolarisExtensions` snapshots `Position2D` and `Velocity2D` into a 5-column `DataFrame` (`EntityId`, `X`, `Y`, `Vx`, `Vy`) and writes updated coordinates back into `World`:

```csharp
using Glacier.Game.Interop;

var df = world.ExportToDataFrame(entitiesSpan);
// Analyze or filter trajectories in Glacier.Polaris, then apply updates:
world.ImportFromDataFrame(df);
```

### RL Observation & Action Tensors

`TensorExtensions` and `GpuGameBridge` connect ECS simulations to tensor workloads without manual marshaling loops:

```csharp
using Glacier.Game.Interop;

// Shape [N, 4]: (X, Y, Vx, Vy)
var observations = world.ToObservationTensor(entitiesSpan);

// Compute [N, 2] actions (deltaVx, deltaVy) and apply in bulk
world.ApplyActionTensor(entitiesSpan, actionsTensor);
```

## 5. GPU Rendering, Physics Solvers, Audio, Animation, Tilemaps & Assets (v2.0.0)

- **GPU-Driven Instanced Sprites (`GpuSpriteRenderer`)**: Enable `UseGpuSpriteRenderer = true` in `WindowConfig` (or instantiate `new GpuSpriteRenderer(gpuSwapchain)`) to draw up to 262k instanced quads per frame on Direct3D 12 (DXIL) or Vulkan (SPIR-V) with zero CPU framebuffer staging.
- **Parallel DAG Scheduling & Structural Buffers**: Implement `IScheduledSystem` to declare `Reads<T>()`, `Writes<T>()`, and `SystemStage` ordering; queue deferred structural changes cleanly via `EntityCommandBuffer.Playback(world)`.
- **BVH, CCD & XPBD Solvers**: Use `DynamicBvh2D`/`DynamicBvh3D` for O(log N) `QueryAabb`, `Raycast2D`/`3D`, and `ShapeCastCircle2D`, paired with `XpbdSolver2D` (`CcdBody2D` anti-tunneling + `DistanceJoint2D`) and `XpbdSolver3D`.
- **Audio, Animation, Tilemaps & Hot-Reload**: Load WAVs via `WavDecoder`, mix 32+ voices in real time with `AudioMixer` + `SpatialAudioSystem`, animate sprite sheets/skeletons via `SpriteAnimatorSystem` + `Skeleton3D`, build greedy-merged colliders from `TilemapChunk`, and stream asset updates automatically through `GameEngine.Assets`.

## 6. Building & Running Benchmarks

```bash
dotnet build Glacier.Game.slnx -c Release
dotnet test Glacier.Game.slnx -c Release

# Quick physical hardware benchmark
dotnet run --project benchmarks/Glacier.Game.Benchmarks/Glacier.Game.Benchmarks.csproj -c Release -- --standalone

# Full BenchmarkDotNet suite
dotnet run --project benchmarks/Glacier.Game.Benchmarks/Glacier.Game.Benchmarks.csproj -c Release
```
