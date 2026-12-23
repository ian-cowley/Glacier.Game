namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Glacier.Polaris;
using Glacier.Polaris.Data;

/// <summary>
/// Writes deterministic .glaciercity archives (Parquet tables via Glacier.Polaris + AOT-safe JSON + Sculta kit)
/// and binary Float32Array scene exports for Baku (Blender 5.3 Geometry Nodes instancing).
/// </summary>
public static class CityBundleWriter
{
    public static long WriteBundle(
        CityData city,
        string bundlePath,
        string? kitDirectory = null,
        string? glbCacheDirectory = null,
        bool includeGlbCache = false)
    {
        ArgumentNullException.ThrowIfNull(city);
        ArgumentException.ThrowIfNullOrWhiteSpace(bundlePath);

        string fullBundlePath = Path.GetFullPath(bundlePath);
        string? parentDir = Path.GetDirectoryName(fullBundlePath);
        if (!string.IsNullOrEmpty(parentDir)) Directory.CreateDirectory(parentDir);

        string tempDir = Path.Combine(Path.GetTempPath(), $"glaciercity_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            string buildingsPq = Path.Combine(tempDir, "buildings.parquet");
            string instancesPq = Path.Combine(tempDir, "instances.parquet");
            string roadsPq = Path.Combine(tempDir, "roads.parquet");

            WriteBuildingsParquet(city, buildingsPq);
            WriteInstancesParquet(city, instancesPq);
            WriteRoadsParquet(city, roadsPq);

            using (var fs = File.Create(fullBundlePath))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                WriteJsonEntry(zip, "city.json", JsonSerializer.SerializeToUtf8Bytes(city.Blueprint, CityBlueprintJsonContext.Default.CityBlueprint));
                WriteJsonEntry(zip, "materials.json", JsonSerializer.SerializeToUtf8Bytes(city.Materials, CityBlueprintJsonContext.Default.ListMaterialRecipe));

                zip.CreateEntryFromFile(buildingsPq, "buildings.parquet", CompressionLevel.SmallestSize);
                zip.CreateEntryFromFile(instancesPq, "instances.parquet", CompressionLevel.SmallestSize);
                zip.CreateEntryFromFile(roadsPq, "roads.parquet", CompressionLevel.SmallestSize);

                if (!string.IsNullOrEmpty(kitDirectory) && Directory.Exists(kitDirectory))
                {
                    foreach (string scultaFile in Directory.EnumerateFiles(kitDirectory, "*.sculta"))
                    {
                        string entryName = $"kit/{Path.GetFileName(scultaFile)}";
                        zip.CreateEntryFromFile(scultaFile, entryName, CompressionLevel.SmallestSize);
                    }
                }

                if (includeGlbCache && !string.IsNullOrEmpty(glbCacheDirectory) && Directory.Exists(glbCacheDirectory))
                {
                    foreach (string glbFile in Directory.EnumerateFiles(glbCacheDirectory, "*.glb"))
                    {
                        string entryName = $"cache/{Path.GetFileName(glbFile)}";
                        zip.CreateEntryFromFile(glbFile, entryName, CompressionLevel.SmallestSize);
                    }
                }
            }

            return new FileInfo(fullBundlePath).Length;
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* best-effort cleanup */ }
        }
    }

    /// <summary>
    /// Exports island geometry JSON + packed little-endian Float32Array (12 floats / 48 B per instance)
    /// for high-speed Baku (Blender 5.3) Geometry Nodes point-cloud instancing.
    /// When <paramref name="maxBakuInstances"/> is &gt; 0, keeps 100% of buildings, landmarks, boats,
    /// foliage, and waterfront props first, then fills remaining budget with stratified vehicles/clutter.
    /// </summary>
    public static void ExportBakuSceneData(CityData city, string outputDir, int maxBakuInstances = 0)
    {
        ArgumentNullException.ThrowIfNull(city);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDir);
        Directory.CreateDirectory(outputDir);

        List<InstanceRecord> exportList = SelectForBaku(city.Instances, maxBakuInstances);

        var meta = new IslandMeta
        {
            Name = city.Blueprint.Name,
            SeawallElevationZ = city.Blueprint.SeawallElevationZ,
            SunElevationDeg = city.Blueprint.SunElevationDeg,
            SunAzimuthDeg = city.Blueprint.SunAzimuthDeg,
            CoastlineXy = FlattenPoints(city.Coastline),
            ReefXy = FlattenPoints(city.ReefPolygon),
            HarbourBasinXy = FlattenPoints(city.HarbourBasin),
            BuildingCount = city.Buildings.Count,
            InstanceCount = exportList.Count,
            InstanceFloatStride = 12,
            Archetypes = city.Blueprint.Archetypes
        };

        foreach (PierBlock p in city.Piers)
        {
            meta.Piers.Add(new PierMeta
            {
                Name = p.Name,
                CenterX = p.CenterX,
                CenterY = p.CenterY,
                WidthX = p.WidthX,
                DepthY = p.DepthY,
                TopZ = p.TopZ
            });
        }

        foreach (RoadSegment r in city.Roads)
        {
            meta.Roads.Add(new RoadMeta
            {
                StartX = r.StartX,
                StartY = r.StartY,
                EndX = r.EndX,
                EndY = r.EndY,
                Width = r.Width,
                Z = r.Z,
                Kind = r.Kind
            });
        }

        string metaPath = Path.Combine(outputDir, "island_meta.json");
        File.WriteAllBytes(metaPath, JsonSerializer.SerializeToUtf8Bytes(meta, CityBlueprintJsonContext.Default.IslandMeta));

        string binPath = Path.Combine(outputDir, "instances_baku.bin");
        float[] packed = new float[exportList.Count * 12];
        for (int i = 0; i < exportList.Count; i++)
        {
            InstanceRecord inst = exportList[i];
            ColorRgb rgb = CityCoordinateFrame.UnpackRgb(inst.PackedRgba);
            int o = i * 12;
            packed[o + 0] = inst.X;
            packed[o + 1] = inst.Y;
            packed[o + 2] = inst.Z;
            packed[o + 3] = inst.YawRadians;
            packed[o + 4] = inst.ScaleX;
            packed[o + 5] = inst.ScaleY;
            packed[o + 6] = inst.ScaleZ;
            packed[o + 7] = inst.ArchetypeId;
            packed[o + 8] = rgb.R;
            packed[o + 9] = rgb.G;
            packed[o + 10] = rgb.B;
            packed[o + 11] = inst.Roughness;
        }

        byte[] bytes = new byte[packed.Length * sizeof(float)];
        Buffer.BlockCopy(packed, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(binPath, bytes);
    }

    private static List<InstanceRecord> SelectForBaku(List<InstanceRecord> all, int maxCount)
    {
        if (maxCount <= 0 || all.Count <= maxCount)
            return all;

        // Keep 100% of buildings, landmarks, boats (0..43), and palms/lamps (52..56).
        var selected = new List<InstanceRecord>(Math.Min(maxCount, all.Count));
        var secondary = new List<InstanceRecord>();
        for (int i = 0; i < all.Count; i++)
        {
            byte a = all[i].ArchetypeId;
            if (a <= 43 || (a >= 52 && a <= 56))
                selected.Add(all[i]);
            else
                secondary.Add(all[i]);
        }

        int budget = maxCount - selected.Count;
        if (budget <= 0) return selected;

        if (secondary.Count <= budget)
        {
            selected.AddRange(secondary);
            return selected;
        }

        // Deterministic stride sampling across secondary clutter/vehicles.
        double step = (double)secondary.Count / budget;
        for (int k = 0; k < budget; k++)
        {
            int idx = (int)Math.Min(secondary.Count - 1, Math.Floor(k * step));
            selected.Add(secondary[idx]);
        }
        return selected;
    }

    private static float[] FlattenPoints(List<Point2F> pts)
    {
        float[] arr = new float[pts.Count * 2];
        for (int i = 0; i < pts.Count; i++)
        {
            arr[i * 2 + 0] = pts[i].X;
            arr[i * 2 + 1] = pts[i].Y;
        }
        return arr;
    }

    private static void WriteJsonEntry(ZipArchive zip, string entryName, byte[] utf8Bytes)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.SmallestSize);
        using var s = entry.Open();
        s.Write(utf8Bytes, 0, utf8Bytes.Length);
    }

    private static void WriteBuildingsParquet(CityData city, string filePath)
    {
        int n = city.Buildings.Count;
        var id = new Int32Series("id", n);
        var cx = new Float32Series("cx", n);
        var cy = new Float32Series("cy", n);
        var z0 = new Float32Series("z0", n);
        var wx = new Float32Series("wx", n);
        var dy = new Float32Series("dy", n);
        var hz = new Float32Series("hz", n);
        var yaw = new Float32Series("yaw", n);
        var archId = new UInt8Series("arch_id", n);
        var seed = new UInt32Series("seed", n);
        var rgba = new UInt32Series("rgba", n);

        for (int i = 0; i < n; i++)
        {
            BuildingRecord b = city.Buildings[i];
            id.Memory.Span[i] = b.Id;
            cx.Memory.Span[i] = b.CenterX;
            cy.Memory.Span[i] = b.CenterY;
            z0.Memory.Span[i] = b.Z0;
            wx.Memory.Span[i] = b.WidthX;
            dy.Memory.Span[i] = b.DepthY;
            hz.Memory.Span[i] = b.HeightZ;
            yaw.Memory.Span[i] = b.YawRadians;
            archId.Memory.Span[i] = b.ArchetypeId;
            seed.Memory.Span[i] = b.Seed;
            rgba.Memory.Span[i] = b.PackedRgba;
        }

        var df = new DataFrame([id, cx, cy, z0, wx, dy, hz, yaw, archId, seed, rgba]);
        df.WriteParquet(filePath);
    }

    private static void WriteInstancesParquet(CityData city, string filePath)
    {
        int n = city.Instances.Count;
        CityBounds bounds = city.Blueprint.QuantizationBounds;

        // Quantize and sort by (ArchId, QX >> 5, QY >> 5) for maximal Parquet + ZIP spatial compression.
        var quantized = new QuantizedInstance12[n];
        for (int i = 0; i < n; i++)
        {
            InstanceRecord inst = city.Instances[i];
            quantized[i] = QuantizedInstance12.Quantize(in inst, bounds);
        }
        Array.Sort(quantized, static (a, b) =>
        {
            int c = a.ArchId.CompareTo(b.ArchId);
            if (c != 0) return c;
            c = (a.QX >> 5).CompareTo(b.QX >> 5);
            if (c != 0) return c;
            return (a.QY >> 5).CompareTo(b.QY >> 5);
        });

        var qx = new UInt16Series("qx", n);
        var qy = new UInt16Series("qy", n);
        var qz = new UInt16Series("qz", n);
        var qrot = new UInt16Series("qrot", n);
        var qscale = new UInt8Series("qscale", n);
        var archId = new UInt8Series("arch_id", n);
        var colorLod = new UInt16Series("color_lod", n);

        for (int i = 0; i < n; i++)
        {
            QuantizedInstance12 q = quantized[i];
            qx.Memory.Span[i] = q.QX;
            qy.Memory.Span[i] = q.QY;
            qz.Memory.Span[i] = q.QZ;
            qrot.Memory.Span[i] = q.QRot;
            qscale.Memory.Span[i] = q.QScale;
            archId.Memory.Span[i] = q.ArchId;
            colorLod.Memory.Span[i] = q.ColorLod;
        }

        var df = new DataFrame([qx, qy, qz, qrot, qscale, archId, colorLod]);
        df.WriteParquet(filePath);
    }

    private static void WriteRoadsParquet(CityData city, string filePath)
    {
        int n = city.Roads.Count;
        var id = new Int32Series("id", n);
        var x0 = new Float32Series("x0", n);
        var y0 = new Float32Series("y0", n);
        var x1 = new Float32Series("x1", n);
        var y1 = new Float32Series("y1", n);
        var width = new Float32Series("width", n);
        var z = new Float32Series("z", n);
        var kind = new UInt8Series("kind", n);

        for (int i = 0; i < n; i++)
        {
            RoadSegment r = city.Roads[i];
            id.Memory.Span[i] = r.Id;
            x0.Memory.Span[i] = r.StartX;
            y0.Memory.Span[i] = r.StartY;
            x1.Memory.Span[i] = r.EndX;
            y1.Memory.Span[i] = r.EndY;
            width.Memory.Span[i] = r.Width;
            z.Memory.Span[i] = r.Z;
            kind.Memory.Span[i] = r.Kind;
        }

        var df = new DataFrame([id, x0, y0, x1, y1, width, z, kind]);
        df.WriteParquet(filePath);
    }
}
