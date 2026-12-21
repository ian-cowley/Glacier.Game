namespace Glacier.Game.Tests;

using System;
using System.Runtime.InteropServices;
using Glacier.Game.Interop;
using Glacier.Game.Physics;
using Xunit;
using Xunit.Abstractions;

public class MetalGameBackendTests
{
    private readonly ITestOutputHelper _output;

    public MetalGameBackendTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void NonApple_Isolation_And_MslInvariants()
    {
        // MSL source must never use double precision (unsupported in Apple Silicon MSL compute)
        Assert.DoesNotContain("double", MetalGameBackend.MslKernelSource, StringComparison.Ordinal);

        if (!OperatingSystem.IsMacOS())
        {
            Assert.False(MetalGameBackend.IsAvailable());
            Assert.Throws<PlatformNotSupportedException>(() => new MetalGameBackend());
            Assert.Throws<PlatformNotSupportedException>(() => new GpuGameBridge(GpuComputeTarget.Metal));
        }
        else
        {
            Assert.True(MetalGameBackend.IsAvailable());
            Assert.ThrowsAny<Exception>(() => new MetalGameBackend(deviceOrdinal: 99));
            Assert.ThrowsAny<Exception>(() => new GpuGameBridge(GpuComputeTarget.Metal, deviceOrdinal: 99));
        }
    }

    [Fact]
    [Trait("Hardware", "Metal")]
    public void MetalHardware_SimulateParticles2D_MatchesCpuReference()
    {
        if (!MetalGameBackend.IsAvailable())
            return;

        const int count = 4096;
        const float dt = 0.016f;
        const float damping = 0.98f;
        const float gravityY = -9.81f;
        float dampFactor = Math.Clamp(1.0f - ((1.0f - damping) * dt), 0.0f, 1.0f);

        var basePos = new Position2D[count];
        var baseVel = new Velocity2D[count];
        for (int i = 0; i < count; i++)
        {
            basePos[i] = new Position2D((i % 257) * 0.37f - 40f, (i % 131) * 0.83f - 50f);
            baseVel[i] = new Velocity2D(((i * 7) % 19) - 9.5f, ((i * 5) % 17) - 8.0f);
        }

        float[] refPos = MemoryMarshal.Cast<Position2D, float>((Position2D[])basePos.Clone()).ToArray();
        float[] refVel = MemoryMarshal.Cast<Velocity2D, float>((Velocity2D[])baseVel.Clone()).ToArray();
        for (int i = 0; i < count; i++)
        {
            int o = i * 2;
            float vx = refVel[o];
            float vy = refVel[o + 1] + gravityY * dt;
            refPos[o] += vx * dt;
            refPos[o + 1] += vy * dt;
            refVel[o] = vx * dampFactor;
            refVel[o + 1] = vy * dampFactor;
        }

        using var bridge = new GpuGameBridge(GpuComputeTarget.Metal);
        Assert.True(bridge.IsGpuAccelerated);
        Assert.Equal(GpuComputeTarget.Metal, bridge.ActiveTarget);

        var gpuPos = (Position2D[])basePos.Clone();
        var gpuVel = (Velocity2D[])baseVel.Clone();
        bridge.SimulateParticles(gpuPos, gpuVel, dt, damping, gravityY);

        float[] actualPos = MemoryMarshal.Cast<Position2D, float>(gpuPos).ToArray();
        float[] actualVel = MemoryMarshal.Cast<Velocity2D, float>(gpuVel).ToArray();

        AssertParity("simulate_particles_2d.pos", refPos, actualPos);
        AssertParity("simulate_particles_2d.vel", refVel, actualVel);

        using var autoBridge = new GpuGameBridge(GpuComputeTarget.Auto);
        Assert.True(autoBridge.IsGpuAccelerated);
        Assert.Equal(GpuComputeTarget.Metal, autoBridge.ActiveTarget);

        using var backend = new MetalGameBackend();
        _output.WriteLine($"[DEVICE] {backend.DeviceName} UMA={backend.HasUnifiedMemory} Family={backend.HighestSupportedFamily} ExecWidth={backend.ThreadExecutionWidth} MaxTG={backend.MaxThreadsPerThreadgroup}");
        Assert.True(backend.HasUnifiedMemory);
        Assert.Equal((nuint)32, backend.ThreadExecutionWidth);
    }

    [Fact]
    [Trait("Hardware", "Metal")]
    public void MetalHardware_SimulateParticlesBounded2D_MatchesCpuReference()
    {
        if (!MetalGameBackend.IsAvailable())
            return;

        const int count = 4096;
        const float dt = 0.05f;
        const float dampFactor = 0.995f;
        const float gravityY = -9.81f;
        const float minX = -10.0f, maxX = 10.0f, minY = -8.0f, maxY = 8.0f, restitution = 0.85f;

        float[] refPos = new float[count * 2];
        float[] refVel = new float[count * 2];
        for (int i = 0; i < count; i++)
        {
            int o = i * 2;
            refPos[o] = ((i % 25) - 12) * 0.95f;
            refPos[o + 1] = ((i % 21) - 10) * 0.9f;
            refVel[o] = ((i % 13) - 6) * 4.5f;
            refVel[o + 1] = ((i % 11) - 5) * 5.0f;
        }

        float[] gpuPos = (float[])refPos.Clone();
        float[] gpuVel = (float[])refVel.Clone();

        for (int i = 0; i < count; i++)
        {
            int o = i * 2;
            float vx = refVel[o];
            float vy = refVel[o + 1] + gravityY * dt;
            float px = refPos[o] + vx * dt;
            float py = refPos[o + 1] + vy * dt;

            if (px < minX) { px = minX; vx = -vx * restitution; }
            else if (px > maxX) { px = maxX; vx = -vx * restitution; }

            if (py < minY) { py = minY; vy = -vy * restitution; }
            else if (py > maxY) { py = maxY; vy = -vy * restitution; }

            refPos[o] = px;
            refPos[o + 1] = py;
            refVel[o] = vx * dampFactor;
            refVel[o + 1] = vy * dampFactor;
        }

        using var backend = new MetalGameBackend();
        backend.SimulateParticlesBoundedRaw(gpuPos, gpuVel, count, dt, dampFactor, gravityY, minX, maxX, minY, maxY, restitution);

        AssertParity("simulate_particles_bounded_2d.pos", refPos, gpuPos);
        AssertParity("simulate_particles_bounded_2d.vel", refVel, gpuVel);
    }

    [Fact]
    [Trait("Hardware", "Metal")]
    public void MetalHardware_PackObservations2D_MatchesCpuReference()
    {
        if (!MetalGameBackend.IsAvailable())
            return;

        const int count = 4096;
        float[] pos = new float[count * 2];
        float[] vel = new float[count * 2];
        float[] refObs = new float[count * 4];
        float[] gpuObs = new float[count * 4];

        for (int i = 0; i < count; i++)
        {
            int o2 = i * 2;
            int o4 = i * 4;
            pos[o2 + 0] = i * 0.25f - 100f;
            pos[o2 + 1] = i * -0.5f + 200f;
            vel[o2 + 0] = (i % 17) * 1.25f - 8f;
            vel[o2 + 1] = (i % 23) * -0.75f + 5f;

            refObs[o4 + 0] = pos[o2 + 0];
            refObs[o4 + 1] = pos[o2 + 1];
            refObs[o4 + 2] = vel[o2 + 0];
            refObs[o4 + 3] = vel[o2 + 1];
        }

        using var backend = new MetalGameBackend();
        backend.PackObservationsRaw(pos, vel, gpuObs, count);

        AssertParity("pack_observations_2d", refObs, gpuObs);
    }

    [Fact]
    [Trait("Hardware", "Metal")]
    public void MetalHardware_ApplyActions2D_MatchesCpuReference()
    {
        if (!MetalGameBackend.IsAvailable())
            return;

        const int count = 4096;
        float[] actions = new float[count * 2];
        float[] refVel = new float[count * 2];
        float[] gpuVel = new float[count * 2];

        for (int i = 0; i < count; i++)
        {
            int o2 = i * 2;
            actions[o2 + 0] = MathF.Sin(i * 0.03f) * 12.5f;
            actions[o2 + 1] = MathF.Cos(i * 0.07f) * 9.25f;
            refVel[o2 + 0] = actions[o2 + 0];
            refVel[o2 + 1] = actions[o2 + 1];
            gpuVel[o2 + 0] = -999f;
            gpuVel[o2 + 1] = 999f;
        }

        using var backend = new MetalGameBackend();
        backend.ApplyActionsRaw(actions, gpuVel, count);

        AssertParity("apply_actions_2d", refVel, gpuVel);
    }

    [Fact]
    [Trait("Hardware", "Metal")]
    public void MetalHardware_ResidentMultiStep_MatchesCpuReference()
    {
        if (!MetalGameBackend.IsAvailable())
            return;

        const int count = 1024;
        const int steps = 5;
        const float dt = 0.016f;
        const float dampFactor = 0.99f;
        const float gravityY = -9.81f;

        float[] refPos = new float[count * 2];
        float[] refVel = new float[count * 2];
        for (int i = 0; i < count; i++)
        {
            refPos[i * 2] = i * 0.1f;
            refPos[i * 2 + 1] = (i % 50) * 0.5f;
            refVel[i * 2] = (i % 7) - 3f;
            refVel[i * 2 + 1] = 4.0f;
        }

        using var backend = new MetalGameBackend();
        nuint byteLen = checked((nuint)(count * 2 * sizeof(float)));
        IntPtr posBuf = backend.AllocateSharedBuffer(byteLen);
        IntPtr velBuf = IntPtr.Zero;
        try
        {
            velBuf = backend.AllocateSharedBuffer(byteLen);
            unsafe
            {
                refPos.AsSpan().CopyTo(new Span<float>((void*)backend.GetBufferContents(posBuf), count * 2));
                refVel.AsSpan().CopyTo(new Span<float>((void*)backend.GetBufferContents(velBuf), count * 2));
            }

            for (int s = 0; s < steps; s++)
            {
                backend.SimulateParticlesResident(posBuf, velBuf, count, dt, dampFactor, gravityY);
                for (int i = 0; i < count; i++)
                {
                    int o = i * 2;
                    float vx = refVel[o];
                    float vy = refVel[o + 1] + gravityY * dt;
                    refPos[o] += vx * dt;
                    refPos[o + 1] += vy * dt;
                    refVel[o] = vx * dampFactor;
                    refVel[o + 1] = vy * dampFactor;
                }
            }

            float[] gpuPos = new float[count * 2];
            float[] gpuVel = new float[count * 2];
            unsafe
            {
                new ReadOnlySpan<float>((void*)backend.GetBufferContents(posBuf), count * 2).CopyTo(gpuPos);
                new ReadOnlySpan<float>((void*)backend.GetBufferContents(velBuf), count * 2).CopyTo(gpuVel);
            }

            AssertParity("simulate_particles_2d_resident.pos", refPos, gpuPos);
            AssertParity("simulate_particles_2d_resident.vel", refVel, gpuVel);
        }
        finally
        {
            if (velBuf != IntPtr.Zero) backend.ReleaseBuffer(velBuf);
            backend.ReleaseBuffer(posBuf);
        }
    }

    private void AssertParity(string kernelName, ReadOnlySpan<float> expected, ReadOnlySpan<float> actual)
    {
        Assert.Equal(expected.Length, actual.Length);

        double dot = 0.0, normE = 0.0, normA = 0.0;
        float maxAbsErr = 0f;
        int worstIdx = -1;
        bool hasNonFinite = false;

        for (int i = 0; i < expected.Length; i++)
        {
            float e = expected[i];
            float a = actual[i];
            if (!float.IsFinite(a) || !float.IsFinite(e))
            {
                hasNonFinite = true;
                continue;
            }
            float err = MathF.Abs(a - e);
            if (err > maxAbsErr)
            {
                maxAbsErr = err;
                worstIdx = i;
            }
            dot += (double)e * a;
            normE += (double)e * e;
            normA += (double)a * a;
        }

        double cosSim = (normE > 0.0 && normA > 0.0) ? dot / (Math.Sqrt(normE) * Math.Sqrt(normA)) : (maxAbsErr == 0f ? 1.0 : 0.0);
        _output.WriteLine($"[PARITY] {kernelName}: maxAbsErr={maxAbsErr:E3} (idx={worstIdx}), cosSim={cosSim:F6}, nonFinite={hasNonFinite}");

        Assert.False(hasNonFinite, $"{kernelName} produced NaN/Inf.");
        Assert.True(cosSim >= 0.9999, $"{kernelName} cosSim {cosSim:F6} < 0.9999");
        Assert.InRange(maxAbsErr, 0f, 1e-4f);
    }
}
