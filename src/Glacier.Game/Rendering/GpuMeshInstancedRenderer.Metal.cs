namespace Glacier.Game.Rendering;

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Glacier.Desktop.Windowing;
using Glacier.Game.Kernels;

public sealed unsafe partial class GpuMeshInstancedRenderer
{
    private const int MetalFrameCount = 2;
    private const string ObjCDylib = "/usr/lib/libobjc.A.dylib";
    private const string MetalFramework = "/System/Library/Frameworks/Metal.framework/Metal";
    private const string FoundationFramework = "/System/Library/Frameworks/Foundation.framework/Foundation";

    // MTLPixelFormat
    private const nuint MTLPixelFormatRGBA8Unorm = 70;
    private const nuint MTLPixelFormatBGRA8Unorm = 80;
    private const nuint MTLPixelFormatRGBA16Float = 115;
    private const nuint MTLPixelFormatDepth32Float = 252;

    // MTLResourceOptions (storage mode shifted << 4)
    private const nuint MTLResourceStorageModeShared = 0u << 4;
    private const nuint MTLStorageModePrivate = 2u;

    // MTLTextureUsage
    private const nuint MTLTextureUsageShaderRead = 1u;
    private const nuint MTLTextureUsageRenderTarget = 4u;

    // MTLLoadAction / MTLStoreAction
    private const nuint MTLLoadActionLoad = 1u;
    private const nuint MTLLoadActionClear = 2u;
    private const nuint MTLStoreActionDontCare = 0u;
    private const nuint MTLStoreActionStore = 1u;

    // MTLVertexFormat
    private const nuint MTLVertexFormatUChar4Normalized = 9u;
    private const nuint MTLVertexFormatFloat2 = 29u;
    private const nuint MTLVertexFormatFloat3 = 30u;

    // MTLPrimitiveType / MTLIndexType
    private const nuint MTLPrimitiveTypeTriangle = 3u;
    private const nuint MTLIndexTypeUInt32 = 1u;

    // MTLCompareFunction
    private const nuint MTLCompareFunctionLess = 1u;
    private const nuint MTLCompareFunctionAlways = 7u;

    // MTLBlendFactor / MTLBlendOperation
    private const nuint MTLBlendFactorOne = 1u;
    private const nuint MTLBlendFactorSourceAlpha = 4u;
    private const nuint MTLBlendFactorOneMinusSourceAlpha = 5u;
    private const nuint MTLBlendOperationAdd = 0u;

    [StructLayout(LayoutKind.Sequential)]
    private struct MtlClearColor
    {
        public double Red;
        public double Green;
        public double Blue;
        public double Alpha;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MtlViewport
    {
        public double OriginX;
        public double OriginY;
        public double Width;
        public double Height;
        public double ZNear;
        public double ZFar;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MtlOrigin
    {
        public nuint X;
        public nuint Y;
        public nuint Z;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MtlSize
    {
        public nuint Width;
        public nuint Height;
        public nuint Depth;
    }

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr objc_getClass(string name);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr sel_registerName(string name);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr objc_autoreleasePoolPush();

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void objc_autoreleasePoolPop(IntPtr pool);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr objc_retain(IntPtr obj);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void objc_release(IntPtr obj);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr MsgSend_IntPtr(IntPtr self, IntPtr op);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_Void(IntPtr self, IntPtr op);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_Void_IntPtr(IntPtr self, IntPtr op, IntPtr arg0);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_Void_ULong(IntPtr self, IntPtr op, nuint arg0);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_Void_Byte(IntPtr self, IntPtr op, byte arg0);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_Void_Double(IntPtr self, IntPtr op, double arg0);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_Void_ClearColor(IntPtr self, IntPtr op, MtlClearColor color);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_Void_Viewport(IntPtr self, IntPtr op, MtlViewport vp);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_Void_DepthBias(IntPtr self, IntPtr op, float depthBias, float slopeScale, float clamp);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr MsgSend_IntPtr_IntPtr(IntPtr self, IntPtr op, IntPtr arg0);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr MsgSend_IntPtr_ULong(IntPtr self, IntPtr op, nuint arg0);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr MsgSend_IntPtr_Utf8(IntPtr self, IntPtr op, byte* utf8);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial byte* MsgSend_Utf8Ptr(IntPtr self, IntPtr op);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr MsgSend_NewBuffer(IntPtr self, IntPtr op, nuint length, nuint options);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr MsgSend_NewLibrary(IntPtr self, IntPtr op, IntPtr source, IntPtr options, ref IntPtr error);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr MsgSend_NewPipeline(IntPtr self, IntPtr op, IntPtr desc, ref IntPtr error);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial IntPtr MsgSend_Tex2DDesc(IntPtr self, IntPtr op, nuint pixelFormat, nuint width, nuint height, byte mipmapped);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_SetBuffer(IntPtr self, IntPtr op, IntPtr buffer, nuint offset, nuint index);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_SetBytes(IntPtr self, IntPtr op, void* bytes, nuint length, nuint index);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_SetTexture(IntPtr self, IntPtr op, IntPtr texture, nuint index);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_DrawPrimitivesInst(IntPtr self, IntPtr op, nuint primType, nuint vertexStart, nuint vertexCount, nuint instanceCount);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_DrawIndexedInstBaseVtx(
        IntPtr self,
        IntPtr op,
        nuint primType,
        nuint indexCount,
        nuint indexType,
        IntPtr indexBuffer,
        nuint indexBufferOffset,
        nuint instanceCount,
        nint baseVertex,
        nuint baseInstance);

    [SupportedOSPlatform("macos")]
    [LibraryImport(ObjCDylib, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void MsgSend_CopyTexToBuf(
        IntPtr self,
        IntPtr op,
        IntPtr sourceTexture,
        nuint sourceSlice,
        nuint sourceLevel,
        MtlOrigin sourceOrigin,
        MtlSize sourceSize,
        IntPtr destinationBuffer,
        nuint destinationOffset,
        nuint destinationBytesPerRow,
        nuint destinationBytesPerImage);

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IntPtr CreateMtlNSString(string text)
    {
        IntPtr cls = objc_getClass("NSString");
        IntPtr sel = sel_registerName("stringWithUTF8String:");
        byte[] utf8 = Encoding.UTF8.GetBytes(text + "\0");
        fixed (byte* p = utf8)
            return MsgSend_IntPtr_Utf8(cls, sel, p);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string ExtractNSError(IntPtr nsError)
    {
        if (nsError == IntPtr.Zero) return "unknown error";
        IntPtr desc = MsgSend_IntPtr(nsError, sel_registerName("localizedDescription"));
        if (desc == IntPtr.Zero) return "unknown error";
        byte* utf8 = MsgSend_Utf8Ptr(desc, sel_registerName("UTF8String"));
        return utf8 != null ? (Marshal.PtrToStringUTF8((IntPtr)utf8) ?? "unknown error") : "unknown error";
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeMetal()
    {
        NativeLibrary.TryLoad(FoundationFramework, out _);
        NativeLibrary.TryLoad(MetalFramework, out _);

        _mtlDevice = _swapchain.NativeDevice;
        _mtlQueue = _swapchain.NativeQueue;
        if (_mtlDevice == IntPtr.Zero || _mtlQueue == IntPtr.Zero)
            throw new PlatformNotSupportedException("MetalSwapchain did not expose a valid MTLDevice/MTLCommandQueue.");

        IntPtr pool = objc_autoreleasePoolPush();
        try
        {
            string mslSource = EmbeddedShaders.LoadCityMetalShaderSource();
            IntPtr nsSource = CreateMtlNSString(mslSource);
            IntPtr nsErr = IntPtr.Zero;
            _mtlLibrary = MsgSend_NewLibrary(_mtlDevice, sel_registerName("newLibraryWithSource:options:error:"), nsSource, IntPtr.Zero, ref nsErr);
            if (_mtlLibrary == IntPtr.Zero)
                throw new InvalidOperationException($"Failed to compile city_metal.metal MSL library: {ExtractNSError(nsErr)}");

            nuint swapFmt = _swapchain.PixelFormat switch
            {
                SwapchainPixelFormat.Rgba16Float => MTLPixelFormatRGBA16Float,
                SwapchainPixelFormat.Bgra8Unorm => MTLPixelFormatBGRA8Unorm,
                _ => MTLPixelFormatRGBA8Unorm
            };

            IntPtr vtxDesc = CreateCityVertexDescriptor();
            _mtlShadowPso = CreateMetalPso("city_shadow_vs", null, vtxDesc, colorFmt: 0, depthFmt: MTLPixelFormatDepth32Float, alphaBlend: false);
            _mtlCityPso = CreateMetalPso("city_inst_vs", "city_inst_ps", vtxDesc, colorFmt: MTLPixelFormatRGBA8Unorm, depthFmt: MTLPixelFormatDepth32Float, alphaBlend: false);
            _mtlFlamePso = CreateMetalPso("city_vfx_vs", "city_vfx_flame_ps", IntPtr.Zero, colorFmt: MTLPixelFormatRGBA8Unorm, depthFmt: MTLPixelFormatDepth32Float, alphaBlend: true);
            _mtlHeatPso = CreateMetalPso("city_vfx_vs", "city_vfx_heat_ps", IntPtr.Zero, colorFmt: MTLPixelFormatRGBA8Unorm, depthFmt: MTLPixelFormatDepth32Float, alphaBlend: false);
            _mtlPostPso = CreateMetalPso("city_post_vs", "city_post_ps", IntPtr.Zero, colorFmt: swapFmt, depthFmt: 0, alphaBlend: false);

            _mtlDepthReadWrite = CreateDepthStencilState(MTLCompareFunctionLess, depthWrite: true);
            _mtlDepthReadOnly = CreateDepthStencilState(MTLCompareFunctionLess, depthWrite: false);
            _mtlDepthDisabled = CreateDepthStencilState(MTLCompareFunctionAlways, depthWrite: false);

            _mtlShadowTex = CreatePrivateTexture2D(
                MTLPixelFormatDepth32Float,
                ShadowMapSize,
                ShadowMapSize,
                MTLTextureUsageRenderTarget | MTLTextureUsageShaderRead);

            RecreateMetalOffscreenTargetsMacOS();

            _mtlInstanceBuffers = new IntPtr[MetalFrameCount];
            _mtlInstanceMapped = new IntPtr[MetalFrameCount];
            _mtlVfxBuffers = new IntPtr[MetalFrameCount];
            _mtlVfxMapped = new IntPtr[MetalFrameCount];
            _mtlSlotCmdBufs = new IntPtr[MetalFrameCount];

            nuint instBytes = checked((nuint)sizeof(MeshInstance3D) * (nuint)_maxInstances);
            nuint vfxBytes = checked((nuint)sizeof(VfxParticle3D) * (nuint)(_maxVfxParticles * 2));
            IntPtr newBufSel = sel_registerName("newBufferWithLength:options:");
            IntPtr contentsSel = sel_registerName("contents");

            for (int i = 0; i < MetalFrameCount; i++)
            {
                _mtlInstanceBuffers[i] = MsgSend_NewBuffer(_mtlDevice, newBufSel, instBytes, MTLResourceStorageModeShared);
                _mtlInstanceMapped[i] = MsgSend_IntPtr(_mtlInstanceBuffers[i], contentsSel);

                _mtlVfxBuffers[i] = MsgSend_NewBuffer(_mtlDevice, newBufSel, vfxBytes, MTLResourceStorageModeShared);
                _mtlVfxMapped[i] = MsgSend_IntPtr(_mtlVfxBuffers[i], contentsSel);
            }
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IntPtr CreateCityVertexDescriptor()
    {
        IntPtr vtxCls = objc_getClass("MTLVertexDescriptor");
        IntPtr desc = MsgSend_IntPtr(vtxCls, sel_registerName("vertexDescriptor"));
        IntPtr attrs = MsgSend_IntPtr(desc, sel_registerName("attributes"));
        IntPtr layouts = MsgSend_IntPtr(desc, sel_registerName("layouts"));
        IntPtr objAtIdx = sel_registerName("objectAtIndexedSubscript:");
        IntPtr setFmt = sel_registerName("setFormat:");
        IntPtr setOff = sel_registerName("setOffset:");
        IntPtr setBufIdx = sel_registerName("setBufferIndex:");

        // Attribute 0: Position (float3 @ 0)
        IntPtr a0 = MsgSend_IntPtr_ULong(attrs, objAtIdx, 0);
        MsgSend_Void_ULong(a0, setFmt, MTLVertexFormatFloat3);
        MsgSend_Void_ULong(a0, setOff, 0);
        MsgSend_Void_ULong(a0, setBufIdx, 0);

        // Attribute 1: Normal (float3 @ 12)
        IntPtr a1 = MsgSend_IntPtr_ULong(attrs, objAtIdx, 1);
        MsgSend_Void_ULong(a1, setFmt, MTLVertexFormatFloat3);
        MsgSend_Void_ULong(a1, setOff, 12);
        MsgSend_Void_ULong(a1, setBufIdx, 0);

        // Attribute 2: TexCoord (float2 @ 24)
        IntPtr a2 = MsgSend_IntPtr_ULong(attrs, objAtIdx, 2);
        MsgSend_Void_ULong(a2, setFmt, MTLVertexFormatFloat2);
        MsgSend_Void_ULong(a2, setOff, 24);
        MsgSend_Void_ULong(a2, setBufIdx, 0);

        // Attribute 3: Color (RGBA8 UNORM @ 32)
        IntPtr a3 = MsgSend_IntPtr_ULong(attrs, objAtIdx, 3);
        MsgSend_Void_ULong(a3, setFmt, MTLVertexFormatUChar4Normalized);
        MsgSend_Void_ULong(a3, setOff, 32);
        MsgSend_Void_ULong(a3, setBufIdx, 0);

        IntPtr l0 = MsgSend_IntPtr_ULong(layouts, objAtIdx, 0);
        MsgSend_Void_ULong(l0, sel_registerName("setStride:"), (nuint)sizeof(Vertex3D));
        MsgSend_Void_ULong(l0, sel_registerName("setStepFunction:"), 1); // MTLVertexStepFunctionPerVertex
        return desc;
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private IntPtr CreateMetalPso(string vsName, string? fsName, IntPtr vertexDesc, nuint colorFmt, nuint depthFmt, bool alphaBlend)
    {
        IntPtr newFnSel = sel_registerName("newFunctionWithName:");
        IntPtr vsFn = MsgSend_IntPtr_IntPtr(_mtlLibrary, newFnSel, CreateMtlNSString(vsName));
        if (vsFn == IntPtr.Zero)
            throw new InvalidOperationException($"MSL vertex function '{vsName}' not found.");

        IntPtr fsFn = IntPtr.Zero;
        if (!string.IsNullOrEmpty(fsName))
        {
            fsFn = MsgSend_IntPtr_IntPtr(_mtlLibrary, newFnSel, CreateMtlNSString(fsName));
            if (fsFn == IntPtr.Zero)
            {
                objc_release(vsFn);
                throw new InvalidOperationException($"MSL fragment function '{fsName}' not found.");
            }
        }

        IntPtr desc = IntPtr.Zero;
        try
        {
            IntPtr cls = objc_getClass("MTLRenderPipelineDescriptor");
            desc = MsgSend_IntPtr(MsgSend_IntPtr(cls, sel_registerName("alloc")), sel_registerName("init"));
            MsgSend_Void_IntPtr(desc, sel_registerName("setVertexFunction:"), vsFn);
            if (fsFn != IntPtr.Zero)
                MsgSend_Void_IntPtr(desc, sel_registerName("setFragmentFunction:"), fsFn);
            if (vertexDesc != IntPtr.Zero)
                MsgSend_Void_IntPtr(desc, sel_registerName("setVertexDescriptor:"), vertexDesc);

            if (colorFmt != 0)
            {
                IntPtr colorAttachments = MsgSend_IntPtr(desc, sel_registerName("colorAttachments"));
                IntPtr ca0 = MsgSend_IntPtr_ULong(colorAttachments, sel_registerName("objectAtIndexedSubscript:"), 0);
                MsgSend_Void_ULong(ca0, sel_registerName("setPixelFormat:"), colorFmt);
                if (alphaBlend)
                {
                    MsgSend_Void_Byte(ca0, sel_registerName("setBlendingEnabled:"), 1);
                    MsgSend_Void_ULong(ca0, sel_registerName("setRgbBlendOperation:"), MTLBlendOperationAdd);
                    MsgSend_Void_ULong(ca0, sel_registerName("setAlphaBlendOperation:"), MTLBlendOperationAdd);
                    MsgSend_Void_ULong(ca0, sel_registerName("setSourceRGBBlendFactor:"), MTLBlendFactorSourceAlpha);
                    MsgSend_Void_ULong(ca0, sel_registerName("setDestinationRGBBlendFactor:"), MTLBlendFactorOneMinusSourceAlpha);
                    MsgSend_Void_ULong(ca0, sel_registerName("setSourceAlphaBlendFactor:"), MTLBlendFactorOne);
                    MsgSend_Void_ULong(ca0, sel_registerName("setDestinationAlphaBlendFactor:"), MTLBlendFactorOneMinusSourceAlpha);
                }
            }

            if (depthFmt != 0)
            {
                MsgSend_Void_ULong(desc, sel_registerName("setDepthAttachmentPixelFormat:"), depthFmt);
            }

            IntPtr nsErr = IntPtr.Zero;
            IntPtr pso = MsgSend_NewPipeline(_mtlDevice, sel_registerName("newRenderPipelineStateWithDescriptor:error:"), desc, ref nsErr);
            if (pso == IntPtr.Zero)
                throw new InvalidOperationException($"Failed to create Metal render pipeline ({vsName}/{fsName}): {ExtractNSError(nsErr)}");
            return pso;
        }
        finally
        {
            if (desc != IntPtr.Zero) objc_release(desc);
            if (fsFn != IntPtr.Zero) objc_release(fsFn);
            objc_release(vsFn);
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private IntPtr CreateDepthStencilState(nuint compareFn, bool depthWrite)
    {
        IntPtr cls = objc_getClass("MTLDepthStencilDescriptor");
        IntPtr desc = MsgSend_IntPtr(MsgSend_IntPtr(cls, sel_registerName("alloc")), sel_registerName("init"));
        try
        {
            MsgSend_Void_ULong(desc, sel_registerName("setDepthCompareFunction:"), compareFn);
            MsgSend_Void_Byte(desc, sel_registerName("setDepthWriteEnabled:"), depthWrite ? (byte)1 : (byte)0);
            return MsgSend_IntPtr_IntPtr(_mtlDevice, sel_registerName("newDepthStencilStateWithDescriptor:"), desc);
        }
        finally
        {
            objc_release(desc);
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private IntPtr CreatePrivateTexture2D(nuint pixelFormat, int width, int height, nuint usage)
    {
        IntPtr cls = objc_getClass("MTLTextureDescriptor");
        IntPtr desc = MsgSend_Tex2DDesc(
            cls,
            sel_registerName("texture2DDescriptorWithPixelFormat:width:height:mipmapped:"),
            pixelFormat,
            (nuint)Math.Max(1, width),
            (nuint)Math.Max(1, height),
            0);
        MsgSend_Void_ULong(desc, sel_registerName("setStorageMode:"), MTLStorageModePrivate);
        MsgSend_Void_ULong(desc, sel_registerName("setUsage:"), usage);
        return MsgSend_IntPtr_IntPtr(_mtlDevice, sel_registerName("newTextureWithDescriptor:"), desc);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RecreateMetalOffscreenTargets()
    {
        IntPtr pool = objc_autoreleasePoolPush();
        try
        {
            WaitAllMetalSlotsMacOS();
            RecreateMetalOffscreenTargetsMacOS();
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RecreateMetalOffscreenTargetsMacOS()
    {
        if (_mtlDepthTex != IntPtr.Zero) { objc_release(_mtlDepthTex); _mtlDepthTex = IntPtr.Zero; }
        if (_mtlSceneColorTex != IntPtr.Zero) { objc_release(_mtlSceneColorTex); _mtlSceneColorTex = IntPtr.Zero; }
        if (_mtlHeatMaskTex != IntPtr.Zero) { objc_release(_mtlHeatMaskTex); _mtlHeatMaskTex = IntPtr.Zero; }

        int w = Math.Max(1, _width);
        int h = Math.Max(1, _height);
        _mtlDepthTex = CreatePrivateTexture2D(MTLPixelFormatDepth32Float, w, h, MTLTextureUsageRenderTarget);
        _mtlSceneColorTex = CreatePrivateTexture2D(MTLPixelFormatRGBA8Unorm, w, h, MTLTextureUsageRenderTarget | MTLTextureUsageShaderRead);
        _mtlHeatMaskTex = CreatePrivateTexture2D(MTLPixelFormatRGBA8Unorm, w, h, MTLTextureUsageRenderTarget | MTLTextureUsageShaderRead);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void UploadMetalMegaBuffersIfDirtyMacOS()
    {
        if (!_geometryDirty || _cpuVertices.Count == 0 || _cpuIndices.Count == 0) return;
        _geometryDirty = false;
        WaitAllMetalSlotsMacOS();

        if (_mtlVertexBuffer != IntPtr.Zero) { objc_release(_mtlVertexBuffer); _mtlVertexBuffer = IntPtr.Zero; }
        if (_mtlIndexBuffer != IntPtr.Zero) { objc_release(_mtlIndexBuffer); _mtlIndexBuffer = IntPtr.Zero; }

        nuint vBytes = checked((nuint)(_cpuVertices.Count * sizeof(Vertex3D)));
        nuint iBytes = checked((nuint)(_cpuIndices.Count * sizeof(uint)));
        IntPtr newBufSel = sel_registerName("newBufferWithLength:options:");
        IntPtr contentsSel = sel_registerName("contents");

        _mtlVertexBuffer = MsgSend_NewBuffer(_mtlDevice, newBufSel, vBytes, MTLResourceStorageModeShared);
        void* vDst = (void*)MsgSend_IntPtr(_mtlVertexBuffer, contentsSel);
        fixed (Vertex3D* vSrc = CollectionsMarshal.AsSpan(_cpuVertices))
            Buffer.MemoryCopy(vSrc, vDst, vBytes, vBytes);

        _mtlIndexBuffer = MsgSend_NewBuffer(_mtlDevice, newBufSel, iBytes, MTLResourceStorageModeShared);
        void* iDst = (void*)MsgSend_IntPtr(_mtlIndexBuffer, contentsSel);
        fixed (uint* iSrc = CollectionsMarshal.AsSpan(_cpuIndices))
            Buffer.MemoryCopy(iSrc, iDst, iBytes, iBytes);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RenderAndPresentMetal(in SwapchainNativeTarget target, string? screenshotPath)
    {
        IntPtr pool = objc_autoreleasePoolPush();
        try
        {
            UploadMetalMegaBuffersIfDirtyMacOS();

            int slot = _mtlFrameSlot;
            WaitMetalSlotMacOS(slot);

            // Stage per-frame instance and VFX buffers in zero-copy UMA shared memory.
            ShadowLightConstants shConst = _shadowPush;
            bool hasCityDraws = _frameInstanceCount > 0 && _frameDraws.Count > 0 && _mtlVertexBuffer != IntPtr.Zero;
            if (hasCityDraws)
            {
                nuint copyBytes = checked((nuint)sizeof(MeshInstance3D) * (nuint)_frameInstanceCount);
                Buffer.MemoryCopy(_frameInstances, (void*)_mtlInstanceMapped[slot], copyBytes, copyBytes);
            }

            if (_frameFlameCount > 0 || _frameHeatCount > 0)
            {
                VfxParticle3D* dst = (VfxParticle3D*)_mtlVfxMapped[slot];
                if (_frameFlameCount > 0)
                    Buffer.MemoryCopy(_frameFlames, dst, (nuint)(_frameFlameCount * sizeof(VfxParticle3D)), (nuint)(_frameFlameCount * sizeof(VfxParticle3D)));
                if (_frameHeatCount > 0)
                    Buffer.MemoryCopy(_frameHeat, dst + _maxVfxParticles, (nuint)(_frameHeatCount * sizeof(VfxParticle3D)), (nuint)(_frameHeatCount * sizeof(VfxParticle3D)));
            }

            IntPtr cmdBuf = MsgSend_IntPtr(_mtlQueue, sel_registerName("commandBuffer"));
            IntPtr rpdCls = objc_getClass("MTLRenderPassDescriptor");
            IntPtr rpdSel = sel_registerName("renderPassDescriptor");
            IntPtr colorAttSel = sel_registerName("colorAttachments");
            IntPtr objAtIdx = sel_registerName("objectAtIndexedSubscript:");
            IntPtr depthAttSel = sel_registerName("depthAttachment");
            IntPtr setTex = sel_registerName("setTexture:");
            IntPtr setLoad = sel_registerName("setLoadAction:");
            IntPtr setStore = sel_registerName("setStoreAction:");
            IntPtr setClearColor = sel_registerName("setClearColor:");
            IntPtr setClearDepth = sel_registerName("setClearDepth:");

            IntPtr renderEncSel = sel_registerName("renderCommandEncoderWithDescriptor:");
            IntPtr endEncSel = sel_registerName("endEncoding");
            IntPtr setPsoSel = sel_registerName("setRenderPipelineState:");
            IntPtr setDsSel = sel_registerName("setDepthStencilState:");
            IntPtr setCullSel = sel_registerName("setCullMode:");
            IntPtr setVpSel = sel_registerName("setViewport:");
            IntPtr setVtxBufSel = sel_registerName("setVertexBuffer:offset:atIndex:");
            IntPtr setVtxBytesSel = sel_registerName("setVertexBytes:length:atIndex:");
            IntPtr setFragBytesSel = sel_registerName("setFragmentBytes:length:atIndex:");
            IntPtr setFragTexSel = sel_registerName("setFragmentTexture:atIndex:");
            IntPtr drawIdxSel = sel_registerName("drawIndexedPrimitives:indexCount:indexType:indexBuffer:indexBufferOffset:instanceCount:baseVertex:baseInstance:");
            IntPtr drawPrimSel = sel_registerName("drawPrimitives:vertexStart:vertexCount:instanceCount:");

            // --- PASS 0: 2048x2048 Directional Shadow Map ---
            if (hasCityDraws && _shadowPush.ShadowParams.W > 0.5f)
            {
                IntPtr shRpd = MsgSend_IntPtr(rpdCls, rpdSel);
                IntPtr shDepth = MsgSend_IntPtr(shRpd, depthAttSel);
                MsgSend_Void_IntPtr(shDepth, setTex, _mtlShadowTex);
                MsgSend_Void_ULong(shDepth, setLoad, MTLLoadActionClear);
                MsgSend_Void_ULong(shDepth, setStore, MTLStoreActionStore);
                MsgSend_Void_Double(shDepth, setClearDepth, 1.0);

                IntPtr enc = MsgSend_IntPtr_IntPtr(cmdBuf, renderEncSel, shRpd);
                MsgSend_Void_Viewport(enc, setVpSel, new MtlViewport { Width = ShadowMapSize, Height = ShadowMapSize, ZNear = 0.0, ZFar = 1.0 });
                MsgSend_Void_ULong(enc, setCullSel, 0);
                MsgSend_Void_DepthBias(enc, sel_registerName("setDepthBias:slopeScale:clamp:"), 80f, 1.6f, 0f);
                MsgSend_Void_IntPtr(enc, setPsoSel, _mtlShadowPso);
                MsgSend_Void_IntPtr(enc, setDsSel, _mtlDepthReadWrite);
                MsgSend_SetBuffer(enc, setVtxBufSel, _mtlVertexBuffer, 0, 0);
                MsgSend_SetBuffer(enc, setVtxBufSel, _mtlInstanceBuffers[slot], 0, 2);

                CityDrawPushConstants spush = _framePush;
                spush.ViewProj = _shadowPush.LightViewProj;
                for (int i = 0; i < _frameDraws.Count; i++)
                {
                    DrawBucket d = _frameDraws[i];
                    if ((d.ArchetypeId & 6) != 0) continue; // ocean & sky dome do not cast shadows
                    MeshRange r = _meshes[d.MeshId];
                    spush.BaseInstance = d.StartInstance;
                    spush.Flags = d.ArchetypeId;
                    MsgSend_SetBytes(enc, setVtxBytesSel, &spush, (nuint)sizeof(CityDrawPushConstants), 1);
                    MsgSend_DrawIndexedInstBaseVtx(enc, drawIdxSel, MTLPrimitiveTypeTriangle, (nuint)r.IndexCount, MTLIndexTypeUInt32, _mtlIndexBuffer, (nuint)(r.IndexOffset * sizeof(uint)), d.InstanceCount, r.VertexOffset, 0);
                }
                MsgSend_Void(enc, endEncSel);
            }

            MtlViewport vp = new() { Width = target.Width, Height = target.Height, ZNear = 0.0, ZFar = 1.0 };

            // --- PASS 1 + 2a: Opaque City/Sky/Ocean + Volumetric Flames -> SceneColor + D32F ---
            {
                IntPtr sRpd = MsgSend_IntPtr(rpdCls, rpdSel);
                IntPtr sCol = MsgSend_IntPtr_ULong(MsgSend_IntPtr(sRpd, colorAttSel), objAtIdx, 0);
                MsgSend_Void_IntPtr(sCol, setTex, _mtlSceneColorTex);
                MsgSend_Void_ULong(sCol, setLoad, MTLLoadActionClear);
                MsgSend_Void_ULong(sCol, setStore, MTLStoreActionStore);
                MsgSend_Void_ClearColor(sCol, setClearColor, new MtlClearColor
                {
                    Red = _clearColor.R / 255.0,
                    Green = _clearColor.G / 255.0,
                    Blue = _clearColor.B / 255.0,
                    Alpha = 1.0
                });

                IntPtr sDepth = MsgSend_IntPtr(sRpd, depthAttSel);
                MsgSend_Void_IntPtr(sDepth, setTex, _mtlDepthTex);
                MsgSend_Void_ULong(sDepth, setLoad, MTLLoadActionClear);
                MsgSend_Void_ULong(sDepth, setStore, _frameHeatCount > 0 ? MTLStoreActionStore : MTLStoreActionDontCare);
                MsgSend_Void_Double(sDepth, setClearDepth, 1.0);

                IntPtr enc = MsgSend_IntPtr_IntPtr(cmdBuf, renderEncSel, sRpd);
                MsgSend_Void_Viewport(enc, setVpSel, vp);
                MsgSend_Void_ULong(enc, setCullSel, 0);

                if (hasCityDraws)
                {
                    MsgSend_Void_IntPtr(enc, setPsoSel, _mtlCityPso);
                    MsgSend_Void_IntPtr(enc, setDsSel, _mtlDepthReadWrite);
                    MsgSend_SetBuffer(enc, setVtxBufSel, _mtlVertexBuffer, 0, 0);
                    MsgSend_SetBuffer(enc, setVtxBufSel, _mtlInstanceBuffers[slot], 0, 2);
                    MsgSend_SetBytes(enc, setFragBytesSel, &shConst, (nuint)sizeof(ShadowLightConstants), 1);
                    MsgSend_SetTexture(enc, setFragTexSel, _mtlShadowTex, 0);

                    CityDrawPushConstants push = _framePush;
                    for (int i = 0; i < _frameDraws.Count; i++)
                    {
                        DrawBucket d = _frameDraws[i];
                        MeshRange r = _meshes[d.MeshId];
                        push.BaseInstance = d.StartInstance;
                        push.Flags = d.ArchetypeId;
                        MsgSend_SetBytes(enc, setVtxBytesSel, &push, (nuint)sizeof(CityDrawPushConstants), 1);
                        MsgSend_SetBytes(enc, setFragBytesSel, &push, (nuint)sizeof(CityDrawPushConstants), 0);
                        MsgSend_DrawIndexedInstBaseVtx(enc, drawIdxSel, MTLPrimitiveTypeTriangle, (nuint)r.IndexCount, MTLIndexTypeUInt32, _mtlIndexBuffer, (nuint)(r.IndexOffset * sizeof(uint)), d.InstanceCount, r.VertexOffset, 0);
                    }
                }

                if (_frameFlameCount > 0)
                {
                    MsgSend_Void_IntPtr(enc, setPsoSel, _mtlFlamePso);
                    MsgSend_Void_IntPtr(enc, setDsSel, _mtlDepthReadOnly);
                    MsgSend_SetBuffer(enc, setVtxBufSel, _mtlVfxBuffers[slot], 0, 1);
                    VfxPushConstants vpC = _vfxPush;
                    vpC.BaseParticle = 0;
                    MsgSend_SetBytes(enc, setVtxBytesSel, &vpC, (nuint)sizeof(VfxPushConstants), 0);
                    MsgSend_SetBytes(enc, setFragBytesSel, &vpC, (nuint)sizeof(VfxPushConstants), 0);
                    MsgSend_DrawPrimitivesInst(enc, drawPrimSel, MTLPrimitiveTypeTriangle, 0, 6, (nuint)_frameFlameCount);
                }

                MsgSend_Void(enc, endEncSel);
            }

            // --- PASS 2b: Rising Heat-Convection Plumes -> HeatMask (cleared neutral 0.5, 0.5, 0, 0) ---
            {
                IntPtr hRpd = MsgSend_IntPtr(rpdCls, rpdSel);
                IntPtr hCol = MsgSend_IntPtr_ULong(MsgSend_IntPtr(hRpd, colorAttSel), objAtIdx, 0);
                MsgSend_Void_IntPtr(hCol, setTex, _mtlHeatMaskTex);
                MsgSend_Void_ULong(hCol, setLoad, MTLLoadActionClear);
                MsgSend_Void_ULong(hCol, setStore, MTLStoreActionStore);
                MsgSend_Void_ClearColor(hCol, setClearColor, new MtlClearColor { Red = 0.5, Green = 0.5, Blue = 0.0, Alpha = 0.0 });

                IntPtr hDepth = MsgSend_IntPtr(hRpd, depthAttSel);
                MsgSend_Void_IntPtr(hDepth, setTex, _mtlDepthTex);
                MsgSend_Void_ULong(hDepth, setLoad, MTLLoadActionLoad);
                MsgSend_Void_ULong(hDepth, setStore, MTLStoreActionDontCare);

                IntPtr enc = MsgSend_IntPtr_IntPtr(cmdBuf, renderEncSel, hRpd);
                if (_frameHeatCount > 0)
                {
                    MsgSend_Void_Viewport(enc, setVpSel, vp);
                    MsgSend_Void_ULong(enc, setCullSel, 0);
                    MsgSend_Void_IntPtr(enc, setPsoSel, _mtlHeatPso);
                    MsgSend_Void_IntPtr(enc, setDsSel, _mtlDepthReadOnly);
                    MsgSend_SetBuffer(enc, setVtxBufSel, _mtlVfxBuffers[slot], 0, 1);
                    VfxPushConstants vpH = _vfxPush;
                    vpH.BaseParticle = (uint)_maxVfxParticles;
                    MsgSend_SetBytes(enc, setVtxBytesSel, &vpH, (nuint)sizeof(VfxPushConstants), 0);
                    MsgSend_SetBytes(enc, setFragBytesSel, &vpH, (nuint)sizeof(VfxPushConstants), 0);
                    MsgSend_DrawPrimitivesInst(enc, drawPrimSel, MTLPrimitiveTypeTriangle, 0, 6, (nuint)_frameHeatCount);
                }
                MsgSend_Void(enc, endEncSel);
            }

            // --- PASS 3: Full-screen FXAA + Heat Refraction Composite -> Swapchain Drawable ---
            {
                IntPtr pRpd = MsgSend_IntPtr(rpdCls, rpdSel);
                IntPtr pCol = MsgSend_IntPtr_ULong(MsgSend_IntPtr(pRpd, colorAttSel), objAtIdx, 0);
                MsgSend_Void_IntPtr(pCol, setTex, target.ResourceHandle);
                MsgSend_Void_ULong(pCol, setLoad, MTLLoadActionClear);
                MsgSend_Void_ULong(pCol, setStore, MTLStoreActionStore);
                MsgSend_Void_ClearColor(pCol, setClearColor, new MtlClearColor { Red = 0.0, Green = 0.0, Blue = 0.0, Alpha = 1.0 });

                IntPtr enc = MsgSend_IntPtr_IntPtr(cmdBuf, renderEncSel, pRpd);
                MsgSend_Void_Viewport(enc, setVpSel, vp);
                MsgSend_Void_ULong(enc, setCullSel, 0);
                MsgSend_Void_IntPtr(enc, setPsoSel, _mtlPostPso);
                MsgSend_Void_IntPtr(enc, setDsSel, _mtlDepthDisabled);
                PostHeatPushConstants postC = _postPush;
                MsgSend_SetBytes(enc, setFragBytesSel, &postC, (nuint)sizeof(PostHeatPushConstants), 0);
                MsgSend_SetTexture(enc, setFragTexSel, _mtlSceneColorTex, 0);
                MsgSend_SetTexture(enc, setFragTexSel, _mtlHeatMaskTex, 1);
                MsgSend_DrawPrimitivesInst(enc, drawPrimSel, MTLPrimitiveTypeTriangle, 0, 3, 1);
                MsgSend_Void(enc, endEncSel);
            }

            // Optional screenshot readback into zero-copy shared MTLBuffer.
            IntPtr readbackBuf = IntPtr.Zero;
            nuint rbPitch = 0;
            if (!string.IsNullOrEmpty(screenshotPath))
            {
                nuint tightPitch = (nuint)target.Width * 4u;
                rbPitch = (tightPitch + 255u) & ~255u;
                nuint rbBytes = rbPitch * (nuint)target.Height;
                readbackBuf = MsgSend_NewBuffer(_mtlDevice, sel_registerName("newBufferWithLength:options:"), rbBytes, MTLResourceStorageModeShared);

                IntPtr blit = MsgSend_IntPtr(cmdBuf, sel_registerName("blitCommandEncoder"));
                MsgSend_CopyTexToBuf(
                    blit,
                    sel_registerName("copyFromTexture:sourceSlice:sourceLevel:sourceOrigin:sourceSize:toBuffer:destinationOffset:destinationBytesPerRow:destinationBytesPerImage:"),
                    target.ResourceHandle,
                    0,
                    0,
                    new MtlOrigin(),
                    new MtlSize { Width = (nuint)target.Width, Height = (nuint)target.Height, Depth = 1 },
                    readbackBuf,
                    0,
                    rbPitch,
                    rbBytes);
                MsgSend_Void(blit, endEncSel);
            }

            _mtlSlotCmdBufs[slot] = objc_retain(cmdBuf);
            MsgSend_Void(cmdBuf, sel_registerName("commit"));
            _mtlFrameSlot = (slot + 1) % MetalFrameCount;

            if (readbackBuf != IntPtr.Zero && !string.IsNullOrEmpty(screenshotPath))
            {
                MsgSend_Void(cmdBuf, sel_registerName("waitUntilCompleted"));
                byte* mapped = (byte*)MsgSend_IntPtr(readbackBuf, sel_registerName("contents"));
                byte[] rgba = new byte[target.Width * target.Height * 4];
                bool isBgra = _swapchain.PixelFormat == SwapchainPixelFormat.Bgra8Unorm;
                for (int y = 0; y < target.Height; y++)
                {
                    byte* srcRow = mapped + (nuint)y * rbPitch;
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
                objc_release(readbackBuf);
                WriteRgbaPng(screenshotPath, target.Width, target.Height, rgba);
            }
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WaitMetalSlotMacOS(int slot)
    {
        if (_mtlSlotCmdBufs.Length == 0) return;
        IntPtr cmdBuf = _mtlSlotCmdBufs[slot];
        if (cmdBuf == IntPtr.Zero) return;
        MsgSend_Void(cmdBuf, sel_registerName("waitUntilCompleted"));
        objc_release(cmdBuf);
        _mtlSlotCmdBufs[slot] = IntPtr.Zero;
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void WaitAllMetalSlotsMacOS()
    {
        for (int i = 0; i < _mtlSlotCmdBufs.Length; i++)
            WaitMetalSlotMacOS(i);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DisposeMetal()
    {
        IntPtr pool = objc_autoreleasePoolPush();
        try
        {
            WaitAllMetalSlotsMacOS();

            if (_mtlVertexBuffer != IntPtr.Zero) { objc_release(_mtlVertexBuffer); _mtlVertexBuffer = IntPtr.Zero; }
            if (_mtlIndexBuffer != IntPtr.Zero) { objc_release(_mtlIndexBuffer); _mtlIndexBuffer = IntPtr.Zero; }

            for (int i = 0; i < _mtlInstanceBuffers.Length; i++)
                if (_mtlInstanceBuffers[i] != IntPtr.Zero) { objc_release(_mtlInstanceBuffers[i]); _mtlInstanceBuffers[i] = IntPtr.Zero; }
            for (int i = 0; i < _mtlVfxBuffers.Length; i++)
                if (_mtlVfxBuffers[i] != IntPtr.Zero) { objc_release(_mtlVfxBuffers[i]); _mtlVfxBuffers[i] = IntPtr.Zero; }

            if (_mtlHeatMaskTex != IntPtr.Zero) { objc_release(_mtlHeatMaskTex); _mtlHeatMaskTex = IntPtr.Zero; }
            if (_mtlSceneColorTex != IntPtr.Zero) { objc_release(_mtlSceneColorTex); _mtlSceneColorTex = IntPtr.Zero; }
            if (_mtlDepthTex != IntPtr.Zero) { objc_release(_mtlDepthTex); _mtlDepthTex = IntPtr.Zero; }
            if (_mtlShadowTex != IntPtr.Zero) { objc_release(_mtlShadowTex); _mtlShadowTex = IntPtr.Zero; }

            if (_mtlDepthDisabled != IntPtr.Zero) { objc_release(_mtlDepthDisabled); _mtlDepthDisabled = IntPtr.Zero; }
            if (_mtlDepthReadOnly != IntPtr.Zero) { objc_release(_mtlDepthReadOnly); _mtlDepthReadOnly = IntPtr.Zero; }
            if (_mtlDepthReadWrite != IntPtr.Zero) { objc_release(_mtlDepthReadWrite); _mtlDepthReadWrite = IntPtr.Zero; }

            if (_mtlPostPso != IntPtr.Zero) { objc_release(_mtlPostPso); _mtlPostPso = IntPtr.Zero; }
            if (_mtlHeatPso != IntPtr.Zero) { objc_release(_mtlHeatPso); _mtlHeatPso = IntPtr.Zero; }
            if (_mtlFlamePso != IntPtr.Zero) { objc_release(_mtlFlamePso); _mtlFlamePso = IntPtr.Zero; }
            if (_mtlCityPso != IntPtr.Zero) { objc_release(_mtlCityPso); _mtlCityPso = IntPtr.Zero; }
            if (_mtlShadowPso != IntPtr.Zero) { objc_release(_mtlShadowPso); _mtlShadowPso = IntPtr.Zero; }

            if (_mtlLibrary != IntPtr.Zero) { objc_release(_mtlLibrary); _mtlLibrary = IntPtr.Zero; }
            _mtlQueue = IntPtr.Zero;
            _mtlDevice = IntPtr.Zero;
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }
}
