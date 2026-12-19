namespace Glacier.Game.Interop;

using System;
using System.Linq;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;
using Glacier.Polaris;
using Glacier.Polaris.Data;

/// <summary>
/// High-performance zero-boxing interoperability extensions between Glacier.Game ECS and Glacier.Polaris DataFrames.
/// </summary>
public static class PolarisExtensions
{
    /// <summary>
    /// Exports specified entity positions and velocities into a columnar Glacier.Polaris DataFrame.
    /// </summary>
    public static DataFrame ExportToDataFrame(this World world, ReadOnlySpan<Entity> entities)
    {
        ArgumentNullException.ThrowIfNull(world);
        int count = entities.Length;
        var idSeries = new Int32Series("EntityId", count);
        var xSeries = new Float32Series("X", count);
        var ySeries = new Float32Series("Y", count);
        var vxSeries = new Float32Series("Vx", count);
        var vySeries = new Float32Series("Vy", count);

        Span<int> ids = idSeries.Memory.Span;
        Span<float> xs = xSeries.Memory.Span;
        Span<float> ys = ySeries.Memory.Span;
        Span<float> vxs = vxSeries.Memory.Span;
        Span<float> vys = vySeries.Memory.Span;

        for (int i = 0; i < count; i++)
        {
            Entity e = entities[i];
            ids[i] = e.Id;

            if (world.TryGetEntityRecord(e.Id, out var tbl, out int row) && tbl != null && world.IsAlive(e))
            {
                if (tbl.Archetype.Mask.Has(ComponentType<Position2D>.Id))
                {
                    ref readonly Position2D pos = ref tbl.GetComponent<Position2D>(row);
                    xs[i] = pos.X;
                    ys[i] = pos.Y;
                }
                if (tbl.Archetype.Mask.Has(ComponentType<Velocity2D>.Id))
                {
                    ref readonly Velocity2D vel = ref tbl.GetComponent<Velocity2D>(row);
                    vxs[i] = vel.X;
                    vys[i] = vel.Y;
                }
            }
        }

        return new DataFrame([idSeries, xSeries, ySeries, vxSeries, vySeries]);
    }

    /// <summary>
    /// Exports all entities matching (Position2D, Velocity2D) sequentially by archetype chunk into a DataFrame.
    /// </summary>
    public static DataFrame ExportToDataFrame(this World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        var query = world.Query<Position2D, Velocity2D>();
        int count = query.TotalCount;

        var idSeries = new Int32Series("EntityId", count);
        var xSeries = new Float32Series("X", count);
        var ySeries = new Float32Series("Y", count);
        var vxSeries = new Float32Series("Vx", count);
        var vySeries = new Float32Series("Vy", count);

        Span<int> ids = idSeries.Memory.Span;
        Span<float> xs = xSeries.Memory.Span;
        Span<float> ys = ySeries.Memory.Span;
        Span<float> vxs = vxSeries.Memory.Span;
        Span<float> vys = vySeries.Memory.Span;

        int cursor = 0;
        foreach (var chunk in query)
        {
            var ents = chunk.Entities;
            var pos = chunk.Component1Span;
            var vel = chunk.Component2Span;
            for (int i = 0; i < chunk.Count; i++)
            {
                ids[cursor] = ents[i].Id;
                xs[cursor] = pos[i].X;
                ys[cursor] = pos[i].Y;
                vxs[cursor] = vel[i].X;
                vys[cursor] = vel[i].Y;
                cursor++;
            }
        }

        return new DataFrame([idSeries, xSeries, ySeries, vxSeries, vySeries]);
    }

    /// <summary>
    /// Spawns entities into the ECS World from a Glacier.Polaris DataFrame using typed span access with zero boxing.
    /// </summary>
    public static int ImportFromDataFrame(this World world, DataFrame df)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(df);

        var xCol = df.Columns.FirstOrDefault(c => c.Name == "X")
            ?? throw new ArgumentException("DataFrame is missing 'X' column.");
        var yCol = df.Columns.FirstOrDefault(c => c.Name == "Y")
            ?? throw new ArgumentException("DataFrame is missing 'Y' column.");
        var vxCol = df.Columns.FirstOrDefault(c => c.Name == "Vx");
        var vyCol = df.Columns.FirstOrDefault(c => c.Name == "Vy");

        int rowCount = xCol.Length;
        if (rowCount == 0) return 0;
        if (yCol.Length < rowCount)
            throw new ArgumentException($"Column 'Y' length {yCol.Length} is smaller than 'X' length {rowCount}.", nameof(df));
        if (vxCol != null && vxCol.Length < rowCount)
            throw new ArgumentException($"Column 'Vx' length {vxCol.Length} is smaller than 'X' length {rowCount}.", nameof(df));
        if (vyCol != null && vyCol.Length < rowCount)
            throw new ArgumentException($"Column 'Vy' length {vyCol.Length} is smaller than 'X' length {rowCount}.", nameof(df));

        float[]? rentedX = null, rentedY = null, rentedVx = null, rentedVy = null;
        ReadOnlySpan<float> xSpan = GetFloatSpan(xCol, ref rentedX);
        ReadOnlySpan<float> ySpan = GetFloatSpan(yCol, ref rentedY);
        ReadOnlySpan<float> vxSpan = vxCol != null ? GetFloatSpan(vxCol, ref rentedVx) : ReadOnlySpan<float>.Empty;
        ReadOnlySpan<float> vySpan = vyCol != null ? GetFloatSpan(vyCol, ref rentedVy) : ReadOnlySpan<float>.Empty;

        bool hasVx = !vxSpan.IsEmpty;
        bool hasVy = !vySpan.IsEmpty;

        for (int i = 0; i < rowCount; i++)
        {
            float vx = hasVx ? vxSpan[i] : 0f;
            float vy = hasVy ? vySpan[i] : 0f;
            world.CreateEntity(new Position2D(xSpan[i], ySpan[i]), new Velocity2D(vx, vy));
        }

        return rowCount;
    }

    private static ReadOnlySpan<float> GetFloatSpan(ISeries col, ref float[]? fallbackBuf)
    {
        if (col is Float32Series f32) return f32.Memory.Span.Slice(0, f32.Length);

        int len = col.Length;
        fallbackBuf = new float[len];
        if (col is Float64Series f64)
        {
            var src = f64.Memory.Span;
            for (int i = 0; i < len; i++) fallbackBuf[i] = (float)src[i];
            return fallbackBuf;
        }
        if (col is Int32Series i32)
        {
            var src = i32.Memory.Span;
            for (int i = 0; i < len; i++) fallbackBuf[i] = src[i];
            return fallbackBuf;
        }
        if (col is Int64Series i64)
        {
            var src = i64.Memory.Span;
            for (int i = 0; i < len; i++) fallbackBuf[i] = src[i];
            return fallbackBuf;
        }

        throw new NotSupportedException($"Column '{col.Name}' type '{col.DataType.Name}' is not a supported numeric series (Float32/Float64/Int32/Int64).");
    }
}
