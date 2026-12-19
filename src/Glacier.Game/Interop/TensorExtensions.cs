namespace Glacier.Game.Interop;

using System;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;
using Glacier.Gpu.Common;
using Glacier.Tensor.Core;

/// <summary>
/// High-performance interoperability extensions between Glacier.Game ECS and Glacier.Tensor.
/// Delivers zero-allocation batch tensor observation extraction, chunked SIMD copying,
/// and zero-PCIe-roundtrip DeviceResidentTensor RL observation/action pipelines.
/// </summary>
public static unsafe class TensorExtensions
{
    /// <summary>
    /// Extracts entity positions and velocities into a newly allocated 2D float tensor of shape [N, 4] (X, Y, Vx, Vy).
    /// </summary>
    public static Tensor<float> ToObservationTensor(this World world, ReadOnlySpan<Entity> entities)
    {
        var tensor = new Tensor<float>(entities.Length, 4);
        FillObservationTensor(world, entities, new Span<float>(tensor.DataPointer, checked(entities.Length * 4)));
        return tensor;
    }

    /// <summary>
    /// Zero-allocation overload writing [N, 4] observations (X, Y, Vx, Vy) into a pre-allocated destination span.
    /// </summary>
    public static void FillObservationTensor(this World world, ReadOnlySpan<Entity> entities, Span<float> destination)
    {
        ArgumentNullException.ThrowIfNull(world);
        int count = entities.Length;
        int required = checked(count * 4);
        if (destination.Length < required)
            throw new ArgumentException($"Destination span length {destination.Length} is smaller than required {required}.", nameof(destination));

        for (int i = 0; i < count; i++)
        {
            Entity e = entities[i];
            float x = 0f, y = 0f, vx = 0f, vy = 0f;

            if (world.TryGetEntityRecord(e.Id, out var tbl, out int row) && tbl != null && world.IsAlive(e))
            {
                if (tbl.Archetype.Mask.Has(ComponentType<Position2D>.Id))
                {
                    ref readonly Position2D pos = ref tbl.GetComponent<Position2D>(row);
                    x = pos.X;
                    y = pos.Y;
                }
                if (tbl.Archetype.Mask.Has(ComponentType<Velocity2D>.Id))
                {
                    ref readonly Velocity2D vel = ref tbl.GetComponent<Velocity2D>(row);
                    vx = vel.X;
                    vy = vel.Y;
                }
            }

            int rowOffset = i * 4;
            destination[rowOffset + 0] = x;
            destination[rowOffset + 1] = y;
            destination[rowOffset + 2] = vx;
            destination[rowOffset + 3] = vy;
        }
    }

    /// <summary>
    /// Zero-allocation archetype-chunk sequential overload packing all (Position2D, Velocity2D) entities
    /// into a [TotalCount, 4] observation span without per-entity random lookups.
    /// </summary>
    public static int FillObservationTensor(this World world, Span<float> destination)
    {
        ArgumentNullException.ThrowIfNull(world);
        var query = world.Query<Position2D, Velocity2D>();
        int required = checked(query.TotalCount * 4);
        if (destination.Length < required)
            throw new ArgumentException($"Destination span length {destination.Length} is smaller than required {required}.", nameof(destination));

        int written = 0;
        foreach (var chunk in query)
        {
            var pos = chunk.Component1Span;
            var vel = chunk.Component2Span;
            for (int i = 0; i < chunk.Count; i++)
            {
                int o = written * 4;
                destination[o + 0] = pos[i].X;
                destination[o + 1] = pos[i].Y;
                destination[o + 2] = vel[i].X;
                destination[o + 3] = vel[i].Y;
                written++;
            }
        }
        return written;
    }

    public static void FillObservationTensor(this World world, Tensor<float> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        FillObservationTensor(world, new Span<float>(destination.DataPointer, checked((int)destination.ElementCount)));
    }

    /// <summary>
    /// Applies action velocities from a 2D tensor of shape [N, 2] directly to entity Velocity2D components.
    /// </summary>
    public static void ApplyActionTensor(this World world, ReadOnlySpan<Entity> entities, Tensor<float> actions)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(actions);
        int count = entities.Length;
        if (actions.Rank < 2 || actions.Shape[0] < count || actions.Shape[1] < 2)
        {
            throw new ArgumentException($"Action tensor must have rank >= 2 and shape at least [{count}, 2].", nameof(actions));
        }

        float* ptr = actions.DataPointer;
        for (int i = 0; i < count; i++)
        {
            Entity e = entities[i];
            int rowOffset = i * 2;
            float vx = ptr[rowOffset + 0];
            float vy = ptr[rowOffset + 1];

            if (world.HasComponent<Velocity2D>(e))
            {
                ref Velocity2D vel = ref world.GetComponentMut<Velocity2D>(e);
                vel.X = vx;
                vel.Y = vy;
            }
            else
            {
                world.AddComponent(e, new Velocity2D(vx, vy));
            }
        }
    }

    /// <summary>
    /// Zero-allocation chunk-sequential action scatter over all (Position2D, Velocity2D) entities.
    /// </summary>
    public static int ApplyActionTensor(this World world, ReadOnlySpan<float> actionsFlat)
    {
        ArgumentNullException.ThrowIfNull(world);
        var query = world.Query<Position2D, Velocity2D>();
        int required = checked(query.TotalCount * 2);
        if (actionsFlat.Length < required)
            throw new ArgumentException($"Action span length {actionsFlat.Length} is smaller than {required}.", nameof(actionsFlat));

        int idx = 0;
        uint tick = world.Tick;
        foreach (var chunk in query)
        {
            var vel = chunk.Component2Span;
            for (int i = 0; i < chunk.Count; i++)
            {
                int o = idx * 2;
                vel[i].X = actionsFlat[o + 0];
                vel[i].Y = actionsFlat[o + 1];
                idx++;
            }
            chunk.MarkChanged<Velocity2D>(tick);
        }
        return idx;
    }

    /// <summary>
    /// Packs GPU-resident particle state directly into a <see cref="DeviceResidentTensor{T}"/> [N, 4]
    /// with zero PCIe host round-trip.
    /// </summary>
    public static DeviceResidentTensor<float> PackDeviceObservations(
        this GpuGameBridge bridge,
        GpuBuffer<float> devPositions,
        GpuBuffer<float> devVelocities,
        int particleCount,
        DeviceResidentTensor<float>? reuseOutput = null)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(devPositions);
        ArgumentNullException.ThrowIfNull(devVelocities);
        if (bridge.ActiveTarget != GpuComputeTarget.Cuda)
            throw new NotSupportedException("PackDeviceObservations currently requires active CUDA GpuGameBridge.");
        if (particleCount < 0) throw new ArgumentOutOfRangeException(nameof(particleCount));
        long requiredPairs = particleCount * 2L;
        if (devPositions.ElementCount < requiredPairs)
            throw new ArgumentException($"devPositions length {devPositions.ElementCount} is smaller than required {requiredPairs}.", nameof(devPositions));
        if (devVelocities.ElementCount < requiredPairs)
            throw new ArgumentException($"devVelocities length {devVelocities.ElementCount} is smaller than required {requiredPairs}.", nameof(devVelocities));

        DeviceResidentTensor<float> output;
        if (reuseOutput != null && reuseOutput.ElementCount >= particleCount * 4L)
        {
            output = reuseOutput;
        }
        else
        {
            var buf = GpuBuffer<float>.AllocateCuda(checked(particleCount * 4));
            var shape = Shape8.Create(particleCount, 4);
            var strides = Shape8.ComputeContiguousStrides(shape);
            output = new DeviceResidentTensor<float>(buf, shape, strides);
        }

        bridge.PackObservationsCuda(devPositions.DevicePointer, devVelocities.DevicePointer, output.DevicePointer, particleCount);
        return output;
    }

    /// <summary>
    /// Scatters a <see cref="DeviceResidentTensor{T}"/> [N, 2] action batch directly into a GPU velocity buffer in VRAM.
    /// </summary>
    public static void ApplyDeviceActions(
        this GpuGameBridge bridge,
        DeviceResidentTensor<float> actions,
        GpuBuffer<float> devVelocities,
        int particleCount)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(devVelocities);
        if (bridge.ActiveTarget != GpuComputeTarget.Cuda)
            throw new NotSupportedException("ApplyDeviceActions currently requires active CUDA GpuGameBridge.");
        if (particleCount < 0) throw new ArgumentOutOfRangeException(nameof(particleCount));
        long requiredPairs = particleCount * 2L;
        if (actions.ElementCount < requiredPairs)
            throw new ArgumentException($"actions length {actions.ElementCount} is smaller than required {requiredPairs}.", nameof(actions));
        if (devVelocities.ElementCount < requiredPairs)
            throw new ArgumentException($"devVelocities length {devVelocities.ElementCount} is smaller than required {requiredPairs}.", nameof(devVelocities));

        bridge.ApplyActionsCuda(actions.DevicePointer, devVelocities.DevicePointer, particleCount);
    }
}
