# Changelog

All notable changes to `Glacier.Game` are documented in this file.

## [1.2.3]

- Aligned `Glacier.Desktop` (`1.2.5`) and `Glacier.Tensor` (`1.2.0`) package dependencies.

## [1.2.2]

- Aligned `Glacier.Desktop` (`1.2.4`), `Glacier.Gpu` (`1.3.0`), `Glacier.Polaris` (`1.2.7`), and `Glacier.Tensor` (`1.1.4`) package dependencies.

## [1.2.1]

- Added post-dispose `ObjectDisposedException` guards on `ArchetypeTable` methods and corresponding unit tests.
- Extended `Glacier.Game.Benchmarks --standalone` with `CollisionKernels.CheckCollisionsAvx512` throughput verification.
- Standardized repository documentation (`README.md`, `docs/manual.md`, `docs/architecture.md`, `docs/benchmarks.md`) to reflect `Glacier.Desktop` HAL wiring and verified Release benchmarks.

## [1.2.0]

- Adopted `Glacier.Desktop` for windowing, input, swapchain presentation, and audio device abstraction.
- Added `PolarisExtensions` (`ExportToDataFrame` / `ImportFromDataFrame`), `TensorExtensions` (`ToObservationTensor` / `ApplyActionTensor`), and `GpuGameBridge` interop.

## [1.1.0]

- Added `CollisionSystem` with `SpatialGrid2D` broadphase hashing, stamped neighbor deduplication, and `CollisionKernels.CheckCollisionsAvx512`.
- Added `PhysicsKernels` and `SimdPhysicsSystem` with 64-byte aligned `ArchetypeTable` storage.
