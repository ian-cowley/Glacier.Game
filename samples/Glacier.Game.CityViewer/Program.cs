using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Input;
using Glacier.Desktop.Windowing.Platform;
using Glacier.Desktop.Windowing.Platform.Headless;
using Glacier.Desktop.Windowing.Platform.Mac;
using Glacier.Desktop.Windowing.Swapchain.D3D12;
using Glacier.Desktop.Windowing.Swapchain.Metal;
using Glacier.Desktop.Windowing.Swapchain.Vulkan;
using Glacier.Game.Rendering;
using Glacier.Game.WorldGen;

// Win32 Virtual Keys for interactive controls.
const int VK_SHIFT = 0x10;
const int VK_ESCAPE = 0x1B;
const int VK_SPACE = 0x20;
const int VK_LEFT = 0x25;
const int VK_UP = 0x26;
const int VK_RIGHT = 0x27;
const int VK_DOWN = 0x28;
const int VK_1 = 0x31;
const int VK_2 = 0x32;
const int VK_3 = 0x33;
const int VK_4 = 0x34;
const int VK_5 = 0x35;
const int VK_A = 0x41;
const int VK_D = 0x44;
const int VK_E = 0x45;
const int VK_G = 0x47;
const int VK_H = 0x48;
const int VK_O = 0x4F;
const int VK_P = 0x50;
const int VK_Q = 0x51;
const int VK_S = 0x53;
const int VK_T = 0x54;
const int VK_W = 0x57;

bool isBench = args.Any(a => a.Equals("--bench", StringComparison.OrdinalIgnoreCase));
bool useMetal = OperatingSystem.IsMacOS() || args.Any(a => a.Equals("--metal", StringComparison.OrdinalIgnoreCase));
bool useVulkan = !useMetal && (OperatingSystem.IsLinux() || args.Any(a => a.Equals("--vulkan", StringComparison.OrdinalIgnoreCase)));
string backendLabel = useMetal ? "Apple Metal (MSL)" : useVulkan ? "Vulkan (SPIR-V)" : "Direct3D 12 (DXIL)";
string backendShort = useMetal ? "Metal" : useVulkan ? "Vulkan" : "D3D12";
string? screenshotPath = null;
string? recordFramesDir = null;
int benchFrames = 120;
for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i].Equals("--screenshot", StringComparison.OrdinalIgnoreCase))
        screenshotPath = Path.GetFullPath(args[i + 1]);
    else if (args[i].Equals("--record-frames", StringComparison.OrdinalIgnoreCase))
        recordFramesDir = Path.GetFullPath(args[i + 1]);
    else if (args[i].Equals("--frames", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[i + 1], out int parsedFrames) && parsedFrames > 0)
        benchFrames = parsedFrames;
}
if (recordFramesDir != null)
    Directory.CreateDirectory(recordFramesDir);
int width = isBench ? 1920 : 1280;
int height = isBench ? 1080 : 720;

string phase1Bundle = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets", "city", "male_phase1", "male_phase1_with_glb.glaciercity"));
string phase0Bundle = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "assets", "city", "male_phase0", "male_phase0_with_glb.glaciercity"));
string bundlePath = File.Exists(phase1Bundle) ? phase1Bundle : phase0Bundle;

Console.WriteLine("=== Glacier.Game.CityViewer (Pillar 19 Phase 2c — Shadows + Free-Fly + XPBD Physics) ===");
Console.WriteLine($"Mode       : {(isBench ? $"Benchmark ({width}x{height}, {benchFrames} frames)" : $"Interactive ({width}x{height})")}");
Console.WriteLine($"Backend    : {backendLabel}");
Console.WriteLine($"Bundle     : {bundlePath}");
if (!isBench)
{
    Console.WriteLine("Controls   : WASD+QE Fly | Shift Boost | Drag/Arrows Look | 1-5 Presets | O Orbit | T/G Sun | H Heat | Space Drop Buoys | P Save PNG | Esc Exit");
}
if (screenshotPath != null)
    Console.WriteLine($"Screenshot : {screenshotPath}");

var swLoad = Stopwatch.StartNew();
CityData city = File.Exists(bundlePath)
    ? CityParcelGenerator.Generate(bundlePath.Contains("phase1") ? CityBlueprint.CreateMaleMaldivesPhase1(1902) : CityBlueprint.CreateMaleMaldivesPhase0(1901))
    : CityParcelGenerator.Generate(CityBlueprint.CreateMaleMaldivesPhase1(1902));
CityBlueprint bp = city.Blueprint;

Mesh3D[] lod0Meshes = File.Exists(bundlePath)
    ? GlbMeshLoader.LoadArchetypeKitFromBundle(bundlePath, bp)
    : bp.Archetypes.Select(a => CityGeometryBuilder.CreateBaseAlignedBox(a.BaseWidthX, a.BaseHeightZ, a.BaseDepthY, Color32.White, a.SupportsTint ? 1f : 0f)).ToArray();

var staticList = new List<MeshInstance3D>(Math.Min(city.Instances.Count, 120000));
var staticArchList = new List<byte>(Math.Min(city.Instances.Count, 120000));
int staticBoatsSeen = 0;
const float bargeExclR2 = 36f * 36f;
for (int i = 0; i < city.Instances.Count; i++)
{
    InstanceRecord rec = city.Instances[i];
    bool keep = rec.ArchetypeId <= 43 || (rec.ArchetypeId >= 52 && rec.ArchetypeId <= 56) || (i % 10 == 0 && staticList.Count < 110000);
    if (!keep) continue;
    if (rec.ArchetypeId >= 44 && rec.ArchetypeId <= 51) continue; // road vehicles handled by live CityTrafficSystem
    if (rec.ArchetypeId >= 34 && rec.ArchetypeId <= 43)
    {
        float dxB = rec.X - CityTrafficSystem.FireBargeX;
        float dzB = -rec.Y - CityTrafficSystem.FireBargeZ;
        if (dxB * dxB + dzB * dzB < bargeExclR2) continue;
        if ((staticBoatsSeen++ % 2) != 0) continue;
    }
    var inst = MeshInstance3D.FromZUpInstance(in rec, lod: 0);
    if (rec.ArchetypeId <= 32)
        inst.Position.Y -= 0.10f; // sink coplanar bottom cap cleanly inside island slab
    staticList.Add(inst);
    staticArchList.Add(rec.ArchetypeId);
}
MeshInstance3D[] staticInstances = staticList.ToArray();
byte[] staticArchIds = staticArchList.ToArray();

var traffic = new CityTrafficSystem(city, vehicleCount: 600, boatCount: 90, seed: 777);
var dynInstances = new MeshInstance3D[traffic.TotalAgentCount];
var dynArchIds = new byte[traffic.TotalAgentCount];

var vfx = new CityVfxSystem(flameParticles: 1800, heatParticles: 600, seed: 909);
var flameBuf = new VfxParticle3D[vfx.FlameCount];
var heatBuf = new VfxParticle3D[vfx.HeatCount];

using var physics = new CityPhysicsSandbox(city, maxBodies: 256, seed: 2026);
var buoyBuf = new MeshInstance3D[physics.MaxBodies];
swLoad.Stop();

Console.WriteLine($"Loaded     : {bp.Archetypes.Count} archetypes, {city.Buildings.Count:N0} buildings, {staticInstances.Length:N0} static + {traffic.TotalAgentCount:N0} live agents + {vfx.TotalParticleCount:N0} VFX ({swLoad.ElapsedMilliseconds} ms)");

using var window = WindowFactory.CreateWindow(new WindowOptions
{
    Title = $"Glacier.Game — Malé, Maldives ({backendShort})",
    Width = width,
    Height = height,
    IsVisible = !isBench
});

if (window is HeadlessWindow || window.NativeHandle == IntPtr.Zero)
{
    Console.Error.WriteLine("ERROR: Native window creation failed (required for hardware GPU swapchain).");
    Environment.Exit(2);
}

var input = new InputState();
bool running = true;
window.InputReceived += evt => input.OnInput(in evt);
window.Closing += () => running = false;

IGpuSwapchain swapchain = useMetal
    ? new MetalSwapchain(
        window is CocoaWindow cw && cw.MetalLayer != IntPtr.Zero ? cw.MetalLayer : window.NativeHandle,
        new SwapchainDescription(width, height, BufferCount: 2, EnableHdr: false, LowLatencyWaitable: false))
    : useVulkan
        ? new VulkanSwapchain(window, new SwapchainDescription(width, height, BufferCount: 2))
        : new D3D12Swapchain(window.NativeHandle, new SwapchainDescription(width, height, BufferCount: 2, EnableHdr: false, LowLatencyWaitable: false));

using (swapchain)
using (var renderer = new GpuMeshInstancedRenderer(swapchain, maxInstancesPerFrame: 262_144))
{
    window.Resized += (w, h) => renderer.Resize(w, h);

    using Mesh3D skyDomeMesh = CityGeometryBuilder.CreateSkyDomeMesh();
    int skyDomeMeshId = renderer.RegisterMesh(skyDomeMesh);
    using Mesh3D oceanMesh = CityGeometryBuilder.CreateAnimatedOceanMesh(gridCells: 144, innerHalfExtent: 1650f, outerHalfExtent: 10000f);
    int oceanMeshId = renderer.RegisterMesh(oceanMesh);
    using Mesh3D islandMesh = CityGeometryBuilder.CreateIslandAndRoadsMesh(city);
    int islandMeshId = renderer.RegisterMesh(islandMesh);
    MeshInstance3D[] worldOriginInst = [new MeshInstance3D(Vector3.Zero, Quaternion.Identity, Vector3.One, 0xFFFFFFFFu, 0)];

    using Mesh3D bargeMesh = CityGeometryBuilder.CreateBaseAlignedBox(14f, 2.3f, 22f, new Color32(46, 52, 60, 255), tintMask: 0f, metallic: 0.72f);
    int bargeMeshId = renderer.RegisterMesh(bargeMesh);
    MeshInstance3D[] bargeInst = [new MeshInstance3D(new Vector3(24f, -0.3f, -472f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.25f), Vector3.One, 0xFFFFFFFFu, 0)];

    // Beveled cube unit mesh for XPBD rigid buoys & cargo crates dropped with Space.
    using Mesh3D buoyMesh = Mesh3D.CreateBox(1f, 1f, 1f, Color32.White);
    int buoyMeshId = renderer.RegisterMesh(buoyMesh);

    var lodSets = new MeshLodSet[bp.Archetypes.Count];
    for (int i = 0; i < bp.Archetypes.Count; i++)
    {
        int id0 = renderer.RegisterMesh(lod0Meshes[i]);
        lod0Meshes[i].Dispose();
        var a = bp.Archetypes[i];
        if (a.Category is "foliage" or "boat" or "landmark" or "vehicle")
        {
            lodSets[i] = new MeshLodSet(id0, id0, id0);
            continue;
        }
        Color32 proxyCol = new(226, 218, 206, 255);
        using Mesh3D lod2Proxy = CityGeometryBuilder.CreateBaseAlignedBox(
            a.BaseWidthX, a.BaseHeightZ, a.BaseDepthY, proxyCol, a.SupportsTint ? 1.0f : 0.0f);
        int id2 = renderer.RegisterMesh(lod2Proxy);
        lodSets[i] = new MeshLodSet(id0, id0, id2);
    }

    var batcher = new CityRenderBatcher(lodSets, bp, maxCapacity: 200_000)
    {
        Lod1Distance = 300f,
        Lod2Distance = 600f,
        FoliageCullDistance = 420f,
        VehicleCullDistance = 520f,
        TinyClutterCullDistance = 200f,
        FarCullDistance = 2400f
    };

    // Camera state (Free-Fly + Presets + Auto-Orbit).
    Vector3 camPos = new(76f, 20f, -536f);
    Vector3 initDir = Vector3.Normalize(new Vector3(18f, 11f, -430f) - camPos);
    float camYaw = MathF.Atan2(initDir.X, initDir.Z);
    float camPitch = MathF.Asin(Math.Clamp(initDir.Y, -0.99f, 0.99f));
    bool autoOrbit = true;
    bool heatEnabled = true;
    float sunElevDeg = 19f;
    float sunAzimDeg = -46f;

    float prevMouseX = 0f, prevMouseY = 0f;
    bool hadMousePos = false;
    bool prevSpace = false, prevO = false, prevH = false, prevP = false;
    bool prev1 = false, prev2 = false, prev3 = false, prev4 = false, prev5 = false;

    void SetPreset(Vector3 pos, Vector3 lookAt)
    {
        autoOrbit = false;
        camPos = pos;
        Vector3 d = Vector3.Normalize(lookAt - pos);
        camYaw = MathF.Atan2(d.X, d.Z);
        camPitch = MathF.Asin(Math.Clamp(d.Y, -0.99f, 0.99f));
    }

    (Vector3 SunDir, Color32 SkyColor) EvalSunAndSky(float elevDeg, float azimDeg)
    {
        float el = elevDeg * MathF.PI / 180f;
        float az = azimDeg * MathF.PI / 180f;
        Vector3 dir = Vector3.Normalize(new Vector3(MathF.Cos(el) * MathF.Sin(az), MathF.Sin(el), MathF.Cos(el) * MathF.Cos(az)));
        float dayT = Math.Clamp((elevDeg - 8f) / 14f, 0f, 1f);
        byte sr = (byte)(218 + (132 - 218) * dayT);
        byte sg = (byte)(164 + (196 - 164) * dayT);
        byte sb = (byte)(132 + (240 - 132) * dayT);
        return (dir, new Color32(sr, sg, sb, 255));
    }

    // Warmup 2 frames.
    var (initSun, initSky) = EvalSunAndSky(sunElevDeg, sunAzimDeg);
    for (int w = 0; w < 2; w++)
    {
        int nDyn = traffic.Step(1f / 60f, dynInstances, dynArchIds);
        var (fn, hn) = vfx.Step(1f / 60f, flameBuf, heatBuf);
        var cam = new Camera3D(new Vector3(140f, 68f, -680f), new Vector3(-20f, 16f, -340f), width / (float)height, 55f, 2.0f, 14000f);
        batcher.BuildFrameBuckets(in cam, staticInstances, staticArchIds, dynInstances.AsSpan(0, nDyn), dynArchIds.AsSpan(0, nDyn));
        renderer.BeginFrame(in cam, initSun, initSky, fogDensity: 0.00048f, timeSeconds: 0f);
        renderer.SubmitInstances(skyDomeMeshId, worldOriginInst, flags: 4u);
        renderer.SubmitInstances(oceanMeshId, worldOriginInst, flags: 2u);
        renderer.SubmitInstances(islandMeshId, worldOriginInst, flags: 1u);
        renderer.SubmitInstances(bargeMeshId, bargeInst, flags: 1u);
        renderer.SubmitBuckets(batcher.PackedInstances, batcher.ActiveBuckets);
        renderer.SubmitVfxParticles(flameBuf.AsSpan(0, fn), heatBuf.AsSpan(0, hn), heatStrength: 0.022f, horizonShimmer: 0.00045f);
        renderer.EndFrameAndPresent(vsyncOverride: false);
    }

    double totalTrafficMs = 0, totalVfxMs = 0, totalPhysMs = 0, totalBatchMs = 0;
    int maxDrawCalls = 0;
    long totalVisInst = 0;
    int frameCount = 0;
    int shotFrame = Math.Min(60, benchFrames - 1);
    float simTime = 0f;
    var swTotal = Stopwatch.StartNew();
    var swFrame = Stopwatch.StartNew();
    var swStep = new Stopwatch();
    var swTitle = Stopwatch.StartNew();
    int fpsAccum = 0;

    while (running && (!isBench || frameCount < benchFrames))
    {
        float dt = isBench ? (recordFramesDir != null ? 1f / 30f : 1f / 60f) : Math.Clamp((float)swFrame.Elapsed.TotalSeconds, 0.001f, 0.05f);
        swFrame.Restart();
        simTime += dt;

        if (!isBench)
        {
            input.NewFrame();
            window.PollEvents();
            if (input.Keyboard.IsKeyDown(VK_ESCAPE)) break;

            bool space = input.Keyboard.IsKeyDown(VK_SPACE);
            bool oKey = input.Keyboard.IsKeyDown(VK_O);
            bool hKey = input.Keyboard.IsKeyDown(VK_H);
            bool pKey = input.Keyboard.IsKeyDown(VK_P);
            bool k1 = input.Keyboard.IsKeyDown(VK_1), k2 = input.Keyboard.IsKeyDown(VK_2), k3 = input.Keyboard.IsKeyDown(VK_3), k4 = input.Keyboard.IsKeyDown(VK_4), k5 = input.Keyboard.IsKeyDown(VK_5);

            if (oKey && !prevO) autoOrbit = !autoOrbit;
            if (hKey && !prevH) heatEnabled = !heatEnabled;
            if (pKey && !prevP)
            {
                string livePath = Path.GetFullPath("male_live_capture.png");
                renderer.RequestScreenshot(livePath);
                Console.WriteLine($"Captured screenshot -> {livePath}");
            }
            if (k1 && !prev1) SetPreset(new Vector3(76f, 20f, -536f), new Vector3(18f, 11f, -430f));
            if (k2 && !prev2) SetPreset(new Vector3(-92f, 28f, -482f), new Vector3(-20f, 14f, -340f));
            if (k3 && !prev3) SetPreset(new Vector3(-860f, 520f, -1040f), new Vector3(0f, 12f, -40f));
            if (k4 && !prev4) SetPreset(new Vector3(40f, 9f, 180f), new Vector3(40f, 14f, -340f));
            if (k5 && !prev5) SetPreset(new Vector3(365f, 30f, -710f), new Vector3(215f, 10f, -560f));

            if (input.Keyboard.IsKeyDown(VK_T)) sunElevDeg = Math.Min(65f, sunElevDeg + 22f * dt);
            if (input.Keyboard.IsKeyDown(VK_G)) sunElevDeg = Math.Max(8f, sunElevDeg - 22f * dt);

            bool dragging = input.Mouse.LeftButton || input.Mouse.RightButton;
            float dx = input.Mouse.DeltaX;
            float dy = input.Mouse.DeltaY;
            if (dragging && hadMousePos && MathF.Abs(dx) < 0.01f && MathF.Abs(dy) < 0.01f)
            {
                dx = input.Mouse.X - prevMouseX;
                dy = input.Mouse.Y - prevMouseY;
            }
            prevMouseX = input.Mouse.X;
            prevMouseY = input.Mouse.Y;
            hadMousePos = true;

            if (dragging && (MathF.Abs(dx) > 0.01f || MathF.Abs(dy) > 0.01f))
            {
                autoOrbit = false;
                camYaw -= dx * 0.0045f;
                camPitch = Math.Clamp(camPitch - dy * 0.0045f, -1.45f, 1.45f);
            }
            float turnSpeed = 1.6f * dt;
            if (input.Keyboard.IsKeyDown(VK_LEFT)) { autoOrbit = false; camYaw += turnSpeed; }
            if (input.Keyboard.IsKeyDown(VK_RIGHT)) { autoOrbit = false; camYaw -= turnSpeed; }
            if (input.Keyboard.IsKeyDown(VK_UP)) { autoOrbit = false; camPitch = Math.Clamp(camPitch + turnSpeed, -1.45f, 1.45f); }
            if (input.Keyboard.IsKeyDown(VK_DOWN)) { autoOrbit = false; camPitch = Math.Clamp(camPitch - turnSpeed, -1.45f, 1.45f); }

            Vector3 fwd = Vector3.Normalize(new Vector3(MathF.Cos(camPitch) * MathF.Sin(camYaw), MathF.Sin(camPitch), MathF.Cos(camPitch) * MathF.Cos(camYaw)));
            Vector3 right = Vector3.Normalize(Vector3.Cross(fwd, Vector3.UnitY));
            float speed = (input.Keyboard.IsKeyDown(VK_SHIFT) ? 240f : 72f) * dt;
            Vector3 move = Vector3.Zero;
            if (input.Keyboard.IsKeyDown(VK_W)) move += fwd;
            if (input.Keyboard.IsKeyDown(VK_S)) move -= fwd;
            if (input.Keyboard.IsKeyDown(VK_D)) move += right;
            if (input.Keyboard.IsKeyDown(VK_A)) move -= right;
            if (input.Keyboard.IsKeyDown(VK_E)) move += Vector3.UnitY;
            if (input.Keyboard.IsKeyDown(VK_Q)) move -= Vector3.UnitY;
            if (move.LengthSquared() > 1e-6f)
            {
                autoOrbit = false;
                camPos += Vector3.Normalize(move) * speed;
                camPos.Y = Math.Max(2.0f, camPos.Y);
            }

            if (space && !prevSpace)
            {
                physics.SpawnCluster(camPos + fwd * 8f, fwd, count: 5, speed: 34f);
            }

            prevSpace = space; prevO = oKey; prevH = hKey; prevP = pKey;
            prev1 = k1; prev2 = k2; prev3 = k3; prev4 = k4; prev5 = k5;
        }
        else if (frameCount == (recordFramesDir != null ? 180 : 10))
        {
            // Spawn non-overlapping buoyant XPBD crates cleanly above the harbour lagoon.
            physics.SpawnCluster(new Vector3(-12f, 4.2f, -494f), new Vector3(0.25f, -0.8f, 0.35f), count: 2, speed: 3.5f);
            physics.SpawnCluster(new Vector3(4f, 4.6f, -498f), new Vector3(0.15f, -0.85f, 0.25f), count: 2, speed: 3.2f);
            physics.SpawnCluster(new Vector3(42f, 4.4f, -492f), new Vector3(-0.20f, -0.85f, 0.30f), count: 2, speed: 3.5f);
            physics.SpawnCluster(new Vector3(54f, 4.2f, -486f), new Vector3(-0.15f, -0.85f, 0.15f), count: 2, speed: 3.0f);
        }

        Vector3 eye, target;
        if (recordFramesDir != null)
        {
            float u = frameCount / (float)Math.Max(1, benchFrames - 1);
            // Smooth 5-waypoint Catmull-Rom single-take tour over the harbour, barge, quay & skyline.
            Vector3[] eyePts =
            [
                new(155f, 36f, -610f),
                new(78f, 20f, -536f),
                new(15f, 19f, -518f),
                new(-78f, 34f, -445f),
                new(-210f, 115f, -590f)
            ];
            Vector3[] tgtPts =
            [
                new(24f, 10f, -455f),
                new(22f, 11f, -468f),
                new(-12f, 14f, -365f),
                new(-8f, 16f, -240f),
                new(0f, 18f, -140f)
            ];
            eye = EvalCatmullRom(eyePts, u);
            target = EvalCatmullRom(tgtPts, u);
            renderer.RequestScreenshot(Path.Combine(recordFramesDir, $"frame_{frameCount:D4}.png"));
        }
        else if (isBench && screenshotPath != null && frameCount == shotFrame)
        {
            eye = new Vector3(76f, 20f, -536f);
            target = new Vector3(18f, 11f, -430f);
            renderer.RequestScreenshot(screenshotPath);
        }
        else if (autoOrbit)
        {
            float angle = 0.25f + simTime * 0.22f;
            float radius = 640f + MathF.Sin(simTime * 0.35f) * 260f;
            eye = new Vector3(MathF.Cos(angle) * radius, 85f + MathF.Sin(simTime * 0.45f) * 55f, -340f + MathF.Sin(angle) * radius * 0.65f);
            target = new Vector3(0f, 14f, -300f);
            camPos = eye;
            Vector3 d = Vector3.Normalize(target - eye);
            camYaw = MathF.Atan2(d.X, d.Z);
            camPitch = MathF.Asin(Math.Clamp(d.Y, -0.99f, 0.99f));
        }
        else
        {
            Vector3 fwd = Vector3.Normalize(new Vector3(MathF.Cos(camPitch) * MathF.Sin(camYaw), MathF.Sin(camPitch), MathF.Cos(camPitch) * MathF.Cos(camYaw)));
            eye = camPos;
            target = camPos + fwd * 120f;
        }

        var (sunDir, skyColor) = EvalSunAndSky(sunElevDeg, sunAzimDeg);
        var cam = new Camera3D(eye, target, renderer.Width / (float)Math.Max(1, renderer.Height), 55f, 2.0f, 14000f);

        swStep.Restart();
        int nDyn = traffic.Step(dt, dynInstances, dynArchIds);
        swStep.Stop();
        totalTrafficMs += swStep.Elapsed.TotalMilliseconds;

        swStep.Restart();
        var (nFlame, nHeat) = vfx.Step(dt, flameBuf, heatBuf);
        swStep.Stop();
        totalVfxMs += swStep.Elapsed.TotalMilliseconds;

        swStep.Restart();
        int nBuoys = physics.Step(dt, simTime, buoyBuf);
        swStep.Stop();
        totalPhysMs += swStep.Elapsed.TotalMilliseconds;

        swStep.Restart();
        batcher.BuildFrameBuckets(in cam, staticInstances, staticArchIds, dynInstances.AsSpan(0, nDyn), dynArchIds.AsSpan(0, nDyn));
        swStep.Stop();
        totalBatchMs += swStep.Elapsed.TotalMilliseconds;

        CityTrafficSystem.SampleOceanWave(24f, -472f, simTime, out float bargeY, out Vector3 bargeN);
        Quaternion bargeTilt = Quaternion.CreateFromAxisAngle(Vector3.Cross(Vector3.UnitY, bargeN), MathF.Acos(Math.Clamp(bargeN.Y, -1f, 1f)) * 0.6f);
        bargeInst[0] = new MeshInstance3D(
            new Vector3(24f, bargeY - 0.35f, -472f),
            Quaternion.Normalize(bargeTilt * Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.25f)),
            Vector3.One,
            0xFFFFFFFFu,
            0);

        renderer.BeginFrame(in cam, sunDir, skyColor, fogDensity: 0.00048f, timeSeconds: simTime);
        renderer.SubmitInstances(skyDomeMeshId, worldOriginInst, flags: 4u);
        renderer.SubmitInstances(oceanMeshId, worldOriginInst, flags: 2u);
        renderer.SubmitInstances(islandMeshId, worldOriginInst, flags: 1u);
        renderer.SubmitInstances(bargeMeshId, bargeInst, flags: 1u);
        if (nBuoys > 0) renderer.SubmitInstances(buoyMeshId, buoyBuf.AsSpan(0, nBuoys), flags: 1u);
        renderer.SubmitBuckets(batcher.PackedInstances, batcher.ActiveBuckets);
        renderer.SubmitVfxParticles(
            flameBuf.AsSpan(0, nFlame),
            heatEnabled ? heatBuf.AsSpan(0, nHeat) : ReadOnlySpan<VfxParticle3D>.Empty,
            heatStrength: heatEnabled ? 0.022f : 0f,
            horizonShimmer: heatEnabled ? 0.00045f : 0f);
        renderer.EndFrameAndPresent(vsyncOverride: !isBench);

        if (renderer.LastFrameDrawCalls > maxDrawCalls) maxDrawCalls = renderer.LastFrameDrawCalls;
        totalVisInst += renderer.LastFrameInstances;
        frameCount++;
        fpsAccum++;

        if (!isBench && swTitle.ElapsedMilliseconds >= 500)
        {
            double liveFps = fpsAccum / swTitle.Elapsed.TotalSeconds;
            window.Title = $"Malé, Maldives [{(useVulkan ? "VK" : "DX12")}] | {liveFps:F0} FPS | {renderer.LastFrameInstances:N0} inst | {nBuoys} buoys | Sun {sunElevDeg:F0}° | {(autoOrbit ? "ORBIT" : "FREE-FLY")} | Space=Drop 1-5=Presets";
            swTitle.Restart();
            fpsAccum = 0;
        }
    }
    swTotal.Stop();

    int n = Math.Max(1, frameCount);
    double avgFrameMs = swTotal.Elapsed.TotalMilliseconds / n;
    double fps = 1000.0 / Math.Max(0.001, avgFrameMs);
    Console.WriteLine($"\nRenderer    : {renderer.BackendName}");
    Console.WriteLine($"Resolution  : {renderer.Width}x{renderer.Height} ({n} frames)");
    Console.WriteLine($"FPS         : {fps:F1} FPS (avg {avgFrameMs:F2} ms/frame)");
    Console.WriteLine($"Traffic ms  : {totalTrafficMs / n:F3} ms/frame ({traffic.TotalAgentCount:N0} live agents)");
    Console.WriteLine($"VFX ms      : {totalVfxMs / n:F3} ms/frame ({vfx.FlameCount:N0} flame + {vfx.HeatCount:N0} heat particles)");
    Console.WriteLine($"Physics ms  : {totalPhysMs / n:F3} ms/frame ({physics.ActiveBodyCount} XPBD rigid buoys)");
    Console.WriteLine($"Batcher ms  : {totalBatchMs / n:F3} ms/frame (avg {(double)totalVisInst / n:N0} visible inst/frame)");
    Console.WriteLine($"Max Draws   : {maxDrawCalls} (incl. 2K shadow pass, ocean, island, barge, buoys, <=192 buckets, 2 VFX + 1 post)");
    if (screenshotPath != null)
        Console.WriteLine($"Saved PNG   : {screenshotPath} ({(File.Exists(screenshotPath) ? new FileInfo(screenshotPath).Length : 0):N0} B)");

    if (isBench)
    {
        if (maxDrawCalls > 200) { Console.Error.WriteLine($"ERROR: Draw calls {maxDrawCalls} exceeded 200!"); Environment.Exit(3); }
        if (recordFramesDir == null && fps < 60.0) { Console.Error.WriteLine($"ERROR: FPS {fps:F1} below 60 FPS gate!"); Environment.Exit(4); }
        Console.WriteLine(recordFramesDir == null
            ? "\nSUCCESS: Phase 2c 1080p Shadow + Physics + VFX gates PASSED."
            : $"\nSUCCESS: Recorded {n} frames to {recordFramesDir}.");
    }
}

static Vector3 EvalCatmullRom(Vector3[] pts, float u)
{
    int segs = pts.Length - 1;
    float s = Math.Clamp(u, 0f, 1f) * segs;
    int i = Math.Min((int)s, segs - 1);
    float t = s - i;
    float t2 = t * t;
    float t3 = t2 * t;
    Vector3 p0 = pts[Math.Max(0, i - 1)];
    Vector3 p1 = pts[i];
    Vector3 p2 = pts[i + 1];
    Vector3 p3 = pts[Math.Min(pts.Length - 1, i + 2)];
    return 0.5f * ((2f * p1)
        + (-p0 + p2) * t
        + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2
        + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
}
