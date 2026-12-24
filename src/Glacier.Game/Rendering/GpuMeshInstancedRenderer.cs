namespace Glacier.Game.Rendering;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using Glacier.Desktop.Windowing;

/// <summary>
/// Hardware GPU-instanced 3D city renderer targeting <see cref="IGpuSwapchain"/>
/// (Direct3D 12 DXIL, Vulkan SPIR-V, and Apple Silicon Metal MSL) with a 3-pass pipeline:
/// <list type="number">
///   <item>Opaque city + animated Gerstner ocean into offscreen <c>SceneColor</c> + <c>D32_SFLOAT</c> depth.</item>
///   <item>Alpha-blended volumetric blackbody flames/smoke into <c>SceneColor</c>, and depth-tested heat plumes into <c>HeatMask</c>.</item>
///   <item>Full-screen heat-current refraction &amp; chromatic dispersion composite onto the swapchain backbuffer.</item>
/// </list>
/// </summary>
public sealed unsafe partial class GpuMeshInstancedRenderer : IDisposable
{
    public const int DefaultMaxInstancesPerFrame = 262_144;
    public const int DefaultMaxVfxParticles = 16_384;
    public const int MaxRegisteredMeshes = 512;
    public const int ShadowMapSize = 2048;

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct MeshRange(int VertexOffset, int IndexOffset, int IndexCount);

    private readonly IGpuSwapchain _swapchain;
    private readonly SwapchainBackend _backend;
    private readonly int _maxInstances;
    private readonly int _maxVfxParticles;

    private int _width;
    private int _height;
    private bool _inFrame;
    private bool _disposed;
    private string? _pendingScreenshotPath;

    // CPU mega-buffer staging for registered meshes (uploaded once on first draw or when dirty).
    private readonly List<Vertex3D> _cpuVertices = new(65536);
    private readonly List<uint> _cpuIndices = new(131072);
    private readonly List<MeshRange> _meshes = new(128);
    private bool _geometryDirty;

    // Per-frame draw state
    private CityDrawPushConstants _framePush;
    private ShadowLightConstants _shadowPush;
    private VfxPushConstants _vfxPush;
    private PostHeatPushConstants _postPush;
    private readonly List<DrawBucket> _frameDraws = new(256);
    private MeshInstance3D* _frameInstances;
    private int _frameInstanceCount;
    private VfxParticle3D* _frameFlames;
    private int _frameFlameCount;
    private VfxParticle3D* _frameHeat;
    private int _frameHeatCount;
    private Color32 _clearColor = new(122, 178, 224, 255);

    // D3D12 state
    private IntPtr _d3dDevice;
    private IntPtr _d3dQueue;
    private IntPtr _d3dRootSig;
    private IntPtr _d3dPso;
    private IntPtr _d3dShadowPso;
    private IntPtr _d3dVfxRootSig;
    private IntPtr _d3dFlamePso;
    private IntPtr _d3dHeatPso;
    private IntPtr _d3dPostRootSig;
    private IntPtr _d3dPostPso;
    private IntPtr _d3dDsvHeap;
    private uint _d3dDsvStride;
    private IntPtr _d3dRtvHeap;
    private uint _d3dRtvStride;
    private IntPtr _d3dSrvHeap;
    private uint _d3dSrvStride;
    private IntPtr _d3dDepthTex;
    private IntPtr _d3dShadowTex;
    private IntPtr _d3dSceneColorTex;
    private IntPtr _d3dHeatMaskTex;
    private IntPtr[] _d3dShadowCbBuffers = [];
    private IntPtr[] _d3dShadowCbMapped = [];
    private ulong[] _d3dShadowCbGpuVa = [];
    private IntPtr[] _d3dCmdAllocs = [];
    private IntPtr _d3dCmdList;
    private IntPtr _d3dFence;
    private IntPtr _d3dFenceEvent;
    private ulong _d3dFenceValue;
    private ulong[] _d3dSlotFenceValues = [];
    private IntPtr[] _d3dInstanceBuffers = [];
    private IntPtr[] _d3dInstanceMapped = [];
    private ulong[] _d3dInstanceGpuVa = [];
    private IntPtr[] _d3dVfxBuffers = [];
    private IntPtr[] _d3dVfxMapped = [];
    private ulong[] _d3dVfxGpuVa = [];
    private IntPtr _d3dVertexBuffer;
    private IntPtr _d3dVertexUpload;
    private IntPtr _d3dIndexBuffer;
    private IntPtr _d3dIndexUpload;
    private ulong _d3dVertexGpuVa;
    private ulong _d3dIndexGpuVa;
    private int _d3dUploadedVertBytes;
    private int _d3dUploadedIdxBytes;
    private bool _d3dPendingGeomCopy;
    private int _d3dFrameSlot;

    // Vulkan state
    private IntPtr _vkLib;
    private IntPtr _vkDevice;
    private IntPtr _vkPhysDevice;
    private IntPtr _vkQueue;
    private ulong _vkRenderPassShadow;
    private ulong _vkRenderPassScene;
    private ulong _vkRenderPassHeat;
    private ulong _vkRenderPassPost;
    private ulong _vkPipelineLayout;
    private ulong _vkPipeline;
    private ulong _vkShadowPipeline;
    private ulong _vkVfxPipelineLayout;
    private ulong _vkFlamePipeline;
    private ulong _vkHeatPipeline;
    private ulong _vkPostPipelineLayout;
    private ulong _vkPostPipeline;
    private ulong _vkDescSetLayout;
    private ulong _vkVfxDescSetLayout;
    private ulong _vkPostDescSetLayout;
    private ulong _vkDescPool;
    private ulong _vkSampler;
    private ulong _vkCmdPool;
    private ulong _vkDepthImage, _vkDepthMem, _vkDepthView;
    private ulong _vkShadowImage, _vkShadowMem, _vkShadowView;
    private ulong _vkSceneImage, _vkSceneMem, _vkSceneView;
    private ulong _vkHeatImage, _vkHeatMem, _vkHeatView;
    private ulong _vkFbShadow, _vkFbScene, _vkFbHeat;
    private ulong _vkPostDescSet;
    private ulong _vkVertexBuf, _vkVertexMem;
    private ulong _vkIndexBuf, _vkIndexMem;
    private int _vkUploadedVertBytes, _vkUploadedIdxBytes;
    private IntPtr[] _vkCmdBuffers = [];
    private ulong[] _vkFences = [];
    private ulong[] _vkDescSets = [];
    private ulong[] _vkVfxDescSets = [];
    private ulong[] _vkInstanceBuffers = [];
    private ulong[] _vkInstanceMemories = [];
    private IntPtr[] _vkInstanceMapped = [];
    private ulong[] _vkShadowUboBuffers = [];
    private ulong[] _vkShadowUboMemories = [];
    private IntPtr[] _vkShadowUboMapped = [];
    private ulong[] _vkVfxBuffers = [];
    private ulong[] _vkVfxMemories = [];
    private IntPtr[] _vkVfxMapped = [];
    private readonly Dictionary<IntPtr, ulong> _vkPostFramebuffers = new();
    private int _vkFrameSlot;
    private int _vkCachedFormat;

    // Apple Metal state
    private IntPtr _mtlDevice;
    private IntPtr _mtlQueue;
    private IntPtr _mtlLibrary;
    private IntPtr _mtlShadowPso;
    private IntPtr _mtlCityPso;
    private IntPtr _mtlFlamePso;
    private IntPtr _mtlHeatPso;
    private IntPtr _mtlPostPso;
    private IntPtr _mtlDepthReadWrite;
    private IntPtr _mtlDepthReadOnly;
    private IntPtr _mtlDepthDisabled;
    private IntPtr _mtlShadowTex;
    private IntPtr _mtlDepthTex;
    private IntPtr _mtlSceneColorTex;
    private IntPtr _mtlHeatMaskTex;
    private IntPtr _mtlVertexBuffer;
    private IntPtr _mtlIndexBuffer;
    private IntPtr[] _mtlInstanceBuffers = [];
    private IntPtr[] _mtlInstanceMapped = [];
    private IntPtr[] _mtlVfxBuffers = [];
    private IntPtr[] _mtlVfxMapped = [];
    private IntPtr[] _mtlSlotCmdBufs = [];
    private int _mtlFrameSlot;

    public int Width => _width;
    public int Height => _height;
    public bool IsGpuAccelerated => true;
    public SwapchainBackend Backend => _backend;
    public string BackendName => _backend switch
    {
        SwapchainBackend.Direct3D12 => "Direct3D 12 Native GPU (DXIL D32F + 2K Shadows + Water/Flame/Heat)",
        SwapchainBackend.Vulkan => "Vulkan Native GPU (SPIR-V D32F + 2K Shadows + Water/Flame/Heat)",
        SwapchainBackend.Metal => "Apple Metal Native GPU (MSL D32F + 2K Shadows + Water/Flame/Heat)",
        _ => _backend.ToString()
    };

    public int RegisteredMeshCount => _meshes.Count;
    public long TotalDrawCalls { get; private set; }
    public int LastFrameDrawCalls { get; private set; }
    public int LastFrameInstances { get; private set; }
    public int LastFrameVfxParticles { get; private set; }
    public long TotalFramesPresented { get; private set; }
    public bool Vsync { get; set; }
    public bool ShadowsEnabled { get; set; } = true;

    public GpuMeshInstancedRenderer(
        IGpuSwapchain swapchain,
        int maxInstancesPerFrame = DefaultMaxInstancesPerFrame,
        int maxVfxParticles = DefaultMaxVfxParticles)
    {
        ArgumentNullException.ThrowIfNull(swapchain);
        _swapchain = swapchain;
        _backend = swapchain.BackendKind;
        _width = Math.Max(1, swapchain.Width);
        _height = Math.Max(1, swapchain.Height);
        _maxInstances = Math.Max(64, maxInstancesPerFrame);
        _maxVfxParticles = Math.Max(64, maxVfxParticles);

        if (_backend != SwapchainBackend.Direct3D12 && _backend != SwapchainBackend.Vulkan && _backend != SwapchainBackend.Metal)
            throw new PlatformNotSupportedException($"GpuMeshInstancedRenderer requires a Direct3D12, Vulkan, or Metal IGpuSwapchain (got {_backend}).");
        if (_backend == SwapchainBackend.Metal && !OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Metal GpuMeshInstancedRenderer backend is only supported on macOS.");
        if (swapchain.NativeDevice == IntPtr.Zero || swapchain.NativeQueue == IntPtr.Zero)
            throw new PlatformNotSupportedException($"Swapchain backend {_backend} does not expose a native GPU device/queue.");

        _frameInstances = (MeshInstance3D*)NativeMemory.AlignedAlloc(
            checked((nuint)sizeof(MeshInstance3D) * (nuint)_maxInstances), 64);
        _frameFlames = (VfxParticle3D*)NativeMemory.AlignedAlloc(
            checked((nuint)sizeof(VfxParticle3D) * (nuint)_maxVfxParticles), 64);
        _frameHeat = (VfxParticle3D*)NativeMemory.AlignedAlloc(
            checked((nuint)sizeof(VfxParticle3D) * (nuint)_maxVfxParticles), 64);

        try
        {
            if (_backend == SwapchainBackend.Direct3D12)
                InitializeD3D12();
            else if (_backend == SwapchainBackend.Vulkan)
                InitializeVulkan();
            else if (OperatingSystem.IsMacOS())
                InitializeMetal();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public int RegisterMesh(Mesh3D mesh)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(mesh);
        if (_meshes.Count >= MaxRegisteredMeshes)
            throw new InvalidOperationException($"GpuMeshInstancedRenderer supports at most {MaxRegisteredMeshes} registered meshes.");

        int meshId = _meshes.Count;
        int vOffset = _cpuVertices.Count;
        int iOffset = _cpuIndices.Count;

        ReadOnlySpan<Vertex3D> verts = mesh.Vertices;
        ReadOnlySpan<uint> indices = mesh.Indices;
        for (int i = 0; i < verts.Length; i++) _cpuVertices.Add(verts[i]);
        for (int i = 0; i < indices.Length; i++) _cpuIndices.Add(indices[i]);

        _meshes.Add(new MeshRange(vOffset, iOffset, indices.Length));
        _geometryDirty = true;
        return meshId;
    }

    public void RequestScreenshot(string pngPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pngPath);
        _pendingScreenshotPath = Path.GetFullPath(pngPath);
    }

    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0 || (width == _width && height == _height)) return;

        _width = width;
        _height = height;
        _swapchain.Resize(width, height);

        if (_backend == SwapchainBackend.Direct3D12)
        {
            WaitAllD3D12Fences();
            RecreateD3D12OffscreenTargets();
        }
        else if (_backend == SwapchainBackend.Vulkan)
        {
            if (_vkDeviceWaitIdle != null) _vkDeviceWaitIdle(_vkDevice);
            DestroyVulkanPostFramebuffers();
            RecreateVulkanOffscreenTargets();
        }
        else if (_backend == SwapchainBackend.Metal && OperatingSystem.IsMacOS())
        {
            RecreateMetalOffscreenTargets();
        }
    }

    public void BeginFrame(
        in Camera3D camera,
        Vector3 sunDirection,
        Color32 skyClearColor,
        float fogDensity = 0.00055f,
        float sunIntensity = 1.45f,
        float ambientLift = 0.42f,
        float timeSeconds = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_inFrame) throw new InvalidOperationException("BeginFrame called while a frame is already active.");

        _inFrame = true;
        _frameInstanceCount = 0;
        _frameFlameCount = 0;
        _frameHeatCount = 0;
        _frameDraws.Clear();
        _clearColor = skyClearColor;

        Vector3 normSun = sunDirection.LengthSquared() > 1e-6f
            ? Vector3.Normalize(sunDirection)
            : Vector3.Normalize(new Vector3(-0.6f, 0.42f, 0.68f));

        Vector3 fogLin = new(
            MathF.Pow(skyClearColor.R / 255f, 2.2f),
            MathF.Pow(skyClearColor.G / 255f, 2.2f),
            MathF.Pow(skyClearColor.B / 255f, 2.2f));

        Matrix4x4 vp = camera.GetViewProjectionMatrix();
        _framePush = new CityDrawPushConstants
        {
            ViewProj = vp,
            CameraPosAndFog = new Vector4(camera.Position, Math.Max(0f, fogDensity)),
            SunDirAndIntensity = new Vector4(normSun, sunIntensity),
            FogColorAndAmbient = new Vector4(fogLin, ambientLift),
            BaseInstance = 0,
            Flags = 0,
            TimeSec = timeSeconds,
            Pad0 = 0f
        };

        // Derive camera right/up basis for world-space VFX billboards.
        Vector3 forward = camera.Target - camera.Position;
        if (forward.LengthSquared() < 1e-6f) forward = new Vector3(0, 0, -1);
        else forward = Vector3.Normalize(forward);
        Vector3 right = Vector3.Cross(forward, camera.Up);
        if (right.LengthSquared() < 1e-6f) right = Vector3.UnitX;
        else right = Vector3.Normalize(right);
        Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));

        _vfxPush = new VfxPushConstants
        {
            ViewProj = vp,
            CameraRightAndTime = new Vector4(right, timeSeconds),
            CameraUpAndStrength = new Vector4(up, 1.0f),
            CameraPosAndPad = new Vector4(camera.Position, 0f),
            BaseParticle = 0,
            Flags = 0
        };

        _postPush = new PostHeatPushConstants
        {
            TimeSec = timeSeconds,
            HeatStrength = 0.016f,
            ChromaticSplit = 0.22f,
            HorizonShimmer = 0.00045f
        };

        // Compute texel-snapped directional shadow cascade centered around camera focus.
        const float shadowSpan = 760f;
        float texelWorld = shadowSpan / ShadowMapSize;
        Vector3 lightUp = MathF.Abs(Vector3.Dot(normSun, Vector3.UnitY)) > 0.98f ? Vector3.UnitZ : Vector3.UnitY;
        Vector3 focus = new(camera.Target.X, 0f, camera.Target.Z);
        Matrix4x4 tmpView = Matrix4x4.CreateLookAt(focus + normSun * 420f, focus, lightUp);
        Vector3 focusLs = Vector3.Transform(focus, tmpView);
        focusLs.X = MathF.Round(focusLs.X / texelWorld) * texelWorld;
        focusLs.Y = MathF.Round(focusLs.Y / texelWorld) * texelWorld;
        Matrix4x4.Invert(tmpView, out Matrix4x4 invTmp);
        Vector3 snappedFocus = Vector3.Transform(focusLs, invTmp);

        Matrix4x4 lightView = Matrix4x4.CreateLookAt(snappedFocus + normSun * 420f, snappedFocus, lightUp);
        Matrix4x4 lightProj = Matrix4x4.CreateOrthographic(shadowSpan, shadowSpan, 10f, 1050f);
        _shadowPush = new ShadowLightConstants
        {
            LightViewProj = lightView * lightProj,
            ShadowParams = new Vector4(1f / ShadowMapSize, 0.0014f, 0.62f, ShadowsEnabled ? 1f : 0f)
        };
    }

    public void SubmitInstances(int meshId, ReadOnlySpan<MeshInstance3D> instances, uint flags = 0)
    {
        if (!_inFrame) throw new InvalidOperationException("Call BeginFrame before SubmitInstances.");
        if ((uint)meshId >= (uint)_meshes.Count || instances.IsEmpty) return;

        int avail = _maxInstances - _frameInstanceCount;
        int copyCount = Math.Min(instances.Length, avail);
        if (copyCount <= 0) return;

        uint start = (uint)_frameInstanceCount;
        instances.Slice(0, copyCount).CopyTo(new Span<MeshInstance3D>(_frameInstances + _frameInstanceCount, copyCount));
        _frameInstanceCount += copyCount;
        _frameDraws.Add(new DrawBucket(meshId, start, (uint)copyCount, (byte)(flags & 0xFFu), 0));
    }

    public void SubmitBuckets(ReadOnlySpan<MeshInstance3D> packedInstances, ReadOnlySpan<DrawBucket> buckets)
    {
        if (!_inFrame) throw new InvalidOperationException("Call BeginFrame before SubmitBuckets.");
        if (packedInstances.IsEmpty || buckets.IsEmpty) return;

        int avail = _maxInstances - _frameInstanceCount;
        int copyCount = Math.Min(packedInstances.Length, avail);
        if (copyCount <= 0) return;

        uint baseOffset = (uint)_frameInstanceCount;
        packedInstances.Slice(0, copyCount).CopyTo(new Span<MeshInstance3D>(_frameInstances + _frameInstanceCount, copyCount));
        _frameInstanceCount += copyCount;

        for (int i = 0; i < buckets.Length; i++)
        {
            DrawBucket b = buckets[i];
            if ((uint)b.MeshId >= (uint)_meshes.Count || b.InstanceCount == 0) continue;
            if (b.StartInstance + b.InstanceCount > (uint)copyCount) continue;
            _frameDraws.Add(new DrawBucket(b.MeshId, baseOffset + b.StartInstance, b.InstanceCount, 0, b.Lod));
        }
    }

    public void SubmitVfxParticles(
        ReadOnlySpan<VfxParticle3D> flames,
        ReadOnlySpan<VfxParticle3D> heatPlumes,
        float heatStrength = 0.016f,
        float horizonShimmer = 0.00045f)
    {
        if (!_inFrame) throw new InvalidOperationException("Call BeginFrame before SubmitVfxParticles.");

        int fc = Math.Min(flames.Length, _maxVfxParticles - _frameFlameCount);
        if (fc > 0)
        {
            flames.Slice(0, fc).CopyTo(new Span<VfxParticle3D>(_frameFlames + _frameFlameCount, fc));
            _frameFlameCount += fc;
        }

        int hc = Math.Min(heatPlumes.Length, _maxVfxParticles - _frameHeatCount);
        if (hc > 0)
        {
            heatPlumes.Slice(0, hc).CopyTo(new Span<VfxParticle3D>(_frameHeat + _frameHeatCount, hc));
            _frameHeatCount += hc;
        }

        _postPush.HeatStrength = Math.Max(0f, heatStrength);
        _postPush.HorizonShimmer = Math.Max(0f, horizonShimmer);
    }

    public void EndFrameAndPresent(bool? vsyncOverride = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_inFrame) throw new InvalidOperationException("EndFrameAndPresent called without matching BeginFrame.");
        _inFrame = false;

        LastFrameDrawCalls = _frameDraws.Count + (_frameFlameCount > 0 ? 1 : 0) + (_frameHeatCount > 0 ? 1 : 0) + 1;
        LastFrameInstances = _frameInstanceCount;
        LastFrameVfxParticles = _frameFlameCount + _frameHeatCount;
        TotalDrawCalls += LastFrameDrawCalls;

        if (!_swapchain.AcquireNativeTarget(out SwapchainNativeTarget target))
            return;

        if (target.Width != _width || target.Height != _height)
        {
            _width = target.Width;
            _height = target.Height;
            if (_backend == SwapchainBackend.Direct3D12)
            {
                WaitAllD3D12Fences();
                RecreateD3D12OffscreenTargets();
            }
            else if (_backend == SwapchainBackend.Vulkan)
            {
                if (_vkDeviceWaitIdle != null) _vkDeviceWaitIdle(_vkDevice);
                DestroyVulkanPostFramebuffers();
                RecreateVulkanOffscreenTargets();
            }
            else if (_backend == SwapchainBackend.Metal && OperatingSystem.IsMacOS())
            {
                RecreateMetalOffscreenTargets();
            }
        }

        string? shot = _pendingScreenshotPath;
        _pendingScreenshotPath = null;

        if (_backend == SwapchainBackend.Direct3D12)
            RenderAndPresentD3D12(in target, shot);
        else if (_backend == SwapchainBackend.Vulkan)
            RenderAndPresentVulkan(in target);
        else if (_backend == SwapchainBackend.Metal && OperatingSystem.IsMacOS())
            RenderAndPresentMetal(in target, shot);

        _swapchain.PresentNativeTarget(vsyncOverride ?? Vsync);
        TotalFramesPresented++;
    }

    /// <summary>
    /// Minimal zero-dependency PNG encoder writing RGBA8 rows using .NET built-in ZLibStream + CRC32.
    /// </summary>
    private static void WriteRgbaPng(string path, int width, int height, ReadOnlySpan<byte> rgba)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var fs = File.Create(path);
        // PNG signature
        fs.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        Span<byte> ihdr = stackalloc byte[13];
        WriteBe32(ihdr, 0, (uint)width);
        WriteBe32(ihdr, 4, (uint)height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(fs, "IHDR"u8, ihdr);

        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Fastest, leaveOpen: true))
        {
            int stride = width * 4;
            byte[] rowBuf = new byte[stride + 1];
            rowBuf[0] = 0; // filter None
            for (int y = 0; y < height; y++)
            {
                rgba.Slice(y * stride, stride).CopyTo(rowBuf.AsSpan(1));
                zlib.Write(rowBuf, 0, rowBuf.Length);
            }
        }
        WriteChunk(fs, "IDAT"u8, idatMs.GetBuffer().AsSpan(0, (int)idatMs.Length));
        WriteChunk(fs, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    private static void WriteBe32(Span<byte> dst, int off, uint v)
    {
        dst[off + 0] = (byte)(v >> 24);
        dst[off + 1] = (byte)(v >> 16);
        dst[off + 2] = (byte)(v >> 8);
        dst[off + 3] = (byte)(v);
    }

    private static void WriteChunk(Stream s, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> hdr = stackalloc byte[4];
        WriteBe32(hdr, 0, (uint)data.Length);
        s.Write(hdr);
        s.Write(type);
        if (!data.IsEmpty) s.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, type);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFFu;
        WriteBe32(hdr, 0, crc);
        s.Write(hdr);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
        }
        return crc;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);

        if (_backend == SwapchainBackend.Direct3D12)
            DisposeD3D12();
        else if (_backend == SwapchainBackend.Vulkan)
            DisposeVulkan();
        else if (_backend == SwapchainBackend.Metal && OperatingSystem.IsMacOS())
            DisposeMetal();

        if (_frameInstances != null) { NativeMemory.AlignedFree(_frameInstances); _frameInstances = null; }
        if (_frameFlames != null) { NativeMemory.AlignedFree(_frameFlames); _frameFlames = null; }
        if (_frameHeat != null) { NativeMemory.AlignedFree(_frameHeat); _frameHeat = null; }
    }
}
