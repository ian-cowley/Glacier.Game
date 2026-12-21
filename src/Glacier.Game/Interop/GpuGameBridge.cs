namespace Glacier.Game.Interop;

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Glacier.Game.Kernels;
using Glacier.Game.Physics;
using Glacier.Gpu.Common;
using Glacier.Gpu.Drivers;
using Glacier.Gpu.Engines;
using Glacier.Gpu.Factory;

public enum GpuComputeTarget
{
    Auto = 0,
    CpuSimd = 1,
    Cuda = 2,
    Hip = 3,
    Vulkan = 4,
    Metal = 5
}

/// <summary>
/// Real multi-backend compute bridge over <c>Glacier.Gpu</c> (NVIDIA CUDA SASS/PTX, AMD ROCm/HIP COv5 HSACO,
/// Apple Silicon Metal 3/4 MSL, and Vulkan 1.2 SPIR-V) with explicit <see cref="GpuComputeTarget"/> enforcement and honest hardware reporting.
/// </summary>
public sealed unsafe class GpuGameBridge : IDisposable
{
    private readonly GpuComputeTarget _requestedTarget;
    private readonly GpuComputeTarget _activeTarget;
    private readonly bool _isGpuAccelerated;
    private readonly string _backendName;

    // CUDA state
    private IntPtr _cudaModule;
    private IntPtr _fnCudaSim;
    private IntPtr _fnCudaSimBounded;
    private IntPtr _fnCudaPackObs;
    private IntPtr _fnCudaApplyAct;

    // HIP state
    private AmdRdnaEngine? _hipEngine;
    private IntPtr _hipModule;
    private IntPtr _fnHipSim;
    private IntPtr _fnHipSimBounded;
    private IntPtr _fnHipPackObs;
    private IntPtr _fnHipApplyAct;

    // Vulkan state
    private VulkanEngine? _vkEngine;
    private VulkanComputePipeline? _vkPipeline;

    // Metal state (macOS Apple Silicon UMA)
    private MetalGameBackend? _metalBackend;

    private bool _disposed;

    public bool IsGpuAccelerated => _isGpuAccelerated;
    public GpuComputeTarget ActiveTarget => _activeTarget;
    public string BackendName => _backendName;

    public GpuGameBridge(GpuComputeTarget target = GpuComputeTarget.Auto, int deviceOrdinal = 0)
    {
        _requestedTarget = target;

        switch (target)
        {
            case GpuComputeTarget.CpuSimd:
                _activeTarget = GpuComputeTarget.CpuSimd;
                _isGpuAccelerated = false;
                _backendName = "CPU SIMD Vectorization (AVX-512 / AVX2 / AdvSimd)";
                break;

            case GpuComputeTarget.Cuda:
                InitializeCuda(deviceOrdinal);
                _activeTarget = GpuComputeTarget.Cuda;
                _isGpuAccelerated = true;
                _backendName = $"NVIDIA CUDA ({CuDriver.GetDeviceName(deviceOrdinal)})";
                break;

            case GpuComputeTarget.Hip:
                InitializeHip(deviceOrdinal);
                _activeTarget = GpuComputeTarget.Hip;
                _isGpuAccelerated = true;
                _backendName = $"AMD ROCm/HIP ({_hipEngine!.DeviceInfo.DeviceName})";
                break;

            case GpuComputeTarget.Vulkan:
                InitializeVulkan(deviceOrdinal);
                _activeTarget = GpuComputeTarget.Vulkan;
                _isGpuAccelerated = true;
                _backendName = $"Vulkan Compute ({_vkEngine!.DeviceInfo.DeviceName})";
                break;

            case GpuComputeTarget.Metal:
                InitializeMetal(deviceOrdinal);
                _activeTarget = GpuComputeTarget.Metal;
                _isGpuAccelerated = true;
                _backendName = $"Apple Metal ({_metalBackend!.DeviceName})";
                break;

            case GpuComputeTarget.Auto:
            default:
                if (TryInitAuto(deviceOrdinal, out GpuComputeTarget resolved, out string name))
                {
                    _activeTarget = resolved;
                    _isGpuAccelerated = resolved != GpuComputeTarget.CpuSimd;
                    _backendName = name;
                }
                else
                {
                    _activeTarget = GpuComputeTarget.CpuSimd;
                    _isGpuAccelerated = false;
                    _backendName = "CPU SIMD Vectorization (AVX-512 / AVX2 / AdvSimd)";
                }
                break;
        }
    }

    private bool TryInitAuto(int deviceOrdinal, out GpuComputeTarget resolved, out string name)
    {
        if (GpuEngineFactory.HasNvidiaGpu)
        {
            try
            {
                InitializeCuda(deviceOrdinal);
                resolved = GpuComputeTarget.Cuda;
                name = $"NVIDIA CUDA ({CuDriver.GetDeviceName(deviceOrdinal)})";
                return true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[GpuGameBridge] CUDA unavailable under Auto: {ex.Message}");
            }
        }

        if (HipDriver.IsAvailable())
        {
            try
            {
                InitializeHip(deviceOrdinal);
                resolved = GpuComputeTarget.Hip;
                name = $"AMD ROCm/HIP ({_hipEngine!.DeviceInfo.DeviceName})";
                return true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[GpuGameBridge] HIP unavailable under Auto: {ex.Message}");
            }
        }

        if (OperatingSystem.IsMacOS() && MetalGameBackend.IsAvailable())
        {
            try
            {
                InitializeMetal(deviceOrdinal);
                resolved = GpuComputeTarget.Metal;
                name = $"Apple Metal ({_metalBackend!.DeviceName})";
                return true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[GpuGameBridge] Metal unavailable under Auto: {ex.Message}");
            }
        }

        if (GpuEngineFactory.HasVulkan)
        {
            try
            {
                InitializeVulkan(deviceOrdinal);
                resolved = GpuComputeTarget.Vulkan;
                name = $"Vulkan Compute ({_vkEngine!.DeviceInfo.DeviceName})";
                return true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[GpuGameBridge] Vulkan unavailable under Auto: {ex.Message}");
            }
        }

        resolved = GpuComputeTarget.CpuSimd;
        name = "CPU SIMD Vectorization (AVX-512 / AVX2 / AdvSimd)";
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeCuda(int deviceOrdinal)
    {
        if (!CuDriver.IsAvailable())
            throw new PlatformNotSupportedException("NVIDIA CUDA driver is unavailable on this system.");

        GpuBuffer<float>.EnsureCudaContext();
        byte[] ptx = EmbeddedShaders.LoadResource("glacier_game_kernels.ptx");
        CuDriver.Check(CuDriver.ModuleLoadData(out _cudaModule, ptx), "cuModuleLoadData(glacier_game_kernels.ptx)");
        CuDriver.Check(CuDriver.ModuleGetFunction(out _fnCudaSim, _cudaModule, "simulate_particles_2d"), "cuModuleGetFunction(simulate_particles_2d)");
        CuDriver.Check(CuDriver.ModuleGetFunction(out _fnCudaSimBounded, _cudaModule, "simulate_particles_bounded_2d"), "cuModuleGetFunction(simulate_particles_bounded_2d)");
        CuDriver.Check(CuDriver.ModuleGetFunction(out _fnCudaPackObs, _cudaModule, "pack_observations_2d"), "cuModuleGetFunction(pack_observations_2d)");
        CuDriver.Check(CuDriver.ModuleGetFunction(out _fnCudaApplyAct, _cudaModule, "apply_actions_2d"), "cuModuleGetFunction(apply_actions_2d)");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeHip(int deviceOrdinal)
    {
        _hipEngine = new AmdRdnaEngine(deviceOrdinal);
        _hipEngine.Initialize();
        byte[] hsaco = EmbeddedShaders.LoadResource("glacier_game_kernels.hsaco");
        _hipModule = _hipEngine.LoadModule(hsaco);
        _fnHipSim = _hipEngine.GetFunction(_hipModule, "simulate_particles_2d");
        _fnHipSimBounded = _hipEngine.GetFunction(_hipModule, "simulate_particles_bounded_2d");
        _fnHipPackObs = _hipEngine.GetFunction(_hipModule, "pack_observations_2d");
        _fnHipApplyAct = _hipEngine.GetFunction(_hipModule, "apply_actions_2d");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeVulkan(int deviceOrdinal)
    {
        _vkEngine = new VulkanEngine(deviceOrdinal);
        _vkEngine.Initialize();
        byte[] spv = EmbeddedShaders.LoadResource("physics_step.spv");
        _vkPipeline = _vkEngine.CreateComputePipeline(spv, storageBufferCount: 2, pushConstantBytes: 16, entryPoint: "main");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeMetal(int deviceOrdinal)
    {
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal backend is only supported on macOS.");

        _metalBackend = new MetalGameBackend(deviceOrdinal);
    }

    /// <summary>
    /// Simulates particles on the active compute backend (GPU VRAM/UMA or CPU SIMD).
    /// </summary>
    public void SimulateParticles(
        Span<Position2D> positions,
        Span<Velocity2D> velocities,
        float dt,
        float damping = 1.0f,
        float gravityY = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (positions.Length != velocities.Length)
            throw new ArgumentException("positions and velocities must have matching lengths.", nameof(velocities));

        int count = positions.Length;
        if (count == 0) return;

        switch (_activeTarget)
        {
            case GpuComputeTarget.Cuda:
                SimulateParticlesCuda(positions, velocities, dt, damping, gravityY);
                break;

            case GpuComputeTarget.Hip:
                SimulateParticlesHip(positions, velocities, dt, damping, gravityY);
                break;

            case GpuComputeTarget.Vulkan:
                SimulateParticlesVulkan(positions, velocities, dt, damping, gravityY);
                break;

            case GpuComputeTarget.Metal:
                SimulateParticlesMetal(positions, velocities, dt, damping, gravityY);
                break;

            default:
                if (gravityY != 0f) PhysicsKernels.ApplyGravityY(velocities, gravityY, dt);
                PhysicsKernels.IntegrateEuler(positions, velocities, dt);
                if (damping < 1.0f) PhysicsKernels.ApplyDamping(velocities, 1.0f - damping, dt);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SimulateParticlesCuda(Span<Position2D> positions, Span<Velocity2D> velocities, float dt, float damping, float gravityY)
    {
        int count = positions.Length;
        int floatCount = checked(count * 2);
        using var devPos = GpuBuffer<float>.AllocateCuda(floatCount);
        using var devVel = GpuBuffer<float>.AllocateCuda(floatCount);

        devPos.CopyFromHost(MemoryMarshal.Cast<Position2D, float>(positions));
        devVel.CopyFromHost(MemoryMarshal.Cast<Velocity2D, float>(velocities));

        SimulateParticlesCudaResident(devPos.DevicePointer, devVel.DevicePointer, count, dt, damping, gravityY);

        devPos.CopyToHost(MemoryMarshal.Cast<Position2D, float>(positions));
        devVel.CopyToHost(MemoryMarshal.Cast<Velocity2D, float>(velocities));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void SimulateParticlesCudaResident(IntPtr posPtr, IntPtr velPtr, int count, float dt, float damping, float gravityY)
    {
        GpuBuffer<float>.EnsureCudaContext();
        float dampFactor = Math.Clamp(1.0f - ((1.0f - damping) * dt), 0.0f, 1.0f);
        uint block = 256;
        uint grid = (uint)((count + block - 1) / block);

        IntPtr pPos = posPtr;
        IntPtr pVel = velPtr;
        int c = count;
        float d = dt;
        float df = dampFactor;
        float gy = gravityY;

        void** args = stackalloc void*[6];
        args[0] = &pPos;
        args[1] = &pVel;
        args[2] = &c;
        args[3] = &d;
        args[4] = &df;
        args[5] = &gy;

        CuDriver.Check(CuDriver.LaunchKernel(_fnCudaSim, grid, 1, 1, block, 1, 1, 0, IntPtr.Zero, (IntPtr)args, IntPtr.Zero), "cuLaunchKernel(simulate_particles_2d)");
        CuDriver.Check(CuDriver.CtxSynchronize(), "cuCtxSynchronize");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void PackObservationsCuda(IntPtr posPtr, IntPtr velPtr, IntPtr obsPtr, int count)
    {
        GpuBuffer<float>.EnsureCudaContext();
        uint block = 256;
        uint grid = (uint)((count + block - 1) / block);
        IntPtr pPos = posPtr, pVel = velPtr, pObs = obsPtr;
        int c = count;
        void** args = stackalloc void*[4];
        args[0] = &pPos;
        args[1] = &pVel;
        args[2] = &pObs;
        args[3] = &c;
        CuDriver.Check(CuDriver.LaunchKernel(_fnCudaPackObs, grid, 1, 1, block, 1, 1, 0, IntPtr.Zero, (IntPtr)args, IntPtr.Zero), "cuLaunchKernel(pack_observations_2d)");
        CuDriver.Check(CuDriver.CtxSynchronize(), "cuCtxSynchronize");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal void ApplyActionsCuda(IntPtr actionsPtr, IntPtr velPtr, int count)
    {
        GpuBuffer<float>.EnsureCudaContext();
        uint block = 256;
        uint grid = (uint)((count + block - 1) / block);
        IntPtr pAct = actionsPtr, pVel = velPtr;
        int c = count;
        void** args = stackalloc void*[3];
        args[0] = &pAct;
        args[1] = &pVel;
        args[2] = &c;
        CuDriver.Check(CuDriver.LaunchKernel(_fnCudaApplyAct, grid, 1, 1, block, 1, 1, 0, IntPtr.Zero, (IntPtr)args, IntPtr.Zero), "cuLaunchKernel(apply_actions_2d)");
        CuDriver.Check(CuDriver.CtxSynchronize(), "cuCtxSynchronize");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SimulateParticlesHip(Span<Position2D> positions, Span<Velocity2D> velocities, float dt, float damping, float gravityY)
    {
        int count = positions.Length;
        int floatCount = checked(count * 2);
        using var umPos = _hipEngine!.AllocateZeroCopy<float>(floatCount);
        using var umVel = _hipEngine!.AllocateZeroCopy<float>(floatCount);

        MemoryMarshal.Cast<Position2D, float>(positions).CopyTo(umPos.Span);
        MemoryMarshal.Cast<Velocity2D, float>(velocities).CopyTo(umVel.Span);

        float dampFactor = Math.Clamp(1.0f - ((1.0f - damping) * dt), 0.0f, 1.0f);
        uint block = (uint)Math.Max(64, _hipEngine.DeviceInfo.WarpSize * 4);
        uint grid = (uint)((count + block - 1) / block);

        IntPtr pPos = umPos.DevicePointer;
        IntPtr pVel = umVel.DevicePointer;
        int c = count;
        float d = dt;
        float df = dampFactor;
        float gy = gravityY;

        Span<IntPtr> kParams = stackalloc IntPtr[6];
        kParams[0] = (IntPtr)(&pPos);
        kParams[1] = (IntPtr)(&pVel);
        kParams[2] = (IntPtr)(&c);
        kParams[3] = (IntPtr)(&d);
        kParams[4] = (IntPtr)(&df);
        kParams[5] = (IntPtr)(&gy);

        _hipEngine.LaunchKernel(_fnHipSim, grid, 1, 1, block, 1, 1, 0, IntPtr.Zero, kParams);
        HipDriver.Check(HipDriver.DeviceSynchronize(), "hipDeviceSynchronize");

        umPos.Span.CopyTo(MemoryMarshal.Cast<Position2D, float>(positions));
        umVel.Span.CopyTo(MemoryMarshal.Cast<Velocity2D, float>(velocities));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SimulateParticlesVulkan(Span<Position2D> positions, Span<Velocity2D> velocities, float dt, float damping, float gravityY)
    {
        int count = positions.Length;
        using var bufPos = _vkEngine!.AllocateDeviceBuffer(MemoryMarshal.Cast<Position2D, float>(positions));
        using var bufVel = _vkEngine!.AllocateDeviceBuffer(MemoryMarshal.Cast<Velocity2D, float>(velocities));

        float dampFactor = Math.Clamp(1.0f - ((1.0f - damping) * dt), 0.0f, 1.0f);
        var push = new VulkanSimPush { Count = (uint)count, Dt = dt, DampFactor = dampFactor, GravityY = gravityY };
        uint groups = (uint)((count + 63) / 64);

        VulkanDeviceBuffer[] bufs = [bufPos, bufVel];
        _vkEngine.DispatchCompute(_vkPipeline!, bufs, groups, 1, 1, new ReadOnlySpan<byte>(&push, 16));

        bufPos.Download(MemoryMarshal.Cast<Position2D, float>(positions));
        bufVel.Download(MemoryMarshal.Cast<Velocity2D, float>(velocities));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SimulateParticlesMetal(Span<Position2D> positions, Span<Velocity2D> velocities, float dt, float damping, float gravityY)
    {
        _metalBackend!.SimulateParticles(positions, velocities, dt, damping, gravityY);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VulkanSimPush
    {
        public uint Count;
        public float Dt;
        public float DampFactor;
        public float GravityY;
    }

    /// <summary>
    /// Steps a device-resident particle pair directly in VRAM with zero host copies.
    /// </summary>
    public void SimulateParticlesResident(GpuBuffer<float> devPositions, GpuBuffer<float> devVelocities, int particleCount, float dt, float damping = 1.0f, float gravityY = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(devPositions);
        ArgumentNullException.ThrowIfNull(devVelocities);
        if (particleCount <= 0) return;
        long requiredFloats = particleCount * 2L;
        if (devPositions.ElementCount < requiredFloats)
            throw new ArgumentException($"devPositions length {devPositions.ElementCount} is smaller than required {requiredFloats}.", nameof(devPositions));
        if (devVelocities.ElementCount < requiredFloats)
            throw new ArgumentException($"devVelocities length {devVelocities.ElementCount} is smaller than required {requiredFloats}.", nameof(devVelocities));

        if (_activeTarget == GpuComputeTarget.Cuda && devPositions.DeviceType == GpuDeviceType.NvidiaDiscrete)
        {
            SimulateParticlesCudaResident(devPositions.DevicePointer, devVelocities.DevicePointer, particleCount, dt, damping, gravityY);
            return;
        }

        if (_activeTarget == GpuComputeTarget.Hip && devPositions.DevicePointer != IntPtr.Zero)
        {
            float dampFactor = Math.Clamp(1.0f - ((1.0f - damping) * dt), 0.0f, 1.0f);
            uint block = (uint)Math.Max(64, _hipEngine!.DeviceInfo.WarpSize * 4);
            uint grid = (uint)((particleCount + block - 1) / block);
            IntPtr pPos = devPositions.DevicePointer;
            IntPtr pVel = devVelocities.DevicePointer;
            int c = particleCount;
            float d = dt, df = dampFactor, gy = gravityY;
            Span<IntPtr> kParams = [(IntPtr)(&pPos), (IntPtr)(&pVel), (IntPtr)(&c), (IntPtr)(&d), (IntPtr)(&df), (IntPtr)(&gy)];
            _hipEngine.LaunchKernel(_fnHipSim, grid, 1, 1, block, 1, 1, 0, IntPtr.Zero, kParams);
            HipDriver.Check(HipDriver.DeviceSynchronize(), "hipDeviceSynchronize");
            return;
        }

        throw new NotSupportedException($"Device-resident particle step requires active CUDA or HIP backend matching buffer device type (active={_activeTarget}, buffer={devPositions.DeviceType}).");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_cudaModule != IntPtr.Zero && CuDriver.IsAvailable())
        {
            try
            {
                GpuBuffer<float>.EnsureCudaContext();
                CuDriver.ModuleUnload(_cudaModule);
            }
            catch { }
            _cudaModule = IntPtr.Zero;
        }

        if (_hipEngine != null)
        {
            if (_hipModule != IntPtr.Zero)
            {
                try { _hipEngine.UnloadModule(_hipModule); } catch { }
                _hipModule = IntPtr.Zero;
            }
            _hipEngine.Dispose();
            _hipEngine = null;
        }

        _vkPipeline?.Dispose();
        _vkPipeline = null;
        _vkEngine?.Dispose();
        _vkEngine = null;

        _metalBackend?.Dispose();
        _metalBackend = null;
    }
}
