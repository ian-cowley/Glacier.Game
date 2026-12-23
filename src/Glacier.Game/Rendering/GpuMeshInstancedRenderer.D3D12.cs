namespace Glacier.Game.Rendering;

using System;
using System.Runtime.InteropServices;
using Glacier.Desktop.Windowing;
using Glacier.Game.Kernels;

public sealed unsafe partial class GpuMeshInstancedRenderer
{
    private const int D3D12FrameCount = 2;
    private const int DXGI_FORMAT_R32_TYPELESS = 39;
    private const int DXGI_FORMAT_D32_FLOAT = 40;
    private const int DXGI_FORMAT_R32_FLOAT = 41;
    private const int DXGI_FORMAT_R32_UINT = 42;
    private const int DXGI_FORMAT_R32G32B32_FLOAT = 6;
    private const int DXGI_FORMAT_R32G32_FLOAT = 16;
    private const int DXGI_FORMAT_R8G8B8A8_UNORM = 28;

    private static readonly Guid IID_ID3D12CommandAllocator = new("6102dee4-af59-4b09-b999-b44d73f09b24");
    private static readonly Guid IID_ID3D12GraphicsCommandList = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
    private static readonly Guid IID_ID3D12RootSignature = new("c54a6b66-72df-4ee8-8be5-a946a1429214");
    private static readonly Guid IID_ID3D12PipelineState = new("765a30f3-f624-4c6f-a828-ace948622445");
    private static readonly Guid IID_ID3D12DescriptorHeap = new("8efb471d-616c-4f49-90f7-127bb763fa51");
    private static readonly Guid IID_ID3D12Resource = new("696442be-a72e-4059-bc79-5b5c98040fad");
    private static readonly Guid IID_ID3D12Fence = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");

    [LibraryImport("d3d12.dll")]
    private static partial int D3D12SerializeRootSignature(D3D12_ROOT_SIGNATURE_DESC* pRootSignature, int Version, out IntPtr ppBlob, out IntPtr ppErrorBlob);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr CreateEventW(IntPtr lpEventAttributes, int bManualReset, int bInitialState, IntPtr lpName);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)] private struct D3D12_DESCRIPTOR_RANGE { public int RangeType; public uint NumDescriptors, BaseShaderRegister, RegisterSpace, OffsetInDescriptorsFromTableStart; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_ROOT_DESCRIPTOR_TABLE { public uint NumDescriptorRanges; public D3D12_DESCRIPTOR_RANGE* pDescriptorRanges; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_ROOT_CONSTANTS { public uint ShaderRegister, RegisterSpace, Num32BitValues; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_ROOT_DESCRIPTOR { public uint ShaderRegister, RegisterSpace; }
    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct D3D12_ROOT_PARAMETER_V1
    {
        [FieldOffset(0)] public int ParameterType;
        [FieldOffset(8)] public D3D12_ROOT_DESCRIPTOR_TABLE DescriptorTable;
        [FieldOffset(8)] public D3D12_ROOT_CONSTANTS Constants;
        [FieldOffset(8)] public D3D12_ROOT_DESCRIPTOR Descriptor;
        [FieldOffset(24)] public int ShaderVisibility;
    }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_STATIC_SAMPLER_DESC { public int Filter, AddressU, AddressV, AddressW; public float MipLODBias; public uint MaxAnisotropy; public int ComparisonFunc, BorderColor; public float MinLOD, MaxLOD; public uint ShaderRegister, RegisterSpace; public int ShaderVisibility; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_ROOT_SIGNATURE_DESC { public uint NumParameters; public D3D12_ROOT_PARAMETER_V1* pParameters; public uint NumStaticSamplers; public D3D12_STATIC_SAMPLER_DESC* pStaticSamplers; public int Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_SHADER_BYTECODE { public IntPtr pShaderBytecode; public nuint BytecodeLength; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_STREAM_OUTPUT_DESC { public IntPtr pSODeclaration; public uint NumEntries; public IntPtr pBufferStrides; public uint NumStrides, RasterizedStream; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_RENDER_TARGET_BLEND_DESC { public int BlendEnable, LogicOpEnable, SrcBlend, DestBlend, BlendOp, SrcBlendAlpha, DestBlendAlpha, BlendOpAlpha, LogicOp; public byte RenderTargetWriteMask; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_BLEND_DESC { public int AlphaToCoverageEnable, IndependentBlendEnable; public D3D12_RENDER_TARGET_BLEND_DESC RT0, RT1, RT2, RT3, RT4, RT5, RT6, RT7; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_RASTERIZER_DESC { public int FillMode, CullMode, FrontCounterClockwise, DepthBias; public float DepthBiasClamp, SlopeScaledDepthBias; public int DepthClipEnable, MultisampleEnable, AntialiasedLineEnable; public uint ForcedSampleCount; public int ConservativeRaster; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_DEPTH_STENCILOP_DESC { public int StencilFailOp, StencilDepthFailOp, StencilPassOp, StencilFunc; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_DEPTH_STENCIL_DESC { public int DepthEnable, DepthWriteMask, DepthFunc, StencilEnable; public byte StencilReadMask, StencilWriteMask; public D3D12_DEPTH_STENCILOP_DESC FrontFace, BackFace; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_INPUT_ELEMENT_DESC { public byte* SemanticName; public uint SemanticIndex; public int Format; public uint InputSlot, AlignedByteOffset; public int InputSlotClass; public uint InstanceDataStepRate; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_INPUT_LAYOUT_DESC { public IntPtr pInputElementDescs; public uint NumElements; }
    [StructLayout(LayoutKind.Sequential)] private struct DXGI_SAMPLE_DESC { public uint Count, Quality; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_CACHED_PIPELINE_STATE { public IntPtr pCachedBlob; public nuint CachedBlobSizeInBytes; }
    [StructLayout(LayoutKind.Sequential)]
    private struct D3D12_GRAPHICS_PIPELINE_STATE_DESC
    {
        public IntPtr pRootSignature; public D3D12_SHADER_BYTECODE VS, PS, DS, HS, GS;
        public D3D12_STREAM_OUTPUT_DESC StreamOutput; public D3D12_BLEND_DESC BlendState;
        public uint SampleMask; public D3D12_RASTERIZER_DESC RasterizerState; public D3D12_DEPTH_STENCIL_DESC DepthStencilState;
        public D3D12_INPUT_LAYOUT_DESC InputLayout; public int IBStripCutValue, PrimitiveTopologyType;
        public uint NumRenderTargets; public int RTVFormat0, RTVFormat1, RTVFormat2, RTVFormat3, RTVFormat4, RTVFormat5, RTVFormat6, RTVFormat7;
        public int DSVFormat; public DXGI_SAMPLE_DESC SampleDesc; public uint NodeMask;
        public D3D12_CACHED_PIPELINE_STATE CachedPSO; public int Flags;
    }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_DESCRIPTOR_HEAP_DESC { public int Type; public uint NumDescriptors; public int Flags; public uint NodeMask; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_HEAP_PROPERTIES { public int Type, CPUPageProperty, MemoryPoolPreference; public uint CreationNodeMask, VisibleNodeMask; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_RESOURCE_DESC { public int Dimension; public ulong Alignment, Width; public uint Height; public ushort DepthOrArraySize, MipLevels; public int Format; public DXGI_SAMPLE_DESC SampleDesc; public int Layout, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_RANGE { public nuint Begin, End; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_VIEWPORT { public float TopLeftX, TopLeftY, Width, Height, MinDepth, MaxDepth; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_RECT { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_VERTEX_BUFFER_VIEW { public ulong BufferLocation; public uint SizeInBytes, StrideInBytes; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_INDEX_BUFFER_VIEW { public ulong BufferLocation; public uint SizeInBytes; public int Format; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_CLEAR_VALUE_COLOR { public int Format; public float R, G, B, A; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_CLEAR_VALUE_DEPTH { public int Format; public float Depth; public byte Stencil; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_DEPTH_STENCIL_VIEW_DESC { public int Format, ViewDimension, Flags; public uint MipSlice; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_TEX2D_SRV { public uint MostDetailedMip, MipLevels, PlaneSlice; public float ResourceMinLODClamp; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct D3D12_SHADER_RESOURCE_VIEW_DESC
    {
        [FieldOffset(0)] public int Format;
        [FieldOffset(4)] public int ViewDimension;
        [FieldOffset(8)] public uint Shader4ComponentMapping;
        [FieldOffset(16)] public D3D12_TEX2D_SRV Texture2D;
    }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_SUBRESOURCE_FOOTPRINT { public int Format; public uint Width, Height, Depth, RowPitch; }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_PLACED_SUBRESOURCE_FOOTPRINT { public ulong Offset; public D3D12_SUBRESOURCE_FOOTPRINT Footprint; }
    [StructLayout(LayoutKind.Explicit, Size = 48)]
    private struct D3D12_TEXTURE_COPY_LOCATION
    {
        [FieldOffset(0)] public IntPtr pResource;
        [FieldOffset(8)] public int Type;
        [FieldOffset(16)] public uint SubresourceIndex;
        [FieldOffset(16)] public D3D12_PLACED_SUBRESOURCE_FOOTPRINT PlacedFootprint;
    }
    [StructLayout(LayoutKind.Sequential)] private struct D3D12_RESOURCE_TRANSITION_BARRIER { public IntPtr pResource; public uint Subresource, StateBefore, StateAfter; }
    [StructLayout(LayoutKind.Explicit, Size = 32)] private struct D3D12_RESOURCE_BARRIER { [FieldOffset(0)] public int Type; [FieldOffset(4)] public int Flags; [FieldOffset(8)] public D3D12_RESOURCE_TRANSITION_BARRIER Transition; }

    private void InitializeD3D12()
    {
        _d3dDevice = _swapchain.NativeDevice;
        _d3dQueue = _swapchain.NativeQueue;
        void** devVtbl = *(void***)_d3dDevice;
        var createRs = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, nuint, Guid*, IntPtr*, int>)devVtbl[16];
        var createPso = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_GRAPHICS_PIPELINE_STATE_DESC*, Guid*, IntPtr*, int>)devVtbl[10];
        var createHeap = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_DESCRIPTOR_HEAP_DESC*, Guid*, IntPtr*, int>)devVtbl[14];
        var getInc = (delegate* unmanaged[Stdcall]<IntPtr, int, uint>)devVtbl[15];

        // 1. Root Signatures (City+Shadow, VFX billboards, Post heat composite).
        D3D12_DESCRIPTOR_RANGE shadowSrvRange = new() { RangeType = 0 /* SRV */, NumDescriptors = 1, BaseShaderRegister = 1 };
        D3D12_ROOT_PARAMETER_V1* cityParams = stackalloc D3D12_ROOT_PARAMETER_V1[4];
        cityParams[0] = new D3D12_ROOT_PARAMETER_V1 { ParameterType = 1 /* 32BIT_CONSTANTS */, Constants = new D3D12_ROOT_CONSTANTS { ShaderRegister = 0, Num32BitValues = 32 }, ShaderVisibility = 0 };
        cityParams[1] = new D3D12_ROOT_PARAMETER_V1 { ParameterType = 3 /* SRV */, Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0 }, ShaderVisibility = 1 /* VERTEX */ };
        cityParams[2] = new D3D12_ROOT_PARAMETER_V1 { ParameterType = 2 /* CBV */, Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 1 }, ShaderVisibility = 5 /* PIXEL */ };
        cityParams[3] = new D3D12_ROOT_PARAMETER_V1 { ParameterType = 0 /* DESC_TABLE */, DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 1, pDescriptorRanges = &shadowSrvRange }, ShaderVisibility = 5 /* PIXEL */ };
        D3D12_STATIC_SAMPLER_DESC sampler = new()
        {
            Filter = 0x15 /* MIN_MAG_MIP_LINEAR */, AddressU = 3 /* CLAMP */, AddressV = 3, AddressW = 3,
            ComparisonFunc = 1, MaxLOD = 3.402823466e+38F, ShaderRegister = 0, ShaderVisibility = 5 /* PIXEL */
        };
        D3D12_ROOT_SIGNATURE_DESC cityRsDesc = new() { NumParameters = 4, pParameters = cityParams, NumStaticSamplers = 1, pStaticSamplers = &sampler, Flags = 0x1 /* ALLOW_IA */ };
        _d3dRootSig = SerializeAndCreateRootSig(createRs, &cityRsDesc);
        _d3dVfxRootSig = BuildRootSigConstantsAndSrv(devVtbl, createRs, 32, flags: 0);

        D3D12_DESCRIPTOR_RANGE srvRange = new() { RangeType = 0 /* SRV */, NumDescriptors = 2, BaseShaderRegister = 0 };
        D3D12_ROOT_PARAMETER_V1* postParams = stackalloc D3D12_ROOT_PARAMETER_V1[2];
        postParams[0] = new D3D12_ROOT_PARAMETER_V1 { ParameterType = 1 /* 32BIT_CONSTANTS */, Constants = new D3D12_ROOT_CONSTANTS { ShaderRegister = 0, Num32BitValues = 4 }, ShaderVisibility = 0 };
        postParams[1] = new D3D12_ROOT_PARAMETER_V1 { ParameterType = 0 /* DESC_TABLE */, DescriptorTable = new D3D12_ROOT_DESCRIPTOR_TABLE { NumDescriptorRanges = 1, pDescriptorRanges = &srvRange }, ShaderVisibility = 5 /* PIXEL */ };
        D3D12_ROOT_SIGNATURE_DESC postRsDesc = new() { NumParameters = 2, pParameters = postParams, NumStaticSamplers = 1, pStaticSamplers = &sampler };
        _d3dPostRootSig = SerializeAndCreateRootSig(createRs, &postRsDesc);

        // 2. Graphics PSOs.
        byte[] shadowVs = EmbeddedShaders.LoadResource("city_shadow_vs.dxil");
        byte[] instVs = EmbeddedShaders.LoadResource("city_inst_vs.dxil");
        byte[] instPs = EmbeddedShaders.LoadResource("city_inst_ps.dxil");
        byte[] vfxVs = EmbeddedShaders.LoadResource("city_vfx_vs.dxil");
        byte[] flamePs = EmbeddedShaders.LoadResource("city_vfx_flame_ps.dxil");
        byte[] heatPs = EmbeddedShaders.LoadResource("city_vfx_heat_ps.dxil");
        byte[] postVs = EmbeddedShaders.LoadResource("city_post_vs.dxil");
        byte[] postPs = EmbeddedShaders.LoadResource("city_post_ps.dxil");

        int swapFmt = _swapchain.PixelFormat switch { SwapchainPixelFormat.Rgba16Float => 10, SwapchainPixelFormat.Bgra8Unorm => 87, _ => 28 };

        byte* sPos = stackalloc byte[9]; sPos[0] = (byte)'P'; sPos[1] = (byte)'O'; sPos[2] = (byte)'S'; sPos[3] = (byte)'I'; sPos[4] = (byte)'T'; sPos[5] = (byte)'I'; sPos[6] = (byte)'O'; sPos[7] = (byte)'N'; sPos[8] = 0;
        byte* sNrm = stackalloc byte[7]; sNrm[0] = (byte)'N'; sNrm[1] = (byte)'O'; sNrm[2] = (byte)'R'; sNrm[3] = (byte)'M'; sNrm[4] = (byte)'A'; sNrm[5] = (byte)'L'; sNrm[6] = 0;
        byte* sTex = stackalloc byte[9]; sTex[0] = (byte)'T'; sTex[1] = (byte)'E'; sTex[2] = (byte)'X'; sTex[3] = (byte)'C'; sTex[4] = (byte)'O'; sTex[5] = (byte)'O'; sTex[6] = (byte)'R'; sTex[7] = (byte)'D'; sTex[8] = 0;
        byte* sCol = stackalloc byte[6]; sCol[0] = (byte)'C'; sCol[1] = (byte)'O'; sCol[2] = (byte)'L'; sCol[3] = (byte)'O'; sCol[4] = (byte)'R'; sCol[5] = 0;

        D3D12_INPUT_ELEMENT_DESC* inputs = stackalloc D3D12_INPUT_ELEMENT_DESC[4];
        inputs[0] = new D3D12_INPUT_ELEMENT_DESC { SemanticName = sPos, Format = DXGI_FORMAT_R32G32B32_FLOAT, AlignedByteOffset = 0 };
        inputs[1] = new D3D12_INPUT_ELEMENT_DESC { SemanticName = sNrm, Format = DXGI_FORMAT_R32G32B32_FLOAT, AlignedByteOffset = 12 };
        inputs[2] = new D3D12_INPUT_ELEMENT_DESC { SemanticName = sTex, Format = DXGI_FORMAT_R32G32_FLOAT, AlignedByteOffset = 24 };
        inputs[3] = new D3D12_INPUT_ELEMENT_DESC { SemanticName = sCol, Format = DXGI_FORMAT_R8G8B8A8_UNORM, AlignedByteOffset = 32 };

        var opaqueBlend = new D3D12_RENDER_TARGET_BLEND_DESC { BlendEnable = 0, SrcBlend = 2, DestBlend = 1, BlendOp = 1, SrcBlendAlpha = 2, DestBlendAlpha = 1, BlendOpAlpha = 1, LogicOp = 4, RenderTargetWriteMask = 0x0F };
        var alphaBlend = new D3D12_RENDER_TARGET_BLEND_DESC { BlendEnable = 1, SrcBlend = 5 /* SRC_ALPHA */, DestBlend = 6 /* INV_SRC_ALPHA */, BlendOp = 1, SrcBlendAlpha = 2, DestBlendAlpha = 6, BlendOpAlpha = 1, LogicOp = 4, RenderTargetWriteMask = 0x0F };

        _d3dShadowPso = CreatePso(createPso, _d3dRootSig, shadowVs, [], inputs, 4, opaqueBlend, depthEnable: 1, depthWrite: 1, rtvFmt: 0, dsvFmt: DXGI_FORMAT_D32_FLOAT, depthBias: 80, slopeBias: 1.6f);
        _d3dPso = CreatePso(createPso, _d3dRootSig, instVs, instPs, inputs, 4, opaqueBlend, depthEnable: 1, depthWrite: 1, rtvFmt: DXGI_FORMAT_R8G8B8A8_UNORM, dsvFmt: DXGI_FORMAT_D32_FLOAT);
        _d3dFlamePso = CreatePso(createPso, _d3dVfxRootSig, vfxVs, flamePs, null, 0, alphaBlend, depthEnable: 1, depthWrite: 0, rtvFmt: DXGI_FORMAT_R8G8B8A8_UNORM, dsvFmt: DXGI_FORMAT_D32_FLOAT);
        _d3dHeatPso = CreatePso(createPso, _d3dVfxRootSig, vfxVs, heatPs, null, 0, opaqueBlend, depthEnable: 1, depthWrite: 0, rtvFmt: DXGI_FORMAT_R8G8B8A8_UNORM, dsvFmt: DXGI_FORMAT_D32_FLOAT);
        _d3dPostPso = CreatePso(createPso, _d3dPostRootSig, postVs, postPs, null, 0, opaqueBlend, depthEnable: 0, depthWrite: 0, rtvFmt: swapFmt, dsvFmt: 0);

        // 3. Descriptor heaps for DSV (2: scene + shadow), Offscreen RTV (2), SRV (3: SceneColor, HeatMask, ShadowMap).
        fixed (Guid* pHeapIid = &IID_ID3D12DescriptorHeap)
        {
            var dsvH = new D3D12_DESCRIPTOR_HEAP_DESC { Type = 3 /* DSV */, NumDescriptors = 2 };
            var rtvH = new D3D12_DESCRIPTOR_HEAP_DESC { Type = 2 /* RTV */, NumDescriptors = 2 };
            var srvH = new D3D12_DESCRIPTOR_HEAP_DESC { Type = 0 /* CBV_SRV_UAV */, NumDescriptors = 3, Flags = 1 /* SHADER_VISIBLE */ };
            fixed (IntPtr* pD = &_d3dDsvHeap) ThrowD3D12(createHeap(_d3dDevice, &dsvH, pHeapIid, pD), "CreateDsvHeap");
            fixed (IntPtr* pR = &_d3dRtvHeap) ThrowD3D12(createHeap(_d3dDevice, &rtvH, pHeapIid, pR), "CreateRtvHeap");
            fixed (IntPtr* pS = &_d3dSrvHeap) ThrowD3D12(createHeap(_d3dDevice, &srvH, pHeapIid, pS), "CreateSrvHeap");
        }
        _d3dDsvStride = getInc(_d3dDevice, 3);
        _d3dRtvStride = getInc(_d3dDevice, 2);
        _d3dSrvStride = getInc(_d3dDevice, 0);

        // Create persistent 2048x2048 directional shadow map texture (R32_TYPELESS -> D32_FLOAT DSV + R32_FLOAT SRV).
        var createResInit = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, uint, IntPtr, Guid*, IntPtr*, int>)devVtbl[27];
        var defHeapInit = new D3D12_HEAP_PROPERTIES { Type = 1 };
        var shDesc = new D3D12_RESOURCE_DESC { Dimension = 3, Width = ShadowMapSize, Height = ShadowMapSize, DepthOrArraySize = 1, MipLevels = 1, Format = DXGI_FORMAT_R32_TYPELESS, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Flags = 0x2 /* ALLOW_DSV */ };
        var shClear = new D3D12_CLEAR_VALUE_DEPTH { Format = DXGI_FORMAT_D32_FLOAT, Depth = 1f };
        fixed (Guid* pResIid = &IID_ID3D12Resource)
        fixed (IntPtr* pSh = &_d3dShadowTex)
            ThrowD3D12(createResInit(_d3dDevice, &defHeapInit, 0, &shDesc, 0x80 /* PSR */, (IntPtr)(&shClear), pResIid, pSh), "CreateShadowTex");

        var shDsvDesc = new D3D12_DEPTH_STENCIL_VIEW_DESC { Format = DXGI_FORMAT_D32_FLOAT, ViewDimension = 3 };
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D3D12_DEPTH_STENCIL_VIEW_DESC*, nuint, void>)devVtbl[21])(_d3dDevice, _d3dShadowTex, &shDsvDesc, GetD3D12CpuHeapStart(_d3dDsvHeap) + _d3dDsvStride);

        var shSrvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC { Format = DXGI_FORMAT_R32_FLOAT, ViewDimension = 4 /* TEX2D */, Shader4ComponentMapping = 0x1688, Texture2D = new D3D12_TEX2D_SRV { MipLevels = 1 } };
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D3D12_SHADER_RESOURCE_VIEW_DESC*, nuint, void>)devVtbl[18])(_d3dDevice, _d3dShadowTex, &shSrvDesc, GetD3D12CpuHeapStart(_d3dSrvHeap) + 2u * _d3dSrvStride);

        RecreateD3D12OffscreenTargets();

        // 4. Command allocators, list, fence, double-buffered instance, shadow CB & VFX upload buffers.
        _d3dCmdAllocs = new IntPtr[D3D12FrameCount];
        _d3dSlotFenceValues = new ulong[D3D12FrameCount];
        _d3dInstanceBuffers = new IntPtr[D3D12FrameCount];
        _d3dInstanceMapped = new IntPtr[D3D12FrameCount];
        _d3dInstanceGpuVa = new ulong[D3D12FrameCount];
        _d3dShadowCbBuffers = new IntPtr[D3D12FrameCount];
        _d3dShadowCbMapped = new IntPtr[D3D12FrameCount];
        _d3dShadowCbGpuVa = new ulong[D3D12FrameCount];
        _d3dVfxBuffers = new IntPtr[D3D12FrameCount];
        _d3dVfxMapped = new IntPtr[D3D12FrameCount];
        _d3dVfxGpuVa = new ulong[D3D12FrameCount];

        var createAlloc = (delegate* unmanaged[Stdcall]<IntPtr, int, Guid*, IntPtr*, int>)devVtbl[9];
        var createRes = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, uint, IntPtr, Guid*, IntPtr*, int>)devVtbl[27];
        var uploadHeap = new D3D12_HEAP_PROPERTIES { Type = 2 };
        var instDesc = new D3D12_RESOURCE_DESC { Dimension = 1, Width = (ulong)sizeof(MeshInstance3D) * (ulong)_maxInstances, Height = 1, DepthOrArraySize = 1, MipLevels = 1, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Layout = 1 };
        var shCbDesc = new D3D12_RESOURCE_DESC { Dimension = 1, Width = 256, Height = 1, DepthOrArraySize = 1, MipLevels = 1, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Layout = 1 };
        var vfxDesc = new D3D12_RESOURCE_DESC { Dimension = 1, Width = (ulong)sizeof(VfxParticle3D) * (ulong)(_maxVfxParticles * 2), Height = 1, DepthOrArraySize = 1, MipLevels = 1, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Layout = 1 };

        fixed (Guid* pAllocIid = &IID_ID3D12CommandAllocator)
        fixed (Guid* pResIid = &IID_ID3D12Resource)
        {
            for (int i = 0; i < D3D12FrameCount; i++)
            {
                IntPtr alloc = IntPtr.Zero;
                ThrowD3D12(createAlloc(_d3dDevice, 0, pAllocIid, &alloc), "CreateCmdAlloc");
                _d3dCmdAllocs[i] = alloc;

                IntPtr ib = IntPtr.Zero, sb = IntPtr.Zero, vb = IntPtr.Zero;
                ThrowD3D12(createRes(_d3dDevice, &uploadHeap, 0, &instDesc, 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800, IntPtr.Zero, pResIid, &ib), "CreateInstBuf");
                ThrowD3D12(createRes(_d3dDevice, &uploadHeap, 0, &shCbDesc, 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800, IntPtr.Zero, pResIid, &sb), "CreateShadowCb");
                ThrowD3D12(createRes(_d3dDevice, &uploadHeap, 0, &vfxDesc, 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800, IntPtr.Zero, pResIid, &vb), "CreateVfxBuf");
                _d3dInstanceBuffers[i] = ib;
                _d3dShadowCbBuffers[i] = sb;
                _d3dVfxBuffers[i] = vb;

                var range = new D3D12_RANGE(); void* m;
                void** irv = *(void***)ib;
                ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void**, int>)irv[8])(ib, 0, &range, &m), "Map(Inst)");
                _d3dInstanceMapped[i] = (IntPtr)m;
                _d3dInstanceGpuVa[i] = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)irv[11])(ib);

                void** srv = *(void***)sb;
                ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void**, int>)srv[8])(sb, 0, &range, &m), "Map(ShadowCb)");
                _d3dShadowCbMapped[i] = (IntPtr)m;
                _d3dShadowCbGpuVa[i] = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)srv[11])(sb);

                void** vrv = *(void***)vb;
                ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void**, int>)vrv[8])(vb, 0, &range, &m), "Map(Vfx)");
                _d3dVfxMapped[i] = (IntPtr)m;
                _d3dVfxGpuVa[i] = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)vrv[11])(vb);
            }
        }

        var createList = (delegate* unmanaged[Stdcall]<IntPtr, uint, int, IntPtr, IntPtr, Guid*, IntPtr*, int>)devVtbl[12];
        fixed (Guid* pListIid = &IID_ID3D12GraphicsCommandList)
        fixed (IntPtr* pList = &_d3dCmdList)
            ThrowD3D12(createList(_d3dDevice, 0, 0, _d3dCmdAllocs[0], IntPtr.Zero, pListIid, pList), "CreateCmdList");
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, int>)(*(void***)_d3dCmdList)[9])(_d3dCmdList), "CloseInitCmdList");

        var createFence = (delegate* unmanaged[Stdcall]<IntPtr, ulong, int, Guid*, IntPtr*, int>)devVtbl[36];
        fixed (Guid* pFenceIid = &IID_ID3D12Fence)
        fixed (IntPtr* pFence = &_d3dFence)
            ThrowD3D12(createFence(_d3dDevice, 0, 0, pFenceIid, pFence), "CreateFence");
        _d3dFenceEvent = CreateEventW(IntPtr.Zero, 0, 0, IntPtr.Zero);
    }

    private IntPtr BuildRootSigConstantsAndSrv(void** devVtbl, delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, nuint, Guid*, IntPtr*, int> createRs, uint numConstants, int flags)
    {
        D3D12_ROOT_PARAMETER_V1* p = stackalloc D3D12_ROOT_PARAMETER_V1[2];
        p[0] = new D3D12_ROOT_PARAMETER_V1 { ParameterType = 1, Constants = new D3D12_ROOT_CONSTANTS { ShaderRegister = 0, Num32BitValues = numConstants }, ShaderVisibility = 0 };
        p[1] = new D3D12_ROOT_PARAMETER_V1 { ParameterType = 3 /* SRV */, Descriptor = new D3D12_ROOT_DESCRIPTOR { ShaderRegister = 0 }, ShaderVisibility = 1 /* VERTEX */ };
        var desc = new D3D12_ROOT_SIGNATURE_DESC { NumParameters = 2, pParameters = p, Flags = flags };
        return SerializeAndCreateRootSig(createRs, &desc);
    }

    private IntPtr SerializeAndCreateRootSig(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, nuint, Guid*, IntPtr*, int> createRs, D3D12_ROOT_SIGNATURE_DESC* desc)
    {
        IntPtr rsBlob = IntPtr.Zero, errBlob = IntPtr.Zero, result = IntPtr.Zero;
        try
        {
            int hr = D3D12SerializeRootSignature(desc, 1, out rsBlob, out errBlob);
            if (hr < 0)
            {
                string msg = "";
                if (errBlob != IntPtr.Zero)
                {
                    IntPtr ptr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)(*(void***)errBlob)[3])(errBlob);
                    if (ptr != IntPtr.Zero) msg = Marshal.PtrToStringAnsi(ptr) ?? "";
                }
                throw new InvalidOperationException($"D3D12SerializeRootSignature failed: 0x{hr:X8} {msg}");
            }
            void** bv = *(void***)rsBlob;
            IntPtr pData = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr>)bv[3])(rsBlob);
            nuint sz = ((delegate* unmanaged[Stdcall]<IntPtr, nuint>)bv[4])(rsBlob);
            fixed (Guid* pIid = &IID_ID3D12RootSignature)
                ThrowD3D12(createRs(_d3dDevice, 0, pData, sz, pIid, &result), "CreateRootSignature");
            return result;
        }
        finally { ReleaseCom(rsBlob); ReleaseCom(errBlob); }
    }

    private IntPtr CreatePso(
        delegate* unmanaged[Stdcall]<IntPtr, D3D12_GRAPHICS_PIPELINE_STATE_DESC*, Guid*, IntPtr*, int> createPso,
        IntPtr rootSig, byte[] vs, byte[] ps, D3D12_INPUT_ELEMENT_DESC* inputs, uint inputCount,
        D3D12_RENDER_TARGET_BLEND_DESC blend, int depthEnable, int depthWrite, int rtvFmt, int dsvFmt,
        int depthBias = 0, float slopeBias = 0f)
    {
        fixed (byte* pVs = vs)
        fixed (byte* pPs = ps)
        {
            var desc = new D3D12_GRAPHICS_PIPELINE_STATE_DESC
            {
                pRootSignature = rootSig,
                VS = new D3D12_SHADER_BYTECODE { pShaderBytecode = (IntPtr)pVs, BytecodeLength = (nuint)vs.Length },
                PS = ps.Length > 0 ? new D3D12_SHADER_BYTECODE { pShaderBytecode = (IntPtr)pPs, BytecodeLength = (nuint)ps.Length } : default,
                BlendState = new D3D12_BLEND_DESC { RT0 = blend },
                SampleMask = uint.MaxValue,
                RasterizerState = new D3D12_RASTERIZER_DESC { FillMode = 3, CullMode = 1 /* NONE */, FrontCounterClockwise = 1, DepthBias = depthBias, SlopeScaledDepthBias = slopeBias, DepthClipEnable = 1 },
                DepthStencilState = new D3D12_DEPTH_STENCIL_DESC { DepthEnable = depthEnable, DepthWriteMask = depthWrite, DepthFunc = 2 /* LESS */ },
                InputLayout = new D3D12_INPUT_LAYOUT_DESC { pInputElementDescs = (IntPtr)inputs, NumElements = inputCount },
                PrimitiveTopologyType = 3, NumRenderTargets = rtvFmt != 0 ? 1u : 0u, RTVFormat0 = rtvFmt, DSVFormat = dsvFmt,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }
            };
            IntPtr pso = IntPtr.Zero;
            fixed (Guid* pIid = &IID_ID3D12PipelineState)
                ThrowD3D12(createPso(_d3dDevice, &desc, pIid, &pso), "CreatePSO");
            return pso;
        }
    }

    private void RecreateD3D12OffscreenTargets()
    {
        ReleaseCom(_d3dDepthTex); _d3dDepthTex = IntPtr.Zero;
        ReleaseCom(_d3dSceneColorTex); _d3dSceneColorTex = IntPtr.Zero;
        ReleaseCom(_d3dHeatMaskTex); _d3dHeatMaskTex = IntPtr.Zero;

        void** devVtbl = *(void***)_d3dDevice;
        var createRes = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, uint, IntPtr, Guid*, IntPtr*, int>)devVtbl[27];
        var defaultHeap = new D3D12_HEAP_PROPERTIES { Type = 1 };
        uint w = (uint)Math.Max(1, _width), h = (uint)Math.Max(1, _height);

        var depthDesc = new D3D12_RESOURCE_DESC { Dimension = 3, Width = w, Height = h, DepthOrArraySize = 1, MipLevels = 1, Format = DXGI_FORMAT_D32_FLOAT, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Flags = 0x2 /* ALLOW_DSV */ };
        var colorDesc = new D3D12_RESOURCE_DESC { Dimension = 3, Width = w, Height = h, DepthOrArraySize = 1, MipLevels = 1, Format = DXGI_FORMAT_R8G8B8A8_UNORM, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Flags = 0x1 /* ALLOW_RTV */ };
        var depthClear = new D3D12_CLEAR_VALUE_DEPTH { Format = DXGI_FORMAT_D32_FLOAT, Depth = 1f };
        var sceneClear = new D3D12_CLEAR_VALUE_COLOR { Format = DXGI_FORMAT_R8G8B8A8_UNORM, R = _clearColor.R / 255f, G = _clearColor.G / 255f, B = _clearColor.B / 255f, A = 1f };
        var heatClear = new D3D12_CLEAR_VALUE_COLOR { Format = DXGI_FORMAT_R8G8B8A8_UNORM, R = 0.5f, G = 0.5f, B = 0f, A = 0f };

        fixed (Guid* pResIid = &IID_ID3D12Resource)
        {
            fixed (IntPtr* pD = &_d3dDepthTex) ThrowD3D12(createRes(_d3dDevice, &defaultHeap, 0, &depthDesc, 0x10 /* DEPTH_WRITE */, (IntPtr)(&depthClear), pResIid, pD), "CreateDepth");
            fixed (IntPtr* pS = &_d3dSceneColorTex) ThrowD3D12(createRes(_d3dDevice, &defaultHeap, 0, &colorDesc, 0x80 /* PSR */, (IntPtr)(&sceneClear), pResIid, pS), "CreateSceneColor");
            fixed (IntPtr* pH = &_d3dHeatMaskTex) ThrowD3D12(createRes(_d3dDevice, &defaultHeap, 0, &colorDesc, 0x80 /* PSR */, (IntPtr)(&heatClear), pResIid, pH), "CreateHeatMask");
        }

        // Views
        var dsvDesc = new D3D12_DEPTH_STENCIL_VIEW_DESC { Format = DXGI_FORMAT_D32_FLOAT, ViewDimension = 3 };
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D3D12_DEPTH_STENCIL_VIEW_DESC*, nuint, void>)devVtbl[21])(_d3dDevice, _d3dDepthTex, &dsvDesc, GetD3D12CpuHeapStart(_d3dDsvHeap));

        nuint rtvBase = GetD3D12CpuHeapStart(_d3dRtvHeap);
        var createRtv = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, nuint, void>)devVtbl[20];
        createRtv(_d3dDevice, _d3dSceneColorTex, IntPtr.Zero, rtvBase);
        createRtv(_d3dDevice, _d3dHeatMaskTex, IntPtr.Zero, rtvBase + _d3dRtvStride);

        nuint srvBase = GetD3D12CpuHeapStart(_d3dSrvHeap);
        var srvDesc = new D3D12_SHADER_RESOURCE_VIEW_DESC { Format = DXGI_FORMAT_R8G8B8A8_UNORM, ViewDimension = 4 /* TEX2D */, Shader4ComponentMapping = 0x1688, Texture2D = new D3D12_TEX2D_SRV { MipLevels = 1 } };
        var createSrv = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, D3D12_SHADER_RESOURCE_VIEW_DESC*, nuint, void>)devVtbl[18];
        createSrv(_d3dDevice, _d3dSceneColorTex, &srvDesc, srvBase);
        createSrv(_d3dDevice, _d3dHeatMaskTex, &srvDesc, srvBase + _d3dSrvStride);
    }

    private void UploadD3D12MegaBuffersIfDirty()
    {
        if (!_geometryDirty || _cpuVertices.Count == 0 || _cpuIndices.Count == 0) return;
        _geometryDirty = false;
        WaitAllD3D12Fences();
        ReleaseCom(_d3dVertexBuffer); _d3dVertexBuffer = IntPtr.Zero;
        ReleaseCom(_d3dVertexUpload); _d3dVertexUpload = IntPtr.Zero;
        ReleaseCom(_d3dIndexBuffer); _d3dIndexBuffer = IntPtr.Zero;
        ReleaseCom(_d3dIndexUpload); _d3dIndexUpload = IntPtr.Zero;

        _d3dUploadedVertBytes = _cpuVertices.Count * sizeof(Vertex3D);
        _d3dUploadedIdxBytes = _cpuIndices.Count * sizeof(uint);
        var createRes = (delegate* unmanaged[Stdcall]<IntPtr, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, uint, IntPtr, Guid*, IntPtr*, int>)(*(void***)_d3dDevice)[27];
        var defHeap = new D3D12_HEAP_PROPERTIES { Type = 1 };
        var upHeap = new D3D12_HEAP_PROPERTIES { Type = 2 };
        var vbDesc = new D3D12_RESOURCE_DESC { Dimension = 1, Width = (ulong)_d3dUploadedVertBytes, Height = 1, DepthOrArraySize = 1, MipLevels = 1, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Layout = 1 };
        var ibDesc = new D3D12_RESOURCE_DESC { Dimension = 1, Width = (ulong)_d3dUploadedIdxBytes, Height = 1, DepthOrArraySize = 1, MipLevels = 1, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Layout = 1 };

        fixed (Guid* pResIid = &IID_ID3D12Resource)
        fixed (IntPtr* pVb = &_d3dVertexBuffer)
        fixed (IntPtr* pVbU = &_d3dVertexUpload)
        fixed (IntPtr* pIb = &_d3dIndexBuffer)
        fixed (IntPtr* pIbU = &_d3dIndexUpload)
        {
            ThrowD3D12(createRes(_d3dDevice, &defHeap, 0, &vbDesc, 0, IntPtr.Zero, pResIid, pVb), "CreateVB");
            ThrowD3D12(createRes(_d3dDevice, &upHeap, 0, &vbDesc, 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800, IntPtr.Zero, pResIid, pVbU), "CreateVBUpload");
            ThrowD3D12(createRes(_d3dDevice, &defHeap, 0, &ibDesc, 0, IntPtr.Zero, pResIid, pIb), "CreateIB");
            ThrowD3D12(createRes(_d3dDevice, &upHeap, 0, &ibDesc, 0x1 | 0x2 | 0x40 | 0x80 | 0x200 | 0x800, IntPtr.Zero, pResIid, pIbU), "CreateIBUpload");
        }

        var range = new D3D12_RANGE(); void* m;
        void** vuv = *(void***)_d3dVertexUpload;
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void**, int>)vuv[8])(_d3dVertexUpload, 0, &range, &m), "Map(VB)");
        fixed (Vertex3D* pSrc = CollectionsMarshal.AsSpan(_cpuVertices)) Buffer.MemoryCopy(pSrc, m, _d3dUploadedVertBytes, _d3dUploadedVertBytes);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void>)vuv[9])(_d3dVertexUpload, 0, null);

        void** iuv = *(void***)_d3dIndexUpload;
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void**, int>)iuv[8])(_d3dIndexUpload, 0, &range, &m), "Map(IB)");
        fixed (uint* pSrc = CollectionsMarshal.AsSpan(_cpuIndices)) Buffer.MemoryCopy(pSrc, m, _d3dUploadedIdxBytes, _d3dUploadedIdxBytes);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void>)iuv[9])(_d3dIndexUpload, 0, null);

        _d3dVertexGpuVa = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)(*(void***)_d3dVertexBuffer)[11])(_d3dVertexBuffer);
        _d3dIndexGpuVa = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)(*(void***)_d3dIndexBuffer)[11])(_d3dIndexBuffer);
        _d3dPendingGeomCopy = true;
    }

    private void RenderAndPresentD3D12(in SwapchainNativeTarget target, string? screenshotPath)
    {
        UploadD3D12MegaBuffersIfDirty();

        int slot = _d3dFrameSlot;
        WaitD3D12Fence(_d3dSlotFenceValues[slot]);
        IntPtr alloc = _d3dCmdAllocs[slot];
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, int>)(*(void***)alloc)[8])(alloc), "ResetCmdAlloc");
        void** lv = *(void***)_d3dCmdList;
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, int>)lv[10])(_d3dCmdList, alloc, _d3dPso), "ResetCmdList");
        var barrierFn = (delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RESOURCE_BARRIER*, void>)lv[26];

        if (_d3dPendingGeomCopy)
        {
            _d3dPendingGeomCopy = false;
            var copyBuf = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, IntPtr, ulong, ulong, void>)lv[15];
            D3D12_RESOURCE_BARRIER* pre = stackalloc D3D12_RESOURCE_BARRIER[2];
            pre[0] = Barrier(_d3dVertexBuffer, 0, 0x400); pre[1] = Barrier(_d3dIndexBuffer, 0, 0x400);
            barrierFn(_d3dCmdList, 2, pre);
            copyBuf(_d3dCmdList, _d3dVertexBuffer, 0, _d3dVertexUpload, 0, (ulong)_d3dUploadedVertBytes);
            copyBuf(_d3dCmdList, _d3dIndexBuffer, 0, _d3dIndexUpload, 0, (ulong)_d3dUploadedIdxBytes);
            D3D12_RESOURCE_BARRIER* post = stackalloc D3D12_RESOURCE_BARRIER[2];
            post[0] = Barrier(_d3dVertexBuffer, 0x400, 0x1); post[1] = Barrier(_d3dIndexBuffer, 0x400, 0x2);
            barrierFn(_d3dCmdList, 2, post);
        }

        nuint rtvBase = GetD3D12CpuHeapStart(_d3dRtvHeap);
        nuint sceneRtv = rtvBase;
        nuint heatRtv = rtvBase + _d3dRtvStride;
        nuint dsv = GetD3D12CpuHeapStart(_d3dDsvHeap);
        nuint shadowDsv = dsv + _d3dDsvStride;
        nuint swapRtv = (nuint)target.ViewOrLayoutHandle;
        IntPtr srvHeap = _d3dSrvHeap;
        ulong srvGpuBase = GetD3D12GpuHeapStart(_d3dSrvHeap);

        // Upload per-frame instances + shadow light constants.
        ShadowLightConstants shConst = _shadowPush;
        Buffer.MemoryCopy(&shConst, (void*)_d3dShadowCbMapped[slot], (nuint)sizeof(ShadowLightConstants), (nuint)sizeof(ShadowLightConstants));
        bool hasCityDraws = _frameInstanceCount > 0 && _frameDraws.Count > 0 && _d3dVertexBuffer != IntPtr.Zero;
        if (hasCityDraws)
        {
            nuint copyBytes = checked((nuint)sizeof(MeshInstance3D) * (nuint)_frameInstanceCount);
            Buffer.MemoryCopy(_frameInstances, (void*)_d3dInstanceMapped[slot], copyBytes, copyBytes);
        }

        ((delegate* unmanaged[Stdcall]<IntPtr, int, void>)lv[20])(_d3dCmdList, 4); // TRIANGLELIST
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, void>)lv[28])(_d3dCmdList, 1, &srvHeap);

        // --- PASS 0: 2048x2048 Directional Shadow Map (skip animated ocean flags=2) ---
        if (hasCityDraws && _shadowPush.ShadowParams.W > 0.5f)
        {
            D3D12_RESOURCE_BARRIER shPre = Barrier(_d3dShadowTex, 0x80, 0x10);
            barrierFn(_d3dCmdList, 1, &shPre);
            var shVp = new D3D12_VIEWPORT { TopLeftX = 0, TopLeftY = 0, Width = ShadowMapSize, Height = ShadowMapSize, MinDepth = 0f, MaxDepth = 1f };
            var shSc = new D3D12_RECT { left = 0, top = 0, right = ShadowMapSize, bottom = ShadowMapSize };
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_VIEWPORT*, void>)lv[21])(_d3dCmdList, 1, &shVp);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RECT*, void>)lv[22])(_d3dCmdList, 1, &shSc);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int, nuint*, void>)lv[46])(_d3dCmdList, 0, IntPtr.Zero, 0, &shadowDsv);
            ((delegate* unmanaged[Stdcall]<IntPtr, nuint, uint, float, byte, uint, IntPtr, void>)lv[47])(_d3dCmdList, shadowDsv, 1, 1f, 0, 0, IntPtr.Zero);

            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[25])(_d3dCmdList, _d3dShadowPso);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[30])(_d3dCmdList, _d3dRootSig);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)lv[40])(_d3dCmdList, 1, _d3dInstanceGpuVa[slot]);
            var vbvS = new D3D12_VERTEX_BUFFER_VIEW { BufferLocation = _d3dVertexGpuVa, SizeInBytes = (uint)_d3dUploadedVertBytes, StrideInBytes = (uint)sizeof(Vertex3D) };
            var ibvS = new D3D12_INDEX_BUFFER_VIEW { BufferLocation = _d3dIndexGpuVa, SizeInBytes = (uint)_d3dUploadedIdxBytes, Format = DXGI_FORMAT_R32_UINT };
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, D3D12_VERTEX_BUFFER_VIEW*, void>)lv[44])(_d3dCmdList, 0, 1, &vbvS);
            ((delegate* unmanaged[Stdcall]<IntPtr, D3D12_INDEX_BUFFER_VIEW*, void>)lv[43])(_d3dCmdList, &ibvS);

            var setCS = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void*, uint, void>)lv[36];
            var drawIS = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, int, uint, void>)lv[13];
            CityDrawPushConstants spush = _framePush;
            spush.ViewProj = _shadowPush.LightViewProj;
            for (int i = 0; i < _frameDraws.Count; i++)
            {
                DrawBucket d = _frameDraws[i];
                if ((d.ArchetypeId & 6) != 0) continue; // ocean & sky dome do not cast shadows
                MeshRange r = _meshes[d.MeshId];
                spush.BaseInstance = d.StartInstance; spush.Flags = d.ArchetypeId;
                setCS(_d3dCmdList, 0, 32, &spush, 0);
                drawIS(_d3dCmdList, (uint)r.IndexCount, d.InstanceCount, (uint)r.IndexOffset, r.VertexOffset, 0);
            }
            D3D12_RESOURCE_BARRIER shPost = Barrier(_d3dShadowTex, 0x10, 0x80);
            barrierFn(_d3dCmdList, 1, &shPost);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[25])(_d3dCmdList, _d3dPso);
        }

        var vp = new D3D12_VIEWPORT { TopLeftX = 0, TopLeftY = 0, Width = target.Width, Height = target.Height, MinDepth = 0f, MaxDepth = 1f };
        var sc = new D3D12_RECT { left = 0, top = 0, right = target.Width, bottom = target.Height };
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_VIEWPORT*, void>)lv[21])(_d3dCmdList, 1, &vp);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RECT*, void>)lv[22])(_d3dCmdList, 1, &sc);

        // Transition SceneColor & HeatMask PSR -> RENDER_TARGET.
        D3D12_RESOURCE_BARRIER* bStart = stackalloc D3D12_RESOURCE_BARRIER[2];
        bStart[0] = Barrier(_d3dSceneColorTex, 0x80, 4);
        bStart[1] = Barrier(_d3dHeatMaskTex, 0x80, 4);
        barrierFn(_d3dCmdList, 2, bStart);

        // --- PASS 1: Opaque city + animated Gerstner ocean (shadow-sampled) -> SceneColor + D32F ---
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, nuint*, int, nuint*, void>)lv[46])(_d3dCmdList, 1, &sceneRtv, 0, &dsv);
        float* cSky = stackalloc float[4];
        cSky[0] = _clearColor.R / 255f; cSky[1] = _clearColor.G / 255f; cSky[2] = _clearColor.B / 255f; cSky[3] = 1f;
        ((delegate* unmanaged[Stdcall]<IntPtr, nuint, float*, uint, IntPtr, void>)lv[48])(_d3dCmdList, sceneRtv, cSky, 0, IntPtr.Zero);
        ((delegate* unmanaged[Stdcall]<IntPtr, nuint, uint, float, byte, uint, IntPtr, void>)lv[47])(_d3dCmdList, dsv, 1, 1f, 0, 0, IntPtr.Zero);

        if (hasCityDraws)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[30])(_d3dCmdList, _d3dRootSig);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)lv[40])(_d3dCmdList, 1, _d3dInstanceGpuVa[slot]);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)lv[38])(_d3dCmdList, 2, _d3dShadowCbGpuVa[slot]); // SetGraphicsRootConstantBufferView
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)lv[32])(_d3dCmdList, 3, srvGpuBase + 2u * _d3dSrvStride); // t1 = ShadowMap
            var vbv = new D3D12_VERTEX_BUFFER_VIEW { BufferLocation = _d3dVertexGpuVa, SizeInBytes = (uint)_d3dUploadedVertBytes, StrideInBytes = (uint)sizeof(Vertex3D) };
            var ibv = new D3D12_INDEX_BUFFER_VIEW { BufferLocation = _d3dIndexGpuVa, SizeInBytes = (uint)_d3dUploadedIdxBytes, Format = DXGI_FORMAT_R32_UINT };
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, D3D12_VERTEX_BUFFER_VIEW*, void>)lv[44])(_d3dCmdList, 0, 1, &vbv);
            ((delegate* unmanaged[Stdcall]<IntPtr, D3D12_INDEX_BUFFER_VIEW*, void>)lv[43])(_d3dCmdList, &ibv);

            var setC = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void*, uint, void>)lv[36];
            var drawI = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, int, uint, void>)lv[13];
            CityDrawPushConstants push = _framePush;
            for (int i = 0; i < _frameDraws.Count; i++)
            {
                DrawBucket d = _frameDraws[i]; MeshRange r = _meshes[d.MeshId];
                push.BaseInstance = d.StartInstance; push.Flags = d.ArchetypeId;
                setC(_d3dCmdList, 0, 32, &push, 0);
                drawI(_d3dCmdList, (uint)r.IndexCount, d.InstanceCount, (uint)r.IndexOffset, r.VertexOffset, 0);
            }
        }

        // Upload VFX particles (flames at offset 0, heat at offset _maxVfxParticles).
        if (_frameFlameCount > 0 || _frameHeatCount > 0)
        {
            VfxParticle3D* dst = (VfxParticle3D*)_d3dVfxMapped[slot];
            if (_frameFlameCount > 0)
                Buffer.MemoryCopy(_frameFlames, dst, (nuint)(_frameFlameCount * sizeof(VfxParticle3D)), (nuint)(_frameFlameCount * sizeof(VfxParticle3D)));
            if (_frameHeatCount > 0)
                Buffer.MemoryCopy(_frameHeat, dst + _maxVfxParticles, (nuint)(_frameHeatCount * sizeof(VfxParticle3D)), (nuint)(_frameHeatCount * sizeof(VfxParticle3D)));
        }

        // --- PASS 2a: Volumetric Flames & Smoke -> SceneColor (depth-tested, no depth write) ---
        if (_frameFlameCount > 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[25])(_d3dCmdList, _d3dFlamePso);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[30])(_d3dCmdList, _d3dVfxRootSig);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)lv[40])(_d3dCmdList, 1, _d3dVfxGpuVa[slot]);
            VfxPushConstants vpC = _vfxPush; vpC.BaseParticle = 0;
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void*, uint, void>)lv[36])(_d3dCmdList, 0, 32, &vpC, 0);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, void>)lv[12])(_d3dCmdList, 6, (uint)_frameFlameCount, 0, 0);
        }

        // --- PASS 2b: Rising Heat-Convection Plumes -> HeatMask (cleared neutral 0.5, 0.5, 0, 0) ---
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, nuint*, int, nuint*, void>)lv[46])(_d3dCmdList, 1, &heatRtv, 0, &dsv);
        float* cHeat = stackalloc float[4]; cHeat[0] = 0.5f; cHeat[1] = 0.5f; cHeat[2] = 0f; cHeat[3] = 0f;
        ((delegate* unmanaged[Stdcall]<IntPtr, nuint, float*, uint, IntPtr, void>)lv[48])(_d3dCmdList, heatRtv, cHeat, 0, IntPtr.Zero);
        if (_frameHeatCount > 0)
        {
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[25])(_d3dCmdList, _d3dHeatPso);
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[30])(_d3dCmdList, _d3dVfxRootSig);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)lv[40])(_d3dCmdList, 1, _d3dVfxGpuVa[slot]);
            VfxPushConstants vpH = _vfxPush; vpH.BaseParticle = (uint)_maxVfxParticles;
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void*, uint, void>)lv[36])(_d3dCmdList, 0, 32, &vpH, 0);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, void>)lv[12])(_d3dCmdList, 6, (uint)_frameHeatCount, 0, 0);
        }

        // --- PASS 3: Full-screen Heat-Distortion Composite -> Swapchain Backbuffer ---
        D3D12_RESOURCE_BARRIER* bComp = stackalloc D3D12_RESOURCE_BARRIER[3];
        bComp[0] = Barrier(_d3dSceneColorTex, 4, 0x80);
        bComp[1] = Barrier(_d3dHeatMaskTex, 4, 0x80);
        bComp[2] = Barrier(target.ResourceHandle, 0, 4);
        barrierFn(_d3dCmdList, 3, bComp);

        ((delegate* unmanaged[Stdcall]<IntPtr, uint, nuint*, int, IntPtr, void>)lv[46])(_d3dCmdList, 1, &swapRtv, 0, IntPtr.Zero);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[25])(_d3dCmdList, _d3dPostPso);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, void>)lv[28])(_d3dCmdList, 1, &srvHeap);
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)lv[30])(_d3dCmdList, _d3dPostRootSig);
        PostHeatPushConstants postC = _postPush;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, void*, uint, void>)lv[36])(_d3dCmdList, 0, 4, &postC, 0);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, ulong, void>)lv[32])(_d3dCmdList, 1, srvGpuBase);
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, void>)lv[12])(_d3dCmdList, 3, 1, 0, 0);

        // Optional readback screenshot capture.
        IntPtr readbackBuf = IntPtr.Zero;
        uint rbPitch = 0;
        if (!string.IsNullOrEmpty(screenshotPath))
        {
            uint tightPitch = (uint)target.Width * 4u;
            rbPitch = (tightPitch + 255u) & ~255u;
            ulong rbBytes = (ulong)rbPitch * (ulong)target.Height;
            var rbHeap = new D3D12_HEAP_PROPERTIES { Type = 3 /* READBACK */ };
            var rbDesc = new D3D12_RESOURCE_DESC { Dimension = 1, Width = rbBytes, Height = 1, DepthOrArraySize = 1, MipLevels = 1, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Layout = 1 };
            fixed (Guid* pResIid = &IID_ID3D12Resource)
                ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, D3D12_HEAP_PROPERTIES*, int, D3D12_RESOURCE_DESC*, uint, IntPtr, Guid*, IntPtr*, int>)(*(void***)_d3dDevice)[27])(_d3dDevice, &rbHeap, 0, &rbDesc, 0x400 /* COPY_DEST */, IntPtr.Zero, pResIid, &readbackBuf), "CreateReadback");

            D3D12_RESOURCE_BARRIER toSrc = Barrier(target.ResourceHandle, 4, 0x800 /* COPY_SOURCE */);
            barrierFn(_d3dCmdList, 1, &toSrc);
            int dxFmt = _swapchain.PixelFormat == SwapchainPixelFormat.Bgra8Unorm ? 87 : 28;
            var dstLoc = new D3D12_TEXTURE_COPY_LOCATION { pResource = readbackBuf, Type = 1, PlacedFootprint = new D3D12_PLACED_SUBRESOURCE_FOOTPRINT { Footprint = new D3D12_SUBRESOURCE_FOOTPRINT { Format = dxFmt, Width = (uint)target.Width, Height = (uint)target.Height, Depth = 1, RowPitch = rbPitch } } };
            var srcLoc = new D3D12_TEXTURE_COPY_LOCATION { pResource = target.ResourceHandle, Type = 0, SubresourceIndex = 0 };
            ((delegate* unmanaged[Stdcall]<IntPtr, D3D12_TEXTURE_COPY_LOCATION*, uint, uint, uint, D3D12_TEXTURE_COPY_LOCATION*, IntPtr, void>)lv[16])(_d3dCmdList, &dstLoc, 0, 0, 0, &srcLoc, IntPtr.Zero);
            D3D12_RESOURCE_BARRIER toPres = Barrier(target.ResourceHandle, 0x800, 0);
            barrierFn(_d3dCmdList, 1, &toPres);
        }
        else
        {
            D3D12_RESOURCE_BARRIER toPres = Barrier(target.ResourceHandle, 4, 0);
            barrierFn(_d3dCmdList, 1, &toPres);
        }

        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, int>)lv[9])(_d3dCmdList), "CloseCmdList");
        void** qv = *(void***)_d3dQueue;
        IntPtr cmdLocal = _d3dCmdList;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, void>)qv[10])(_d3dQueue, 1, &cmdLocal);
        ulong fenceVal = ++_d3dFenceValue;
        ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, int>)qv[14])(_d3dQueue, _d3dFence, fenceVal), "SignalFence");
        _d3dSlotFenceValues[slot] = fenceVal;
        _d3dFrameSlot = (slot + 1) % D3D12FrameCount;

        if (readbackBuf != IntPtr.Zero && !string.IsNullOrEmpty(screenshotPath))
        {
            WaitD3D12Fence(fenceVal);
            void** rbv = *(void***)readbackBuf;
            var rRange = new D3D12_RANGE { Begin = 0, End = (nuint)(rbPitch * (uint)target.Height) };
            void* mapped = null;
            ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void**, int>)rbv[8])(readbackBuf, 0, &rRange, &mapped), "MapReadback");
            byte[] rgba = new byte[target.Width * target.Height * 4];
            bool isBgra = _swapchain.PixelFormat == SwapchainPixelFormat.Bgra8Unorm;
            for (int y = 0; y < target.Height; y++)
            {
                byte* srcRow = (byte*)mapped + (nuint)y * rbPitch;
                int dstOff = y * target.Width * 4;
                for (int x = 0; x < target.Width; x++)
                {
                    byte c0 = srcRow[x * 4 + 0];
                    byte c1 = srcRow[x * 4 + 1];
                    byte c2 = srcRow[x * 4 + 2];
                    rgba[dstOff + x * 4 + 0] = isBgra ? c2 : c0;
                    rgba[dstOff + x * 4 + 1] = c1;
                    rgba[dstOff + x * 4 + 2] = isBgra ? c0 : c2;
                    rgba[dstOff + x * 4 + 3] = 255;
                }
            }
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, D3D12_RANGE*, void>)rbv[9])(readbackBuf, 0, null);
            ReleaseCom(readbackBuf);
            WriteRgbaPng(screenshotPath, target.Width, target.Height, rgba);
        }
    }

    private static D3D12_RESOURCE_BARRIER Barrier(IntPtr res, uint before, uint after)
        => new() { Type = 0, Transition = new D3D12_RESOURCE_TRANSITION_BARRIER { pResource = res, Subresource = 0xffffffff, StateBefore = before, StateAfter = after } };

    private void WaitAllD3D12Fences()
    {
        ulong maxT = 0;
        for (int i = 0; i < _d3dSlotFenceValues.Length; i++) if (_d3dSlotFenceValues[i] > maxT) maxT = _d3dSlotFenceValues[i];
        if (maxT > 0) WaitD3D12Fence(maxT);
    }

    private void WaitD3D12Fence(ulong targetValue)
    {
        if (_d3dFence == IntPtr.Zero || targetValue == 0) return;
        void** fv = *(void***)_d3dFence;
        if (((delegate* unmanaged[Stdcall]<IntPtr, ulong>)fv[8])(_d3dFence) < targetValue)
        {
            ThrowD3D12(((delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, int>)fv[9])(_d3dFence, targetValue, _d3dFenceEvent), "SetEventOnCompletion");
            WaitForSingleObject(_d3dFenceEvent, 0xffffffffu);
        }
    }

    private static nuint GetD3D12CpuHeapStart(IntPtr heap) { nuint h = 0; ((delegate* unmanaged[Stdcall]<IntPtr, nuint*, nuint*>)(*(void***)heap)[9])(heap, &h); return h; }
    private static ulong GetD3D12GpuHeapStart(IntPtr heap) { ulong h = 0; ((delegate* unmanaged[Stdcall]<IntPtr, ulong*, ulong*>)(*(void***)heap)[10])(heap, &h); return h; }
    private static void ReleaseCom(IntPtr com) { if (com != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)(*(void***)com)[2])(com); }

    private void ThrowD3D12(int hr, string site)
    {
        if (hr < 0)
        {
            int reason = _d3dDevice != IntPtr.Zero ? ((delegate* unmanaged[Stdcall]<IntPtr, int>)(*(void***)_d3dDevice)[37])(_d3dDevice) : 0;
            throw new InvalidOperationException($"D3D12 {site} failed: HRESULT 0x{hr:X8} (DeviceRemovedReason=0x{reason:X8}).");
        }
    }

    private void DisposeD3D12()
    {
        if (_d3dDevice == IntPtr.Zero) return;
        if (_d3dQueue != IntPtr.Zero && _d3dFence != IntPtr.Zero)
        {
            try { ulong v = ++_d3dFenceValue; ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, ulong, int>)(*(void***)_d3dQueue)[14])(_d3dQueue, _d3dFence, v); WaitD3D12Fence(v); } catch { }
        }
        ReleaseCom(_d3dVertexUpload); ReleaseCom(_d3dVertexBuffer); ReleaseCom(_d3dIndexUpload); ReleaseCom(_d3dIndexBuffer);
        ReleaseCom(_d3dHeatMaskTex); ReleaseCom(_d3dSceneColorTex); ReleaseCom(_d3dShadowTex); ReleaseCom(_d3dDepthTex);
        ReleaseCom(_d3dSrvHeap); ReleaseCom(_d3dRtvHeap); ReleaseCom(_d3dDsvHeap);
        for (int i = 0; i < _d3dInstanceBuffers.Length; i++) ReleaseCom(_d3dInstanceBuffers[i]);
        for (int i = 0; i < _d3dShadowCbBuffers.Length; i++) ReleaseCom(_d3dShadowCbBuffers[i]);
        for (int i = 0; i < _d3dVfxBuffers.Length; i++) ReleaseCom(_d3dVfxBuffers[i]);
        for (int i = 0; i < _d3dCmdAllocs.Length; i++) ReleaseCom(_d3dCmdAllocs[i]);
        if (_d3dFenceEvent != IntPtr.Zero) { CloseHandle(_d3dFenceEvent); _d3dFenceEvent = IntPtr.Zero; }
        ReleaseCom(_d3dFence); ReleaseCom(_d3dCmdList);
        ReleaseCom(_d3dPostPso); ReleaseCom(_d3dHeatPso); ReleaseCom(_d3dFlamePso); ReleaseCom(_d3dShadowPso); ReleaseCom(_d3dPso);
        ReleaseCom(_d3dPostRootSig); ReleaseCom(_d3dVfxRootSig); ReleaseCom(_d3dRootSig);
    }
}
