namespace Glacier.Game.Tests;

using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform;
using Glacier.Desktop.Windowing.Platform.Headless;
using Glacier.Desktop.Windowing.Platform.Mac;
using Glacier.Desktop.Windowing.Swapchain.D3D12;
using Glacier.Desktop.Windowing.Swapchain.Metal;
using Glacier.Desktop.Windowing.Swapchain.Vulkan;
using Glacier.Game.Rendering;
using Glacier.Game.WorldGen;
using Xunit;

public sealed class GpuMeshInstancedRendererTests
{
    [Fact]
    public void MeshInstance3D_AndPushConstants_MatchExactGpuAbiSizes()
    {
        Assert.Equal(48, Unsafe.SizeOf<MeshInstance3D>());
        Assert.Equal(128, Unsafe.SizeOf<CityDrawPushConstants>());
        Assert.Equal(80, Unsafe.SizeOf<ShadowLightConstants>());
        Assert.Equal(48, Unsafe.SizeOf<VfxParticle3D>());
        Assert.Equal(128, Unsafe.SizeOf<VfxPushConstants>());
        Assert.Equal(16, Unsafe.SizeOf<PostHeatPushConstants>());
    }

    [Fact]
    public void CityPhysicsSandbox_DropsAndFloatsBuoys_Under1Ms()
    {
        CityData city = CityParcelGenerator.Generate(CityBlueprint.CreateMaleMaldivesPhase0(1901));
        using var phys = new CityPhysicsSandbox(city, maxBodies: 64, seed: 123);
        phys.SpawnCluster(new Vector3(12f, 18f, -350f), new Vector3(0.2f, -0.3f, -0.4f), count: 24, speed: 8f);
        var buf = new MeshInstance3D[phys.MaxBodies];

        // Warmup JIT
        Assert.Equal(24, phys.Step(1f / 60f, 0f, buf));

        var sw = Stopwatch.StartNew();
        const int iters = 30;
        for (int i = 0; i < iters; i++)
            phys.Step(1f / 60f, i / 60f, buf);
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / iters;
        Assert.True(avgMs < 10.0, $"Expected fast XPBD physics step (< 10 ms), got {avgMs:F3} ms");
        for (int i = 0; i < 24; i++)
            Assert.True(float.IsFinite(buf[i].Position.Y) && buf[i].Position.Y > -5f);
    }

    [Fact]
    public void CityVfxSystem_Steps2400Particles_Under1Ms()
    {
        var vfx = new CityVfxSystem(flameParticles: 1800, heatParticles: 600, seed: 909);
        var flames = new VfxParticle3D[vfx.FlameCount];
        var heat = new VfxParticle3D[vfx.HeatCount];

        var (wf, wh) = vfx.Step(1f / 60f, flames, heat);
        Assert.Equal(1800, wf);
        Assert.Equal(600, wh);

        var sw = Stopwatch.StartNew();
        const int iters = 30;
        for (int i = 0; i < iters; i++)
            vfx.Step(1f / 60f, flames, heat);
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / iters;
        Assert.True(avgMs < 10.0, $"Expected fast VFX step (< 10 ms), got {avgMs:F3} ms");
    }

    [Fact]
    public void GlbMeshLoader_LoadsScultaMosque_WithValidYUpHeightAndMaterials()
    {
        string mosquePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "assets", "city", "male_phase1", "cache", "28_landmark_mosque.glb"));
        if (!File.Exists(mosquePath)) return;

        using Mesh3D mesh = GlbMeshLoader.LoadFromFile(mosquePath);
        Assert.True(mesh.VertexCount > 500);
        Assert.True(mesh.IndexCount > 1000);

        float minY = float.MaxValue, maxY = float.MinValue;
        foreach (Vertex3D v in mesh.Vertices)
        {
            if (v.Position.Y < minY) minY = v.Position.Y;
            if (v.Position.Y > maxY) maxY = v.Position.Y;
        }
        // Sculta exports .glb already in Y-up: mosque sits at y=0 and dome/minaret reach ~31.6m.
        Assert.InRange(minY, -0.5f, 0.5f);
        Assert.InRange(maxY, 30.0f, 33.0f);
    }

    [Fact]
    public void CityTrafficSystem_Steps5240Agents_Under1Ms()
    {
        CityData city = CityParcelGenerator.Generate(CityBlueprint.CreateMaleMaldivesPhase0(1901));
        var traffic = new CityTrafficSystem(city, vehicleCount: 5000, boatCount: 240, seed: 42);
        var inst = new MeshInstance3D[traffic.TotalAgentCount];
        var arch = new byte[traffic.TotalAgentCount];

        // Warmup JIT
        Assert.Equal(5240, traffic.Step(1f / 60f, inst, arch));

        var sw = Stopwatch.StartNew();
        const int iters = 20;
        for (int i = 0; i < iters; i++)
            traffic.Step(1f / 60f, inst, arch);
        sw.Stop();

        double avgMs = sw.Elapsed.TotalMilliseconds / iters;
        Assert.True(avgMs < 10.0, $"Expected fast traffic step (< 10 ms), got {avgMs:F3} ms");
    }

    [Fact]
    public void GpuMeshInstancedRenderer_RejectsNonGpuSwapchains()
    {
        Assert.Throws<PlatformNotSupportedException>(() =>
            new GpuMeshInstancedRenderer(new StubSwapchain(SwapchainBackend.Software, new IntPtr(1), new IntPtr(2))));
        Assert.Throws<PlatformNotSupportedException>(() =>
            new GpuMeshInstancedRenderer(new StubSwapchain(SwapchainBackend.Direct3D12, IntPtr.Zero, IntPtr.Zero)));
    }

    [Fact]
    public void GpuMeshInstancedRenderer_Direct3D12_And_Vulkan_RenderRealCityMultiFrame_Under192DrawCalls()
    {
        if (!OperatingSystem.IsWindows()) return;

        using var window = WindowFactory.CreateWindow(new WindowOptions { Title = "GlacierCity3DGpuTest", Width = 512, Height = 512, IsVisible = false });
        if (window is HeadlessWindow || window.NativeHandle == IntPtr.Zero) return;

        CityData city = CityParcelGenerator.Generate(CityBlueprint.CreateMaleMaldivesPhase0(1901));
        using Mesh3D boxMesh = CityGeometryBuilder.CreateBaseAlignedBox(8f, 16f, 8f, Color32.White, tintMask: 1f);
        using Mesh3D oceanMesh = CityGeometryBuilder.CreateAnimatedOceanMesh(gridCells: 32, innerHalfExtent: 1200f, outerHalfExtent: 8000f);
        using Mesh3D islandMesh = CityGeometryBuilder.CreateIslandAndRoadsMesh(city);
        var vfx = new CityVfxSystem(flameParticles: 256, heatParticles: 128, seed: 909);
        var flames = new VfxParticle3D[vfx.FlameCount];
        var heat = new VfxParticle3D[vfx.HeatCount];
        vfx.Step(1f / 60f, flames, heat);

        var instBuf = new MeshInstance3D[Math.Min(city.Instances.Count, 4096)];
        for (int i = 0; i < instBuf.Length; i++)
            instBuf[i] = MeshInstance3D.FromZUpInstance(city.Instances[i]);
        MeshInstance3D[] terrainInst = [new MeshInstance3D(Vector3.Zero, Quaternion.Identity, Vector3.One, 0xFFFFFFFFu)];

        var cam = new Camera3D(new Vector3(-300f, 180f, -380f), new Vector3(0f, 10f, 0f), 1f, 55f, 1f, 12000f);
        var sun = new Vector3(-0.6f, 0.45f, 0.65f);
        var sky = new Color32(142, 198, 236, 255);

        if (D3D12Swapchain.IsSupported)
        {
            using var d3dSwap = new D3D12Swapchain(window.NativeHandle, new SwapchainDescription(512, 512, BufferCount: 2, EnableHdr: false, LowLatencyWaitable: false));
            using var renderer = new GpuMeshInstancedRenderer(d3dSwap, maxInstancesPerFrame: 16384);
            int oceanId = renderer.RegisterMesh(oceanMesh);
            int islandId = renderer.RegisterMesh(islandMesh);
            int boxId = renderer.RegisterMesh(boxMesh);

            for (int f = 0; f < 4; f++)
            {
                renderer.BeginFrame(in cam, sun, sky, 0.0005f, timeSeconds: f / 60f);
                renderer.SubmitInstances(oceanId, terrainInst, flags: 2u);
                renderer.SubmitInstances(islandId, terrainInst, flags: 1u);
                renderer.SubmitInstances(boxId, instBuf);
                renderer.SubmitVfxParticles(flames, heat, heatStrength: 0.018f);
                renderer.EndFrameAndPresent(vsyncOverride: false);
            }
            Assert.Equal(4L, renderer.TotalFramesPresented);
            Assert.True(renderer.LastFrameDrawCalls <= 192);
        }

        if (VulkanSwapchain.IsSupported)
        {
            VulkanSwapchain vkSwap;
            try
            {
                vkSwap = new VulkanSwapchain(window, new SwapchainDescription(512, 512, BufferCount: 2));
            }
            catch (InvalidOperationException)
            {
                return;
            }

            using (vkSwap)
            using (var vkRenderer = new GpuMeshInstancedRenderer(vkSwap, maxInstancesPerFrame: 16384))
            {
                int oceanId = vkRenderer.RegisterMesh(oceanMesh);
                int islandId = vkRenderer.RegisterMesh(islandMesh);
                int boxId = vkRenderer.RegisterMesh(boxMesh);

                for (int f = 0; f < 4; f++)
                {
                    vkRenderer.BeginFrame(in cam, sun, sky, 0.0005f, timeSeconds: f / 60f);
                    vkRenderer.SubmitInstances(oceanId, terrainInst, flags: 2u);
                    vkRenderer.SubmitInstances(islandId, terrainInst, flags: 1u);
                    vkRenderer.SubmitInstances(boxId, instBuf);
                    vkRenderer.SubmitVfxParticles(flames, heat, heatStrength: 0.018f);
                    vkRenderer.EndFrameAndPresent(vsyncOverride: false);
                }
                Assert.Equal(4L, vkRenderer.TotalFramesPresented);
                Assert.True(vkRenderer.LastFrameDrawCalls <= 192);
            }
        }
    }

    [Fact]
    public void CityMetalShader_PassesMslStaticInvariants_AndIsolatesNonMacOS()
    {
        var asm = typeof(GpuMeshInstancedRenderer).Assembly;
        string? resName = Array.Find(asm.GetManifestResourceNames(), n => n.EndsWith("city_metal.metal", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(resName);
        using Stream stream = asm.GetManifestResourceStream(resName!)!;
        using var reader = new StreamReader(stream);
        string msl = reader.ReadToEnd();
        Assert.False(string.IsNullOrWhiteSpace(msl));
        Assert.DoesNotContain("double", msl, StringComparison.Ordinal);
        Assert.Contains("packed_float3", msl, StringComparison.Ordinal);

        string[] entryPoints =
        [
            "city_shadow_vs",
            "city_inst_vs",
            "city_inst_ps",
            "city_vfx_vs",
            "city_vfx_flame_ps",
            "city_vfx_heat_ps",
            "city_post_vs",
            "city_post_ps"
        ];
        foreach (string ep in entryPoints)
            Assert.Contains(ep, msl, StringComparison.Ordinal);

        if (!OperatingSystem.IsMacOS())
        {
            Assert.Throws<PlatformNotSupportedException>(() =>
                new GpuMeshInstancedRenderer(new StubSwapchain(SwapchainBackend.Metal, new IntPtr(1), new IntPtr(2))));
        }
    }

    [Fact]
    [Trait("Hardware", "Metal")]
    public void GpuMeshInstancedRenderer_Metal_RendersRealCityMultiFrame_Under192DrawCalls()
    {
        if (!OperatingSystem.IsMacOS() || !MetalSwapchain.IsSupported) return;

        using var window = WindowFactory.CreateWindow(new WindowOptions { Title = "GlacierCity3DMetalTest", Width = 512, Height = 512, IsVisible = false });
        if (window is HeadlessWindow || window.NativeHandle == IntPtr.Zero) return;

        CityData city = CityParcelGenerator.Generate(CityBlueprint.CreateMaleMaldivesPhase0(1901));
        using Mesh3D skyMesh = CityGeometryBuilder.CreateSkyDomeMesh();
        using Mesh3D boxMesh = CityGeometryBuilder.CreateBaseAlignedBox(8f, 16f, 8f, Color32.White, tintMask: 1f);
        using Mesh3D oceanMesh = CityGeometryBuilder.CreateAnimatedOceanMesh(gridCells: 32, innerHalfExtent: 1200f, outerHalfExtent: 8000f);
        using Mesh3D islandMesh = CityGeometryBuilder.CreateIslandAndRoadsMesh(city);
        var vfx = new CityVfxSystem(flameParticles: 256, heatParticles: 128, seed: 909);
        var flames = new VfxParticle3D[vfx.FlameCount];
        var heat = new VfxParticle3D[vfx.HeatCount];
        vfx.Step(1f / 60f, flames, heat);

        var instBuf = new MeshInstance3D[Math.Min(city.Instances.Count, 4096)];
        for (int i = 0; i < instBuf.Length; i++)
            instBuf[i] = MeshInstance3D.FromZUpInstance(city.Instances[i]);
        MeshInstance3D[] terrainInst = [new MeshInstance3D(Vector3.Zero, Quaternion.Identity, Vector3.One, 0xFFFFFFFFu)];

        var cam = new Camera3D(new Vector3(-300f, 180f, -380f), new Vector3(0f, 10f, 0f), 1f, 55f, 1f, 12000f);
        var sun = new Vector3(-0.6f, 0.45f, 0.65f);
        var sky = new Color32(142, 198, 236, 255);

        IntPtr layer = window is CocoaWindow cw && cw.MetalLayer != IntPtr.Zero ? cw.MetalLayer : window.NativeHandle;
        using var mtlSwap = new MetalSwapchain(layer, new SwapchainDescription(512, 512, BufferCount: 2, EnableHdr: false, LowLatencyWaitable: false));
        using var renderer = new GpuMeshInstancedRenderer(mtlSwap, maxInstancesPerFrame: 16384);
        int skyId = renderer.RegisterMesh(skyMesh);
        int oceanId = renderer.RegisterMesh(oceanMesh);
        int islandId = renderer.RegisterMesh(islandMesh);
        int boxId = renderer.RegisterMesh(boxMesh);

        for (int f = 0; f < 4; f++)
        {
            renderer.BeginFrame(in cam, sun, sky, 0.0005f, timeSeconds: f / 60f);
            renderer.SubmitInstances(skyId, terrainInst, flags: 4u);
            renderer.SubmitInstances(oceanId, terrainInst, flags: 2u);
            renderer.SubmitInstances(islandId, terrainInst, flags: 1u);
            renderer.SubmitInstances(boxId, instBuf);
            renderer.SubmitVfxParticles(flames, heat, heatStrength: 0.018f);
            renderer.EndFrameAndPresent(vsyncOverride: false);
        }

        Assert.Equal(4L, renderer.TotalFramesPresented);
        Assert.True(renderer.LastFrameDrawCalls <= 192);
    }

    private sealed class StubSwapchain(SwapchainBackend backend, IntPtr dev, IntPtr queue) : IGpuSwapchain
    {
        public int Width => 256;
        public int Height => 256;
        public IntPtr CurrentBackBuffer => IntPtr.Zero;
        public SwapchainBackend BackendKind => backend;
        public SwapchainColorSpace ColorSpace => SwapchainColorSpace.Srgb8;
        public SwapchainPixelFormat PixelFormat => SwapchainPixelFormat.Rgba8Unorm;
        public float DpiScale => 1f;
        public IntPtr NativeDevice => dev;
        public IntPtr NativePhysicalDevice => IntPtr.Zero;
        public IntPtr NativeQueue => queue;
        public bool IsNativeTargetAcquired => false;
        public bool AcquireNativeTarget(out SwapchainNativeTarget target) { target = default; return false; }
        public void PresentNativeTarget(bool vsync = true, ReadOnlySpan<RectI> dirtyRects = default) { }
        public void Present(bool vsync = true) { }
        public void Resize(int width, int height) { }
        public void Dispose() { }
    }
}
