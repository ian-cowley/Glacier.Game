namespace Glacier.Game.Interop;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Glacier.Game.Physics;
using Glacier.Gpu.Drivers;

/// <summary>
/// Bare-metal Apple Silicon Metal 3/4 compute backend for <c>Glacier.Game</c> particle physics and RL tensor kernels.
/// Uses <see cref="MetalDriver.NativeRuntime"/> (<see cref="IMetalRuntime"/>) with zero-copy
/// <c>MTLResourceStorageModeShared</c> Unified Memory buffers and runtime-compiled Metal Shading Language (MSL).
/// </summary>
public sealed unsafe class MetalGameBackend : IDisposable
{
    /// <summary>
    /// Complete MSL port of all compute kernels in <c>src/Glacier.Game/Kernels/glacier_game_kernels.cu</c>.
    /// Strictly FP32/integer with matching 1D vector rank on grid attributes.
    /// </summary>
    public const string MslKernelSource = """
        #include <metal_stdlib>
        using namespace metal;

        struct SimParams {
            int count;
            float dt;
            float dampFactor;
            float gravityY;
        };

        struct BoundedSimParams {
            int count;
            float dt;
            float dampFactor;
            float gravityY;
            float minX;
            float maxX;
            float minY;
            float maxY;
            float restitution;
        };

        // Interleaved Position2D (x, y) and Velocity2D (vx, vy) Euler + damping step
        kernel void simulate_particles_2d(
            device float* pos [[buffer(0)]],
            device float* vel [[buffer(1)]],
            constant SimParams& params [[buffer(2)]],
            uint idx [[thread_position_in_grid]])
        {
            if (idx >= uint(params.count)) return;

            ulong o = ulong(idx) * 2ul;
            float vx = vel[o];
            float vy = vel[o + 1ul] + params.gravityY * params.dt;

            pos[o] += vx * params.dt;
            pos[o + 1ul] += vy * params.dt;

            vel[o] = vx * params.dampFactor;
            vel[o + 1ul] = vy * params.dampFactor;
        }

        // Bounded simulation step with boundary clamp and restitution bounce
        kernel void simulate_particles_bounded_2d(
            device float* pos [[buffer(0)]],
            device float* vel [[buffer(1)]],
            constant BoundedSimParams& params [[buffer(2)]],
            uint idx [[thread_position_in_grid]])
        {
            if (idx >= uint(params.count)) return;

            ulong o = ulong(idx) * 2ul;
            float vx = vel[o];
            float vy = vel[o + 1ul] + params.gravityY * params.dt;
            float px = pos[o] + vx * params.dt;
            float py = pos[o + 1ul] + vy * params.dt;

            if (px < params.minX) { px = params.minX; vx = -vx * params.restitution; }
            else if (px > params.maxX) { px = params.maxX; vx = -vx * params.restitution; }

            if (py < params.minY) { py = params.minY; vy = -vy * params.restitution; }
            else if (py > params.maxY) { py = params.maxY; vy = -vy * params.restitution; }

            pos[o] = px;
            pos[o + 1ul] = py;
            vel[o] = vx * params.dampFactor;
            vel[o + 1ul] = vy * params.dampFactor;
        }

        // Pack [N, 4] RL observation tensor [x, y, vx, vy] directly in UMA
        kernel void pack_observations_2d(
            device const float* pos [[buffer(0)]],
            device const float* vel [[buffer(1)]],
            device float* obsOut [[buffer(2)]],
            constant int& count [[buffer(3)]],
            uint idx [[thread_position_in_grid]])
        {
            if (idx >= uint(count)) return;

            ulong o2 = ulong(idx) * 2ul;
            ulong o4 = ulong(idx) * 4ul;
            obsOut[o4 + 0ul] = pos[o2 + 0ul];
            obsOut[o4 + 1ul] = pos[o2 + 1ul];
            obsOut[o4 + 2ul] = vel[o2 + 0ul];
            obsOut[o4 + 3ul] = vel[o2 + 1ul];
        }

        // Scatter [N, 2] RL action tensor [vx, vy] directly to UMA velocity buffer
        kernel void apply_actions_2d(
            device const float* actionsIn [[buffer(0)]],
            device float* vel [[buffer(1)]],
            constant int& count [[buffer(2)]],
            uint idx [[thread_position_in_grid]])
        {
            if (idx >= uint(count)) return;

            ulong o2 = ulong(idx) * 2ul;
            vel[o2 + 0ul] = actionsIn[o2 + 0ul];
            vel[o2 + 1ul] = actionsIn[o2 + 1ul];
        }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private struct SimParams
    {
        public int Count;
        public float Dt;
        public float DampFactor;
        public float GravityY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BoundedSimParams
    {
        public int Count;
        public float Dt;
        public float DampFactor;
        public float GravityY;
        public float MinX;
        public float MaxX;
        public float MinY;
        public float MaxY;
        public float Restitution;
    }

    private IMetalRuntime? _runtime;
    private IntPtr _device;
    private IntPtr _commandQueue;
    private IntPtr _library;
    private IntPtr _psoSim;
    private IntPtr _psoSimBounded;
    private IntPtr _psoPackObs;
    private IntPtr _psoApplyAct;

    private nuint _simTgWidth = 32;
    private nuint _simBoundedTgWidth = 32;
    private nuint _packObsTgWidth = 32;
    private nuint _applyActTgWidth = 32;

    private bool _disposed;

    public string DeviceName { get; private set; } = string.Empty;
    public bool HasUnifiedMemory { get; private set; }
    public MTLGPUFamily HighestSupportedFamily { get; private set; }
    public nuint ThreadExecutionWidth { get; private set; }
    public nuint MaxThreadsPerThreadgroup { get; private set; }

    /// <summary>
    /// Returns <see langword="true"/> only on macOS when the Apple Metal runtime is available.
    /// Safe to call on Windows and Linux without touching Apple frameworks.
    /// </summary>
    public static bool IsAvailable()
    {
        if (!OperatingSystem.IsMacOS())
            return false;

        return IsAvailableMacOS();
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAvailableMacOS() => MetalDriver.IsAvailable();

    public MetalGameBackend(int deviceOrdinal = 0)
    {
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal game backend is only supported on macOS.");

        if (deviceOrdinal < 0)
            throw new ArgumentOutOfRangeException(nameof(deviceOrdinal), "Device ordinal must be non-negative.");

        try
        {
            InitializeMacOS(deviceOrdinal);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void InitializeMacOS(int deviceOrdinal)
    {
        IMetalRuntime runtime = MetalDriver.NativeRuntime;
        if (!runtime.IsAvailable)
            throw new PlatformNotSupportedException("Apple Metal driver is unavailable on this system.");

        _runtime = runtime;
        _device = runtime.CreateDevice(deviceOrdinal);
        MetalDeviceProperties props = runtime.GetDeviceProperties(_device);
        DeviceName = props.Name;
        HasUnifiedMemory = props.HasUnifiedMemory;
        HighestSupportedFamily = props.HighestSupportedFamily;

        _commandQueue = runtime.CreateCommandQueue(_device);
        _library = runtime.CompileLibrary(_device, MslKernelSource, out string? compileErr);
        if (_library == IntPtr.Zero)
            throw new InvalidOperationException($"Failed to compile Glacier.Game MSL kernels: {compileErr ?? "unknown error"}");

        (_psoSim, nuint simExecW, nuint simMaxT) = CompilePipeline(runtime, "simulate_particles_2d");
        (_psoSimBounded, nuint bExecW, nuint bMaxT) = CompilePipeline(runtime, "simulate_particles_bounded_2d");
        (_psoPackObs, nuint pExecW, nuint pMaxT) = CompilePipeline(runtime, "pack_observations_2d");
        (_psoApplyAct, nuint aExecW, nuint aMaxT) = CompilePipeline(runtime, "apply_actions_2d");

        ThreadExecutionWidth = simExecW;
        MaxThreadsPerThreadgroup = simMaxT;

        _simTgWidth = ChooseThreadgroupWidth(simExecW, simMaxT);
        _simBoundedTgWidth = ChooseThreadgroupWidth(bExecW, bMaxT);
        _packObsTgWidth = ChooseThreadgroupWidth(pExecW, pMaxT);
        _applyActTgWidth = ChooseThreadgroupWidth(aExecW, aMaxT);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private (IntPtr Pipeline, nuint ExecutionWidth, nuint MaxThreads) CompilePipeline(IMetalRuntime runtime, string kernelName)
    {
        IntPtr fn = runtime.GetFunction(_library, kernelName);
        if (fn == IntPtr.Zero)
            throw new InvalidOperationException($"MSL kernel function '{kernelName}' not found in compiled library.");

        try
        {
            IntPtr pso = runtime.CreateComputePipelineState(_device, fn, out string? psoErr);
            if (pso == IntPtr.Zero)
                throw new InvalidOperationException($"Failed to create Metal compute pipeline for '{kernelName}': {psoErr ?? "unknown error"}");

            nuint execWidth = runtime.GetThreadExecutionWidth(pso);
            nuint maxThreads = runtime.GetMaxTotalThreadsPerThreadgroup(pso);
            return (pso, execWidth, maxThreads);
        }
        finally
        {
            runtime.ReleaseObject(fn);
        }
    }

    private static nuint ChooseThreadgroupWidth(nuint execWidth, nuint maxThreads)
    {
        nuint warp = execWidth > 0 ? execWidth : 32;
        nuint cap = maxThreads > 0 ? maxThreads : warp;
        nuint target = Math.Min((nuint)256, cap);
        nuint aligned = (target / warp) * warp;
        return aligned > 0 ? aligned : Math.Min(warp, cap);
    }

    /// <summary>
    /// Allocates a zero-copy <c>MTLResourceStorageModeShared</c> buffer owned by the caller.
    /// Release with <see cref="ReleaseBuffer(IntPtr)"/>.
    /// </summary>
    public IntPtr AllocateSharedBuffer(nuint byteLength)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal game backend is only supported on macOS.");
        return AllocateSharedBufferMacOS(Math.Max(byteLength, (nuint)16));
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private IntPtr AllocateSharedBufferMacOS(nuint byteLength) => _runtime!.CreateSharedBuffer(_device, byteLength);

    /// <summary>
    /// Returns the CPU/GPU shared virtual address (<c>MTLBuffer.contents</c>) of a shared buffer.
    /// </summary>
    public IntPtr GetBufferContents(IntPtr mtlBuffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal game backend is only supported on macOS.");
        return GetBufferContentsMacOS(mtlBuffer);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private IntPtr GetBufferContentsMacOS(IntPtr mtlBuffer) => _runtime!.GetBufferContents(mtlBuffer);

    /// <summary>
    /// Releases a Metal buffer previously allocated via <see cref="AllocateSharedBuffer(nuint)"/>.
    /// </summary>
    public void ReleaseBuffer(IntPtr mtlBuffer)
    {
        if (mtlBuffer == IntPtr.Zero || _runtime == null) return;
        if (!OperatingSystem.IsMacOS()) return;
        ReleaseObjectMacOS(mtlBuffer);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ReleaseObjectMacOS(IntPtr handle) => _runtime!.ReleaseObject(handle);

    /// <summary>
    /// Runs <c>simulate_particles_2d</c> via zero-copy UMA shared buffers using the engine's damping convention.
    /// </summary>
    public void SimulateParticles(Span<Position2D> positions, Span<Velocity2D> velocities, float dt, float damping = 1.0f, float gravityY = 0f)
    {
        if (positions.Length != velocities.Length)
            throw new ArgumentException("positions and velocities must have matching lengths.", nameof(velocities));

        float dampFactor = Math.Clamp(1.0f - ((1.0f - damping) * dt), 0.0f, 1.0f);
        SimulateParticlesRaw(
            MemoryMarshal.Cast<Position2D, float>(positions),
            MemoryMarshal.Cast<Velocity2D, float>(velocities),
            positions.Length,
            dt,
            dampFactor,
            gravityY);
    }

    /// <summary>
    /// Runs <c>simulate_particles_2d</c> directly with explicit <paramref name="dampFactor"/> matching <c>glacier_game_kernels.cu</c>.
    /// </summary>
    public void SimulateParticlesRaw(Span<float> posXy, Span<float> velXy, int count, float dt, float dampFactor, float gravityY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (count <= 0) return;
        int required = checked(count * 2);
        if (posXy.Length < required) throw new ArgumentException($"posXy length {posXy.Length} is smaller than {required}.", nameof(posXy));
        if (velXy.Length < required) throw new ArgumentException($"velXy length {velXy.Length} is smaller than {required}.", nameof(velXy));
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal game backend is only supported on macOS.");

        SimulateParticlesRawMacOS(posXy.Slice(0, required), velXy.Slice(0, required), count, dt, dampFactor, gravityY);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SimulateParticlesRawMacOS(Span<float> posXy, Span<float> velXy, int count, float dt, float dampFactor, float gravityY)
    {
        IMetalRuntime runtime = _runtime!;
        IntPtr posBuf = runtime.CreateSharedBufferWithBytes(_device, MemoryMarshal.AsBytes(posXy));
        IntPtr velBuf = IntPtr.Zero;
        try
        {
            velBuf = runtime.CreateSharedBufferWithBytes(_device, MemoryMarshal.AsBytes(velXy));
            SimulateParticlesResidentMacOS(posBuf, velBuf, count, dt, dampFactor, gravityY);

            new ReadOnlySpan<float>((void*)runtime.GetBufferContents(posBuf), posXy.Length).CopyTo(posXy);
            new ReadOnlySpan<float>((void*)runtime.GetBufferContents(velBuf), velXy.Length).CopyTo(velXy);
        }
        finally
        {
            if (velBuf != IntPtr.Zero) runtime.ReleaseObject(velBuf);
            runtime.ReleaseObject(posBuf);
        }
    }

    /// <summary>
    /// Executes <c>simulate_particles_2d</c> directly on caller-owned zero-copy UMA shared <c>MTLBuffer</c> handles.
    /// </summary>
    public void SimulateParticlesResident(IntPtr posMtlBuffer, IntPtr velMtlBuffer, int count, float dt, float dampFactor, float gravityY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (count <= 0) return;
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal game backend is only supported on macOS.");
        SimulateParticlesResidentMacOS(posMtlBuffer, velMtlBuffer, count, dt, dampFactor, gravityY);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SimulateParticlesResidentMacOS(IntPtr posMtlBuffer, IntPtr velMtlBuffer, int count, float dt, float dampFactor, float gravityY)
    {
        var paramsVal = new SimParams
        {
            Count = count,
            Dt = dt,
            DampFactor = dampFactor,
            GravityY = gravityY
        };
        Dispatch2Buffers1Params(_psoSim, _simTgWidth, count, posMtlBuffer, velMtlBuffer, new ReadOnlySpan<byte>(&paramsVal, sizeof(SimParams)), paramIndex: 2);
    }

    /// <summary>
    /// Runs <c>simulate_particles_bounded_2d</c> via zero-copy UMA shared buffers using the engine's damping convention.
    /// </summary>
    public void SimulateParticlesBounded(
        Span<Position2D> positions,
        Span<Velocity2D> velocities,
        float dt,
        float damping,
        float gravityY,
        float minX,
        float maxX,
        float minY,
        float maxY,
        float restitution)
    {
        if (positions.Length != velocities.Length)
            throw new ArgumentException("positions and velocities must have matching lengths.", nameof(velocities));

        float dampFactor = Math.Clamp(1.0f - ((1.0f - damping) * dt), 0.0f, 1.0f);
        SimulateParticlesBoundedRaw(
            MemoryMarshal.Cast<Position2D, float>(positions),
            MemoryMarshal.Cast<Velocity2D, float>(velocities),
            positions.Length,
            dt,
            dampFactor,
            gravityY,
            minX,
            maxX,
            minY,
            maxY,
            restitution);
    }

    /// <summary>
    /// Runs <c>simulate_particles_bounded_2d</c> directly with explicit <paramref name="dampFactor"/> matching <c>glacier_game_kernels.cu</c>.
    /// </summary>
    public void SimulateParticlesBoundedRaw(
        Span<float> posXy,
        Span<float> velXy,
        int count,
        float dt,
        float dampFactor,
        float gravityY,
        float minX,
        float maxX,
        float minY,
        float maxY,
        float restitution)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (count <= 0) return;
        int required = checked(count * 2);
        if (posXy.Length < required) throw new ArgumentException($"posXy length {posXy.Length} is smaller than {required}.", nameof(posXy));
        if (velXy.Length < required) throw new ArgumentException($"velXy length {velXy.Length} is smaller than {required}.", nameof(velXy));
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal game backend is only supported on macOS.");

        SimulateParticlesBoundedRawMacOS(posXy.Slice(0, required), velXy.Slice(0, required), count, dt, dampFactor, gravityY, minX, maxX, minY, maxY, restitution);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SimulateParticlesBoundedRawMacOS(
        Span<float> posXy,
        Span<float> velXy,
        int count,
        float dt,
        float dampFactor,
        float gravityY,
        float minX,
        float maxX,
        float minY,
        float maxY,
        float restitution)
    {
        IMetalRuntime runtime = _runtime!;
        IntPtr posBuf = runtime.CreateSharedBufferWithBytes(_device, MemoryMarshal.AsBytes(posXy));
        IntPtr velBuf = IntPtr.Zero;
        try
        {
            velBuf = runtime.CreateSharedBufferWithBytes(_device, MemoryMarshal.AsBytes(velXy));
            var paramsVal = new BoundedSimParams
            {
                Count = count,
                Dt = dt,
                DampFactor = dampFactor,
                GravityY = gravityY,
                MinX = minX,
                MaxX = maxX,
                MinY = minY,
                MaxY = maxY,
                Restitution = restitution
            };
            Dispatch2Buffers1Params(_psoSimBounded, _simBoundedTgWidth, count, posBuf, velBuf, new ReadOnlySpan<byte>(&paramsVal, sizeof(BoundedSimParams)), paramIndex: 2);

            new ReadOnlySpan<float>((void*)runtime.GetBufferContents(posBuf), posXy.Length).CopyTo(posXy);
            new ReadOnlySpan<float>((void*)runtime.GetBufferContents(velBuf), velXy.Length).CopyTo(velXy);
        }
        finally
        {
            if (velBuf != IntPtr.Zero) runtime.ReleaseObject(velBuf);
            runtime.ReleaseObject(posBuf);
        }
    }

    /// <summary>
    /// Runs <c>pack_observations_2d</c> via zero-copy UMA shared buffers, packing <c>[x, y, vx, vy]</c>.
    /// </summary>
    public void PackObservations(ReadOnlySpan<Position2D> positions, ReadOnlySpan<Velocity2D> velocities, Span<float> obsOut)
    {
        if (positions.Length != velocities.Length)
            throw new ArgumentException("positions and velocities must have matching lengths.", nameof(velocities));

        PackObservationsRaw(
            MemoryMarshal.Cast<Position2D, float>(positions),
            MemoryMarshal.Cast<Velocity2D, float>(velocities),
            obsOut,
            positions.Length);
    }

    /// <summary>
    /// Runs <c>pack_observations_2d</c> directly on interleaved float spans matching <c>glacier_game_kernels.cu</c>.
    /// </summary>
    public void PackObservationsRaw(ReadOnlySpan<float> posXy, ReadOnlySpan<float> velXy, Span<float> obsOut, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (count <= 0) return;
        int req2 = checked(count * 2);
        int req4 = checked(count * 4);
        if (posXy.Length < req2) throw new ArgumentException($"posXy length {posXy.Length} is smaller than {req2}.", nameof(posXy));
        if (velXy.Length < req2) throw new ArgumentException($"velXy length {velXy.Length} is smaller than {req2}.", nameof(velXy));
        if (obsOut.Length < req4) throw new ArgumentException($"obsOut length {obsOut.Length} is smaller than {req4}.", nameof(obsOut));
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal game backend is only supported on macOS.");

        PackObservationsRawMacOS(posXy.Slice(0, req2), velXy.Slice(0, req2), obsOut.Slice(0, req4), count);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void PackObservationsRawMacOS(ReadOnlySpan<float> posXy, ReadOnlySpan<float> velXy, Span<float> obsOut, int count)
    {
        IMetalRuntime runtime = _runtime!;
        IntPtr posBuf = runtime.CreateSharedBufferWithBytes(_device, MemoryMarshal.AsBytes(posXy));
        IntPtr velBuf = IntPtr.Zero;
        IntPtr obsBuf = IntPtr.Zero;
        try
        {
            velBuf = runtime.CreateSharedBufferWithBytes(_device, MemoryMarshal.AsBytes(velXy));
            obsBuf = runtime.CreateSharedBuffer(_device, checked((nuint)(obsOut.Length * sizeof(float))));

            int c = count;
            Dispatch3Buffers1Params(_psoPackObs, _packObsTgWidth, count, posBuf, velBuf, obsBuf, new ReadOnlySpan<byte>(&c, sizeof(int)), paramIndex: 3);

            new ReadOnlySpan<float>((void*)runtime.GetBufferContents(obsBuf), obsOut.Length).CopyTo(obsOut);
        }
        finally
        {
            if (obsBuf != IntPtr.Zero) runtime.ReleaseObject(obsBuf);
            if (velBuf != IntPtr.Zero) runtime.ReleaseObject(velBuf);
            runtime.ReleaseObject(posBuf);
        }
    }

    /// <summary>
    /// Runs <c>apply_actions_2d</c> via zero-copy UMA shared buffers, scattering <c>[vx, vy]</c> into velocity state.
    /// </summary>
    public void ApplyActions(ReadOnlySpan<float> actionsIn, Span<Velocity2D> velocities)
    {
        ApplyActionsRaw(actionsIn, MemoryMarshal.Cast<Velocity2D, float>(velocities), velocities.Length);
    }

    /// <summary>
    /// Runs <c>apply_actions_2d</c> directly on interleaved float spans matching <c>glacier_game_kernels.cu</c>.
    /// </summary>
    public void ApplyActionsRaw(ReadOnlySpan<float> actionsIn, Span<float> velXy, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (count <= 0) return;
        int req2 = checked(count * 2);
        if (actionsIn.Length < req2) throw new ArgumentException($"actionsIn length {actionsIn.Length} is smaller than {req2}.", nameof(actionsIn));
        if (velXy.Length < req2) throw new ArgumentException($"velXy length {velXy.Length} is smaller than {req2}.", nameof(velXy));
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Apple Metal game backend is only supported on macOS.");

        ApplyActionsRawMacOS(actionsIn.Slice(0, req2), velXy.Slice(0, req2), count);
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ApplyActionsRawMacOS(ReadOnlySpan<float> actionsIn, Span<float> velXy, int count)
    {
        IMetalRuntime runtime = _runtime!;
        IntPtr actBuf = runtime.CreateSharedBufferWithBytes(_device, MemoryMarshal.AsBytes(actionsIn));
        IntPtr velBuf = IntPtr.Zero;
        try
        {
            velBuf = runtime.CreateSharedBufferWithBytes(_device, MemoryMarshal.AsBytes(velXy));

            int c = count;
            Dispatch2Buffers1Params(_psoApplyAct, _applyActTgWidth, count, actBuf, velBuf, new ReadOnlySpan<byte>(&c, sizeof(int)), paramIndex: 2);

            new ReadOnlySpan<float>((void*)runtime.GetBufferContents(velBuf), velXy.Length).CopyTo(velXy);
        }
        finally
        {
            if (velBuf != IntPtr.Zero) runtime.ReleaseObject(velBuf);
            runtime.ReleaseObject(actBuf);
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Dispatch2Buffers1Params(
        IntPtr pso,
        nuint tgWidth,
        int count,
        IntPtr buf0,
        IntPtr buf1,
        ReadOnlySpan<byte> paramBytes,
        nuint paramIndex)
    {
        IMetalRuntime runtime = _runtime!;
        IntPtr cmdBuf = runtime.CreateCommandBuffer(_commandQueue);
        IntPtr encoder = IntPtr.Zero;
        try
        {
            encoder = runtime.CreateComputeCommandEncoder(cmdBuf);
            runtime.SetComputePipelineState(encoder, pso);
            runtime.SetBuffer(encoder, buf0, 0, 0);
            runtime.SetBuffer(encoder, buf1, 0, 1);
            runtime.SetBytes(encoder, paramBytes, paramIndex);

            nuint groups = ((nuint)count + tgWidth - 1) / tgWidth;
            runtime.DispatchThreadgroups(encoder, MTLSize.Create1D(groups), MTLSize.Create1D(tgWidth));
            runtime.EndEncoding(encoder);
            runtime.ReleaseObject(encoder);
            encoder = IntPtr.Zero;

            runtime.Commit(cmdBuf);
            runtime.WaitUntilCompleted(cmdBuf);
        }
        finally
        {
            if (encoder != IntPtr.Zero)
            {
                try
                {
                    runtime.EndEncoding(encoder);
                }
                catch
                {
                    // Preserve original exception while still releasing encoder and command buffer.
                }
                runtime.ReleaseObject(encoder);
            }
            runtime.ReleaseObject(cmdBuf);
        }
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Dispatch3Buffers1Params(
        IntPtr pso,
        nuint tgWidth,
        int count,
        IntPtr buf0,
        IntPtr buf1,
        IntPtr buf2,
        ReadOnlySpan<byte> paramBytes,
        nuint paramIndex)
    {
        IMetalRuntime runtime = _runtime!;
        IntPtr cmdBuf = runtime.CreateCommandBuffer(_commandQueue);
        IntPtr encoder = IntPtr.Zero;
        try
        {
            encoder = runtime.CreateComputeCommandEncoder(cmdBuf);
            runtime.SetComputePipelineState(encoder, pso);
            runtime.SetBuffer(encoder, buf0, 0, 0);
            runtime.SetBuffer(encoder, buf1, 0, 1);
            runtime.SetBuffer(encoder, buf2, 0, 2);
            runtime.SetBytes(encoder, paramBytes, paramIndex);

            nuint groups = ((nuint)count + tgWidth - 1) / tgWidth;
            runtime.DispatchThreadgroups(encoder, MTLSize.Create1D(groups), MTLSize.Create1D(tgWidth));
            runtime.EndEncoding(encoder);
            runtime.ReleaseObject(encoder);
            encoder = IntPtr.Zero;

            runtime.Commit(cmdBuf);
            runtime.WaitUntilCompleted(cmdBuf);
        }
        finally
        {
            if (encoder != IntPtr.Zero)
            {
                try
                {
                    runtime.EndEncoding(encoder);
                }
                catch
                {
                    // Preserve original exception while still releasing encoder and command buffer.
                }
                runtime.ReleaseObject(encoder);
            }
            runtime.ReleaseObject(cmdBuf);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (OperatingSystem.IsMacOS() && _runtime != null)
        {
            DisposeMacOS();
        }

        _psoSim = IntPtr.Zero;
        _psoSimBounded = IntPtr.Zero;
        _psoPackObs = IntPtr.Zero;
        _psoApplyAct = IntPtr.Zero;
        _library = IntPtr.Zero;
        _commandQueue = IntPtr.Zero;
        _device = IntPtr.Zero;
        _runtime = null;
    }

    [SupportedOSPlatform("macos")]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DisposeMacOS()
    {
        IMetalRuntime runtime = _runtime!;
        if (_psoSim != IntPtr.Zero) runtime.ReleaseObject(_psoSim);
        if (_psoSimBounded != IntPtr.Zero) runtime.ReleaseObject(_psoSimBounded);
        if (_psoPackObs != IntPtr.Zero) runtime.ReleaseObject(_psoPackObs);
        if (_psoApplyAct != IntPtr.Zero) runtime.ReleaseObject(_psoApplyAct);
        if (_library != IntPtr.Zero) runtime.ReleaseObject(_library);
        if (_commandQueue != IntPtr.Zero) runtime.ReleaseObject(_commandQueue);
        if (_device != IntPtr.Zero) runtime.ReleaseObject(_device);
    }
}
