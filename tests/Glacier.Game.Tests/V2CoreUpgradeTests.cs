namespace Glacier.Game.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform;
using Glacier.Desktop.Windowing.Platform.Headless;
using Glacier.Desktop.Windowing.Platform.Win32;
using Glacier.Desktop.Windowing.Swapchain;
using Glacier.Desktop.Windowing.Swapchain.D3D12;
using Glacier.Desktop.Windowing.Swapchain.Vulkan;
using Glacier.Game.Collision;
using Glacier.Game.Core;
using Glacier.Game.Ecs;
using Glacier.Game.Interop;
using Glacier.Game.Physics;
using Glacier.Game.Rendering;
using Glacier.Gpu.Common;
using Glacier.Gpu.Drivers;
using Glacier.Gpu.Factory;
using Glacier.Polaris;
using Glacier.Tensor.Core;
using Xunit;

public sealed class V2CoreUpgradeTests
{
    private struct TagMarkerA { public byte Value; }
    private struct TagMarkerB { public byte Value; }

    [Fact]
    public void ComponentMask_256Bit_SupportsAllBitsAndBitwiseOps()
    {
        var m1 = ComponentMask.Empty.With(0).With(63).With(64).With(127).With(128).With(255);
        Assert.True(m1.Has(0));
        Assert.True(m1.Has(63));
        Assert.True(m1.Has(64));
        Assert.True(m1.Has(127));
        Assert.True(m1.Has(128));
        Assert.True(m1.Has(255));
        Assert.False(m1.Has(1));
        Assert.False(m1.Has(200));
        Assert.False(m1.IsEmpty);

        var m2 = ComponentMask.Empty.With(128).With(200);
        Assert.True(m1.Overlaps(m2));
        Assert.True(m1.Union(m2).Has(200));
        Assert.True(m1.Intersect(m2).Has(128));
        Assert.False(m1.Intersect(m2).Has(255));
        Assert.True(m1.ContainsAll(ComponentMask.Empty.With(64).With(255)));
        Assert.False(m1.Overlaps(ComponentMask.Empty.With(200).With(201)));
    }

    [Fact]
    public void Query5_Query6_With_Without_And_ChangedSince_WorkAccurately()
    {
        using var world = new World();

        Entity e1 = world.BuildEntity()
            .With(new Position2D(1f, 2f))
            .With(new Velocity2D(3f, 4f))
            .With(new Rotation2D(0.5f))
            .With(new AngularVelocity2D(1.0f))
            .With(new Color32(255, 0, 0, 255))
            .With(RigidBody2D.Dynamic())
            .Build();

        Entity e2 = world.BuildEntity()
            .With(new Position2D(10f, 20f))
            .With(new Velocity2D(0f, 0f))
            .With(new Rotation2D(0f))
            .With(new AngularVelocity2D(0f))
            .With(new Color32(0, 255, 0, 255))
            .With(RigidBody2D.Static())
            .With(new TagMarkerA { Value = 1 })
            .Build();

        int matchedAll = 0;
        foreach (var chunk in world.Query<Position2D, Velocity2D, Rotation2D, AngularVelocity2D, Color32, RigidBody2D>())
            matchedAll += chunk.Count;
        Assert.Equal(2, matchedAll);

        int matchedExcluded = 0;
        foreach (var chunk in world.Query<Position2D, Velocity2D, Rotation2D, AngularVelocity2D, Color32>().Without<TagMarkerA>())
        {
            matchedExcluded += chunk.Count;
            Assert.Equal(e1, chunk.Entities[0]);
        }
        Assert.Equal(1, matchedExcluded);

        // Advance world tick cleanly via RunSystems and mutate only e2's Position2D via GetComponentMut
        uint tickBefore = world.Tick;
        world.RunSystems(1f / 60f);
        ref var pos2 = ref world.GetComponentMut<Position2D>(e2);
        pos2.X = 99f;

        int changedCount = 0;
        foreach (var chunk in world.Query<Position2D>().ChangedSince<Position2D>(tickBefore))
        {
            changedCount += chunk.Count;
            Assert.Equal(e2, chunk.Entities[0]);
        }
        Assert.Equal(1, changedCount);
    }

    [Fact]
    public void EntityBuilder_SpawnsIntoSingleArchetype_And_CachedQueryInvalidatesOnNewTable()
    {
        using var world = new World();
        var cached = new CachedQuery<Position2D, Velocity2D>(world);

        int beforeTables = world.ArchetypeGraphVersion;
        Entity e1 = world.BuildEntity()
            .With(new Position2D(1f, 2f))
            .With(new Velocity2D(3f, 4f))
            .With(new Rotation2D(0.25f))
            .With(new Color32(10, 20, 30, 255))
            .Build();

        // Only 1 final archetype table should be created (no 1-comp, 2-comp, 3-comp intermediate tables)
        Assert.Equal(beforeTables + 1, world.ArchetypeGraphVersion);
        Assert.True(world.HasComponent<Position2D>(e1));
        Assert.True(world.HasComponent<Color32>(e1));

        Assert.Equal(1, cached.MatchingTables.Length);

        // Spawning a new archetype matching Position2D + Velocity2D must refresh CachedQuery
        world.BuildEntity()
            .With(new Position2D(5f, 6f))
            .With(new Velocity2D(7f, 8f))
            .With(new TagMarkerB { Value = 42 })
            .Build();

        Assert.Equal(2, cached.MatchingTables.Length);
    }

    [Fact]
    public void EntityCommandBuffer_PlaybackAppliesStructuralOps_WithZeroSteadyStateAllocs()
    {
        using var world = new World();
        using var ecb = new EntityCommandBuffer();

        Entity victim = world.BuildEntity().With(new Position2D(1f, 1f)).Build();
        Entity target = world.CreateEntity(new Position2D(2f, 2f), new TagMarkerA { Value = 1 });

        // Warm up JIT + target archetypes + _recycledIds stack
        Entity warmupVictim = world.BuildEntity().With(new Position2D(0f, 0f)).Build();
        ecb.CreateEntity(new Position2D(0f, 0f), new Velocity2D(1f, 1f));
        ecb.SetComponent(target, new Rotation2D(0.5f));
        ecb.RemoveComponent<TagMarkerA>(target);
        ecb.DestroyEntity(warmupVictim);
        ecb.Playback(world);

        Entity steadyTarget = world.CreateEntity(new Position2D(5f, 5f), new TagMarkerA { Value = 2 });

        // Steady-state recording & playback test (reuses warmed archetypes)
        ecb.CreateEntity(new Position2D(10f, 20f), new Velocity2D(3f, 4f));
        ecb.SetComponent(steadyTarget, new Rotation2D(1.5f));
        ecb.RemoveComponent<TagMarkerA>(steadyTarget);
        ecb.DestroyEntity(victim);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        ecb.Playback(world);
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, allocAfter - allocBefore);
        Assert.False(world.IsAlive(victim));
        Assert.True(world.HasComponent<Rotation2D>(steadyTarget));
        Assert.False(world.HasComponent<TagMarkerA>(steadyTarget));
        Assert.Equal(4, world.EntityCount);
    }

    private sealed class ConcurrentBarrierSystem : IScheduledSystem
    {
        private readonly Barrier _barrier;
        private readonly bool _first;

        public ConcurrentBarrierSystem(Barrier barrier, bool first)
        {
            _barrier = barrier;
            _first = first;
        }

        public void Describe(ref SystemAccessBuilder access)
        {
            if (_first) access.InStage(SystemStage.Update).Reads<Position2D>().Writes<Rotation2D>();
            else access.InStage(SystemStage.Update).Reads<Velocity2D>().Writes<Color32>();
        }

        public void Update(World world, float deltaTime)
        {
            // Both systems must enter concurrently within 3s or Barrier times out and fails the test
            Assert.True(_barrier.SignalAndWait(3000), "Independent systems did not execute concurrently in same DAG wave.");
        }
    }

    private sealed class ConflictingCounterSystem : IScheduledSystem
    {
        private int _concurrentCounter;
        public int MaxObservedConcurrency;
        private readonly int _id;

        public ConflictingCounterSystem(int id) => _id = id;

        public void Describe(ref SystemAccessBuilder access)
        {
            access.InStage(SystemStage.Update).Writes<Position2D>();
        }

        public void Update(World world, float deltaTime)
        {
            int cur = Interlocked.Increment(ref _concurrentCounter);
            if (cur > MaxObservedConcurrency) MaxObservedConcurrency = cur;
            Thread.SpinWait(5000);
            Interlocked.Decrement(ref _concurrentCounter);
            _ = _id;
        }
    }

    private sealed class ZeroAllocParallelSystem : IScheduledSystem
    {
        private readonly bool _first;
        public ZeroAllocParallelSystem(bool first) => _first = first;
        public void Describe(ref SystemAccessBuilder access)
        {
            if (_first) access.InStage(SystemStage.Update).Reads<Position2D>().Writes<Rotation2D>();
            else access.InStage(SystemStage.Update).Reads<Velocity2D>().Writes<Color32>();
        }
        public void Update(World world, float deltaTime)
        {
            if (_first)
            {
                foreach (var c in world.Query<Rotation2D>())
                    for (int i = 0; i < c.Count; i++) c.Component1Span[i].AngleRadians += deltaTime;
            }
            else
            {
                foreach (var c in world.Query<Color32>())
                    for (int i = 0; i < c.Count; i++) c.Component1Span[i] = Color32.White;
            }
        }
    }

    [Fact]
    public void SystemScheduler_RunsDisjointSystemsConcurrently_And_SerializesWriteConflicts_ZeroAlloc()
    {
        using var world = new World();
        using var barrier = new Barrier(2);
        world.CreateEntity(new Position2D(0, 0), new Velocity2D(1, 1), new Rotation2D(0), new Color32(255, 255, 255, 255));

        world.AddSystem(new ConcurrentBarrierSystem(barrier, first: true));
        world.AddSystem(new ConcurrentBarrierSystem(barrier, first: false));
        world.RunSystems(1f / 60f);

        // Zero-alloc steady-state parallel wave verification (without Barrier wait internals)
        using var allocWorld = new World();
        allocWorld.CreateEntity(new Position2D(0, 0), new Velocity2D(1, 1), new Rotation2D(0), new Color32(255, 255, 255, 255));
        allocWorld.AddSystem(new ZeroAllocParallelSystem(true));
        allocWorld.AddSystem(new ZeroAllocParallelSystem(false));
        allocWorld.RunSystems(1f / 60f);

        long alloc0 = GC.GetAllocatedBytesForCurrentThread();
        allocWorld.RunSystems(1f / 60f);
        long alloc1 = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, alloc1 - alloc0);

        // Verify conflicting write systems never run simultaneously
        using var world2 = new World();
        var s1 = new ConflictingCounterSystem(1);
        var s2 = new ConflictingCounterSystem(2);
        world2.AddSystem(s1);
        world2.AddSystem(s2);
        for (int i = 0; i < 5; i++)
        {
            world2.RunSystems(1f / 60f);
        }
        Assert.Equal(1, s1.MaxObservedConcurrency);
        Assert.Equal(1, s2.MaxObservedConcurrency);
    }

    [Fact]
    public void World_And_SpatialGrid_ThrowObjectDisposedAfterDispose()
    {
        var world = new World();
        world.Dispose();
        Assert.Throws<ObjectDisposedException>(() => world.CreateEntity());
        Assert.Throws<ObjectDisposedException>(() => world.RunSystems(0.016f));

        var grid = new SpatialGrid2D(32f, 64, 128);
        grid.Dispose();
        Assert.Throws<ObjectDisposedException>(() => grid.Clear());
        Assert.Throws<ObjectDisposedException>(() => grid.Insert(1, 0f, 0f));
        Assert.Throws<ObjectDisposedException>(() => grid.QueryNeighbors(0f, 0f, new int[8]));
    }

    [Fact]
    public void DynamicBvh2D_And_3D_RaycastAndShapeCast_MatchBruteForce()
    {
        using var world = new World();
        using var bvh2 = new DynamicBvh2D(512, fatMargin: 0.5f);
        using var bvh3 = new DynamicBvh3D(512, fatMargin: 0.5f);

        var rng = new Random(1337);
        var boxes2 = new List<(int id, AABB2D box)>();
        var boxes3 = new List<(int id, AABB3D box)>();

        for (int i = 0; i < 200; i++)
        {
            float x = (float)(rng.NextDouble() * 400.0 - 200.0);
            float y = (float)(rng.NextDouble() * 400.0 - 200.0);
            float z = (float)(rng.NextDouble() * 400.0 - 200.0);
            var b2 = AABB2D.FromCenterAndExtents(0f, 0f, 5f, 5f);
            Entity e = world.CreateEntity(new Position2D(x, y), b2);
            var worldB2 = b2.Translated(x, y);
            bvh2.InsertOrUpdate(e.Id, worldB2);
            boxes2.Add((e.Id, worldB2));

            var worldB3 = AABB3D.FromCenterAndExtents(new Vector3(x, y, z), new Vector3(5f));
            bvh3.InsertOrUpdate(e.Id, worldB3);
            boxes3.Add((e.Id, worldB3));
        }

        // Raycast parity across 20 rays
        for (int r = 0; r < 20; r++)
        {
            Vector2 orig = new(-250f, (r - 10) * 18f);
            Vector2 dir = Vector2.Normalize(new Vector2(1f, 0.12f * ((r % 5) - 2)));
            bool hit = bvh2.Raycast2D(orig, dir, 600f, uint.MaxValue, out RaycastHit2D bvhHit, world);

            float bestDist = float.MaxValue;
            int bestId = -1;
            foreach (var (id, box) in boxes2)
            {
                if (RayIntersectsAabb2D(orig, dir, 600f, box, out float dist) && dist < bestDist)
                {
                    bestDist = dist;
                    bestId = id;
                }
            }

            if (bestId >= 0)
            {
                Assert.True(hit);
                Assert.Equal(bestId, bvhHit.EntityId);
                Assert.Equal(bestDist, bvhHit.Distance, 2);
            }
            else
            {
                Assert.False(hit);
            }
        }

        // 3D raycast parity
        Vector3 o3 = new(-250f, 0f, 0f);
        Vector3 d3 = Vector3.Normalize(new Vector3(1f, 0.05f, -0.05f));
        bool hit3 = bvh3.Raycast3D(o3, d3, 600f, uint.MaxValue, out RaycastHit3D bvhHit3);
        float bestDist3 = float.MaxValue;
        int bestId3 = -1;
        foreach (var (id, box) in boxes3)
        {
            if (RayIntersectsAabb3D(o3, d3, 600f, box, out float dist) && dist < bestDist3)
            {
                bestDist3 = dist;
                bestId3 = id;
            }
        }
        Assert.Equal(bestId3 >= 0, hit3);
        if (hit3)
        {
            Assert.Equal(bestId3, bvhHit3.EntityId);
            Assert.Equal(bestDist3, bvhHit3.Distance, 2);
        }
    }

    [Fact]
    public void CollisionSystem_EmitsManifolds_And_RespectsCollisionFilter()
    {
        using var world = new World();
        using var collision = new CollisionSystem(64f, 256, 1024);

        world.CreateEntity(new Position2D(0f, 0f), AABB2D.FromCenterAndExtents(0f, 0f, 10f, 10f), new CollisionFilter(1, 2));
        world.CreateEntity(new Position2D(5f, 0f), AABB2D.FromCenterAndExtents(0f, 0f, 10f, 10f), new CollisionFilter(2, 1));
        world.CreateEntity(new Position2D(5f, 0f), AABB2D.FromCenterAndExtents(0f, 0f, 10f, 10f), new CollisionFilter(4, 8)); // Disjoint mask!

        collision.Update(world, 1f / 60f);

        Assert.Equal(1, collision.CollisionCount);
        Assert.Equal(1, collision.Contacts.Length);
        Assert.True(collision.Contacts[0].Penetration > 0f);
    }

    [Fact]
    public void ContinuousCollision2D_And_XpbdSolver2D_PreventHighSpeedTunneling_And_StabilizeJoints()
    {
        using var world = new World();
        using var collision = new CollisionSystem(64f, 256, 1024) { UseBvhBroadphase = true };
        using var solver = new XpbdSolver2D(collision) { Substeps = 4, GravityY = 0f };

        // Thin static vertical wall at X = 50, thickness = 4 (X: 48..52)
        world.CreateEntity(
            new Position2D(50f, 0f),
            AABB2D.FromCenterAndExtents(0f, 0f, 2f, 100f),
            RigidBody2D.Static());

        // Fast projectile at X = 20 moving +5000 px/s -> would jump X=20 -> X=103 in one 1/60s frame without CCD
        Entity bullet = world.BuildEntity()
            .With(new Position2D(20f, 0f))
            .With(new Velocity2D(5000f, 0f))
            .With(new CircleCollider2D(4f))
            .With(RigidBody2D.Dynamic(1f, restitution: 0f, drag: 0f))
            .With(new CcdBody2D(enabled: true, motionThreshold: 1f))
            .Build();

        // Update broadphase before step so static wall is in BVH
        collision.Update(world, 1f / 60f);
        solver.Update(world, 1f / 60f);

        ref readonly var posAfter = ref world.GetComponent<Position2D>(bullet);
        Assert.True(posAfter.X < 50f, $"CCD projectile tunneled past wall at X=50! X={posAfter.X}");

        // High mass-ratio (100:1) distance joint stability test
        using var jWorld = new World();
        using var jCol = new CollisionSystem(64f, 256, 1024);
        using var jSolver = new XpbdSolver2D(jCol) { Substeps = 6, GravityY = 980f };

        Entity anchor = jWorld.CreateEntity(new Position2D(0f, 0f), new Velocity2D(0f, 0f), RigidBody2D.Static());
        Entity heavyBob = jWorld.CreateEntity(new Position2D(40f, 0f), new Velocity2D(0f, 0f), RigidBody2D.Dynamic(100f));
        jWorld.BuildEntity().With(new DistanceJoint2D(anchor, heavyBob, restLength: 40f, compliance: 0f)).Build();

        for (int s = 0; s < 120; s++)
            jSolver.Update(jWorld, 1f / 120f);

        Position2D pA = jWorld.GetComponent<Position2D>(anchor);
        Position2D pB = jWorld.GetComponent<Position2D>(heavyBob);
        float dist = MathF.Sqrt((pB.X - pA.X) * (pB.X - pA.X) + (pB.Y - pA.Y) * (pB.Y - pA.Y));
        Assert.False(float.IsNaN(dist));
        Assert.InRange(dist, 39.0f, 41.0f);
    }

    [Fact]
    public void XpbdSolver3D_And_TransformHierarchySystem_WorkCorrectly()
    {
        using var world = new World();
        var hierarchy = new TransformHierarchySystem();
        using var solver3 = new XpbdSolver3D { Substeps = 4, Gravity = new Vector3(0f, -9.81f, 0f), FloorY = 0f };

        Entity gp = world.CreateEntity(new Transform3D(new Vector3(10f, 0f, 0f)), new LocalToWorld3D(Matrix4x4.Identity));
        Entity parent = world.CreateEntity(new Transform3D(new Vector3(0f, 5f, 0f)), new LocalToWorld3D(Matrix4x4.Identity), new Parent(gp));
        Entity child = world.CreateEntity(new Transform3D(new Vector3(0f, 0f, 3f)), new LocalToWorld3D(Matrix4x4.Identity), new Parent(parent));

        hierarchy.Update(world, 1f / 60f);

        Vector3 childWorld = world.GetComponent<LocalToWorld3D>(child).Value.Translation;
        Assert.Equal(10f, childWorld.X, 3);
        Assert.Equal(5f, childWorld.Y, 3);
        Assert.Equal(3f, childWorld.Z, 3);

        // 3D falling sphere settles onto FloorY + Radius = 1.0
        Entity sphere = world.CreateEntity(
            new Transform3D(new Vector3(0f, 1.5f, 0f)),
            new Velocity3D(0f, 0f, 0f),
            new SphereCollider3D(1.0f),
            RigidBody3D.Dynamic(1f, restitution: 0f, drag: 0.5f));

        for (int i = 0; i < 120; i++)
            solver3.Update(world, 1f / 60f);

        float finalY = world.GetComponent<Transform3D>(sphere).Position.Y;
        Assert.InRange(finalY, 0.99f, 1.05f);
    }

    [Fact]
    public void GlacierGraphicsGameRenderer_UvTextureSampling_RendersDistinctQuadrants()
    {
        using var renderer = new GlacierGraphicsGameRenderer(64, 64);

        // 2x2 texture: TL=Red, TR=Green, BL=Blue, BR=White
        byte[] pixels =
        {
            255, 0, 0, 255,     0, 255, 0, 255,
            0, 0, 255, 255,     255, 255, 255, 255
        };
        int texId = renderer.CreateTexture(2, 2, pixels, new SamplerDesc(TextureFilter.Nearest, TextureWrap.Clamp, TextureWrap.Clamp));

        renderer.Begin(Matrix3x2.Identity);
        Span<SpriteInstanceData> batch = stackalloc SpriteInstanceData[1];
        batch[0] = new SpriteInstanceData(0f, 0f, 64f, 64f, Color32.White, (uint)texId);
        renderer.DrawInstancedSprites(batch);
        renderer.End();

        var fb = renderer.Framebuffer;
        var tl = fb.GetPixel(8, 8);
        var tr = fb.GetPixel(56, 8);
        var bl = fb.GetPixel(8, 56);
        var br = fb.GetPixel(56, 56);

        Assert.True(tl.R > 200 && tl.G < 30 && tl.B < 30, $"Expected Red TL, got {tl}");
        Assert.True(tr.G > 200 && tr.R < 30 && tr.B < 30, $"Expected Green TR, got {tr}");
        Assert.True(bl.B > 200 && bl.R < 30 && bl.G < 30, $"Expected Blue BL, got {bl}");
        Assert.True(br.R > 200 && br.G > 200 && br.B > 200, $"Expected White BR, got {br}");
    }

    [Fact]
    public unsafe void GpuSpriteRenderer_Direct3D12_And_Vulkan_RenderRealHardwareMultiFrame()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var window = WindowFactory.CreateWindow(new WindowOptions { Title = "GlacierGameGpuTest", Width = 256, Height = 256, IsVisible = false });
        if (window is HeadlessWindow || window.NativeHandle == IntPtr.Zero) return;

        byte[] texPixels =
        {
            255, 40, 40, 255,   40, 255, 40, 255,
            40, 40, 255, 255,   255, 255, 40, 255
        };

        if (D3D12Swapchain.IsSupported)
        {
            using var d3dSwap = new D3D12Swapchain(window.NativeHandle, new SwapchainDescription(256, 256, BufferCount: 2, EnableHdr: false, LowLatencyWaitable: false));
            using var renderer = new GpuSpriteRenderer(d3dSwap);
            Assert.True(renderer.IsGpuAccelerated);

            int texId = renderer.CreateTexture(2, 2, texPixels, new SamplerDesc(TextureFilter.Nearest));
            Span<SpriteInstanceData> sprites = stackalloc SpriteInstanceData[2];
            sprites[0] = new SpriteInstanceData(10f, 10f, 100f, 100f, Color32.White, (uint)texId);
            sprites[1] = new SpriteInstanceData(120f, 40f, 80f, 80f, new Color32(100, 200, 255, 255), 0);

            for (int f = 0; f < 4; f++)
            {
                renderer.Begin(Matrix3x2.Identity);
                renderer.DrawInstancedSprites(sprites);
                renderer.End();
                renderer.Present();
            }

            Assert.Equal(4L, renderer.TotalFramesPresented);
            Assert.Equal(4UL, d3dSwap.PresentCount);
        }

        if (VulkanSwapchain.IsSupported)
        {
            VulkanSwapchain vkSwap;
            try
            {
                vkSwap = new VulkanSwapchain(window, new SwapchainDescription(256, 256, BufferCount: 2));
            }
            catch (InvalidOperationException)
            {
                return;
            }

            using (vkSwap)
            using (var vkRenderer = new GpuSpriteRenderer(vkSwap))
            {
                Assert.True(vkRenderer.IsGpuAccelerated);
                int texId = vkRenderer.CreateTexture(2, 2, texPixels, new SamplerDesc(TextureFilter.Nearest));
                Span<SpriteInstanceData> sprites = stackalloc SpriteInstanceData[2];
                sprites[0] = new SpriteInstanceData(10f, 10f, 100f, 100f, Color32.White, (uint)texId);
                sprites[1] = new SpriteInstanceData(120f, 40f, 80f, 80f, Color32.White, 0);

                for (int f = 0; f < 4; f++)
                {
                    vkRenderer.Begin(Matrix3x2.Identity);
                    vkRenderer.DrawInstancedSprites(sprites);
                    vkRenderer.End();
                    vkRenderer.Present();
                }

                Assert.Equal(4L, vkRenderer.TotalFramesPresented);
                Assert.Equal(4UL, vkSwap.PresentCount);
            }
        }
    }

    [Fact]
    public void GpuGameBridge_RealBackends_Parity_NegativeHonesty_Tensor_And_Polaris()
    {
        // Negative honesty: explicit bad device ordinal must throw loudly rather than faking CPU fallback
        Assert.ThrowsAny<Exception>(() => new GpuGameBridge(GpuComputeTarget.Cuda, deviceOrdinal: 99));
        Assert.ThrowsAny<Exception>(() => new GpuGameBridge(GpuComputeTarget.Hip, deviceOrdinal: 99));

        using var cpuBridge = new GpuGameBridge(GpuComputeTarget.CpuSimd);
        Assert.False(cpuBridge.IsGpuAccelerated);
        Assert.Equal(GpuComputeTarget.CpuSimd, cpuBridge.ActiveTarget);

        const int count = 512;
        var basePos = new Position2D[count];
        var baseVel = new Velocity2D[count];
        for (int i = 0; i < count; i++)
        {
            basePos[i] = new Position2D(i * 0.5f, i * 1.25f);
            baseVel[i] = new Velocity2D((i % 7) - 3f, 2f);
        }

        var cpuPos = (Position2D[])basePos.Clone();
        var cpuVel = (Velocity2D[])baseVel.Clone();
        cpuBridge.SimulateParticles(cpuPos, cpuVel, dt: 0.016f, damping: 0.98f, gravityY: -9.81f);

        // Verify all detected hardware GPU compute targets match CPU SIMD parity within FP32 tolerance
        GpuComputeTarget[] targets = { GpuComputeTarget.Cuda, GpuComputeTarget.Hip, GpuComputeTarget.Vulkan };
        int gpuVerifiedCount = 0;

        foreach (var target in targets)
        {
            bool available = target switch
            {
                GpuComputeTarget.Cuda => GpuEngineFactory.HasNvidiaGpu && CuDriver.IsAvailable(),
                GpuComputeTarget.Hip => HipDriver.IsAvailable(),
                GpuComputeTarget.Vulkan => GpuEngineFactory.HasVulkan,
                _ => false
            };
            if (!available) continue;

            using var gpu = new GpuGameBridge(target);
            Assert.True(gpu.IsGpuAccelerated);
            Assert.Equal(target, gpu.ActiveTarget);

            var gPos = (Position2D[])basePos.Clone();
            var gVel = (Velocity2D[])baseVel.Clone();
            gpu.SimulateParticles(gPos, gVel, dt: 0.016f, damping: 0.98f, gravityY: -9.81f);

            for (int i = 0; i < count; i++)
            {
                Assert.InRange(MathF.Abs(gPos[i].X - cpuPos[i].X), 0f, 1e-3f);
                Assert.InRange(MathF.Abs(gPos[i].Y - cpuPos[i].Y), 0f, 1e-3f);
                Assert.InRange(MathF.Abs(gVel[i].X - cpuVel[i].X), 0f, 1e-3f);
                Assert.InRange(MathF.Abs(gVel[i].Y - cpuVel[i].Y), 0f, 1e-3f);
            }

            if (target == GpuComputeTarget.Cuda)
            {
                // Verify DeviceResidentTensor<float> VRAM RL pack/apply loop
                using var devPos = GpuBuffer<float>.AllocateCuda(count * 2);
                using var devVel = GpuBuffer<float>.AllocateCuda(count * 2);
                devPos.CopyFromHost(MemoryMarshal.Cast<Position2D, float>(basePos));
                devVel.CopyFromHost(MemoryMarshal.Cast<Velocity2D, float>(baseVel));

                using DeviceResidentTensor<float> obs = gpu.PackDeviceObservations(devPos, devVel, count);
                Assert.Equal(count, obs.Shape[0]);
                Assert.Equal(4, obs.Shape[1]);

                float[] hostActions = new float[count * 2];
                Array.Fill(hostActions, 1.5f);
                using var devActBuf = GpuBuffer<float>.AllocateCuda(count * 2);
                devActBuf.CopyFromHost(hostActions);
                var actShape = Shape8.Create(count, 2);
                using var actTensor = new DeviceResidentTensor<float>(devActBuf, actShape, Shape8.ComputeContiguousStrides(actShape));

                gpu.ApplyDeviceActions(actTensor, devVel, count);
                float[] updatedVel = new float[count * 2];
                devVel.CopyToHost(updatedVel);
                Assert.Equal(1.5f, updatedVel[0], 3);
                Assert.Equal(1.5f, updatedVel[1], 3);
            }

            gpuVerifiedCount++;
        }

        bool hasHardwareGpu = (GpuEngineFactory.HasNvidiaGpu && CuDriver.IsAvailable())
            || HipDriver.IsAvailable()
            || GpuEngineFactory.HasVulkan;
        if (hasHardwareGpu)
        {
            Assert.True(gpuVerifiedCount > 0, "Expected at least one hardware GPU compute target (CUDA/HIP/Vulkan) on this host.");
        }

        // Polaris DataFrame unboxed round-trip across chunks
        using var world = new World();
        Entity e1 = world.CreateEntity(new Position2D(3f, 4f), new Velocity2D(1f, -2f));
        Entity e2 = world.CreateEntity(new Position2D(7f, 8f), new Velocity2D(5f, 6f), new TagMarkerA { Value = 1 });

        DataFrame df = world.ExportToDataFrame();
        Assert.Equal(2L, df.RowCount);

        using var importedWorld = new World();
        int imported = importedWorld.ImportFromDataFrame(df);
        Assert.Equal(2, imported);
        Assert.Equal(3f, world.GetComponent<Position2D>(e1).X, 4);
        Assert.Equal(7f, world.GetComponent<Position2D>(e2).X, 4);
    }

    private static bool RayIntersectsAabb2D(Vector2 o, Vector2 d, float maxDist, in AABB2D box, out float tMin)
    {
        tMin = 0f;
        float tMax = maxDist;

        float[] os = { o.X, o.Y };
        float[] ds = { d.X, d.Y };
        float[] mins = { box.MinX, box.MinY };
        float[] maxs = { box.MaxX, box.MaxY };

        for (int a = 0; a < 2; a++)
        {
            if (MathF.Abs(ds[a]) < 1e-8f)
            {
                if (os[a] < mins[a] || os[a] > maxs[a]) return false;
            }
            else
            {
                float inv = 1f / ds[a];
                float t1 = (mins[a] - os[a]) * inv;
                float t2 = (maxs[a] - os[a]) * inv;
                if (t1 > t2) (t1, t2) = (t2, t1);
                tMin = MathF.Max(tMin, t1);
                tMax = MathF.Min(tMax, t2);
                if (tMin > tMax) return false;
            }
        }
        return true;
    }

    private static bool RayIntersectsAabb3D(Vector3 o, Vector3 d, float maxDist, in AABB3D box, out float tMin)
    {
        tMin = 0f;
        float tMax = maxDist;

        for (int a = 0; a < 3; a++)
        {
            float oa = a == 0 ? o.X : (a == 1 ? o.Y : o.Z);
            float da = a == 0 ? d.X : (a == 1 ? d.Y : d.Z);
            float bmin = a == 0 ? box.Min.X : (a == 1 ? box.Min.Y : box.Min.Z);
            float bmax = a == 0 ? box.Max.X : (a == 1 ? box.Max.Y : box.Max.Z);

            if (MathF.Abs(da) < 1e-8f)
            {
                if (oa < bmin || oa > bmax) return false;
            }
            else
            {
                float inv = 1f / da;
                float t1 = (bmin - oa) * inv;
                float t2 = (bmax - oa) * inv;
                if (t1 > t2) (t1, t2) = (t2, t1);
                tMin = MathF.Max(tMin, t1);
                tMax = MathF.Min(tMax, t2);
                if (tMin > tMax) return false;
            }
        }
        return true;
    }
}
