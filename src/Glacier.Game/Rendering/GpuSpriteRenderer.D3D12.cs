namespace Glacier.Game.Rendering;

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using Glacier.Desktop.Windowing;
using Glacier.Game.Kernels;

public sealed unsafe partial class GpuSpriteRenderer
{
    private const int D3D12FrameCount = 2;

    private static readonly Guid IID_ID3D12CommandAllocator = new("6102dee4-af59-4b09-b999-b44d73f09b24");
    private static readonly Guid IID_ID3D12GraphicsCommandList = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
    private static readonly Guid IID_ID3D12RootSignature = new("c54a6b66-72df-4ee8-8be5-a946a1429214");
    private static readonly Guid IID_ID3D12PipelineState = new("765a30f3-f624-4c6f-a828-ace948622445");
    private static readonly Guid IID_ID3D12DescriptorHeap = new("8efb471d-616c-4f49-90f7-127bb763fa51");
    private static readonly Guid IID_ID3D12Resource = new("696442be-a72e-4059-bc79-5b5c98040fad");
    private static readonly Guid IID_ID3D12Fence = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");

    [LibraryImport("d3d12.dll")]
    private static partial int D3D12SerializeRootSignature(
        D3D12_ROOT_SIGNATURE_DESC* pRootSignature,
        int Version,
        out IntPtr ppBlob,
        out IntPtr ppErrorBlob);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateEventW(IntPtr lpEventAttributes, int bManualReset, int bInitialState, IntPtr lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_DESCRIPTOR_RANGE
    {
        public int RangeType; // 0 = SRV
        public uint NumDescriptors;
        public uint BaseShaderRegister;
        public uint RegisterSpace;
        public uint OffsetInDescriptorsFromTableStart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_ROOT_DESCRIPTOR_TABLE
    {
        public uint NumDescriptorRanges;
        public D3D12_DESCRIPTOR_RANGE* pDescriptorRanges;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_ROOT_CONSTANTS
    {
        public uint ShaderRegister;
        public uint RegisterSpace;
        public uint Num32BitValues;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_ROOT_DESCRIPTOR
    {
        public uint ShaderRegister;
        public uint RegisterSpace;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct D3D12_ROOT_PARAMETER_V1
    {
        [FieldOffset(0)] public int ParameterType;
        [FieldOffset(8)] public D3D12_ROOT_DESCRIPTOR_TABLE DescriptorTable;
        [FieldOffset(8)] public D3D12_ROOT_CONSTANTS Constants;
        [FieldOffset(8)] public D3D12_ROOT_DESCRIPTOR Descriptor;
        [FieldOffset(24)] public int ShaderVisibility;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_STATIC_SAMPLER_DESC
    {
        public int Filter;
        public int AddressU;
        public int AddressV;
        public int AddressW;
        public float MipLODBias;
        public uint MaxAnisotropy;
        public int ComparisonFunc;
        public int BorderColor;
        public float MinLOD;
        public float MaxLOD;
        public uint ShaderRegister;
        public uint RegisterSpace;
        public int ShaderVisibility;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_ROOT_SIGNATURE_DESC
    {
        public uint NumParameters;
        public D3D12_ROOT_PARAMETER_V1* pParameters;
        public uint NumStaticSamplers;
        public D3D12_STATIC_SAMPLER_DESC* pStaticSamplers;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_SHADER_BYTECODE
    {
        public IntPtr pShaderBytecode;
        public nuint BytecodeLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_STREAM_OUTPUT_DESC
    {
        public IntPtr pSODeclaration;
        public uint NumEntries;
        public IntPtr pBufferStrides;
        public uint NumStrides;
        public uint RasterizedStream;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_RENDER_TARGET_BLEND_DESC
    {
        public int BlendEnable;
        public int LogicOpEnable;
        public int SrcBlend;
        public int DestBlend;
        public int BlendOp;
        public int SrcBlendAlpha;
        public int DestBlendAlpha;
        public int BlendOpAlpha;
        public int LogicOp;
        public byte RenderTargetWriteMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_BLEND_DESC
    {
        public int AlphaToCoverageEnable;
        public int IndependentBlendEnable;
        public D3D12_RENDER_TARGET_BLEND_DESC RT0, RT1, RT2, RT3, RT4, RT5, RT6, RT7;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_RASTERIZER_DESC
    {
        public int FillMode;
        public int CullMode;
        public int FrontCounterClockwise;
        public int DepthBias;
        public float DepthBiasClamp;
        public float SlopeScaledDepthBias;
        public int DepthClipEnable;
        public int MultisampleEnable;
        public int AntialiasedLineEnable;
        public uint ForcedSampleCount;
        public int ConservativeRaster;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_DEPTH_STENCILOP_DESC
    {
        public int StencilFailOp;
        public int StencilDepthFailOp;
        public int StencilPassOp;
        public int StencilFunc;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_DEPTH_STENCIL_DESC
    {
        public int DepthEnable;
        public int DepthWriteMask;
        public int DepthFunc;
        public int StencilEnable;
        public byte StencilReadMask;
        public byte StencilWriteMask;
        public D3D12_DEPTH_STENCILOP_DESC FrontFace;
        public D3D12_DEPTH_STENCILOP_DESC BackFace;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_INPUT_LAYOUT_DESC
    {
        public IntPtr pInputElementDescs;
        public uint NumElements;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DXGI_SAMPLE_DESC
    {
        public uint Count;
        public uint Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_CACHED_PIPELINE_STATE
    {
        public IntPtr pCachedBlob;
        public nuint CachedBlobSizeInBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_GRAPHICS_PIPELINE_STATE_DESC
    {
        public IntPtr pRootSignature;
        public D3D12_SHADER_BYTECODE VS;
        public D3D12_SHADER_BYTECODE PS;
        public D3D12_SHADER_BYTECODE DS;
        public D3D12_SHADER_BYTECODE HS;
        public D3D12_SHADER_BYTECODE GS;
        public D3D12_STREAM_OUTPUT_DESC StreamOutput;
        public D3D12_BLEND_DESC BlendState;
        public uint SampleMask;
        public D3D12_RASTERIZER_DESC RasterizerState;
        public D3D12_DEPTH_STENCIL_DESC DepthStencilState;
        public D3D12_INPUT_LAYOUT_DESC InputLayout;
        public int IBStripCutValue;
        public int PrimitiveTopologyType;
        public uint NumRenderTargets;
        public int RTVFormat0, RTVFormat1, RTVFormat2, RTVFormat3, RTVFormat4, RTVFormat5, RTVFormat6, RTVFormat7;
        public int DSVFormat;
        public DXGI_SAMPLE_DESC SampleDesc;
        public uint NodeMask;
        public D3D12_CACHED_PIPELINE_STATE CachedPSO;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_DESCRIPTOR_HEAP_DESC
    {
        public int Type;
        public uint NumDescriptors;
        public int Flags;
        public uint NodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_HEAP_PROPERTIES
    {
        public int Type;
        public int CPUPageProperty;
        public int MemoryPoolPreference;
        public uint CreationNodeMask;
        public uint VisibleNodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_RESOURCE_DESC
    {
        public int Dimension;
        public ulong Alignment;
        public ulong Width;
        public uint Height;
        public ushort DepthOrArraySize;
        public ushort MipLevels;
        public int Format;
        public DXGI_SAMPLE_DESC SampleDesc;
        public int Layout;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_TEX2D_SRV
    {
        public uint MostDetailedMip;
        public uint MipLevels;
        public uint PlaneSlice;
        public float ResourceMinLODClamp;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct D3D12_SHADER_RESOURCE_VIEW_DESC
    {
        [FieldOffset(0)] public int Format;
        [FieldOffset(4)] public int ViewDimension;
        [FieldOffset(8)] public uint Shader4ComponentMapping;
        [FieldOffset(16)] public D3D12_TEX2D_SRV Texture2D;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_VIEWPORT
    {
        public float TopLeftX, TopLeftY, Width, Height, MinDepth, MaxDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_RECT
    {
        public int left, top, right, bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_RESOURCE_TRANSITION_BARRIER
    {
        public IntPtr pResource;
        public uint Subresource;
        public uint StateBefore;
        public uint StateAfter;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct D3D12_RESOURCE_BARRIER
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(4)] public int Flags;
        [FieldOffset(8)] public D3D12_RESOURCE_TRANSITION_BARRIER Transition;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_SUBRESOURCE_FOOTPRINT
    {
        public int Format;
        public uint Width, Height, Depth, RowPitch;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_PLACED_SUBRESOURCE_FOOTPRINT
    {
        public ulong Offset;
        public D3D12_SUBRESOURCE_FOOTPRINT Footprint;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct D3D12_TEXTURE_COPY_LOCATION
    {
        [FieldOffset(0)] public IntPtr pResource;
        [FieldOffset(8)] public int Type;
        [FieldOffset(16)] public D3D12_PLACED_SUBRESOURCE_FOOTPRINT PlacedFootprint;
        [FieldOffset(16)] public uint SubresourceIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_RANGE
    {
        public nuint Begin, End;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpritePushConstants
    {
        public Matrix4x4 ViewProj;
        public uint BaseInstance;
        public uint Pad0, Pad1, Pad2;
    }

    private void InitializeD3D12()
    {
        _d3dDevice = _swapchain.NativeDevice;
        _d3dQueue = _swapchain.NativeQueue;
        void** devVtbl = *(void***)_d3dDevice;

        // 1. Root Signature: [0] 20 32-bit constants (b0), [1] Root SRV (t0), [2] SRV Table[64] (t1..t64) + static sampler s0
        var texRange = new D3D12_DESCRIPTOR_RANGE
        {
            RangeType = 0, // SRV
            NumDescriptors = MaxTextures,
            BaseShaderRegister = 1,
            RegisterSpace = 0,
            OffsetInDescriptorsFromTableStart = 0
        };

        var rootParams = stackalloc D3D12_ROOT_PARAMETER_V1[3];
        rootParams[0] = new D3D12_ROOT_PARAMETER_V1
        {
            ParameterType = 1, // D3D12_ROOT_PARAMETER_TYPE_32BIT_CONSTANTS
            Constants = new D3D12_ROOT_CONSTANTS { ShaderRegister = 0, RegisterSpace = 0, Num32BitValues = 20 },
            ShaderVisibility = 0 // ALL
        };
        rootParams[1] = new D3D12_ROOT_PARAMETER_V1
        {
            ParameterType = 3, // D3D12_ROOT_PARAMETER_TYPE_SRV
            Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0, RegisterSpace = 0 },
            ShaderVisibility = 1 // VERTEX
        };
        rootParams[2] = new D3D12_ROOT_PARAMETER_V1
        {
            ParameterType = 0, // D3D12_ROOT_PARAMETER_TYPE_DESCRIPTOR_TABLE
            DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 1, pDescriptorRanges = &texRange },
            ShaderVisibility = 5 // PIXEL
        };

        var sampler = new D3D12_STATIC_SAMPLER_DESC
        {
            Filter = 0x15, // D3D12_FILTER_MIN_MAG_MIP_LINEAR
            AddressU = 3, // CLAMP
            AddressV = 3,
            AddressW = 3,
            MipLODBias = 0f,
            MaxAnisotropy = 1,
            ComparisonFunc = 1, // NEVER
            BorderColor = 0,
            MinLOD = 0f,
            MaxLOD = float.MaxValue,
            ShaderRegister = 0,
            RegisterSpace = 0,
            ShaderVisibility = 5 // PIXEL
        };

        var rsDesc = new D3D12_ROOT_SIGNATURE_DESC
        {
            NumParameters = 3,
            pParameters = rootParams,
            NumStaticSamplers = 1,
            pStaticSamplers = &sampler,
            Flags = 0
        };

        int hrSer = D3D12SerializeRootSignature(&rsDesc, 1, out IntPtr rsBlob, out IntPtr errBlob);
        if (errBlob != IntPtr.Zero) ReleaseCom(errBlob);
        ThrowD3D12(hrSer, "D3D12SerializeRootSignature");

        try
        {
            void** blobVtbl = *(void***)rsBlob;
            var getPtr = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)blobVtbl[3];
            var getSize = (delegate* unmanaged[Stdcall]<IntPtr, nuint>)blobVtbl[4];

            var createRs = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, nuint, Guid*, IntPtr*, int>)devVtbl[16];
            fixed (Guid* pIid = &IID_ID3D12RootSignature)
            fixed (IntPtr* pOut = &_d3dRootSig)
            {
                ThrowD3D12(createRs(_d3dDevice, 0, getPtr(rsBlob), getSize(rsBlob), pIid, pOut), "ID3D12Device::CreateRootSignature");
            }
        }
        finally
        {
            ReleaseCom(rsBlob);
        }

        // 2. Graphics PSO from embedded DXIL blobs
        byte[] vsDxil = EmbeddedShaders.LoadResource("sprite_vs.dxil");
        byte[] psDxil = EmbeddedShaders.LoadResource("sprite_ps.dxil");

        int dxgiFormat = _swapchain.PixelFormat switch
        {
            SwapchainPixelFormat.Rgba16Float => 10, // DXGI_FORMAT_R16G16B16A16_FLOAT
            SwapchainPixelFormat.Bgra8Unorm => 87,  // DXGI_FORMAT_B8G8R8A8_UNORM
            _ => 28 // DXGI_FORMAT_R8G8B8A8_UNORM
        };

        fixed (byte* pVs = vsDxil)
        fixed (byte* pPs = psDxil)
        {
            var rtBlend = new D3D12_RENDER_TARGET_BLEND_DESC
            {
                BlendEnable = 1,
                LogicOpEnable = 0,
                SrcBlend = 5,       // D3D12_BLEND_SRC_ALPHA
                DestBlend = 6,      // D3D12_BLEND_INV_SRC_ALPHA
                BlendOp = 1,        // ADD
                SrcBlendAlpha = 2,  // ONE
                DestBlendAlpha = 6, // INV_SRC_ALPHA
                BlendOpAlpha = 1,
                LogicOp = 4,        // NOOP
                RenderTargetWriteMask = 0x0F
            };

            var psoDesc = new D3D12_GRAPHICS_PIPELINE_STATE_DESC
            {
                pRootSignature = _d3dRootSig,
                VS = new D3D12_SHADER_BYTECODE { pShaderBytecode = (IntPtr)pVs, BytecodeLength = (nuint)vsDxil.Length },
                PS = new D3D12_SHADER_BYTECODE { pShaderBytecode = (IntPtr)pPs, BytecodeLength = (nuint)psDxil.Length },
                BlendState = new D3D12_BLEND_DESC { AlphaToCoverageEnable = 0, IndependentBlendEnable = 0, RT0 = rtBlend },
                SampleMask = uint.MaxValue,
                RasterizerState = new D3D12_RASTERIZER_DESC
                {
                    FillMode = 3, // SOLID
                    CullMode = 1, // NONE
                    FrontCounterClockwise = 0,
                    DepthClipEnable = 1
                },
                DepthStencilState = new D3D12_DEPTH_STENCIL_DESC { DepthEnable = 0, StencilEnable = 0 },
                PrimitiveTopologyType = 3, // TRIANGLE
                NumRenderTargets = 1,
                RTVFormat0 = dxgiFormat,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
                NodeMask = 0
            };

            var createPso = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_GRAPHICS_PIPELINE_STATE_DESC*, Guid*, IntPtr*, int>)devVtbl[10];
            fixed (Guid* pIid = &IID_ID3D12PipelineState)
            fixed (IntPtr* pOut = &_d3dPso)
            {
                ThrowD3D12(createPso(_d3dDevice, &psoDesc, pIid, pOut), "ID3D12Device::CreateGraphicsPipelineState");
            }
        }

        // 3. Shader-visible SRV Descriptor Heap (64 texture slots)
        var heapDesc = new D3D12_DESCRIPTOR_HEAP_DESC
        {
            Type = 0, // CBV_SRV_UAV
            NumDescriptors = MaxTextures,
            Flags = 1, // SHADER_VISIBLE
            NodeMask = 0
        };
        var createHeap = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_DESCRIPTOR_HEAP_DESC*, Guid*, IntPtr*, int>)devVtbl[14];
        fixed (Guid* pHeapIid = &IID_ID3D12DescriptorHeap)
        fixed (IntPtr* pHeap = &_d3dSrvHeap)
        {
            ThrowD3D12(createHeap(_d3dDevice, &heapDesc, pHeapIid, pHeap), "ID3D12Device::CreateDescriptorHeap(SRV)");
        }
        var getInc = (delegate* unmanaged[Stdcall]<IntPtr, int, uint>)devVtbl[15];
        _d3dSrvStride = getInc(_d3dDevice, 0);

        // 4. Command Allocators, Command List, Fence, and Double-Buffered Instance Upload Buffers
        _d3dCmdAllocs = new IntPtr[D3D12FrameCount];
        _d3dSlotFenceValues = new ulong[D3D12FrameCount];
        _d3dInstanceBuffers = new IntPtr[D3D12FrameCount];
        _d3dInstanceMapped = new IntPtr[D3D12FrameCount];
        _d3dInstanceGpuVa = new ulong[D3D12FrameCount];

        var createAlloc = (delegate* unmanaged[Stdcall]<IntPtr, int, Guid*, IntPtr*, int>)devVtbl[9];
        var createRes = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, uint, IntPtr, Guid*, IntPtr*, int>)devVtbl[27];

        var uploadHeap = new D3D12_HEAP_PROPERTIES { Type = 2 }; // UPLOAD
        ulong instBufBytes = (ulong)sizeof(SpriteInstanceData) * (ulong)_maxInstances;
        var instDesc = new D3D12_RESOURCE_DESC
        {
            Dimension = 1, // BUFFER
            Width = instBufBytes,
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = 0,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Layout = 1 // ROW_MAJOR
        };

        fixed (Guid* pAllocIid = &IID_ID3D12CommandAllocator)
        fixed (Guid* pResIid = &IID_ID3D12Resource)
        {
            for (int i = 0; i < D3D12FrameCount; i++)
            {
                IntPtr alloc = IntPtr.Zero;
                ThrowD3D12(createAlloc(_d3dDevice, 0, pAllocIid, &alloc), "CreateCommandAllocator");
                _d3dCmdAllocs[i] = alloc;

                IntPtr buf = IntPtr.Zero;
                ThrowD3D12(createRes(_d3dDevice, &uploadHeap, 0, &instDesc, 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800, IntPtr.Zero, pResIid, &buf), "CreateCommittedResource(Instances)");
                _d3dInstanceBuffers[i] = buf;

                void** resVtbl = *(void***)buf;
                var mapFn = (delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void**, int>)resVtbl[8];
                var getGpuVa = (delegate* unmanaged[Stdcall]<IntPtr, ulong>)resVtbl[11];
                var range = new D3D12_RANGE();
                void* mapped = null;
                ThrowD3D12(mapFn(buf, 0, &range, &mapped), "Map(Instances)");
                _d3dInstanceMapped[i] = (IntPtr)mapped;
                _d3dInstanceGpuVa[i] = getGpuVa(buf);
            }
        }

        var createList = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, IntPtr, IntPtr, Guid*, IntPtr*, int>)devVtbl[12];
        fixed (Guid* pListIid = &IID_ID3D12GraphicsCommandList)
        fixed (IntPtr* pList = &_d3dCmdList)
        {
            ThrowD3D12(createList(_d3dDevice, 0, 0, _d3dCmdAllocs[0], IntPtr.Zero, pListIid, pList), "CreateCommandList");
        }
        void** listVtbl = *(void***)_d3dCmdList;
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, int>)listVtbl[9])(_d3dCmdList), "Close");

        var createFence = (delegate* unmanaged[Stdcall]<IntPtr, ulong, int, Guid*, IntPtr*, int>)devVtbl[36];
        fixed (Guid* pFenceIid = &IID_ID3D12Fence)
        fixed (IntPtr* pFence = &_d3dFence)
        {
            ThrowD3D12(createFence(_d3dDevice, 0, 0, pFenceIid, pFence), "CreateFence");
        }
        _d3dFenceEvent = CreateEventW(IntPtr.Zero, 0, 0, IntPtr.Zero);

        // Initialize all 64 SRV descriptor slots pointing to slot 0 (1x1 white) once uploaded
        UploadD3D12TextureSlot(0);
        nuint srvCpuBase = GetD3D12CpuHeapStart(_d3dSrvHeap);
        var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC
        {
            Format = 28, // R8G8B8A8_UNORM
            ViewDimension = 4, // TEXTURE2D
            Shader4ComponentMapping = 0x1688, // D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING
            Texture2D = new D3D12_TEX2D_SRV { MostDetailedMip = 0, MipLevels = 1 }
        };
        var createSrv = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D3D12_SHADER_RESOURCE_VIEW_DESC*, nuint, void>)devVtbl[18];
        for (int s = 1; s < MaxTextures; s++)
        {
            createSrv(_d3dDevice, _d3dTextures[0], &srvDesc, srvCpuBase + (nuint)s * _d3dSrvStride);
        }
    }

    private void UploadD3D12TextureSlot(int slot)
    {
        var tex = _cpuTextures[slot];
        if (tex == null) return;

        void** devVtbl = *(void***)_d3dDevice;
        var createRes = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, uint, IntPtr, Guid*, IntPtr*, int>)devVtbl[27];

        if (_d3dTextures[slot] != IntPtr.Zero || _d3dTexUploads[slot] != IntPtr.Zero)
        {
            WaitAllD3D12Fences();
            if (_d3dTextures[slot] != IntPtr.Zero) { ReleaseCom(_d3dTextures[slot]); _d3dTextures[slot] = IntPtr.Zero; }
            if (_d3dTexUploads[slot] != IntPtr.Zero) { ReleaseCom(_d3dTexUploads[slot]); _d3dTexUploads[slot] = IntPtr.Zero; }
        }

        var defaultHeap = new D3D12_HEAP_PROPERTIES { Type = 1 };
        var texDesc = new D3D12_RESOURCE_DESC
        {
            Dimension = 3, // TEXTURE2D
            Width = (ulong)tex.Width,
            Height = (uint)tex.Height,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = 28, // R8G8B8A8_UNORM
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Layout = 0
        };

        uint tightPitch = checked((uint)tex.Width * 4u);
        uint rowPitch = checked((tightPitch + 255u) & ~255u);
        ulong uploadBytes = checked((ulong)rowPitch * (ulong)tex.Height);

        var uploadHeap = new D3D12_HEAP_PROPERTIES { Type = 2 };
        var uploadDesc = new D3D12_RESOURCE_DESC
        {
            Dimension = 1,
            Width = uploadBytes,
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = 0,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Layout = 1
        };

        fixed (Guid* pResIid = &IID_ID3D12Resource)
        fixed (IntPtr* pTexOut = &_d3dTextures[slot])
        fixed (IntPtr* pUpOut = &_d3dTexUploads[slot])
        {
            ThrowD3D12(createRes(_d3dDevice, &defaultHeap, 0, &texDesc, 0x400 /* COPY_DEST */, IntPtr.Zero, pResIid, pTexOut), "CreateTex2D");
            ThrowD3D12(createRes(_d3dDevice, &uploadHeap, 0, &uploadDesc, 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800, IntPtr.Zero, pResIid, pUpOut), "CreateTexUpload");
        }

        void** upVtbl = *(void***)_d3dTexUploads[slot];
        var mapFn = (delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void**, int>)upVtbl[8];
        var unmapFn = (delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void>)upVtbl[9];
        var range = new D3D12_RANGE();
        void* mapped = null;
        ThrowD3D12(mapFn(_d3dTexUploads[slot], 0, &range, &mapped), "MapTexUpload");

        ReadOnlySpan<byte> pixels = tex.AsBytes();
        fixed (byte* pSrc = pixels)
        {
            for (int y = 0; y < tex.Height; y++)
            {
                Buffer.MemoryCopy(pSrc + (nuint)y * tightPitch, (byte*)mapped + (nuint)y * rowPitch, rowPitch, tightPitch);
            }
        }
        unmapFn(_d3dTexUploads[slot], 0, null);

        nuint srvCpuBase = GetD3D12CpuHeapStart(_d3dSrvHeap);
        var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC
        {
            Format = 28,
            ViewDimension = 4,
            Shader4ComponentMapping = 0x1688,
            Texture2D = new D3D12_TEX2D_SRV { MostDetailedMip = 0, MipLevels = 1 }
        };
        var createSrv = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D3D12_SHADER_RESOURCE_VIEW_DESC*, nuint, void>)devVtbl[18];
        createSrv(_d3dDevice, _d3dTextures[slot], &srvDesc, srvCpuBase + (nuint)slot * _d3dSrvStride);
    }

    private void RenderAndPresentD3D12(in SwapchainNativeTarget target)
    {
        int slot = _d3dFrameSlot;
        WaitD3D12Fence(_d3dSlotFenceValues[slot]);

        IntPtr alloc = _d3dCmdAllocs[slot];
        void** allocVtbl = *(void***)alloc;
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, int>)allocVtbl[8])(alloc), "ResetCmdAlloc");

        void** listVtbl = *(void***)_d3dCmdList;
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)listVtbl[10])(_d3dCmdList, alloc, _d3dPso), "ResetCmdList");

        var barrierFn = (delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RESOURCE_BARRIER*, void>)listVtbl[26];
        var copyTexFn = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_TEXTURE_COPY_LOCATION*, uint, uint, uint, D3D12_TEXTURE_COPY_LOCATION*, IntPtr, void>)listVtbl[16];

        // Upload any dirty textures on the GPU command list before draw
        for (int t = 0; t < MaxTextures; t++)
        {
            if (!_textureDirty[t]) continue;
            if (t != 0) UploadD3D12TextureSlot(t);
            _textureDirty[t] = false;

            var tex = _cpuTextures[t];
            if (tex == null || _d3dTextures[t] == IntPtr.Zero || _d3dTexUploads[t] == IntPtr.Zero) continue;

            uint tightPitch = checked((uint)tex.Width * 4u);
            uint rowPitch = checked((tightPitch + 255u) & ~255u);
            var dstLoc = new D3D12_TEXTURE_COPY_LOCATION { pResource = _d3dTextures[t], Type = 0, SubresourceIndex = 0 };
            var srcLoc = new D3D12_TEXTURE_COPY_LOCATION
            {
                pResource = _d3dTexUploads[t],
                Type = 1,
                PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT
                {
                    Offset = 0,
                    Footprint = new D3D12_SUBRESOURCE_FOOTPRINT
                    {
                        Format = 28,
                        Width = (uint)tex.Width,
                        Height = (uint)tex.Height,
                        Depth = 1,
                        RowPitch = rowPitch
                    }
                }
            };
            copyTexFn(_d3dCmdList, &dstLoc, 0, 0, 0, &srcLoc, IntPtr.Zero);

            var texBarrier = new D3D12_RESOURCE_BARRIER
            {
                Type = 0,
                Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
                {
                    pResource = _d3dTextures[t],
                    Subresource = 0xffffffff,
                    StateBefore = 0x400, // COPY_DEST
                    StateAfter = 0x80    // PIXEL_SHADER_RESOURCE
                }
            };
            barrierFn(_d3dCmdList, 1, &texBarrier);
        }

        // Transition swapchain backbuffer PRESENT -> RENDER_TARGET
        var toRt = new D3D12_RESOURCE_BARRIER
        {
            Type = 0,
            Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
            {
                pResource = target.ResourceHandle,
                Subresource = 0xffffffff,
                StateBefore = 0, // PRESENT
                StateAfter = 4   // RENDER_TARGET
            }
        };
        barrierFn(_d3dCmdList, 1, &toRt);

        nuint rtv = (nuint)target.ViewOrLayoutHandle;
        var omSetRt = (delegate* unmanaged[Stdcall]<IntPtr, uint, nuint*, int, IntPtr, void>)listVtbl[46];
        omSetRt(_d3dCmdList, 1, &rtv, 0, IntPtr.Zero);

        float* clearRgba = stackalloc float[4];
        clearRgba[0] = _clearColor.R / 255f;
        clearRgba[1] = _clearColor.G / 255f;
        clearRgba[2] = _clearColor.B / 255f;
        clearRgba[3] = _clearColor.A / 255f;
        var clearRtv = (delegate* unmanaged[Stdcall]<IntPtr, nuint, float*, uint, IntPtr, void>)listVtbl[48];
        clearRtv(_d3dCmdList, rtv, clearRgba, 0, IntPtr.Zero);

        if (_frameInstanceCount > 0)
        {
            nuint copyBytes = checked((nuint)sizeof(SpriteInstanceData) * (nuint)_frameInstanceCount);
            Buffer.MemoryCopy(_frameInstances, (void*)_d3dInstanceMapped[slot], copyBytes, copyBytes);

            var vp = new D3D12_VIEWPORT { TopLeftX = 0, TopLeftY = 0, Width = target.Width, Height = target.Height, MinDepth = 0f, MaxDepth = 1f };
            var scissor = new D3D12_RECT { left = 0, top = 0, right = target.Width, bottom = target.Height };
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_VIEWPORT*, void>)listVtbl[21])(_d3dCmdList, 1, &vp);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RECT*, void>)listVtbl[22])(_d3dCmdList, 1, &scissor);
            ((delegate* unmanaged[Stdcall]<IntPtr, int, void>)listVtbl[20])(_d3dCmdList, 4); // TRIANGLELIST

            IntPtr srvHeap = _d3dSrvHeap;
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, void>)listVtbl[28])(_d3dCmdList, 1, &srvHeap);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)listVtbl[30])(_d3dCmdList, _d3dRootSig);

            var push = new SpritePushConstants { ViewProj = BuildOrthoViewProj(), BaseInstance = 0 };
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void*, uint, void>)listVtbl[36])(_d3dCmdList, 0, 20, &push, 0);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)listVtbl[40])(_d3dCmdList, 1, _d3dInstanceGpuVa[slot]);
            ulong srvGpuBase = GetD3D12GpuHeapStart(_d3dSrvHeap);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)listVtbl[32])(_d3dCmdList, 2, srvGpuBase);

            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, void>)listVtbl[12])(_d3dCmdList, 6, (uint)_frameInstanceCount, 0, 0);
        }

        // Transition RENDER_TARGET -> PRESENT
        var toPresent = new D3D12_RESOURCE_BARRIER
        {
            Type = 0,
            Transition = new D3D12_RESOURCE_TRANSITION_BARRIER
            {
                pResource = target.ResourceHandle,
                Subresource = 0xffffffff,
                StateBefore = 4, // RENDER_TARGET
                StateAfter = 0   // PRESENT
            }
        };
        barrierFn(_d3dCmdList, 1, &toPresent);

        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, int>)listVtbl[9])(_d3dCmdList), "CloseCmdList");

        void** qVtbl = *(void***)_d3dQueue;
        IntPtr cmdListLocal = _d3dCmdList;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, void>)qVtbl[10])(_d3dQueue, 1, &cmdListLocal);

        ulong fenceVal = ++_d3dFenceValue;
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, int>)qVtbl[14])(_d3dQueue, _d3dFence, fenceVal), "SignalFence");
        _d3dSlotFenceValues[slot] = fenceVal;
        _d3dFrameSlot = (slot + 1) % D3D12FrameCount;
    }

    private void WaitAllD3D12Fences()
    {
        ulong maxTarget = 0;
        for (int i = 0; i < _d3dSlotFenceValues.Length; i++)
        {
            if (_d3dSlotFenceValues[i] > maxTarget) maxTarget = _d3dSlotFenceValues[i];
        }
        if (maxTarget > 0) WaitD3D12Fence(maxTarget);
    }

    private void WaitD3D12Fence(ulong targetValue)
    {
        if (_d3dFence == IntPtr.Zero || targetValue == 0) return;
        void** fVtbl = *(void***)_d3dFence;
        if (((delegate* unmanaged[Stdcall]<IntPtr, ulong>)fVtbl[8])(_d3dFence) < targetValue)
        {
            ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, int>)fVtbl[9])(_d3dFence, targetValue, _d3dFenceEvent), "SetEventOnCompletion");
            WaitForSingleObject(_d3dFenceEvent, 0xffffffffu);
        }
    }

    private static nuint GetD3D12CpuHeapStart(IntPtr heap)
    {
        void** vtbl = *(void***)heap;
        nuint handle = 0;
        ((delegate* unmanaged[Stdcall]<IntPtr, nuint*, nuint*>)vtbl[9])(heap, &handle);
        return handle;
    }

    private static ulong GetD3D12GpuHeapStart(IntPtr heap)
    {
        void** vtbl = *(void***)heap;
        ulong handle = 0;
        ((delegate* unmanaged[Stdcall]<IntPtr, ulong*, ulong*>)vtbl[10])(heap, &handle);
        return handle;
    }

    private static void ReleaseCom(IntPtr com)
    {
        if (com == IntPtr.Zero) return;
        void** vtbl = *(void***)com;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2])(com);
    }

    private void ThrowD3D12(int hr, string site)
    {
        if (hr < 0)
        {
            int reason = 0;
            if (_d3dDevice != IntPtr.Zero)
            {
                void** devVtbl = *(void***)_d3dDevice;
                reason = ((delegate* unmanaged[Stdcall]<IntPtr, int>)devVtbl[37])(_d3dDevice);
            }
            throw new InvalidOperationException($"D3D12 {site} failed with HRESULT 0x{hr:X8} (DeviceRemovedReason=0x{reason:X8}).");
        }
    }

    private void DisposeD3D12()
    {
        if (_d3dDevice == IntPtr.Zero) return;
        if (_d3dQueue != IntPtr.Zero && _d3dFence != IntPtr.Zero)
        {
            try
            {
                ulong v = ++_d3dFenceValue;
                void** qVtbl = *(void***)_d3dQueue;
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, int>)qVtbl[14])(_d3dQueue, _d3dFence, v);
                WaitD3D12Fence(v);
            }
            catch { }
        }

        for (int i = 0; i < MaxTextures; i++)
        {
            ReleaseCom(_d3dTexUploads[i]); _d3dTexUploads[i] = IntPtr.Zero;
            ReleaseCom(_d3dTextures[i]); _d3dTextures[i] = IntPtr.Zero;
        }
        for (int i = 0; i < _d3dInstanceBuffers.Length; i++)
        {
            ReleaseCom(_d3dInstanceBuffers[i]); _d3dInstanceBuffers[i] = IntPtr.Zero;
        }
        for (int i = 0; i < _d3dCmdAllocs.Length; i++)
        {
            ReleaseCom(_d3dCmdAllocs[i]); _d3dCmdAllocs[i] = IntPtr.Zero;
        }
        if (_d3dFenceEvent != IntPtr.Zero) { CloseHandle(_d3dFenceEvent); _d3dFenceEvent = IntPtr.Zero; }
        ReleaseCom(_d3dFence); _d3dFence = IntPtr.Zero;
        ReleaseCom(_d3dCmdList); _d3dCmdList = IntPtr.Zero;
        ReleaseCom(_d3dSrvHeap); _d3dSrvHeap = IntPtr.Zero;
        ReleaseCom(_d3dPso); _d3dPso = IntPtr.Zero;
        ReleaseCom(_d3dRootSig); _d3dRootSig = IntPtr.Zero;
    }
}
