namespace Glacier.Game.Benchmarks;

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Glacier.Game.Audio;
using Glacier.Game.Collision;
using Glacier.Game.Ecs;
using Glacier.Game.Interop;
using Glacier.Game.Physics;
using Glacier.Gpu.Drivers;
using Glacier.Gpu.Factory;

public class Program
{
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--standalone")
        {
            RunStandaloneBenchmark();
            return;
        }

        BenchmarkRunner.Run<PhysicsBenchmarks>();
    }

    private static void RunStandaloneBenchmark()
    {
        Console.WriteLine("===============================================================================");
        Console.WriteLine("  GLACIER.GAME PHYSICAL HARDWARE BENCHMARK SUITE");
        Console.WriteLine("===============================================================================\n");

        const int entityCount = 250000;
        const int iterations = 1000;

        var posX = new float[entityCount];
        var posY = new float[entityCount];
        var velX = new float[entityCount];
        var velY = new float[entityCount];

        var rng = new Random(42);
        for (int i = 0; i < entityCount; i++)
        {
            posX[i] = (float)(rng.NextDouble() * 1920.0);
            posY[i] = (float)(rng.NextDouble() * 1080.0);
            velX[i] = (float)(rng.NextDouble() * 200.0 - 100.0);
            velY[i] = (float)(rng.NextDouble() * 200.0 - 100.0);
        }

        using var world = new World(entityCount);
        for (int i = 0; i < entityCount; i++)
        {
            world.CreateEntity(
                new Position2D(posX[i], posY[i]),
                new Velocity2D(velX[i], velY[i])
            );
        }

        // 1. 250,000 Entities SIMD Euler Integration (Array Spans)
        Console.WriteLine("--- 1. AVX-512 SIMD Euler Integration (250,000 Entities) ---");
        for (int w = 0; w < 50; w++)
            PhysicsKernels.IntegrateEuler(posX.AsSpan(), posY.AsSpan(), velX.AsSpan(), velY.AsSpan(), 0.004166f);

        var swEuler = System.Diagnostics.Stopwatch.StartNew();
        for (int it = 0; it < iterations; it++)
        {
            PhysicsKernels.IntegrateEuler(posX.AsSpan(), posY.AsSpan(), velX.AsSpan(), velY.AsSpan(), 0.004166f);
        }
        swEuler.Stop();
        double msPerEuler = swEuler.Elapsed.TotalMilliseconds / iterations;
        double entitiesPerSecEuler = (double)entityCount * iterations / swEuler.Elapsed.TotalSeconds;
        Console.WriteLine($"[AVX-512 Euler]:      {swEuler.Elapsed.TotalMilliseconds:F2} ms for {iterations:N0} frames | {msPerEuler:F4} ms/frame | Throughput: {entitiesPerSecEuler / 1e6:F2} Million entities/sec");

        // 2. 64-byte Aligned ECS ArchetypeTable Physics System Update
        Console.WriteLine("\n--- 2. 64-Byte Aligned ECS Archetype Table Physics Update (250,000 Entities) ---");
        var physicsSystem = new SimdPhysicsSystem(0f, 1920f, 0f, 1080f, 0.95f);
        for (int w = 0; w < 50; w++)
            physicsSystem.Update(world, 0.004166f);

        var swSys = System.Diagnostics.Stopwatch.StartNew();
        for (int it = 0; it < iterations; it++)
        {
            physicsSystem.Update(world, 0.004166f);
        }
        swSys.Stop();
        double msPerSys = swSys.Elapsed.TotalMilliseconds / iterations;
        double entitiesPerSecSys = (double)entityCount * iterations / swSys.Elapsed.TotalSeconds;
        Console.WriteLine($"[ECS Archetype Table]: {swSys.Elapsed.TotalMilliseconds:F2} ms for {iterations:N0} updates | {msPerSys:F4} ms/frame | Throughput: {entitiesPerSecSys / 1e6:F2} Million entities/sec");

        // 3. ECS SoA Query Traversal
        Console.WriteLine("\n--- 3. ECS SoA Query Traversal (250,000 Entities) ---");
        var q = world.Query<Position2D, Velocity2D>();
        float sum = 0f;
        for (int w = 0; w < 50; w++)
        {
            var p = q.Component1Span;
            var v = q.Component2Span;
            for (int i = 0; i < q.Count; i++) sum += p[i].X + v[i].X;
        }

        var swQuery = System.Diagnostics.Stopwatch.StartNew();
        for (int it = 0; it < iterations; it++)
        {
            var p = q.Component1Span;
            var v = q.Component2Span;
            for (int i = 0; i < q.Count; i++)
            {
                sum += p[i].X + v[i].X;
            }
        }
        swQuery.Stop();
        double msPerQuery = swQuery.Elapsed.TotalMilliseconds / iterations;
        double queriesPerSec = (double)entityCount * iterations / swQuery.Elapsed.TotalSeconds;
        Console.WriteLine($"[ECS SoA Query]:       {swQuery.Elapsed.TotalMilliseconds:F2} ms for {iterations:N0} runs | {msPerQuery:F4} ms/run | Throughput: {queriesPerSec / 1e6:F2} Million entities/sec (Checksum: {sum:E2})");

        // 4. 16-Wide AVX-512 AABB Collision Checks (100,000 targets)
        Console.WriteLine("\n--- 4. AVX-512 16-Wide AABB Collision Check (100,000 Targets) ---");
        const int targetCount = 100_000;
        var minX = new float[targetCount];
        var maxX = new float[targetCount];
        var minY = new float[targetCount];
        var maxY = new float[targetCount];
        var mask = new ushort[(targetCount + 15) / 16];
        for (int i = 0; i < targetCount; i++)
        {
            minX[i] = (float)(rng.NextDouble() * 1920.0);
            maxX[i] = minX[i] + 10f;
            minY[i] = (float)(rng.NextDouble() * 1080.0);
            maxY[i] = minY[i] + 10f;
        }

        for (int w = 0; w < 50; w++)
            CollisionKernels.CheckCollisionsAvx512(minX, maxX, minY, maxY, 500f, 550f, 500f, 550f, mask);

        var swCol = System.Diagnostics.Stopwatch.StartNew();
        for (int it = 0; it < iterations; it++)
        {
            CollisionKernels.CheckCollisionsAvx512(minX, maxX, minY, maxY, 500f, 550f, 500f, 550f, mask);
        }
        swCol.Stop();
        double msPerCol = swCol.Elapsed.TotalMilliseconds / iterations;
        double checksPerSec = (double)targetCount * iterations / swCol.Elapsed.TotalSeconds;
        Console.WriteLine($"[AVX-512 AABB Col]:    {swCol.Elapsed.TotalMilliseconds:F2} ms for {iterations:N0} runs | {msPerCol:F4} ms/run | Throughput: {checksPerSec / 1e6:F2} Million targets/sec");

        // 5. DynamicBvh2D Broadphase + Raycast (10,000 bodies x 1,000 rays)
        Console.WriteLine("\n--- 5. DynamicBvh2D SAH Raycast (10,000 Bodies) ---");
        using var bvh = new DynamicBvh2D(10_000, fatMargin: 1.0f);
        for (int i = 0; i < 10_000; i++)
        {
            float x = (float)(rng.NextDouble() * 1920.0);
            float y = (float)(rng.NextDouble() * 1080.0);
            bvh.InsertOrUpdate(i, AABB2D.FromCenterAndExtents(x, y, 8f, 8f));
        }
        int rayHits = 0;
        for (int w = 0; w < 100; w++)
            if (bvh.Raycast2D(new Vector2(-10f, 540f), Vector2.UnitX, 2000f, uint.MaxValue, out _)) rayHits++;
        rayHits = 0;
        var swBvh = System.Diagnostics.Stopwatch.StartNew();
        for (int r = 0; r < 10_000; r++)
        {
            if (bvh.Raycast2D(new Vector2(-10f, (r % 1080)), Vector2.UnitX, 2000f, uint.MaxValue, out _)) rayHits++;
        }
        swBvh.Stop();
        Console.WriteLine($"[DynamicBvh2D Ray]:    {swBvh.Elapsed.TotalMilliseconds:F2} ms for 10,000 rays ({rayHits:N0} hits) | {swBvh.Elapsed.TotalMilliseconds / 10.0:F3} us/ray");

        // 6. AudioMixer 32-Voice SIMD Stereo Mixing (48kHz, 512-frame buffers x 2,000)
        Console.WriteLine("\n--- 6. AudioMixer 32-Voice AVX-512 Stereo Mix (48kHz) ---");
        using var mixer = new AudioMixer(48000, 2, maxVoices: 64);
        int toneClip = mixer.RegisterClip(AudioClip.CreateSineWave(440f, 1.0f, 0.5f, 48000, 2));
        for (int v = 0; v < 32; v++)
            mixer.Play(toneClip, volume: 0.03f, pan: ((v % 5) - 2) * 0.4f, pitch: 1.0f, loop: true);
        var audioOut = new float[512 * 2];
        for (int w = 0; w < 50; w++) mixer.MixFrames(audioOut);
        var swAudio = System.Diagnostics.Stopwatch.StartNew();
        for (int it = 0; it < 2000; it++) mixer.MixFrames(audioOut);
        swAudio.Stop();
        Console.WriteLine($"[AudioMixer 32-Voice]: {swAudio.Elapsed.TotalMilliseconds:F2} ms for 2,000 buffers ({2000 * 512 / 48000.0:F2}s audio) | {swAudio.Elapsed.TotalMilliseconds / 2000.0:F4} ms/buffer");

        // 7. Real Hardware GPU Particle Simulation (100,000 Particles, 100 steps)
        Console.WriteLine("\n--- 7. Real Hardware GPU Particle Step (100,000 Particles) ---");
        const int gpuN = 100_000;
        var gPos = new Position2D[gpuN];
        var gVel = new Velocity2D[gpuN];
        for (int i = 0; i < gpuN; i++)
        {
            gPos[i] = new Position2D(i % 1920, (i / 1920f) * 10f);
            gVel[i] = new Velocity2D(5f, -5f);
        }
        GpuComputeTarget[] hwTargets = { GpuComputeTarget.CpuSimd, GpuComputeTarget.Cuda, GpuComputeTarget.Hip, GpuComputeTarget.Vulkan };
        foreach (var t in hwTargets)
        {
            bool avail = t switch
            {
                GpuComputeTarget.CpuSimd => true,
                GpuComputeTarget.Cuda => GpuEngineFactory.HasNvidiaGpu && CuDriver.IsAvailable(),
                GpuComputeTarget.Hip => HipDriver.IsAvailable(),
                GpuComputeTarget.Vulkan => GpuEngineFactory.HasVulkan,
                _ => false
            };
            if (!avail) continue;
            using var bridge = new GpuGameBridge(t);
            bridge.SimulateParticles(gPos, gVel, 0.016f, 0.99f, -9.81f);
            var swGpu = System.Diagnostics.Stopwatch.StartNew();
            for (int step = 0; step < 50; step++)
                bridge.SimulateParticles(gPos, gVel, 0.016f, 0.99f, -9.81f);
            swGpu.Stop();
            Console.WriteLine($"[{bridge.BackendName}]: {swGpu.Elapsed.TotalMilliseconds:F2} ms for 50 steps | {swGpu.Elapsed.TotalMilliseconds / 50.0:F3} ms/step ({gpuN * 50.0 / swGpu.Elapsed.TotalSeconds / 1e6:F2} M particles/sec)");
        }

        Console.WriteLine("\n===============================================================================");
        Console.WriteLine("  GLACIER.GAME PHYSICAL BENCHMARK COMPLETE");
        Console.WriteLine("===============================================================================\n");
    }
}

[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 3)]
public class PhysicsBenchmarks
{
    private const int EntityCount = 250000;

    private float[] _posX = null!;
    private float[] _posY = null!;
    private float[] _velX = null!;
    private float[] _velY = null!;

    private float[] _minX = null!;
    private float[] _maxX = null!;
    private float[] _minY = null!;
    private float[] _maxY = null!;
    private ushort[] _collisionMask = null!;

    private World _world = null!;

    [GlobalSetup]
    public void Setup()
    {
        _posX = new float[EntityCount];
        _posY = new float[EntityCount];
        _velX = new float[EntityCount];
        _velY = new float[EntityCount];

        _minX = new float[100000];
        _maxX = new float[100000];
        _minY = new float[100000];
        _maxY = new float[100000];
        _collisionMask = new ushort[(100000 + 15) / 16];

        var rng = new Random(42);
        for (int i = 0; i < EntityCount; i++)
        {
            _posX[i] = (float)(rng.NextDouble() * 1920.0);
            _posY[i] = (float)(rng.NextDouble() * 1080.0);
            _velX[i] = (float)(rng.NextDouble() * 200.0 - 100.0);
            _velY[i] = (float)(rng.NextDouble() * 200.0 - 100.0);
        }

        for (int i = 0; i < 100000; i++)
        {
            _minX[i] = (float)(rng.NextDouble() * 1920.0);
            _maxX[i] = _minX[i] + 10f;
            _minY[i] = (float)(rng.NextDouble() * 1080.0);
            _maxY[i] = _minY[i] + 10f;
        }

        _world = new World(EntityCount);
        for (int i = 0; i < EntityCount; i++)
        {
            _world.CreateEntity(
                new Position2D(_posX[i], _posY[i]),
                new Velocity2D(_velX[i], _velY[i])
            );
        }
    }

    [Benchmark(Description = "Euler Integration (250,000 Entities SIMD)")]
    public void Benchmark_IntegrateEuler_SIMD()
    {
        PhysicsKernels.IntegrateEuler(_posX, _posY, _velX, _velY, 0.004166f); // 240 FPS dt
    }

    [Benchmark(Description = "ECS SoA Query Traversal (250,000 Entities)")]
    public float Benchmark_EcsQuery()
    {
        var q = _world.Query<Position2D, Velocity2D>();
        var p = q.Component1Span;
        var v = q.Component2Span;
        float total = 0f;
        for (int i = 0; i < q.Count; i++)
        {
            total += p[i].X + v[i].X;
        }
        return total;
    }

    [Benchmark(Description = "Collision AABB 16-Wide SIMD (100,000 Targets)")]
    public void Benchmark_Collision_SIMD()
    {
        CollisionKernels.CheckCollisionsAvx512(
            _minX, _maxX, _minY, _maxY,
            targetMinX: 500f, targetMaxX: 550f,
            targetMinY: 500f, targetMaxY: 550f,
            _collisionMask
        );
    }
}
