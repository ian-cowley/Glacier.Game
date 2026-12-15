namespace Glacier.Game.Rendering;

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Glacier.Desktop.Windowing;
using Glacier.Game.Kernels;

/// <summary>
/// Hardware GPU-driven instanced textured sprite renderer targeting <see cref="IGpuSwapchain"/>
/// (Direct3D 12 DXIL and Vulkan SPIR-V) with zero CPU framebuffer rasterization or host-staging blits.
/// </summary>
public sealed unsafe partial class GpuSpriteRenderer : ITexturedRenderer
{
    public const int MaxTextures = 64;
    public const int MaxInstancesPerFrame = 262_144;

    private readonly IGpuSwapchain _swapchain;
    private readonly SwapchainBackend _backend;
    private readonly int _maxInstances;

    private int _width;
    private int _height;
    private Matrix3x2 _viewTransform = Matrix3x2.Identity;
    private Color32 _clearColor = Color32.Black;

    // CPU-side staging array for batching DrawBatch/DrawInstancedSprites within Begin..End
    private SpriteInstanceData* _frameInstances;
    private int _frameInstanceCount;
    private bool _inFrame;
    private bool _disposed;

    // Texture slot registry (slot 0 = built-in 1x1 white fallback texture)
    private readonly Texture2D?[] _cpuTextures = new Texture2D?[MaxTextures];
    private readonly bool[] _textureDirty = new bool[MaxTextures];
    private int _nextTextureSlot = 1;

    // D3D12 GPU state
    private IntPtr _d3dDevice;
    private IntPtr _d3dQueue;
    private IntPtr _d3dRootSig;
    private IntPtr _d3dPso;
    private IntPtr _d3dSrvHeap;
    private uint _d3dSrvStride;
    private IntPtr[] _d3dCmdAllocs = Array.Empty<IntPtr>();
    private IntPtr _d3dCmdList;
    private IntPtr _d3dFence;
    private IntPtr _d3dFenceEvent;
    private ulong _d3dFenceValue;
    private ulong[] _d3dSlotFenceValues = Array.Empty<ulong>();
    private IntPtr[] _d3dInstanceBuffers = Array.Empty<IntPtr>();
    private IntPtr[] _d3dInstanceMapped = Array.Empty<IntPtr>();
    private ulong[] _d3dInstanceGpuVa = Array.Empty<ulong>();
    private readonly IntPtr[] _d3dTextures = new IntPtr[MaxTextures];
    private readonly IntPtr[] _d3dTexUploads = new IntPtr[MaxTextures];
    private int _d3dFrameSlot;

    // Vulkan GPU state
    private IntPtr _vkLib;
    private IntPtr _vkDevice;
    private IntPtr _vkPhysDevice;
    private IntPtr _vkQueue;
    private ulong _vkRenderPass;
    private ulong _vkPipelineLayout;
    private ulong _vkPipeline;
    private ulong _vkDescSetLayout;
    private ulong _vkDescPool;
    private ulong _vkSampler;
    private ulong _vkCmdPool;
    private IntPtr[] _vkCmdBuffers = Array.Empty<IntPtr>();
    private ulong[] _vkFences = Array.Empty<ulong>();
    private ulong[] _vkInstanceBuffers = Array.Empty<ulong>();
    private ulong[] _vkInstanceMemories = Array.Empty<ulong>();
    private IntPtr[] _vkInstanceMapped = Array.Empty<IntPtr>();
    private readonly ulong[] _vkImages = new ulong[MaxTextures];
    private readonly ulong[] _vkImageMemories = new ulong[MaxTextures];
    private readonly ulong[] _vkImageViews = new ulong[MaxTextures];
    private readonly Dictionary<IntPtr, ulong> _vkFramebuffers = new();
    private int _vkFrameSlot;
    private int _vkCachedFormat;

    public int Width => _width;
    public int Height => _height;
    public bool IsGpuAccelerated => true;
    public string BackendName => _backend switch
    {
        SwapchainBackend.Direct3D12 => "Direct3D 12 Native GPU (DXIL Instanced Bindless)",
        SwapchainBackend.Vulkan => "Vulkan Native GPU (SPIR-V Instanced Bindless)",
        _ => _backend.ToString()
    };

    public long TotalDrawCalls { get; private set; }
    public long TotalVerticesRendered { get; private set; }
    public long TotalFramesPresented { get; private set; }
    public Color32 ClearColor { get => _clearColor; set => _clearColor = value; }
    public bool Vsync { get; set; } = false;

    public GpuSpriteRenderer(IGpuSwapchain swapchain, int maxInstancesPerFrame = MaxInstancesPerFrame)
    {
        ArgumentNullException.ThrowIfNull(swapchain);
        _swapchain = swapchain;
        _backend = swapchain.BackendKind;
        _width = swapchain.Width;
        _height = swapchain.Height;
        _maxInstances = Math.Max(64, maxInstancesPerFrame);

        if (_backend != SwapchainBackend.Direct3D12 && _backend != SwapchainBackend.Vulkan)
        {
            throw new PlatformNotSupportedException($"GpuSpriteRenderer requires a Direct3D12 or Vulkan IGpuSwapchain (got {_backend}).");
        }
        if (swapchain.NativeDevice == IntPtr.Zero || swapchain.NativeQueue == IntPtr.Zero)
        {
            throw new PlatformNotSupportedException($"Swapchain backend {_backend} does not expose a native GPU device/queue.");
        }

        _frameInstances = (SpriteInstanceData*)NativeMemory.AlignedAlloc(
            checked((nuint)sizeof(SpriteInstanceData) * (nuint)_maxInstances), 64);

        try
        {
            // Slot 0: default 1x1 white texture so untextured quads sample (1, 1, 1, 1) * tint
            byte[] white = [255, 255, 255, 255];
            _cpuTextures[0] = new Texture2D(1, 1, white, new SamplerDesc(TextureFilter.Nearest));
            _textureDirty[0] = true;

            if (_backend == SwapchainBackend.Direct3D12)
                InitializeD3D12();
            else
                InitializeVulkan();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Initialize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (width <= 0 || height <= 0) return;
        if (width != _width || height != _height)
        {
            _width = width;
            _height = height;
            _swapchain.Resize(width, height);
            if (_backend == SwapchainBackend.Vulkan)
            {
                DestroyVulkanFramebuffers();
            }
        }
    }

    public int CreateTexture(Texture2D texture)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(texture);
        return CreateTexture(texture.Width, texture.Height, texture.AsBytes(), texture.Sampler);
    }

    public int CreateTexture(int width, int height, ReadOnlySpan<byte> rgba8, SamplerDesc sampler = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int slot = -1;
        for (int i = 1; i < MaxTextures; i++)
        {
            int candidate = ((_nextTextureSlot - 1 + (i - 1)) % (MaxTextures - 1)) + 1;
            if (_cpuTextures[candidate] == null)
            {
                slot = candidate;
                _nextTextureSlot = (candidate % (MaxTextures - 1)) + 1;
                break;
            }
        }
        if (slot < 0)
            throw new InvalidOperationException($"GpuSpriteRenderer supports up to {MaxTextures - 1} active textures.");

        _cpuTextures[slot] = new Texture2D(width, height, rgba8, sampler);
        _textureDirty[slot] = true;
        return slot;
    }

    public void UpdateTexture(int textureId, ReadOnlySpan<byte> rgba8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)textureId >= MaxTextures || _cpuTextures[textureId] == null)
            throw new ArgumentOutOfRangeException(nameof(textureId));

        _cpuTextures[textureId]!.SetPixels(rgba8);
        _textureDirty[textureId] = true;
    }

    public void DestroyTexture(int textureId)
    {
        if ((uint)textureId >= MaxTextures || textureId == 0) return;
        _cpuTextures[textureId]?.Dispose();
        _cpuTextures[textureId] = null;
        _textureDirty[textureId] = false;
    }

    public void Begin(in Matrix3x2 transform)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _viewTransform = transform;
        _frameInstanceCount = 0;
        _inFrame = true;
    }

    public void DrawBatch(ReadOnlySpan<Vertex2D> vertices, ReadOnlySpan<uint> indices) => DrawBatch(vertices, indices, 0);

    public void DrawBatch(ReadOnlySpan<Vertex2D> vertices, ReadOnlySpan<uint> indices, int textureId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Convert quad batches (4 vertices / 6 indices per quad) cleanly into GPU instances
        uint texSlot = (uint)Math.Clamp(textureId, 0, MaxTextures - 1);
        for (int i = 0; i + 5 < indices.Length && _frameInstanceCount < _maxInstances; i += 6)
        {
            uint i0 = indices[i];
            uint i1 = indices[i + 1];
            uint i2 = indices[i + 2];
            if (i0 < (uint)vertices.Length && i1 < (uint)vertices.Length && i2 < (uint)vertices.Length)
            {
                Vertex2D v0 = vertices[(int)i0];
                Vertex2D v2 = vertices[(int)i2];
                float w = v2.Position.X - v0.Position.X;
                float h = v2.Position.Y - v0.Position.Y;
                _frameInstances[_frameInstanceCount++] = new SpriteInstanceData(
                    v0.Position.X, v0.Position.Y, w, h, v0.Color, texSlot,
                    v0.TexCoord.X, v0.TexCoord.Y, v2.TexCoord.X, v2.TexCoord.Y);
            }
        }
        TotalVerticesRendered += vertices.Length;
    }

    public void DrawInstancedSprites(ReadOnlySpan<SpriteInstanceData> instances)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (instances.IsEmpty) return;

        int remaining = _maxInstances - _frameInstanceCount;
        int copyCount = Math.Min(instances.Length, remaining);
        if (copyCount <= 0) return;

        instances[..copyCount].CopyTo(new Span<SpriteInstanceData>(_frameInstances + _frameInstanceCount, copyCount));
        _frameInstanceCount += copyCount;
        TotalVerticesRendered += copyCount * 4L;
    }

    public void End()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _inFrame = false;
    }

    public void Present()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_inFrame) End();

        if (!_swapchain.AcquireNativeTarget(out SwapchainNativeTarget target))
            return;

        if (_width != target.Width || _height != target.Height)
        {
            _width = target.Width;
            _height = target.Height;
        }

        if (_backend == SwapchainBackend.Direct3D12)
            RenderAndPresentD3D12(in target);
        else
            RenderAndPresentVulkan(in target);

        _swapchain.PresentNativeTarget(Vsync);
        TotalDrawCalls++;
        TotalFramesPresented++;
        _frameInstanceCount = 0;
    }

    private Matrix4x4 BuildOrthoViewProj()
    {
        float w = Math.Max(1, _width);
        float h = Math.Max(1, _height);
        // Row-vector/column-major ortho mapping [0..W, 0..H] -> NDC [-1..1, 1..-1]
        var vt = _viewTransform;
        var view = new Matrix4x4(
            vt.M11, vt.M12, 0f, 0f,
            vt.M21, vt.M22, 0f, 0f,
            0f, 0f, 1f, 0f,
            vt.M31, vt.M32, 0f, 1f);
        var ortho = Matrix4x4.CreateOrthographicOffCenter(0f, w, h, 0f, -1f, 1f);
        // Transpose for HLSL/GLSL column-major mul(mat, vec)
        return Matrix4x4.Transpose(view * ortho);
    }

    ~GpuSpriteRenderer() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);

        if (_backend == SwapchainBackend.Direct3D12)
            DisposeD3D12();
        else if (_backend == SwapchainBackend.Vulkan)
            DisposeVulkan();

        for (int i = 0; i < MaxTextures; i++)
        {
            _cpuTextures[i]?.Dispose();
            _cpuTextures[i] = null;
        }

        if (_frameInstances != null)
        {
            NativeMemory.AlignedFree(_frameInstances);
            _frameInstances = null;
        }
    }
}
