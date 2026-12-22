# Tutorial 02: Glacier.Game v2.1.0 Deep Dive

`Glacier.Game` `v2.1.0` replaces sequential simulation loops and untextured CPU quads with a parallel ECS DAG, BVH/CCD/XPBD physics, instanced Direct3D 12 and Vulkan sprites, a lock-free audio mixer, and VRAM / Shared-UMA resident compute bridges. No third-party native wrappers sit between your C# code and the hardware—when something stalls, you own the exact line of code that caused it.

```mermaid
%%{init: {'theme': 'base', 'themeVariables': { 'background': '#0f1014', 'primaryColor': '#181a20', 'primaryTextColor': '#e2e8f0', 'primaryBorderColor': '#06b6d4', 'lineColor': '#06b6d4', 'secondaryColor': '#181a20', 'tertiaryColor': '#0f1014' }}}%%
flowchart LR
    DAG["SystemScheduler (Parallel DAG Waves)"] --> ECS["World (256-bit SoA + EntityCommandBuffer)"]
    DAG --> BVH["DynamicBvh2D / 3D + CCD + XpbdSolver2D / 3D"]
    DAG --> AUDIO["AudioMixer + SpatialAudioSystem (SPSC Ring)"]
    ECS --> RENDER["GpuSpriteRenderer (D3D12 DXIL / Vulkan SPIR-V)"]
    ECS --> CPU["GlacierGraphicsGameRenderer (CPU UV Fallback)"]
    ECS --> GPU["GpuGameBridge (CUDA / HIP / Vulkan / Metal 4 / CPU SIMD)"]
```

---

## 1. Parallel ECS DAG, Change Detection, and Deferred Commands

Calling `World.AddComponent` four times per entity used to migrate memory across four intermediate archetype tables. `World.BuildEntity()` stages components into unmanaged scratch memory and drops the entity straight into its final `ArchetypeTable` on `.Build()`.

```csharp
using Glacier.Game.Ecs;
using Glacier.Game.Physics;
using Glacier.Game.Rendering;

using var world = new World(initialCapacity: 8192);
uint lastSeenTick = world.Tick;

Entity runner = world.BuildEntity()
    .With(new Position2D(16f, 24f))
    .With(new Velocity2D(120f, 0f))
    .With(new AABB2D(-8f, -8f, 8f, 8f))
    .With(RigidBody2D.Dynamic(mass: 2.0f, restitution: 0.75f))
    .With(Color32.Cyan)
    .Build();

foreach (var chunk in world.Query<Position2D, Velocity2D>()
    .Without<CcdBody2D>()
    .ChangedSince<Position2D>(lastSeenTick))
{
    var pos = chunk.Component1Span;
    var vel = chunk.Component2Span;
    for (int i = 0; i < chunk.Count; i++)
    {
        pos[i].X += vel[i].X * (1f / 60f);
    }
}
```

### Scheduling Systems Without Data Races

Implement `IScheduledSystem` to declare component reads, writes, stages, and explicit `Before<T>()` or `After<T>()` edges. `SystemScheduler` compiles disjoint systems into parallel ThreadPool waves using Kahn's topological sort and falls back to serialization whenever write masks overlap.

```csharp
using Glacier.Game.Ecs;
using Glacier.Game.Physics;

public sealed class SpinSystem : IScheduledSystem
{
    public void Describe(ref SystemAccessBuilder access) =>
        access.InStage(SystemStage.Update)
              .Writes<Rotation2D>()
              .Reads<AngularVelocity2D>();

    public void Update(World world, float deltaTime)
    {
        foreach (var chunk in world.Query<Rotation2D, AngularVelocity2D>())
        {
            var rot = chunk.Component1Span;
            var ang = chunk.Component2Span;
            for (int i = 0; i < chunk.Count; i++)
                rot[i].AngleRadians += ang[i].RadiansPerSecond * deltaTime;
        }
    }
}
```

Structural mutations inside parallel waves belong in `EntityCommandBuffer`. Recording spawns or destroys into unmanaged memory keeps workers lock-free, and calling `ecb.Playback(world)` at a sync point applies every change with `0 B` of steady-state heap allocation once archetypes exist.

---

## 2. Dynamic BVH, Swept CCD, and XPBD Physics

Fast projectiles and thin walls share an old disagreement: Euler integration moves a bullet across a wall in one frame, and neither object notices the other was there. `Glacier.Game` solves that with three layers.

1. **`DynamicBvh2D` / `DynamicBvh3D`:** Flat unmanaged Surface-Area-Heuristic (SAH) trees with configurable `fatMargin` so small frame jitter skips tree rebuilds.
2. **`ContinuousCollision2D`:** Exact swept Time-Of-Impact (`SweepCircles` and `SweepAabbs`) returning `toi` in `[0, 1]` and contact normals.
3. **`XpbdSolver2D` / `XpbdSolver3D`:** Substepped position-based solver reading `RigidBody2D`, `CcdBody2D`, `PhysicsMaterial2D`, and `DistanceJoint2D` (`Compliance = 0f` for stiff constraints, positive values for soft springs).

```csharp
using System.Numerics;
using Glacier.Game.Collision;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;

using var world = new World();
using var collision = new CollisionSystem(cellSize: 64f, cellCount: 256, maxEntities: 1024)
{
    UseBvhBroadphase = true
};
using var solver = new XpbdSolver2D(collision, substeps: 4) { GravityY = 980f };

Entity wall = world.CreateEntity(
    new Position2D(100f, 0f),
    AABB2D.FromCenterAndExtents(0f, 0f, 2f, 200f),
    RigidBody2D.Static(restitution: 0f));

Entity round = world.BuildEntity()
    .With(new Position2D(0f, 0f))
    .With(new Velocity2D(9000f, 0f))
    .With(new CircleCollider2D(4f))
    .With(RigidBody2D.Dynamic(mass: 1f, restitution: 0.2f, drag: 0f))
    .With(new CcdBody2D(enabled: true, motionThreshold: 0.5f))
    .Build();

collision.Update(world, 1f / 60f);
solver.Update(world, 1f / 60f);

// Query the same BVH directly for line-of-sight or swept circle casts
if (collision.Bvh.Raycast2D(Vector2.Zero, Vector2.UnitX, 150f, uint.MaxValue, out RaycastHit2D hit, world))
{
    float hitDistance = hit.Distance;
}
```

The trade-off is simple: setting `Substeps = 8` keeps 100:1 mass-ratio joints calm under heavy gravity at roughly twice the CPU cost of `Substeps = 4`. Measure your frame budget before cranking substeps up to hide a bad constraint layout.

---

## 3. GPU-Driven Instanced Sprites and Headless Pixel Rasterization

`GameEngine` switches between two `ITexturedRenderer` implementations depending on `WindowConfig`:

| Mode | Renderer Class | Backing Surface | Best Fit |
| :--- | :--- | :--- | :--- |
| `UseGpuSpriteRenderer = true` | `GpuSpriteRenderer` | `IGpuSwapchain` (D3D12 DXIL or Vulkan SPIR-V) | Live GPU rendering up to `262,144` instances/frame |
| Default / `Headless = true` | `GlacierGraphicsGameRenderer` | `LinearFramebuffer` + optional `SoftwareSwapchain` | CI pixel assertions, PNG snapshots, software fallback |

`GpuSpriteRenderer` checks `swapchain.BackendKind` and native device/queue pointers upfront. Pass a software swapchain or a zeroed native handle and it throws `PlatformNotSupportedException` instead of pretending to run on hardware.

```csharp
using System.Numerics;
using Glacier.Game.Rendering;

using var renderer = new GlacierGraphicsGameRenderer(320, 240);
byte[] checkerboard =
{
    255, 0, 0, 255,     0, 255, 255, 255,
    0, 255, 255, 255,   255, 0, 0, 255
};
int texId = renderer.CreateTexture(2, 2, checkerboard, new SamplerDesc(TextureFilter.Nearest));

using var batch = new SpriteBatch(renderer, maxQuads: 64);
batch.Begin(Matrix3x2.Identity);
batch.DrawSprite(
    texId,
    x: 160f, y: 120f, width: 64f, height: 64f,
    rotationRadians: MathF.PI * 0.25f, originX: 0.5f, originY: 0.5f,
    color: Color32.White);
batch.End();
renderer.Present();

byte[] pngBytes = renderer.EncodeToPng();
```

---

## 4. SIMD Audio Mixing, Animation, Tilemaps, and Asset Hot-Reload

### Lock-Free SPSC Audio Mixing

`AudioMixer` allocates voice slots in unmanaged memory, drains a fixed command ring on the audio thread, mixes stereo voices with `Vector512<float>` / `Vector256<float>` gain, and pushes frames straight into an `IAudioStream` SPSC ring buffer via `PumpToStream`. Pair it with `SpatialAudioSystem` (`AudioListener2D` / `SpatialAudioEmitter`) for distance attenuation and Doppler pitch shifts, or with `SimulatedAudioDevice` in headless tests.

```csharp
using Glacier.Desktop.Audio.Simulated;
using Glacier.Game.Audio;

using var mixer = new AudioMixer(sampleRate: 48000, channels: 2, maxVoices: 32);
using var stream = new SimulatedAudioDevice(sampleRate: 48000, channels: 2, bufferCapacity: 8192);
stream.Start();

AudioClip tone = AudioClip.CreateSineWave(440f, 0.25f, volume: 0.5f, sampleRate: 48000, channels: 2);
int clipId = mixer.RegisterClip(tone);
ulong voice = mixer.Play(clipId, volume: 0.8f, pan: -0.5f, pitch: 1.0f, loop: false);

int framesPumped = mixer.PumpToStream(stream);
int drainedSamples = stream.Drain(framesPumped * 2);
```

### Tilemaps, Skeletal Animation, and Debounced Hot-Reload

- **Greedy Tilemap Colliders (`TilemapChunk`):** `chunk.BuildMergedColliders(world)` merges adjacent solid tiles into minimal `AABB2D` entities, while `chunk.EmitRenderInstances(...)` packs visible tiles into `SpriteInstanceData` spans.
- **2D/3D Animation (`SpriteAnimatorSystem`, `Skeleton3D`):** `SpriteSheetAtlas` maps grid frames onto `SpriteComponent` UVs, and `Skeleton3D.EvaluatePose(clip, elapsed, locals, worlds, skins)` writes hierarchy matrices into caller-provided `Span<T>` buffers with zero allocations.
- **Generational Assets (`AssetServer`):** `LoadTexture`, `LoadAudio`, and `LoadRawBytes` hand out `AssetHandle<T>` pairs carrying slot IDs and generation counters. Enable `EnableHotReload(true)` and call `PollHotReloads()` on the main thread; stale handles after `Unload` return `null` instead of crashing into recycled slots.

---

## 5. Multi-Backend GPU Compute and ML Interop

`GpuGameBridge` runs particle physics across `CpuSimd`, `Cuda` (PTX), `Hip` (ROCm COv5 HSACO), and `Vulkan` (SPIR-V). Host-backed `SimulateParticles(positions, velocities, ...)` copies spans across PCIe on every step, which explains why 100k particles over host round-trips clock `0.820 ms/step` on CUDA while CPU AVX-512 sits at `0.025 ms/step`.

For RL training loops, leave state inside VRAM:

- Allocate `GpuBuffer<float>` buffers on CUDA or HIP and call `SimulateParticlesResident`.
- Pack `[N, 4]` observations straight into a `DeviceResidentTensor<float>` via `PackDeviceObservations` and feed `[N, 2]` policy outputs back through `ApplyDeviceActions`.
- Export and import ECS columns to `Glacier.Polaris` via `world.ExportToDataFrame()` and `world.ImportFromDataFrame(df)` without boxing cells.

---

## Next Steps

- Run the non-GPU verification suite to confirm headless rendering, XPBD invariants, DAG determinism, and audio mixing locally:
  ```powershell
  dotnet test Glacier.Game.slnx -c Release -p:NuGetAudit=false --filter "Hardware!=Gpu"
  ```
- Inspect [`docs/benchmarks.md`](../benchmarks.md) for measured Release timings across Zen 5 AVX-512, RTX 4060 CUDA/Vulkan, and Radeon 890M ROCm/HIP.
- Open [`samples/Glacier.Game.Sample/Program.cs`](../../samples/Glacier.Game.Sample/Program.cs) to see the ECS loop, spatial collision, and headless benchmark wired end to end.
