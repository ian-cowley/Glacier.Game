# Glacier.Game Benchmarks

## Test Environment

- **CPU**: AMD Ryzen AI 9 HX 370 (12C/24T Zen 5, AVX-512)
- **Discrete GPU**: NVIDIA GeForce RTX 4060 Laptop GPU (8 GB VRAM)
- **Integrated GPU**: AMD Radeon 890M Graphics (RDNA 3.5)
- **RAM**: 31 GB
- **OS**: Windows 11 (`10.0.26300.0`)
- **Runtime**: `.NET 10.0.15` (`.NET SDK 11.0.100`, Release x64)

## Reproduction Command

```bash
dotnet run --project benchmarks/Glacier.Game.Benchmarks/Glacier.Game.Benchmarks.csproj -c Release -- --standalone
```

For full microbenchmark statistics and memory allocations, omit `--standalone` to run BenchmarkDotNet.

## Measured Results (`--standalone`, Release)

| Kernel / Subsystem | Workload Size | Iterations | Total Time | Time / Iteration | Throughput |
| :--- | :--- | :---: | :---: | :---: | :--- |
| `PhysicsKernels.IntegrateEuler` (AVX-512 Euler) | 250,000 entities | 1,000 | `54.46 ms` | `0.0545 ms` | `4,590.31M entities/sec` |
| `SimdPhysicsSystem` on 64-byte aligned `ArchetypeTable` | 250,000 entities | 1,000 | `76.83 ms` | `0.0768 ms` | `3,254.10M entities/sec` |
| `World.Query<Position2D, Velocity2D>` SoA Traversal | 250,000 entities | 1,000 | `157.09 ms` | `0.1571 ms` | `1,591.46M entities/sec` |
| `CollisionKernels.CheckCollisionsAvx512` (16-wide AABB) | 100,000 targets | 1,000 | `12.27 ms` | `0.0123 ms` | `8,153.15M targets/sec` |

## Raw Command Output

```text
=== [1/5] Glacier.Game Standalone Benchmarks (Release) ===
===============================================================================
  GLACIER.GAME PHYSICAL HARDWARE BENCHMARK SUITE
===============================================================================

--- 1. AVX-512 SIMD Euler Integration (250,000 Entities) ---
[AVX-512 Euler]:      54.46 ms for 1,000 frames | 0.0545 ms/frame | Throughput: 4590.31 Million entities/sec

--- 2. 64-Byte Aligned ECS Archetype Table Physics Update (250,000 Entities) ---
[ECS Archetype Table]: 76.83 ms for 1,000 updates | 0.0768 ms/frame | Throughput: 3254.10 Million entities/sec

--- 3. ECS SoA Query Traversal (250,000 Entities) ---
[ECS SoA Query]:       157.09 ms for 1,000 runs | 0.1571 ms/run | Throughput: 1591.46 Million entities/sec (Checksum: 3.44E+010)

--- 4. AVX-512 16-Wide AABB Collision Check (100,000 Targets) ---
[AVX-512 AABB Col]:    12.27 ms for 1,000 runs | 0.0123 ms/run | Throughput: 8153.15 Million targets/sec

===============================================================================
  GLACIER.GAME PHYSICAL BENCHMARK COMPLETE
===============================================================================
```

Unit and integration test suite (`dotnet test Glacier.Game.slnx -c Release`): **83 passed, 0 failed, 0 skipped**.
