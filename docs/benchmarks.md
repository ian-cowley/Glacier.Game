# Glacier.Game Benchmarks (`v2.1.0`)

## Test Environments

- **Windows 11 Workstation**: AMD Ryzen AI 9 HX 370 (12C/24T Zen 5, AVX-512), NVIDIA GeForce RTX 4060 Laptop GPU (8 GB VRAM), AMD Radeon 890M Graphics (RDNA 3.5), 31 GB RAM, Windows 11 (`10.0.26300.0`), `.NET 10.0.16` (`.NET SDK 11.0.100`, Release x64).
- **Apple Silicon M6 Mac Mini**: Apple M6 (12 cores: 2 Super + 4 Performance + 6 Efficiency, `AdvSimd.Arm64`), 12-core Apple M6 GPU (`MTLGPUFamilyApple11`, `SupportsMetal4=True`), `32 GiB` Unified Memory (`MTLResourceStorageModeShared`), `macOS 27.3.0` (`Arm64`), `.NET 10.0.16` (Release Arm64).

## Reproduction Command

```bash
dotnet run --project benchmarks/Glacier.Game.Benchmarks/Glacier.Game.Benchmarks.csproj -c Release -p:NuGetAudit=false -- --standalone
```

For full microbenchmark statistics and memory allocations, omit `--standalone` to run BenchmarkDotNet.

## Measured Results (`--standalone`, Release)

| Kernel / Subsystem | Workload Size | Iterations | Total Time | Time / Iteration | Throughput |
| :--- | :--- | :---: | :---: | :---: | :--- |
| `PhysicsKernels.IntegrateEuler` (AVX-512 Euler) | 250,000 entities | 1,000 | `28.36 ms` | `0.0284 ms` | `8,814.52M entities/sec` |
| `SimdPhysicsSystem` on 64-byte aligned `ArchetypeTable` | 250,000 entities | 1,000 | `65.96 ms` | `0.0660 ms` | `3,789.91M entities/sec` |
| `World.Query<Position2D, Velocity2D>` SoA Traversal | 250,000 entities | 1,000 | `316.67 ms` | `0.3167 ms` | `789.46M entities/sec` |
| `CollisionKernels.CheckCollisionsAvx512` (16-wide AABB) | 100,000 targets | 1,000 | `12.04 ms` | `0.0120 ms` | `8,308.48M targets/sec` |
| `DynamicBvh2D.Raycast2D` (SAH BVH) | 10,000 bodies | 10,000 rays | `64.96 ms` | `6.496 us/ray` | `153.94k rays/sec` |
| `AudioMixer.MixFrames` (32 voices, 48 kHz stereo SIMD) | 512 frames/buf | 2,000 | `39.14 ms` | `0.0196 ms` | `545x` real-time (`21.33 s` audio) |
| `GpuGameBridge` CPU SIMD Step (`SimulateParticles`) | 100,000 particles | 50 | `1.24 ms` | `0.025 ms` | `4,034.21M particles/sec` |
| `GpuGameBridge` NVIDIA CUDA (RTX 4060, w/ host round-trip) | 100,000 particles | 50 | `40.98 ms` | `0.820 ms` | `122.02M particles/sec` |
| `GpuGameBridge` AMD ROCm/HIP (Radeon 890M, COv5 zero-copy) | 100,000 particles | 50 | `824.09 ms` | `16.482 ms` | `6.07M particles/sec` |
| `GpuGameBridge` Vulkan Compute (RTX 4060 SPIR-V, w/ staging) | 100,000 particles | 50 | `2102.00 ms` | `42.040 ms` | `2.38M particles/sec` |

> **Host-Round-Trip vs. Device-Resident Note:** For 100k particles over 50 iterations, PCIe/staging copies dominate `GpuGameBridge.SimulateParticles(Span<Position2D>, Span<Velocity2D>)`. Keep state resident in VRAM or Apple Silicon Shared UMA via `SimulateParticlesResident` + `PackDeviceObservations` + `ApplyDeviceActions` (`DeviceResidentTensor<float>`) for multi-step RL rollouts.

## Apple Silicon M6 Metal 4 Particle Compute (`GpuGameBridge` / `MetalGameBackend`, `v2.1.0`)

Measured on Apple M6 Mac Mini (`MTLGPUFamilyApple11`, `32 GiB` Unified Memory, `macOS 27.3.0`, `.NET 10.0.16` Release Arm64) at `N = 262,144` particles:

| Benchmark | Workload Size | Warmup / Iters | Median | Mean | p95 | Throughput | Notes |
| :--- | :---: | :---: | ---: | ---: | ---: | ---: | :--- |
| `simulate_particles_2d_resident` | `262,144` particles | 5 / 30 | **`0.158 ms`** (`0.1583 ms`) | `0.1591 ms` | `0.1870 ms` | **`1,655.47 M particles/s`** | Zero-copy resident `MTLBuffer` |
| `simulate_particles_bounded_2d` | `262,144` particles | 5 / 30 | `0.573 ms` (`0.5725 ms`) | `0.5930 ms` | `0.6282 ms` | **`457.89 M particles/s`** | Includes span copy into/out of UMA |
| `simulate_particles_2d_span` | `262,144` particles | 5 / 30 | `0.590 ms` (`0.5896 ms`) | `0.5973 ms` | `0.6709 ms` | **`444.61 M particles/s`** | Includes span copy into/out of UMA |

## Raw Command Output

```text
===============================================================================
  GLACIER.GAME PHYSICAL HARDWARE BENCHMARK SUITE
===============================================================================

--- 1. AVX-512 SIMD Euler Integration (250,000 Entities) ---
[AVX-512 Euler]:      28.36 ms for 1,000 frames | 0.0284 ms/frame | Throughput: 8814.52 Million entities/sec

--- 2. 64-Byte Aligned ECS Archetype Table Physics Update (250,000 Entities) ---
[ECS Archetype Table]: 65.96 ms for 1,000 updates | 0.0660 ms/frame | Throughput: 3789.91 Million entities/sec

--- 3. ECS SoA Query Traversal (250,000 Entities) ---
[ECS SoA Query]:       316.67 ms for 1,000 runs | 0.3167 ms/run | Throughput: 789.46 Million entities/sec (Checksum: 3.44E+010)

--- 4. AVX-512 16-Wide AABB Collision Check (100,000 Targets) ---
[AVX-512 AABB Col]:    12.04 ms for 1,000 runs | 0.0120 ms/run | Throughput: 8308.48 Million targets/sec

--- 5. DynamicBvh2D SAH Raycast (10,000 Bodies) ---
[DynamicBvh2D Ray]:    64.96 ms for 10,000 rays (10,000 hits) | 6.496 us/ray

--- 6. AudioMixer 32-Voice AVX-512 Stereo Mix (48kHz) ---
[AudioMixer 32-Voice]: 39.14 ms for 2,000 buffers (21.33s audio) | 0.0196 ms/buffer

--- 7. Real Hardware GPU Particle Step (100,000 Particles) ---
[CPU SIMD Vectorization (AVX-512 / AVX2 / AdvSimd)]: 1.24 ms for 50 steps | 0.025 ms/step (4034.21 M particles/sec)
[NVIDIA CUDA (NVIDIA GeForce RTX 4060 Laptop GPU)]: 40.98 ms for 50 steps | 0.820 ms/step (122.02 M particles/sec)
[AMD ROCm/HIP (AMD Radeon(TM) 890M Graphics)]: 824.09 ms for 50 steps | 16.482 ms/step (6.07 M particles/sec)
[Vulkan Compute (NVIDIA GeForce RTX 4060 Laptop GPU)]: 2102.00 ms for 50 steps | 42.040 ms/step (2.38 M particles/sec)

===============================================================================
  GLACIER.GAME PHYSICAL BENCHMARK COMPLETE
===============================================================================
```

Unit and integration test suite (`dotnet test Glacier.Game.slnx -c Release -p:NuGetAudit=false`): **102 passed, 0 failed, 0 skipped**.
