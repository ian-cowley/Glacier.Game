namespace Glacier.Game.Tests;

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Glacier.Desktop.Audio.Simulated;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform;
using Glacier.Desktop.Windowing.Platform.Headless;
using Glacier.Desktop.Windowing.Swapchain;
using Glacier.Desktop.Windowing.Swapchain.D3D12;
using Glacier.Desktop.Windowing.Swapchain.Software;
using Glacier.Desktop.Windowing.Swapchain.Vulkan;
using Glacier.Game.Animation;
using Glacier.Game.Audio;
using Glacier.Game.Collision;
using Glacier.Game.Core;
using Glacier.Game.Ecs;
using Glacier.Game.Interop;
using Glacier.Game.Physics;
using Glacier.Game.Rendering;
using Glacier.Gpu.Drivers;
using Glacier.Gpu.Factory;
using Xunit;

public sealed class V2VisualAndFunctionalDepthTests
{
    private struct EnergyTag { public byte Value; }

    // =========================================================================
    // 1. HEADLESS FRAME PIXEL ASSERTIONS (GlacierGraphicsGameRenderer)
    // =========================================================================

    [Fact]
    public void GlacierGraphicsGameRenderer_AlphaBlend_ViewTransform_Clip_And_PngRoundTrip_VerifyPixels()
    {
        using var renderer = new GlacierGraphicsGameRenderer(128, 96);
        using var batch = new SpriteBatch(renderer, maxQuads: 64);

        // View transform shifts geometry (+16, +8) in screen space
        Matrix3x2 view = Matrix3x2.CreateTranslation(16f, 8f);
        batch.Begin(view);

        // Opaque blue base at world [4..44) x [4..44) -> screen [20..60) x [12..52)
        batch.DrawQuad(4f, 4f, 40f, 40f, new Color32(0, 0, 255, 255));

        // 50% translucent red overlap at world [20..60) x [16..56) -> screen [36..76) x [24..64)
        batch.DrawQuad(20f, 16f, 40f, 40f, new Color32(255, 0, 0, 128));

        // Partially clipped quad extending off right/bottom edge: world [100..140) -> screen [116..156)
        batch.DrawQuad(100f, 70f, 40f, 40f, new Color32(0, 255, 0, 255));
        batch.End();
        renderer.Present();

        var fb = renderer.Framebuffer;

        // Background outside all shifted quads remains cleared black
        var bg = fb.GetPixel(4, 4);
        Assert.Equal(0, bg.R);
        Assert.Equal(0, bg.G);
        Assert.Equal(0, bg.B);
        Assert.Equal(255, bg.A);

        // Base-only region (screen 25, 16)
        var baseOnly = fb.GetPixel(25, 16);
        Assert.Equal(0, baseOnly.R);
        Assert.Equal(0, baseOnly.G);
        Assert.Equal(255, baseOnly.B);

        // Alpha-blended overlap region (screen 45, 35): ~50% red over blue
        var blended = fb.GetPixel(45, 35);
        Assert.InRange(blended.R, 120, 136);
        Assert.Equal(0, blended.G);
        Assert.InRange(blended.B, 120, 136);

        // Clipped green quad interior (screen 122, 85)
        var clipped = fb.GetPixel(122, 85);
        Assert.Equal(0, clipped.R);
        Assert.Equal(255, clipped.G);
        Assert.Equal(0, clipped.B);

        // Encode framebuffer to PNG and decode back via Texture2D.FromPng to verify exact pixel parity
        byte[] png = renderer.EncodeToPng();
        using var decoded = Texture2D.FromPng(png, new SamplerDesc(TextureFilter.Nearest));
        Assert.Equal(128, decoded.Width);
        Assert.Equal(96, decoded.Height);

        var decodedPixels = decoded.AsRgba32();
        var pngBlended = decodedPixels[35 * 128 + 45];
        Assert.Equal(blended.R, pngBlended.R);
        Assert.Equal(blended.G, pngBlended.G);
        Assert.Equal(blended.B, pngBlended.B);
    }

    [Fact]
    public void GlacierGraphicsGameRenderer_RotatedFlippedSprites_And_BilinearSampling_VerifyPixels()
    {
        using var renderer = new GlacierGraphicsGameRenderer(96, 96);

        // 2x1 texture: left texel = Red, right texel = Cyan
        byte[] texPixels =
        {
            255, 0, 0, 255,
            0, 255, 255, 255
        };
        int nearestTex = renderer.CreateTexture(2, 1, texPixels, new SamplerDesc(TextureFilter.Nearest, TextureWrap.Clamp, TextureWrap.Clamp));
        int linearTex = renderer.CreateTexture(2, 1, texPixels, new SamplerDesc(TextureFilter.Bilinear, TextureWrap.Clamp, TextureWrap.Clamp));

        using var batch = new SpriteBatch(renderer, maxQuads: 32);
        batch.Begin();

        // FlipX swaps left/right: left half should become Cyan, right half Red
        batch.DrawSprite(
            nearestTex,
            x: 8f, y: 8f, width: 32f, height: 16f,
            rotationRadians: 0f, originX: 0f, originY: 0f,
            color: Color32.White,
            flipX: true);

        // 90-degree rotation around center (origin 0.5, 0.5) at (64, 24) with size 24x8 -> spans X:[60..68], Y:[12..36]
        // Original left (Red) rotates to top (small Y), right (Cyan) rotates to bottom (large Y)
        batch.DrawSprite(
            nearestTex,
            x: 64f, y: 24f, width: 24f, height: 8f,
            rotationRadians: MathF.PI * 0.5f, originX: 0.5f, originY: 0.5f,
            color: Color32.White);

        // Bilinear quad across X:[8..48], Y:[48..64]: center sample (x=28, u=0.5) blends Red & Cyan into ~(128,128,128)
        batch.DrawSprite(linearTex, 8f, 48f, 40f, 16f, Color32.White);
        batch.End();

        var fb = renderer.Framebuffer;

        // Flipped sprite checks
        var flipLeft = fb.GetPixel(14, 16);
        var flipRight = fb.GetPixel(34, 16);
        Assert.True(flipLeft.R < 20 && flipLeft.G > 230 && flipLeft.B > 230, $"Expected Cyan on flipped left, got {flipLeft}");
        Assert.True(flipRight.R > 230 && flipRight.G < 20 && flipRight.B < 20, $"Expected Red on flipped right, got {flipRight}");

        // Rotated sprite checks (top half vs bottom half along X=64)
        var rotTop = fb.GetPixel(64, 16);
        var rotBottom = fb.GetPixel(64, 32);
        Assert.True(rotTop.R > 230 && rotTop.G < 20 && rotTop.B < 20, $"Expected Red on rotated top, got {rotTop}");
        Assert.True(rotBottom.R < 20 && rotBottom.G > 230 && rotBottom.B > 230, $"Expected Cyan on rotated bottom, got {rotBottom}");

        // Bilinear center gradient check
        var mid = fb.GetPixel(28, 56);
        Assert.InRange(mid.R, 100, 155);
        Assert.InRange(mid.G, 100, 155);
        Assert.InRange(mid.B, 100, 155);
    }

    [Fact]
    public unsafe void GameEngine_HeadlessRender_DrawsAabbAndStandaloneSpriteEntities_ToFramebufferAndSwapchain()
    {
        using var engine = new GameEngine(new WindowConfig
        {
            Width = 120,
            Height = 90,
            FixedTimeStepHz = 60,
            Headless = true
        });

        var renderer = Assert.IsType<GlacierGraphicsGameRenderer>(engine.Renderer);
        byte[] greenTex = { 0, 220, 40, 255 };
        int texId = renderer.CreateTexture(1, 1, greenTex, new SamplerDesc(TextureFilter.Nearest));

        // Entity 1: Position2D + AABB2D + Color32 (magenta box at [10..30] x [10..30])
        engine.World.CreateEntity(
            new Position2D(20f, 20f),
            AABB2D.FromCenterAndExtents(0f, 0f, 10f, 10f),
            Color32.Magenta);

        // Entity 2: Standalone Position2D + SpriteComponent without AABB2D at [60..90] x [40..70]
        engine.World.CreateEntity(
            new Position2D(60f, 40f),
            new SpriteComponent(texId, 30f, 30f));

        // Verify SoftwareSwapchain received the identical framebuffer bytes on the presented backbuffer
        var sw = Assert.IsType<SoftwareSwapchain>(engine.Swapchain);
        IntPtr presentedBuffer = sw.CurrentBackBuffer;

        engine.Render();

        var fb = renderer.Framebuffer;
        var p1 = fb.GetPixel(20, 20);
        var p2 = fb.GetPixel(75, 55);
        var bg = fb.GetPixel(5, 80);

        Assert.Equal(255, p1.R);
        Assert.Equal(0, p1.G);
        Assert.Equal(255, p1.B);

        Assert.Equal(0, p2.R);
        Assert.Equal(220, p2.G);
        Assert.Equal(40, p2.B);

        Assert.Equal(0, bg.R);
        Assert.Equal(0, bg.G);
        Assert.Equal(0, bg.B);

        Assert.Equal(1UL, sw.PresentCount);
        byte* backPtr = (byte*)presentedBuffer;
        int off = (55 * 120 + 75) * 4;
        Assert.Equal(0, backPtr[off + 0]);
        Assert.Equal(220, backPtr[off + 1]);
        Assert.Equal(40, backPtr[off + 2]);
        Assert.Equal(255, backPtr[off + 3]);
    }

    // =========================================================================
    // 2. DynamicBvh2D + XPBD + CCD TUNNELING & ENERGY INVARIANTS
    // =========================================================================

    [Fact]
    public void DynamicBvh2D_ShapeCastCircle2D_FatMarginRefit_LayerMask_And_Removal_MatchGeometry()
    {
        using var world = new World();
        using var bvh = new DynamicBvh2D(initialCapacity: 64, fatMargin: 2.0f);

        // Layer 1 circle obstacle at (60, 0) with radius 5
        Entity circleTarget = world.CreateEntity(new Position2D(60f, 0f), new CircleCollider2D(5f));
        bvh.InsertOrUpdate(circleTarget.Id, AABB2D.FromCenterAndExtents(60f, 0f, 5f, 5f), layer: 1u);

        // Layer 2 AABB obstacle at (40, 0) with half-extents (4, 10)
        Entity boxTarget = world.CreateEntity(new Position2D(40f, 0f), AABB2D.FromCenterAndExtents(0f, 0f, 4f, 10f));
        bvh.InsertOrUpdate(boxTarget.Id, AABB2D.FromCenterAndExtents(40f, 0f, 4f, 10f), layer: 2u);

        Assert.Equal(2, bvh.LeafCount);

        // Small jitter inside fatMargin=2.0 returns the same leaf index without node churn
        int leafBefore = bvh.InsertOrUpdate(circleTarget.Id, AABB2D.FromCenterAndExtents(60.5f, 0f, 5f, 5f), layer: 1u);
        int leafAfter = bvh.InsertOrUpdate(circleTarget.Id, AABB2D.FromCenterAndExtents(60.75f, 0f, 5f, 5f), layer: 1u);
        Assert.Equal(leafBefore, leafAfter);

        // Raycast masked to Layer 1 skips the closer Layer 2 box and hits the Layer 1 circle
        Assert.True(bvh.Raycast2D(new Vector2(0f, 0f), Vector2.UnitX, 100f, layerMask: 1u, out RaycastHit2D rayHit, world));
        Assert.Equal(circleTarget.Id, rayHit.EntityId);
        Assert.InRange(rayHit.Distance, 54.9f, 55.1f);

        // ShapeCastCircle2D radius 2 moving along +X by 100 against Layer 2 box at X=[36..44]
        // Impact center X = 36 - 2 = 34 -> fraction = 0.34
        Span<ShapeCastHit2D> shapeHits = stackalloc ShapeCastHit2D[4];
        int hitCount = bvh.ShapeCastCircle2D(Vector2.Zero, radius: 2f, delta: new Vector2(100f, 0f), layerMask: 2u, shapeHits, world);
        Assert.Equal(1, hitCount);
        Assert.Equal(boxTarget.Id, shapeHits[0].EntityId);
        Assert.InRange(shapeHits[0].Fraction, 0.33f, 0.35f);
        Assert.True(shapeHits[0].Normal.X < -0.9f);

        // Removal cleans up leaf count and prevents future hits
        Assert.True(bvh.Remove(boxTarget.Id));
        Assert.False(bvh.Remove(boxTarget.Id));
        Assert.Equal(1, bvh.LeafCount);

        Span<int> overlapIds = stackalloc int[8];
        int overlaps = bvh.QueryAabb(new AABB2D(30f, -20f, 50f, 20f), overlapIds);
        Assert.Equal(0, overlaps);
    }

    [Fact]
    public void ContinuousCollision2D_SweepCircles_And_SweepAabbs_ExactToiAndMissInvariants()
    {
        // Circle A at (-10, 0) r=2 moving (+20, 0), Circle B at (+10, 0) r=2 stationary.
        // Center gap = 20, sumR = 4, impact distance = 16 -> TOI = 16 / 20 = 0.8
        bool hitCircle = ContinuousCollision2D.SweepCircles(
            new Vector2(-10f, 0f), 2f, new Vector2(20f, 0f),
            new Vector2(10f, 0f), 2f, Vector2.Zero,
            out float toiCircle, out Vector2 normCircle);
        Assert.True(hitCircle);
        Assert.Equal(0.8f, toiCircle, 4);
        Assert.Equal(-1f, normCircle.X, 4);
        Assert.Equal(0f, normCircle.Y, 4);

        // Grazing miss along Y=5 (> sumR=4)
        bool missCircle = ContinuousCollision2D.SweepCircles(
            new Vector2(-10f, 5f), 2f, new Vector2(25f, 0f),
            new Vector2(10f, 0f), 2f, Vector2.Zero,
            out _, out _);
        Assert.False(missCircle);

        // AABB A [0..4] x [0..4] moving (+12, 0) toward AABB B [10..14] x [0..4]
        // Gap = 6, dx = 12 -> TOI = 0.5
        bool hitBox = ContinuousCollision2D.SweepAabbs(
            new AABB2D(0f, 0f, 4f, 4f), new Vector2(12f, 0f),
            new AABB2D(10f, 0f, 14f, 4f), Vector2.Zero,
            out float toiBox, out Vector2 normBox);
        Assert.True(hitBox);
        Assert.Equal(0.5f, toiBox, 4);
        Assert.Equal(-1f, normBox.X, 4);
        Assert.Equal(0f, normBox.Y, 4);
    }

    [Fact]
    public void XpbdSolver2D_HighSpeedCcdCircleAndAabb_PreventTunnelingThroughThinWall()
    {
        using var world = new World();
        using var collision = new CollisionSystem(cellSize: 64f, cellCount: 256, maxEntities: 512) { UseBvhBroadphase = true };
        using var solver = new XpbdSolver2D(collision, substeps: 4) { GravityY = 0f };

        // Thin static wall spanning X=[100..102], Y=[-200..200]
        world.CreateEntity(
            new Position2D(101f, 0f),
            AABB2D.FromCenterAndExtents(0f, 0f, 1f, 200f),
            RigidBody2D.Static(restitution: 0f));

        // Fast CCD circle projectile at X=0, Y=-40 moving +12000 px/s (200 px/frame >> 2px wall)
        Entity fastCircle = world.BuildEntity()
            .With(new Position2D(0f, -40f))
            .With(new Velocity2D(12_000f, 0f))
            .With(new CircleCollider2D(3f))
            .With(RigidBody2D.Dynamic(mass: 1f, restitution: 0f, drag: 0f))
            .With(new CcdBody2D(enabled: true, motionThreshold: 0.5f))
            .Build();

        // Fast CCD AABB projectile at X=0, Y=+40 moving +12000 px/s
        Entity fastBox = world.BuildEntity()
            .With(new Position2D(0f, 40f))
            .With(new Velocity2D(12_000f, 0f))
            .With(AABB2D.FromCenterAndExtents(0f, 0f, 3f, 3f))
            .With(RigidBody2D.Dynamic(mass: 1f, restitution: 0f, drag: 0f))
            .With(new CcdBody2D(enabled: true, motionThreshold: 0.5f))
            .Build();

        // Seed BVH before stepping and run 5 frames
        collision.Update(world, 1f / 60f);
        for (int frame = 0; frame < 5; frame++)
        {
            solver.Update(world, 1f / 60f);
        }

        float circleX = world.GetComponent<Position2D>(fastCircle).X;
        float boxX = world.GetComponent<Position2D>(fastBox).X;

        Assert.True(circleX < 100f, $"CCD circle tunneled past thin wall at X=100! Final X={circleX}");
        Assert.True(boxX < 100f, $"CCD AABB tunneled past thin wall at X=100! Final X={boxX}");
    }

    [Fact]
    public void XpbdSolver2D_ElasticMomentumEnergyConservation_And_PendulumEnergyBound()
    {
        // Part A: Head-on 2-body elastic collision (mass 3kg @ +40 px/s vs mass 1kg @ -20 px/s)
        using (var world = new World())
        using (var collision = new CollisionSystem(cellSize: 64f, cellCount: 256, maxEntities: 256) { UseBvhBroadphase = true })
        using (var solver = new XpbdSolver2D(collision, substeps: 8) { GravityY = 0f })
        {
            const float m1 = 3f, m2 = 1f;
            Entity b1 = world.CreateEntity(
                new Position2D(-20f, 0f),
                new Velocity2D(40f, 0f),
                AABB2D.FromCenterAndExtents(0f, 0f, 5f, 5f),
                RigidBody2D.Dynamic(mass: m1, restitution: 1.0f, drag: 0f));

            Entity b2 = world.CreateEntity(
                new Position2D(20f, 0f),
                new Velocity2D(-20f, 0f),
                AABB2D.FromCenterAndExtents(0f, 0f, 5f, 5f),
                RigidBody2D.Dynamic(mass: m2, restitution: 1.0f, drag: 0f));

            float initialMomentum = m1 * 40f + m2 * (-20f);
            float initialKE = 0.5f * m1 * 40f * 40f + 0.5f * m2 * (-20f) * (-20f);

            for (int f = 0; f < 60; f++)
            {
                solver.Update(world, 1f / 60f);
            }

            var v1 = world.GetComponent<Velocity2D>(b1);
            var v2 = world.GetComponent<Velocity2D>(b2);
            float finalMomentum = m1 * v1.X + m2 * v2.X;
            float finalKE = 0.5f * m1 * (v1.X * v1.X + v1.Y * v1.Y) + 0.5f * m2 * (v2.X * v2.X + v2.Y * v2.Y);

            // Analytical 1D elastic post-impact velocities: v1' = 10, v2' = 70
            Assert.True(v2.X > v1.X, "Bodies should separate after elastic impact.");
            Assert.InRange(finalMomentum, initialMomentum - 0.5f, initialMomentum + 0.5f);
            Assert.InRange(finalKE, initialKE * 0.90f, initialKE * 1.05f);
        }

        // Part B: 100:1 pendulum under gravity stays energy-bounded without numerical blowup
        using (var pWorld = new World())
        using (var pCol = new CollisionSystem(cellSize: 64f, cellCount: 128, maxEntities: 128))
        using (var pSolver = new XpbdSolver2D(pCol, substeps: 8) { GravityY = 980f })
        {
            const float restLen = 60f;
            Entity anchor = pWorld.CreateEntity(new Position2D(0f, 0f), new Velocity2D(0f, 0f), RigidBody2D.Static());
            Entity bob = pWorld.CreateEntity(new Position2D(restLen, 0f), new Velocity2D(0f, 0f), RigidBody2D.Dynamic(mass: 100f, drag: 0f));
            pWorld.BuildEntity()
                .With(new DistanceJoint2D(anchor, bob, restLength: restLen, compliance: 0f))
                .With(new EnergyTag { Value = 1 })
                .Build();

            // At Y=0 with v=0, gravitational potential relative to Y=0 is 0; total mechanical energy E = 0.5*v^2 - g*y (Y-down).
            float maxObservedEnergy = 0f;
            for (int step = 0; step < 300; step++)
            {
                pSolver.Update(pWorld, 1f / 120f);
                var p = pWorld.GetComponent<Position2D>(bob);
                var v = pWorld.GetComponent<Velocity2D>(bob);
                Assert.False(float.IsNaN(p.X) || float.IsNaN(p.Y));

                float dist = MathF.Sqrt(p.X * p.X + p.Y * p.Y);
                Assert.InRange(dist, restLen - 0.5f, restLen + 0.5f);

                float specificEnergy = 0.5f * (v.X * v.X + v.Y * v.Y) - 980f * p.Y;
                if (specificEnergy > maxObservedEnergy) maxObservedEnergy = specificEnergy;
            }

            // Specific mechanical energy must not inject spurious positive energy above a small numerical drift bound
            Assert.True(maxObservedEnergy < 2500f, $"XPBD pendulum injected unbounded energy: {maxObservedEnergy}");
        }
    }

    // =========================================================================
    // 3. PARALLEL ECS DAG DETERMINISM ACROSS THREAD COUNTS
    // =========================================================================

    private sealed class DagPositionIntegrateSystem : IScheduledSystem
    {
        public void Describe(ref SystemAccessBuilder access) =>
            access.InStage(SystemStage.FixedUpdate).Writes<Position2D>().Reads<Velocity2D>();

        public void Update(World world, float deltaTime)
        {
            foreach (var chunk in world.Query<Position2D, Velocity2D>())
            {
                var pos = chunk.Component1Span;
                var vel = chunk.Component2Span;
                for (int i = 0; i < chunk.Count; i++)
                {
                    pos[i].X += vel[i].X * deltaTime;
                    pos[i].Y += vel[i].Y * deltaTime;
                }
            }
        }
    }

    private sealed class DagRotationSpinSystem : IScheduledSystem
    {
        public void Describe(ref SystemAccessBuilder access) =>
            access.InStage(SystemStage.FixedUpdate).Writes<Rotation2D>().Reads<AngularVelocity2D>();

        public void Update(World world, float deltaTime)
        {
            foreach (var chunk in world.Query<Rotation2D, AngularVelocity2D>())
            {
                var rot = chunk.Component1Span;
                var ang = chunk.Component2Span;
                for (int i = 0; i < chunk.Count; i++)
                {
                    rot[i].AngleRadians += ang[i].RadiansPerSecond * deltaTime;
                }
            }
        }
    }

    private sealed class DagColorPulseSystem : IScheduledSystem
    {
        public void Describe(ref SystemAccessBuilder access) =>
            access.InStage(SystemStage.Update).Writes<Color32>().Reads<Position2D>().After<DagPositionIntegrateSystem>();

        public void Update(World world, float deltaTime)
        {
            foreach (var chunk in world.Query<Color32, Position2D>())
            {
                var col = chunk.Component1Span;
                var pos = chunk.Component2Span;
                for (int i = 0; i < chunk.Count; i++)
                {
                    byte r = (byte)(Math.Clamp((int)MathF.Abs(pos[i].X), 0, 255));
                    byte g = (byte)(Math.Clamp((int)MathF.Abs(pos[i].Y), 0, 255));
                    col[i] = new Color32(r, g, 128, 255);
                }
            }
        }
    }

    private sealed class DagVelocityDecaySystem : IScheduledSystem
    {
        public void Describe(ref SystemAccessBuilder access) =>
            access.InStage(SystemStage.PostUpdate).Writes<Velocity2D>().Reads<Position2D>();

        public void Update(World world, float deltaTime)
        {
            foreach (var chunk in world.Query<Velocity2D, Position2D>())
            {
                var vel = chunk.Component1Span;
                var pos = chunk.Component2Span;
                for (int i = 0; i < chunk.Count; i++)
                {
                    vel[i].X = vel[i].X * 0.99f - pos[i].X * 0.001f * deltaTime;
                    vel[i].Y = vel[i].Y * 0.99f - pos[i].Y * 0.001f * deltaTime;
                }
            }
        }
    }

    [Fact]
    public void SystemScheduler_ParallelDagExecution_IsBitExactDeterministicAcrossThreadCountsAndSequential()
    {
        static (Position2D[] pos, Velocity2D[] vel, Rotation2D[] rot, Color32[] col) RunSimulation(
            bool enableParallel, int maxWorkerThreads)
        {
            ThreadPool.GetMinThreads(out int origMinW, out int origMinIo);
            ThreadPool.GetMaxThreads(out int origMaxW, out int origMaxIo);

            try
            {
                if (enableParallel && maxWorkerThreads > 0)
                {
                    int clampedMax = Math.Max(maxWorkerThreads, origMinW);
                    ThreadPool.SetMaxThreads(clampedMax, origMaxIo);
                }

                const int count = 1200;
                using var world = new World(initialCapacity: count + 64);
                world.Scheduler.EnableParallelExecution = enableParallel;

                var entities = new Entity[count];
                for (int i = 0; i < count; i++)
                {
                    if ((i & 1) == 0)
                    {
                        entities[i] = world.BuildEntity()
                            .With(new Position2D(i * 0.25f, (i % 37) * 1.5f))
                            .With(new Velocity2D((i % 13) - 6f, (i % 11) - 5f))
                            .With(new Rotation2D(i * 0.01f))
                            .With(new AngularVelocity2D(0.5f + (i % 5) * 0.1f))
                            .With(Color32.White)
                            .Build();
                    }
                    else
                    {
                        entities[i] = world.BuildEntity()
                            .With(new Position2D(i * 0.25f, (i % 37) * 1.5f))
                            .With(new Velocity2D((i % 13) - 6f, (i % 11) - 5f))
                            .With(new Rotation2D(i * 0.01f))
                            .With(new AngularVelocity2D(0.5f + (i % 5) * 0.1f))
                            .With(Color32.White)
                            .With(new EnergyTag { Value = (byte)(i % 7) })
                            .Build();
                    }
                }

                world.AddSystem(new DagPositionIntegrateSystem());
                world.AddSystem(new DagRotationSpinSystem());
                world.AddSystem(new DagColorPulseSystem());
                world.AddSystem(new DagVelocityDecaySystem());

                for (int step = 0; step < 30; step++)
                {
                    world.RunSystems(1f / 60f);
                }

                var outPos = new Position2D[count];
                var outVel = new Velocity2D[count];
                var outRot = new Rotation2D[count];
                var outCol = new Color32[count];
                for (int i = 0; i < count; i++)
                {
                    outPos[i] = world.GetComponent<Position2D>(entities[i]);
                    outVel[i] = world.GetComponent<Velocity2D>(entities[i]);
                    outRot[i] = world.GetComponent<Rotation2D>(entities[i]);
                    outCol[i] = world.GetComponent<Color32>(entities[i]);
                }
                return (outPos, outVel, outRot, outCol);
            }
            finally
            {
                ThreadPool.SetMaxThreads(origMaxW, origMaxIo);
                ThreadPool.SetMinThreads(origMinW, origMinIo);
            }
        }

        var seq = RunSimulation(enableParallel: false, maxWorkerThreads: 1);
        var par2 = RunSimulation(enableParallel: true, maxWorkerThreads: 2);
        var parDefault = RunSimulation(enableParallel: true, maxWorkerThreads: 0);

        Assert.Equal(seq.pos, par2.pos);
        Assert.Equal(seq.vel, par2.vel);
        Assert.Equal(seq.rot, par2.rot);
        Assert.Equal(seq.col, par2.col);

        Assert.Equal(seq.pos, parDefault.pos);
        Assert.Equal(seq.vel, parDefault.vel);
        Assert.Equal(seq.rot, parDefault.rot);
        Assert.Equal(seq.col, parDefault.col);
    }

    // =========================================================================
    // 4. AudioMixer SPSC RING-BUFFER MIXING & ZERO-ALLOC STEADY STATE
    // =========================================================================

    [Fact]
    public void AudioMixer_SpscRingBuffer_MultiVoiceMix_Resampling_StopVoice_And_ZeroSteadyStateAllocs()
    {
        const int sampleRate = 48000;
        const int channels = 2;

        using var mixer = new AudioMixer(sampleRate: sampleRate, channels: channels, maxVoices: 16);
        using var simStream = new SimulatedAudioDevice(sampleRate: sampleRate, channels: channels, bufferCapacity: 8192);
        simStream.Start();

        // Constant +0.4f stereo clip and +0.8f mono clip
        float[] stereoSamples = new float[256 * 2];
        Array.Fill(stereoSamples, 0.4f);
        int stereoClip = mixer.RegisterClip(new AudioClip(stereoSamples, sampleRate, channels: 2));

        float[] monoSamples = new float[256];
        Array.Fill(monoSamples, 0.8f);
        int monoClip = mixer.RegisterClip(new AudioClip(monoSamples, sampleRate, channels: 1));

        // Voice A: hard-left pan (-1.0) stereo clip at 1.0x volume (L=+0.4, R=0)
        // Voice B: hard-right pan (+1.0) mono clip at 0.5x volume, 2.0x pitch (L=0, R=+0.4)
        ulong vLeft = mixer.Play(stereoClip, volume: 1.0f, pan: -1.0f, pitch: 1.0f, loop: true);
        ulong vRight = mixer.Play(monoClip, volume: 0.5f, pan: 1.0f, pitch: 2.0f, loop: true);

        Assert.True(mixer.IsVoiceActive(vLeft));
        Assert.True(mixer.IsVoiceActive(vRight));

        // Direct mix check for stereo separation and SIMD clamping
        float[] mixBuf = new float[64 * channels];
        mixer.MixFrames(mixBuf);
        Assert.Equal(0.4f, mixBuf[0], 4);
        Assert.Equal(0.4f, mixBuf[1], 4);

        // Overdrive MasterVolume to verify SIMD clamp keeps samples within [-1, 1]
        mixer.MasterVolume = 2.0f;
        ulong vBoost = mixer.Play(stereoClip, volume: 2.0f, pan: 0.0f, pitch: 1.0f, loop: true);
        mixer.MixFrames(mixBuf);
        for (int i = 0; i < mixBuf.Length; i++)
        {
            Assert.InRange(mixBuf[i], -1.0f, 1.0f);
        }
        Assert.Equal(1.0f, mixBuf[0], 4);

        mixer.StopVoice(vBoost);
        mixer.MasterVolume = 1.0f;

        // Warm up SPSC stream pumping, then assert 0 B heap allocation on steady-state MixFrames + PumpToStream
        int warmupFrames = mixer.PumpToStream(simStream);
        Assert.True(warmupFrames > 0);
        Assert.True(simStream.AvailableRead > 0);
        simStream.Drain(simStream.AvailableRead);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        mixer.UpdateVoice(vLeft, volume: 0.75f, pan: -1.0f, pitch: 1.0f);
        int pumpedFrames = mixer.PumpToStream(simStream);
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, allocAfter - allocBefore);
        Assert.True(pumpedFrames > 0);
        Assert.Equal(pumpedFrames * channels, simStream.AvailableRead);

        int drained = simStream.Drain(pumpedFrames * channels);
        Assert.Equal(pumpedFrames * channels, drained);
        Assert.Equal(0, simStream.AvailableRead);

        // StopAll clears active voice slots on next mix pass
        mixer.StopAll();
        mixer.MixFrames(mixBuf);
        Assert.Equal(0, mixer.ActiveVoiceCount);
        Assert.All(mixBuf, sample => Assert.Equal(0f, sample));
    }

    // =========================================================================
    // 5. HARDWARE-GATED GPU SMOKE TEST
    // =========================================================================

    [Fact]
    [Trait("Hardware", "Gpu")]
    public void GpuBackends_WhenPresent_ExecuteSpriteAndComputeParity()
    {
        if (GpuEngineFactory.HasNvidiaGpu && CuDriver.IsAvailable())
        {
            using var cuda = new GpuGameBridge(GpuComputeTarget.Cuda);
            Assert.True(cuda.IsGpuAccelerated);

            var pos = new[] { new Position2D(1f, 2f), new Position2D(3f, 4f) };
            var vel = new[] { new Velocity2D(10f, -5f), new Velocity2D(-2f, 8f) };
            cuda.SimulateParticles(pos, vel, dt: 0.5f, damping: 1.0f, gravityY: 0f);

            Assert.Equal(6f, pos[0].X, 3);
            Assert.Equal(-0.5f, pos[0].Y, 3);
            Assert.Equal(2f, pos[1].X, 3);
            Assert.Equal(8f, pos[1].Y, 3);
        }

        if (OperatingSystem.IsWindows() && D3D12Swapchain.IsSupported)
        {
            using var window = WindowFactory.CreateWindow(new WindowOptions
            {
                Title = "GlacierGameGpuDepthTest",
                Width = 128,
                Height = 128,
                IsVisible = false
            });
            if (window is not HeadlessWindow && window.NativeHandle != IntPtr.Zero)
            {
                using var swap = new D3D12Swapchain(window.NativeHandle, new SwapchainDescription(128, 128, BufferCount: 2));
                using var gpuSprites = new GpuSpriteRenderer(swap);
                Assert.True(gpuSprites.IsGpuAccelerated);

                gpuSprites.Begin(Matrix3x2.Identity);
                Span<SpriteInstanceData> one = stackalloc SpriteInstanceData[1];
                one[0] = new SpriteInstanceData(8f, 8f, 32f, 32f, Color32.Cyan, 0);
                gpuSprites.DrawInstancedSprites(one);
                gpuSprites.End();
                gpuSprites.Present();
                Assert.Equal(1L, gpuSprites.TotalFramesPresented);
            }
        }
    }
}
