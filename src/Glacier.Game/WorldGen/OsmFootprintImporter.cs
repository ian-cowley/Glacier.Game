namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Glacier.Game.Physics;

/// <summary>
/// AOT-safe OpenStreetMap GeoJSON FeatureCollection importer projecting WGS84 (lon, lat)
/// building polygons and highway polylines into canonical right-handed Z-up meters.
/// </summary>
public static class OsmFootprintImporter
{
    private const double EarthMetersPerDegLat = 111320.0;

    public static CityData ImportGeoJson(
        string geoJson,
        double originLon,
        double originLat,
        CityBlueprint? blueprint = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(geoJson);
        CityBlueprint bp = blueprint ?? CityBlueprint.CreateMaleMaldivesPhase0(seed: 1901);
        var rng = new CityRng(bp.Seed);
        var city = new CityData
        {
            Blueprint = bp,
            Materials = CityBlueprint.CreateDefaultMaterialRecipes()
        };

        double cosLat = Math.Cos(originLat * Math.PI / 180.0);
        double metersPerDegLon = EarthMetersPerDegLat * Math.Max(0.01, cosLat);

        Point2F Project(double lon, double lat) => new(
            (float)((lon - originLon) * metersPerDegLon),
            (float)((lat - originLat) * EarthMetersPerDegLat));

        using var doc = JsonDocument.Parse(geoJson);
        if (!doc.RootElement.TryGetProperty("features", out JsonElement features) || features.ValueKind != JsonValueKind.Array)
            return city;

        using var scatter = new CollisionFreeScatterer(roadCellSize: 24f, bvhCapacity: 4096);
        int roadId = 0;
        int buildingId = 0;

        // First pass: import roads so buildings avoid road intrusions.
        foreach (JsonElement feat in features.EnumerateArray())
        {
            if (!feat.TryGetProperty("geometry", out JsonElement geom) || !feat.TryGetProperty("properties", out JsonElement props))
                continue;
            if (!props.TryGetProperty("highway", out JsonElement hwElem) || hwElem.ValueKind != JsonValueKind.String)
                continue;
            if (!geom.TryGetProperty("type", out JsonElement typeElem) || typeElem.GetString() != "LineString")
                continue;
            if (!geom.TryGetProperty("coordinates", out JsonElement coords) || coords.ValueKind != JsonValueKind.Array)
                continue;

            string hwTag = hwElem.GetString() ?? "residential";
            float width = hwTag is "primary" or "trunk" or "secondary" ? 9.5f : hwTag is "tertiary" ? 7.5f : 5.4f;
            byte kind = hwTag is "primary" or "trunk" ? (byte)2 : hwTag is "secondary" or "tertiary" ? (byte)1 : (byte)0;

            Point2F? prev = null;
            foreach (JsonElement pt in coords.EnumerateArray())
            {
                if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() < 2) continue;
                Point2F cur = Project(pt[0].GetDouble(), pt[1].GetDouble());
                if (prev.HasValue)
                {
                    var seg = new RoadSegment(roadId++, prev.Value.X, prev.Value.Y, cur.X, cur.Y, width, bp.SeawallElevationZ + 0.04f, kind);
                    city.Roads.Add(seg);
                    scatter.AddRoadSegment(in seg, extraClearance: 0.25f);
                }
                prev = cur;
            }
        }

        // Second pass: import building footprints.
        foreach (JsonElement feat in features.EnumerateArray())
        {
            if (!feat.TryGetProperty("geometry", out JsonElement geom) || !feat.TryGetProperty("properties", out JsonElement props))
                continue;
            if (!props.TryGetProperty("building", out JsonElement bTag) || bTag.ValueKind == JsonValueKind.Null)
                continue;
            if (!geom.TryGetProperty("type", out JsonElement typeElem) || typeElem.GetString() != "Polygon")
                continue;
            if (!geom.TryGetProperty("coordinates", out JsonElement rings) || rings.ValueKind != JsonValueKind.Array || rings.GetArrayLength() == 0)
                continue;

            JsonElement outer = rings[0];
            var pts = new List<Point2F>(outer.GetArrayLength());
            foreach (JsonElement pt in outer.EnumerateArray())
            {
                if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() < 2) continue;
                pts.Add(Project(pt[0].GetDouble(), pt[1].GetDouble()));
            }
            if (pts.Count < 3) continue;
            // Remove closing duplicate vertex if present.
            if (pts.Count > 3 && MathF.Abs(pts[0].X - pts[^1].X) < 1e-4f && MathF.Abs(pts[0].Y - pts[^1].Y) < 1e-4f)
                pts.RemoveAt(pts.Count - 1);

            float cx = 0f, cy = 0f;
            float longestLenSq = 0f;
            float yaw = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                cx += pts[i].X;
                cy += pts[i].Y;
                Point2F next = pts[(i + 1) % pts.Count];
                float dx = next.X - pts[i].X;
                float dy = next.Y - pts[i].Y;
                float l2 = dx * dx + dy * dy;
                if (l2 > longestLenSq)
                {
                    longestLenSq = l2;
                    yaw = MathF.Atan2(dy, dx);
                }
            }
            cx /= pts.Count;
            cy /= pts.Count;

            // Project vertices onto oriented axes to extract width/depth.
            float cosY = MathF.Cos(-yaw);
            float sinY = MathF.Sin(-yaw);
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            for (int i = 0; i < pts.Count; i++)
            {
                float rx = pts[i].X - cx;
                float ry = pts[i].Y - cy;
                float u = rx * cosY - ry * sinY;
                float v = rx * sinY + ry * cosY;
                if (u < minU) minU = u;
                if (u > maxU) maxU = u;
                if (v < minV) minV = v;
                if (v > maxV) maxV = v;
            }

            float widthX = MathF.Max(2.0f, maxU - minU);
            float depthY = MathF.Max(2.0f, maxV - minV);
            float heightZ = ParseHeightMeters(props, rng);

            byte archId = (byte)(bp.Archetypes.Count > 0 ? rng.NextInt(0, Math.Min(4, bp.Archetypes.Count)) : 0);
            ColorRgb col = bp.PastelPalette.Count > 0
                ? bp.PastelPalette[rng.NextInt(0, bp.PastelPalette.Count)]
                : new ColorRgb(0.85f, 0.82f, 0.78f);
            uint rgba = CityCoordinateFrame.PackRgba(col);

            var rec = new BuildingRecord(buildingId, cx, cy, bp.SeawallElevationZ, widthX, depthY, heightZ, yaw, archId, (uint)rng.NextUInt64(), rgba);
            AABB3D box = CollisionFreeScatterer.BuildingToWorldAabb(in rec, shrink: 0f);
            if (!scatter.TryReserveFootprint(buildingId, in box, checkRoads: true))
                continue;

            city.Buildings.Add(rec);
            float sx = bp.Archetypes.Count > archId ? widthX / MathF.Max(0.5f, bp.Archetypes[archId].BaseWidthX) : 1f;
            float sy = bp.Archetypes.Count > archId ? depthY / MathF.Max(0.5f, bp.Archetypes[archId].BaseDepthY) : 1f;
            float sz = bp.Archetypes.Count > archId ? heightZ / MathF.Max(0.5f, bp.Archetypes[archId].BaseHeightZ) : 1f;
            city.Instances.Add(new InstanceRecord(cx, cy, bp.SeawallElevationZ, yaw, 0f, sx, sy, sz, archId, 0, rgba, 0.70f));
            buildingId++;
        }

        return city;
    }

    public static CityData ImportGeoJsonFile(string path, double originLon, double originLat, CityBlueprint? blueprint = null)
        => ImportGeoJson(File.ReadAllText(path), originLon, originLat, blueprint);

    private static float ParseHeightMeters(JsonElement props, CityRng rng)
    {
        if (props.TryGetProperty("height", out JsonElement hElem))
        {
            if (hElem.ValueKind == JsonValueKind.Number && hElem.TryGetSingle(out float hv))
                return MathF.Max(3.0f, hv);
            if (hElem.ValueKind == JsonValueKind.String &&
                float.TryParse((hElem.GetString() ?? "").Replace("m", "", StringComparison.OrdinalIgnoreCase).Trim(),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out float hvs))
                return MathF.Max(3.0f, hvs);
        }

        if (props.TryGetProperty("building:levels", out JsonElement lElem))
        {
            if (lElem.ValueKind == JsonValueKind.Number && lElem.TryGetSingle(out float lv))
                return MathF.Max(3.0f, lv * 3.1f);
            if (lElem.ValueKind == JsonValueKind.String &&
                float.TryParse(lElem.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float lvs))
                return MathF.Max(3.0f, lvs * 3.1f);
        }

        return rng.NextFloat(11f, 22f);
    }
}
