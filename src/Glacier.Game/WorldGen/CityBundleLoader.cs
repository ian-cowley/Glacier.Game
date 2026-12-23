namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;
using Glacier.Polaris;
using Glacier.Polaris.Data;

/// <summary>
/// Loads a .glaciercity archive back into canonical right-handed Z-up CityData and
/// spawns ECS entities into Glacier.Game using the single Z-up -> Y-up coordinate swizzle.
/// </summary>
public static class CityBundleLoader
{
    public static CityData Load(string bundlePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundlePath);
        string fullPath = Path.GetFullPath(bundlePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"City bundle not found: {fullPath}", fullPath);

        string tempDir = Path.Combine(Path.GetTempPath(), $"glaciercity_load_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var city = new CityData();
            using (var zip = ZipFile.OpenRead(fullPath))
            {
                ZipArchiveEntry? cityEntry = zip.GetEntry("city.json")
                    ?? throw new InvalidDataException("Bundle is missing required 'city.json'.");
                using (var s = cityEntry.Open())
                {
                    city.Blueprint = JsonSerializer.Deserialize(s, CityBlueprintJsonContext.Default.CityBlueprint)
                        ?? throw new InvalidDataException("Failed to deserialize 'city.json'.");
                }

                ZipArchiveEntry? matEntry = zip.GetEntry("materials.json");
                if (matEntry != null)
                {
                    using var s = matEntry.Open();
                    city.Materials = JsonSerializer.Deserialize(s, CityBlueprintJsonContext.Default.ListMaterialRecipe) ?? [];
                }

                ExtractIfPresent(zip, "buildings.parquet", Path.Combine(tempDir, "buildings.parquet"));
                ExtractIfPresent(zip, "instances.parquet", Path.Combine(tempDir, "instances.parquet"));
                ExtractIfPresent(zip, "roads.parquet", Path.Combine(tempDir, "roads.parquet"));
            }

            string bPath = Path.Combine(tempDir, "buildings.parquet");
            if (File.Exists(bPath)) ReadBuildings(bPath, city.Buildings);

            string iPath = Path.Combine(tempDir, "instances.parquet");
            if (File.Exists(iPath)) ReadInstances(iPath, city.Blueprint.QuantizationBounds, city.Instances);

            string rPath = Path.Combine(tempDir, "roads.parquet");
            if (File.Exists(rPath)) ReadRoads(rPath, city.Roads);

            return city;
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* best-effort cleanup */ }
        }
    }

    /// <summary>
    /// Spawns all city instances into the given Glacier.Game ECS World as Transform3D entities
    /// converted deterministically from canonical Z-up to Y-up.
    /// </summary>
    public static int SpawnIntoWorld(World world, CityData city)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(city);

        int count = city.Instances.Count;
        for (int i = 0; i < count; i++)
        {
            InstanceRecord inst = city.Instances[i];
            Transform3D tr = CityCoordinateFrame.ToGameTransform(in inst);
            Entity e = world.CreateEntity();
            world.AddComponent(e, in tr);
        }
        return count;
    }

    private static void ExtractIfPresent(ZipArchive zip, string entryName, string destPath)
    {
        ZipArchiveEntry? entry = zip.GetEntry(entryName);
        if (entry != null) entry.ExtractToFile(destPath, overwrite: true);
    }

    private static void ReadBuildings(string filePath, List<BuildingRecord> target)
    {
        DataFrame df = LazyFrame.ScanParquet(filePath).Collect().GetAwaiter().GetResult();
        if (df.RowCount == 0) return;

        var id = Col(df, "id");
        var cx = Col(df, "cx");
        var cy = Col(df, "cy");
        var z0 = Col(df, "z0");
        var wx = Col(df, "wx");
        var dy = Col(df, "dy");
        var hz = Col(df, "hz");
        var yaw = Col(df, "yaw");
        var arch = Col(df, "arch_id");
        var seed = Col(df, "seed");
        var rgba = Col(df, "rgba");

        for (int i = 0; i < df.RowCount; i++)
        {
            target.Add(new BuildingRecord(
                ReadInt32(id, i), ReadFloat(cx, i), ReadFloat(cy, i), ReadFloat(z0, i),
                ReadFloat(wx, i), ReadFloat(dy, i), ReadFloat(hz, i), ReadFloat(yaw, i),
                ReadUInt8(arch, i), ReadUInt32(seed, i), ReadUInt32(rgba, i)));
        }
    }

    private static void ReadInstances(string filePath, CityBounds bounds, List<InstanceRecord> target)
    {
        DataFrame df = LazyFrame.ScanParquet(filePath).Collect().GetAwaiter().GetResult();
        if (df.RowCount == 0) return;

        var qx = Col(df, "qx");
        var qy = Col(df, "qy");
        var qz = Col(df, "qz");
        var qrot = Col(df, "qrot");
        var qscale = Col(df, "qscale");
        var arch = Col(df, "arch_id");
        var colorLod = Col(df, "color_lod");

        for (int i = 0; i < df.RowCount; i++)
        {
            var q = new QuantizedInstance12(
                ReadUInt16(qx, i), ReadUInt16(qy, i), ReadUInt16(qz, i), ReadUInt16(qrot, i),
                ReadUInt8(qscale, i), ReadUInt8(arch, i), ReadUInt16(colorLod, i));
            target.Add(q.Dequantize(bounds));
        }
    }

    private static void ReadRoads(string filePath, List<RoadSegment> target)
    {
        DataFrame df = LazyFrame.ScanParquet(filePath).Collect().GetAwaiter().GetResult();
        if (df.RowCount == 0) return;

        var id = Col(df, "id");
        var x0 = Col(df, "x0");
        var y0 = Col(df, "y0");
        var x1 = Col(df, "x1");
        var y1 = Col(df, "y1");
        var width = Col(df, "width");
        var z = Col(df, "z");
        var kind = Col(df, "kind");

        for (int i = 0; i < df.RowCount; i++)
        {
            target.Add(new RoadSegment(
                ReadInt32(id, i), ReadFloat(x0, i), ReadFloat(y0, i),
                ReadFloat(x1, i), ReadFloat(y1, i), ReadFloat(width, i),
                ReadFloat(z, i), ReadUInt8(kind, i)));
        }
    }

    private static ISeries Col(DataFrame df, string name)
        => df.Columns.FirstOrDefault(c => c.Name == name)
            ?? throw new InvalidDataException($"Parquet table is missing column '{name}'.");

    private static float ReadFloat(ISeries col, int i) => col switch
    {
        Float32Series f32 => f32.Memory.Span[i],
        Float64Series f64 => (float)f64.Memory.Span[i],
        _ => throw new InvalidDataException($"Column '{col.Name}' expected float series, got {col.GetType().Name}.")
    };

    private static int ReadInt32(ISeries col, int i) => col switch
    {
        Int32Series s => s.Memory.Span[i],
        Int64Series s => (int)s.Memory.Span[i],
        UInt32Series s => unchecked((int)s.Memory.Span[i]),
        _ => throw new InvalidDataException($"Column '{col.Name}' expected int32 series, got {col.GetType().Name}.")
    };

    private static uint ReadUInt32(ISeries col, int i) => col switch
    {
        UInt32Series s => s.Memory.Span[i],
        Int32Series s => unchecked((uint)s.Memory.Span[i]),
        Int64Series s => unchecked((uint)s.Memory.Span[i]),
        _ => throw new InvalidDataException($"Column '{col.Name}' expected uint32 series, got {col.GetType().Name}.")
    };

    private static ushort ReadUInt16(ISeries col, int i) => col switch
    {
        UInt16Series s => s.Memory.Span[i],
        Int32Series s => unchecked((ushort)s.Memory.Span[i]),
        UInt32Series s => unchecked((ushort)s.Memory.Span[i]),
        Int64Series s => unchecked((ushort)s.Memory.Span[i]),
        _ => throw new InvalidDataException($"Column '{col.Name}' expected uint16 series, got {col.GetType().Name}.")
    };

    private static byte ReadUInt8(ISeries col, int i) => col switch
    {
        UInt8Series s => s.Memory.Span[i],
        Int32Series s => unchecked((byte)s.Memory.Span[i]),
        UInt32Series s => unchecked((byte)s.Memory.Span[i]),
        Int64Series s => unchecked((byte)s.Memory.Span[i]),
        _ => throw new InvalidDataException($"Column '{col.Name}' expected uint8 series, got {col.GetType().Name}.")
    };
}
