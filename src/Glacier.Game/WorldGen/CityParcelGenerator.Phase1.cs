namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Numerics;
using Glacier.Game.Physics;

public static partial class CityParcelGenerator
{
    /// <summary>
    /// Full-scale Phase 1 Malé, Maldives generator: 64 archetypes, 12,000+ non-overlapping buildings,
    /// 880,000+ grounded micro-detail instances (rooftops, motorbikes, cars, palms, lamps, waterfront clutter, fleet).
    /// </summary>
    private static CityData GeneratePhase1(CityBlueprint blueprint)
    {
        var rng = new CityRng(blueprint.Seed);
        var city = new CityData
        {
            Blueprint = blueprint,
            Materials = CityBlueprint.CreateDefaultMaterialRecipes()
        };

        float seawallZ = blueprint.SeawallElevationZ;
        float hw = blueprint.IslandHalfWidthX;        // 860 m (1.72 km wide)
        float hd = blueprint.IslandHalfDepthY;        // 560 m (1.12 km deep)
        float harbourHw = blueprint.HarbourHalfWidthX; // 210 m
        float harbourSouthY = hd - blueprint.HarbourDepthY; // 415 m
        float harbourNorthY = hd + 90f;

        // 1. Coral reef shelf & organic island coastline with carved North Commercial Harbour.
        BuildCoastlineAndHarbour(city, hw, hd, harbourHw, harbourSouthY, harbourNorthY);

        // 2. Breakwater piers, harbour arms, and main concrete quay.
        city.Piers.Add(new PierBlock("WestBreakwater", -harbourHw - 4f, harbourNorthY - 72f, 16f, 150f, seawallZ + 0.35f));
        city.Piers.Add(new PierBlock("EastBreakwater", harbourHw + 4f, harbourNorthY - 72f, 16f, 150f, seawallZ + 0.35f));
        city.Piers.Add(new PierBlock("NorthArmWest", -130f, harbourNorthY + 8f, 168f, 14f, seawallZ + 0.45f));
        city.Piers.Add(new PierBlock("NorthArmEast", 130f, harbourNorthY + 8f, 168f, 14f, seawallZ + 0.45f));
        city.Piers.Add(new PierBlock("HarbourQuay", 0f, harbourSouthY - 6f, harbourHw * 2f + 28f, 18f, seawallZ + 0.05f));
        city.Piers.Add(new PierBlock("WestJetty", -harbourHw + 62f, harbourSouthY + 52f, 10f, 100f, seawallZ + 0.15f));
        city.Piers.Add(new PierBlock("EastJetty", harbourHw - 62f, harbourSouthY + 52f, 10f, 100f, seawallZ + 0.15f));
        city.Piers.Add(new PierBlock("SeaplanePontoon", harbourHw + 88f, harbourNorthY - 40f, 64f, 10f, 0.75f));

        // 3. Arterial avenues & dense interior Malé street grid.
        using var scatter = new CollisionFreeScatterer(roadCellSize: 32f, bvhCapacity: 24576);
        int roadId = 0;

        void AddRoad(float x0, float y0, float x1, float y1, float width, byte kind)
        {
            var seg = new RoadSegment(roadId++, x0, y0, x1, y1, width, seawallZ + 0.04f, kind);
            city.Roads.Add(seg);
            scatter.AddRoadSegment(in seg, extraClearance: 0.35f);
        }

        float[] xs = [-760, -680, -600, -520, -440, -360, -280, -200, -120, -40, 40, 120, 200, 280, 360, 440, 520, 600, 680, 760];
        float[] ys = [-480, -410, -340, -270, -200, -130, -60, 10, 80, 150, 220, 290, 360, 400];

        for (int yi = 0; yi < ys.Length; yi++)
        {
            float y = ys[yi];
            bool isMain = yi == 6 || yi == 12 || yi == ys.Length - 1;
            float w = isMain ? 10.0f : 5.4f;
            byte kind = yi == ys.Length - 1 ? (byte)2 : (isMain ? (byte)1 : (byte)0);
            if (!TryClipHorizontalLineToIsland(y, hw - 18f, hd - 18f, harbourHw + 12f, harbourSouthY - 8f, out float xMin, out float xMax))
                continue;
            AddRoad(xMin, y, xMax, y, w, kind);
        }

        for (int xi = 0; xi < xs.Length; xi++)
        {
            float x = xs[xi];
            bool isMain = MathF.Abs(x) <= 45f || MathF.Abs(x) == 280f;
            float w = isMain ? 9.2f : 5.2f;
            byte kind = isMain ? (byte)1 : (byte)0;
            if (!TryClipVerticalLineToIsland(x, hw - 18f, hd - 18f, harbourHw + 12f, harbourSouthY - 8f, out float yMin, out float yMax))
                continue;
            AddRoad(x, yMin, x, yMax, w, kind);
        }

        // Outer coastal ring promenade.
        const int ringSegs = 48;
        for (int i = 0; i < ringSegs; i++)
        {
            float a0 = (i / (float)ringSegs) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)ringSegs) * MathF.PI * 2f;
            Point2F p0 = CoastPoint(a0, hw - 14f, hd - 14f);
            Point2F p1 = CoastPoint(a1, hw - 14f, hd - 14f);
            if ((p0.Y > harbourSouthY - 12f && MathF.Abs(p0.X) < harbourHw + 18f) ||
                (p1.Y > harbourSouthY - 12f && MathF.Abs(p1.X) < harbourHw + 18f))
                continue;
            AddRoad(p0.X, p0.Y, p1.X, p1.Y, 9.0f, 2);
        }

        // 4. Place all 6 civic landmarks FIRST.
        var archList = blueprint.Archetypes;
        int buildingId = 0;

        // 28: Grand Islamic Centre Mosque facing north at Republic Square
        PlaceBuilding(city, scatter, ref buildingId, archList[28], 0f, 340f, seawallZ, 1.0f, 1.0f, 1.0f, 0f, rng, 0xFFF2F5F7u, checkRoads: false);
        // 29: Ministry Tower anchoring Republic Square skyline
        PlaceBuilding(city, scatter, ref buildingId, archList[29], -78f, 326f, seawallZ, 1.0f, 1.0f, 1.0f, 0f, rng, 0xFFDCE4ECu, checkRoads: false);
        // 30: Harbour Control Tower on east harbour quay
        PlaceBuilding(city, scatter, ref buildingId, archList[30], harbourHw - 22f, harbourSouthY - 18f, seawallZ, 1.0f, 1.0f, 1.0f, -MathF.PI * 0.5f, rng, 0xFFE6E8EAu, checkRoads: false);
        // 31: Coral Lighthouse at west breakwater entrance head
        PlaceBuilding(city, scatter, ref buildingId, archList[31], -44f, harbourNorthY + 8f, seawallZ + 0.45f, 1.0f, 1.0f, 1.0f, 0f, rng, 0xFFFFFFFFu, checkRoads: false);
        // 32: Waterfront Republic Monument Pavilion on plaza
        PlaceBuilding(city, scatter, ref buildingId, archList[32], 56f, 376f, seawallZ, 1.0f, 1.0f, 1.0f, 0f, rng, 0xFFF4F1E8u, checkRoads: false);
        // 33: Arched Harbour Pedestrian Footbridge spanning west jetty
        PlaceBuilding(city, scatter, ref buildingId, archList[33], -harbourHw + 30f, harbourSouthY + 32f, 0.0f, 1.0f, 1.0f, 1.0f, 0f, rng, 0xFFE2E6E8u, checkRoads: false);

        // 5. Dense Malé urban blocks: fill to 12,000–12,600 non-overlapping buildings.
        // Build block edges including outer skirts so full island density matches real Malé!
        List<float> blockXs = [-840f];
        blockXs.AddRange(xs);
        blockXs.Add(840f);
        List<float> blockYs = [-540f];
        blockYs.AddRange(ys);
        blockYs.Add(540f);

        for (int bi = 0; bi < blockXs.Count - 1 && city.Buildings.Count < blueprint.TargetMaxBuildings; bi++)
        {
            for (int bj = 0; bj < blockYs.Count - 1 && city.Buildings.Count < blueprint.TargetMaxBuildings; bj++)
            {
                float x0 = blockXs[bi] + 3.0f;
                float x1 = blockXs[bi + 1] - 3.0f;
                float y0 = blockYs[bj] + 3.0f;
                float y1 = blockYs[bj + 1] - 3.0f;
                if (x1 - x0 < 6f || y1 - y0 < 6f) continue;

                // Keep Republic Square mosque plaza open.
                if (x0 < 72f && x1 > -104f && y0 < 394f && y1 > 312f)
                    continue;

                float cursorY = y0;
                while (cursorY + 5.0f <= y1 && city.Buildings.Count < blueprint.TargetMaxBuildings)
                {
                    float rowStep = rng.NextFloat(6.8f, 8.6f);
                    float cy = cursorY + rowStep * 0.5f;
                    float cursorX = x0;
                    while (cursorX + 4.8f <= x1 && city.Buildings.Count < blueprint.TargetMaxBuildings)
                    {
                        bool isHarbourFront = cy > harbourSouthY - 68f && MathF.Abs(cursorX) < harbourHw + 90f;
                        bool isAvenueFront = MathF.Abs(cy - 10f) < 28f || MathF.Abs(cursorX) < 60f;
                        byte archId = (isHarbourFront && rng.NextFloat() < 0.65f) || (isAvenueFront && rng.NextFloat() < 0.25f)
                            ? (byte)rng.NextInt(16, 28)
                            : (byte)rng.NextInt(0, 16);

                        ArchetypeCatalogEntry arch = archList[archId];
                        float sx = rng.NextFloat(0.60f, 0.90f);
                        float sy = rng.NextFloat(0.60f, 0.88f);
                        float sz = archId >= 16
                            ? rng.NextFloat(0.75f, 1.18f)
                            : rng.NextFloat(0.65f, 1.25f);

                        float lotW = arch.BaseWidthX * sx;
                        float cx = cursorX + lotW * 0.5f;
                        float yaw = rng.NextInt(0, 4) * (MathF.PI * 0.5f);

                        if (IsInsideLand(cx, cy, hw - 22f, hd - 22f, harbourHw + 10f, harbourSouthY - 8f))
                        {
                            ColorRgb col = blueprint.PastelPalette[rng.NextInt(0, blueprint.PastelPalette.Count)];
                            float j = rng.NextFloat(0.90f, 1.07f);
                            col = new ColorRgb(Math.Clamp(col.R * j, 0f, 1f), Math.Clamp(col.G * j, 0f, 1f), Math.Clamp(col.B * j, 0f, 1f));
                            PlaceBuilding(city, scatter, ref buildingId, arch, cx, cy, seawallZ, sx, sy, sz, yaw, rng,
                                CityCoordinateFrame.PackRgba(col), checkRoads: true);
                        }

                        cursorX += MathF.Max(lotW + rng.NextFloat(0.45f, 1.10f), 4.6f);
                    }
                    cursorY += rowStep;
                }
            }
        }

        // Tight infill pass to guarantee >= 12,000 buildings.
        int infillAttempts = 0;
        while (city.Buildings.Count < blueprint.TargetMinBuildings && infillAttempts < 120000)
        {
            infillAttempts++;
            float cx = rng.NextFloat(-hw + 24f, hw - 24f);
            float cy = rng.NextFloat(-hd + 24f, hd - 24f);
            if (!IsInsideLand(cx, cy, hw - 20f, hd - 20f, harbourHw + 10f, harbourSouthY - 8f))
                continue;
            if (cx > -104f && cx < 72f && cy > 312f && cy < 394f)
                continue;

            byte archId = (byte)rng.NextInt(0, 16);
            ArchetypeCatalogEntry arch = archList[archId];
            float sx = rng.NextFloat(0.48f, 0.72f);
            float sy = rng.NextFloat(0.48f, 0.72f);
            float sz = rng.NextFloat(0.55f, 1.20f);
            float yaw = rng.NextInt(0, 4) * (MathF.PI * 0.5f);
            ColorRgb col = blueprint.PastelPalette[rng.NextInt(0, blueprint.PastelPalette.Count)];
            PlaceBuilding(city, scatter, ref buildingId, arch, cx, cy, seawallZ, sx, sy, sz, yaw, rng,
                CityCoordinateFrame.PackRgba(col), checkRoads: true);
        }

        // Pre-size instance list for 880K+ rows to avoid repeated reallocations.
        int targetInst = Math.Max(blueprint.TargetMinInstances, 880000);
        if (city.Instances.Capacity < targetInst + 16384)
            city.Instances.Capacity = targetInst + 16384;

        // 6. Harbour & lagoon fleet (34–43: dhonis, ferries, speedboats, yachts, tugs, barges, sailboats, seaplanes).
        ScatterPhase1Fleet(city, scatter, rng, hw, hd, harbourHw, harbourSouthY, harbourNorthY, ref buildingId);

        // 7. Rooftop utility scatter on all 12K+ buildings (57 AC/tank, 58 solar array, 59 satellite dish).
        int bCount = city.Buildings.Count;
        for (int i = 0; i < bCount; i++)
        {
            BuildingRecord b = city.Buildings[i];
            if (b.ArchetypeId >= 28) continue;
            int props = rng.NextInt(8, 16);
            float roofZ = b.Z0 + b.HeightZ - 0.9f;
            if (b.ArchetypeId <= 15) roofZ = b.Z0 + b.HeightZ - 1.85f;
            else if (b.ArchetypeId <= 19) roofZ = b.Z0 + b.HeightZ - 2.0f;

            for (int p = 0; p < props; p++)
            {
                float u = rng.NextFloat();
                byte archId = u < 0.42f ? (byte)57 : (u < 0.74f ? (byte)58 : (byte)59);
                float offX = rng.NextFloat(-b.WidthX * 0.30f, b.WidthX * 0.30f);
                float offY = rng.NextFloat(-b.DepthY * 0.30f, b.DepthY * 0.30f);
                float sc = rng.NextFloat(0.55f, 0.92f);
                float yaw = rng.NextInt(0, 4) * (MathF.PI * 0.5f);
                city.Instances.Add(new InstanceRecord(
                    b.CenterX + offX, b.CenterY + offY, roofZ,
                    yaw, 0f, sc, sc, sc, archId, 0, 0xFFE6E4DEu, 0.48f));
            }
        }

        // 8. Waterfront promenade, Republic Square, coastal seawall & avenue props (lamps, bollards, umbrellas, barriers, planters, palms).
        ScatterPhase1StreetAndCoastProps(city, rng, hw, hd, harbourHw, harbourSouthY, seawallZ);

        // 9. Dense Malé vehicles: parked motorbikes/scooters along streets + cars/taxis/vans/trucks/buses in lanes.
        ScatterPhase1Vehicles(city, blueprint, rng, seawallZ, targetInst);

        return city;
    }

    private static void ScatterPhase1Fleet(
        CityData city,
        CollisionFreeScatterer scatter,
        CityRng rng,
        float hw,
        float hd,
        float harbourHw,
        float harbourSouthY,
        float harbourNorthY,
        ref int idCounter)
    {
        // Moored dhonis & ferries along main quay.
        for (float x = -harbourHw + 18f; x <= harbourHw - 18f; x += 12f)
        {
            if (MathF.Abs(x) < 16f) continue;
            byte arch = rng.NextFloat() < 0.25f ? (byte)37 : (byte)rng.NextInt(34, 37);
            float by = harbourSouthY + rng.NextFloat(14f, 22f);
            var box = new AABB3D(new Vector3(x - 3f, by - 9f, 0f), new Vector3(x + 3f, by + 9f, 4f));
            if (scatter.TryReserveFootprint(idCounter++, in box, checkRoads: false))
            {
                city.Instances.Add(new InstanceRecord(x, by, 0f, MathF.PI * 0.5f + rng.NextFloat(-0.08f, 0.08f), 0f, 1f, 1f, 1f, arch, 0, 0xFFEEEEEEu, 0.38f));
            }
        }

        // Hero seaplanes floating near the eastern seaplane pontoon!
        for (int s = 0; s < 4; s++)
        {
            float sx = harbourHw + 62f + s * 22f;
            float sy = harbourNorthY - 22f + (s % 2) * 18f;
            city.Instances.Add(new InstanceRecord(sx, sy, 0f, -0.35f + s * 0.14f, 0f, 1f, 1f, 1f, 43, 0, 0xFFEEEEEEu, 0.30f));
        }

        // Dense harbour basin & offshore lagoon fleet.
        int targetBoats = 260;
        int placed = 0;
        for (int attempt = 0; attempt < 5000 && placed < targetBoats; attempt++)
        {
            bool inBasin = attempt % 3 == 0;
            float bx, by, yaw;
            if (inBasin)
            {
                bx = rng.NextFloat(-harbourHw + 16f, harbourHw - 16f);
                by = rng.NextFloat(harbourSouthY + 30f, harbourNorthY - 14f);
                yaw = rng.NextFloat(0f, MathF.PI * 2f);
            }
            else
            {
                float ang = rng.NextFloat(0f, MathF.PI * 2f);
                float dist = rng.NextFloat(1.12f, 1.85f);
                bx = MathF.Cos(ang) * hw * dist;
                by = MathF.Sin(ang) * hd * dist;
                yaw = ang + MathF.PI * 0.5f + rng.NextFloat(-0.35f, 0.35f);
            }

            float u = rng.NextFloat();
            byte arch = u < 0.42f ? (byte)rng.NextInt(34, 37)
                : u < 0.56f ? (byte)37
                : u < 0.72f ? (byte)38
                : u < 0.80f ? (byte)39
                : u < 0.86f ? (byte)40
                : u < 0.91f ? (byte)41
                : u < 0.97f ? (byte)42
                : (byte)43;
            float r = arch == 41 || arch == 39 ? 13f : arch == 43 ? 11f : 7.5f;
            var box = new AABB3D(new Vector3(bx - r, by - r, 0f), new Vector3(bx + r, by + r, 6f));
            if (scatter.TryReserveFootprint(idCounter++, in box, checkRoads: false))
            {
                float sc = rng.NextFloat(0.90f, 1.15f);
                city.Instances.Add(new InstanceRecord(bx, by, 0f, yaw, 0f, sc, sc, sc, arch, 0, 0xFFEEEEEEu, 0.36f));
                placed++;
            }
        }
    }

    private static void ScatterPhase1StreetAndCoastProps(
        CityData city,
        CityRng rng,
        float hw,
        float hd,
        float harbourHw,
        float harbourSouthY,
        float seawallZ)
    {
        // Republic Square palms, banyan trees, cafe umbrellas & planters.
        for (float px = -66f; px <= 66f; px += 12f)
        {
            for (float py = 326f; py <= 390f; py += 16f)
            {
                if (MathF.Abs(px) < 18f && py < 362f) continue;
                float u = rng.NextFloat();
                byte arch = u < 0.35f ? (byte)52 : u < 0.52f ? (byte)53 : u < 0.65f ? (byte)54 : u < 0.82f ? (byte)61 : (byte)63;
                uint rgba = arch == 61 ? CityCoordinateFrame.PackRgba(city.Blueprint.PastelPalette[rng.NextInt(0, city.Blueprint.PastelPalette.Count)]) : 0xFF448844u;
                city.Instances.Add(new InstanceRecord(px + rng.NextFloat(-1.5f, 1.5f), py + rng.NextFloat(-1.5f, 1.5f), seawallZ, rng.NextFloat(0, MathF.PI * 2f), 0f, 1f, 1f, 1f, arch, 0, rgba, 0.62f));
            }
        }

        // Dense coastal seawall ring: barriers, mooring bollards, palms, lamps, cafe umbrellas, benches.
        const int coastCount = 2600;
        for (int i = 0; i < coastCount; i++)
        {
            float ang = (i / (float)coastCount) * MathF.PI * 2f;
            Point2F pt = CoastPoint(ang, hw - 4.5f, hd - 4.5f);
            if (pt.Y > harbourSouthY - 4f && MathF.Abs(pt.X) < harbourHw + 8f)
                continue;

            byte arch = (i % 12) switch
            {
                0 => 52,
                3 => 55,
                6 => 53,
                9 => 61,
                1 or 4 or 7 or 10 => 62,
                _ => 63
            };
            float sc = arch is 52 or 53 ? rng.NextFloat(0.85f, 1.3f) : 1.0f;
            uint col = arch == 61 ? CityCoordinateFrame.PackRgba(city.Blueprint.PastelPalette[rng.NextInt(0, city.Blueprint.PastelPalette.Count)]) : 0xFFDAD8D2u;
            city.Instances.Add(new InstanceRecord(pt.X, pt.Y, seawallZ, ang + MathF.PI * 0.5f, 0f, sc, sc, sc, arch, 0, col, 0.58f));
        }

        // Harbour quay bollards, lamps, umbrellas, and palms.
        for (float x = -harbourHw + 4f; x <= harbourHw - 4f; x += 2.6f)
        {
            city.Instances.Add(new InstanceRecord(x, harbourSouthY - 1.2f, seawallZ + 0.05f, 0f, 0f, 1f, 1f, 1f, 60, 0, 0xFF3A3E42u, 0.48f));
            if (MathF.Abs(x % 13f) < 2.6f)
                city.Instances.Add(new InstanceRecord(x, harbourSouthY - 5.2f, seawallZ + 0.05f, -MathF.PI * 0.5f, 0f, 1f, 1f, 1f, 56, 0, 0xFFFFE599u, 0.30f));
            if (MathF.Abs(x % 18f) < 2.6f && MathF.Abs(x) > 16f)
                city.Instances.Add(new InstanceRecord(x, harbourSouthY - 10.5f, seawallZ + 0.05f, rng.NextFloat(0, MathF.PI * 2f), 0f, 1f, 1f, 1f, 52, 0, 0xFF338A38u, 0.62f));
        }

        // Dense street-level clutter lining every road segment (lamps, planters, bollards, occasional palms & umbrellas).
        for (int i = 0; i < city.Roads.Count; i++)
        {
            RoadSegment r = city.Roads[i];
            float dx = r.EndX - r.StartX;
            float dy = r.EndY - r.StartY;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 12f) continue;

            float dirX = dx / len;
            float dirY = dy / len;
            float nrmX = -dirY;
            float nrmY = dirX;
            float yaw = MathF.Atan2(dy, dx);
            float sideOff = r.Width * 0.5f + 0.65f;

            // Place props densely every ~2.2 m on both sides.
            int steps = Math.Max(4, (int)(len / 2.2f));
            for (int s = 0; s < steps; s++)
            {
                float t = (s + 0.5f) / steps;
                float bx = r.StartX + dx * t;
                float by = r.StartY + dy * t;
                for (int side = -1; side <= 1; side += 2)
                {
                    float px = bx + nrmX * (sideOff * side);
                    float py = by + nrmY * (sideOff * side);
                    int mod = (s + i + (side > 0 ? 3 : 0)) % 14;
                    byte arch = mod switch
                    {
                        0 => r.Kind >= 1 ? (byte)56 : (byte)55,
                        4 => (byte)63,
                        8 => r.Kind == 2 ? (byte)61 : (byte)52,
                        11 => (byte)62,
                        _ => (byte)60
                    };
                    float sc = arch == 52 ? rng.NextFloat(0.68f, 1.05f) : (arch == 60 ? 0.85f : 1.0f);
                    uint col = arch == 61 ? CityCoordinateFrame.PackRgba(city.Blueprint.PastelPalette[rng.NextInt(0, city.Blueprint.PastelPalette.Count)]) : 0xFFCFCAC2u;
                    city.Instances.Add(new InstanceRecord(px, py, seawallZ, yaw + (side > 0 ? 0f : MathF.PI), 0f, sc, sc, sc, arch, 0, col, 0.55f));
                }
            }
        }
    }

    private static void ScatterPhase1Vehicles(
        CityData city,
        CityBlueprint blueprint,
        CityRng rng,
        float seawallZ,
        int targetTotalInstances)
    {
        // First pass: realistic moving traffic & dense parked motorbike/scooter rows along every road.
        var roadCount = city.Roads.Count;
        for (int i = 0; i < roadCount; i++)
        {
            RoadSegment r = city.Roads[i];
            float dx = r.EndX - r.StartX;
            float dy = r.EndY - r.StartY;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 12f) continue;

            float nrmX = -dy / len;
            float nrmY = dx / len;
            float yaw = MathF.Atan2(dy, dx);

            // Moving lane vehicles (cars, taxis, vans, pickups, trucks, minibuses).
            int laneSlots = Math.Clamp((int)(len / 18f), 1, 80);
            for (int s = 0; s < laneSlots; s++)
            {
                if (rng.NextFloat() > 0.68f) continue;
                float t = (s + rng.NextFloat(0.15f, 0.85f)) / laneSlots;
                float laneOff = rng.NextFloat() < 0.5f ? -r.Width * 0.22f : r.Width * 0.22f;
                float u = rng.NextFloat();
                byte arch = u < 0.34f ? (byte)46 : u < 0.54f ? (byte)47 : u < 0.68f ? (byte)48 : u < 0.80f ? (byte)49 : u < 0.91f ? (byte)50 : (byte)51;
                ColorRgb c = blueprint.CarPalette[rng.NextInt(0, blueprint.CarPalette.Count)];
                city.Instances.Add(new InstanceRecord(
                    r.StartX + dx * t + nrmX * laneOff, r.StartY + dy * t + nrmY * laneOff,
                    seawallZ + 0.04f, laneOff > 0 ? yaw : yaw + MathF.PI, 0f, 1f, 1f, 1f,
                    arch, 0, CityCoordinateFrame.PackRgba(c), 0.32f));
            }
        }

        // Fill remaining budget up to targetTotalInstances (880,000+) with realistic Malé parked motorbikes/scooters
        // and courtyard micro-details (solar/AC/dishes/planters/bollards) strictly grounded on roads or roofs.
        int remaining = targetTotalInstances - city.Instances.Count;
        if (remaining <= 0) return;

        int perRoad = Math.Max(1, remaining / Math.Max(1, roadCount));
        for (int i = 0; i < roadCount && city.Instances.Count < targetTotalInstances; i++)
        {
            RoadSegment r = city.Roads[i];
            float dx = r.EndX - r.StartX;
            float dy = r.EndY - r.StartY;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 10f) continue;

            float nrmX = -dy / len;
            float nrmY = dx / len;
            float yaw = MathF.Atan2(dy, dx);
            float curbOff = r.Width * 0.44f;

            for (int k = 0; k < perRoad && city.Instances.Count < targetTotalInstances; k++)
            {
                float t = rng.NextFloat();
                int side = (k & 1) == 0 ? 1 : -1;
                float rowJitter = rng.NextFloat(-0.35f, 0.35f);
                float px = r.StartX + dx * t + nrmX * (side * curbOff + rowJitter);
                float py = r.StartY + dy * t + nrmY * (side * curbOff + rowJitter);

                float u = rng.NextFloat();
                byte arch = u < 0.48f ? (byte)44 : u < 0.88f ? (byte)45 : (byte)60;
                ColorRgb c = blueprint.CarPalette[rng.NextInt(0, blueprint.CarPalette.Count)];
                float parkYaw = yaw + side * MathF.PI * 0.5f + rng.NextFloat(-0.18f, 0.18f);
                float sc = arch == 60 ? 0.72f : rng.NextFloat(0.92f, 1.06f);
                city.Instances.Add(new InstanceRecord(
                    px, py, seawallZ + 0.04f, parkYaw, 0f, sc, sc, sc,
                    arch, 0, CityCoordinateFrame.PackRgba(c), 0.35f));
            }
        }

        // Top up any rounding remainder cleanly on roof edges/courtyards.
        int bCount = city.Buildings.Count;
        while (city.Instances.Count < targetTotalInstances && bCount > 0)
        {
            BuildingRecord b = city.Buildings[rng.NextInt(0, bCount)];
            float roofZ = b.ArchetypeId >= 28 ? b.Z0 + 0.1f : b.Z0 + b.HeightZ - 1.5f;
            float px = b.CenterX + rng.NextFloat(-b.WidthX * 0.32f, b.WidthX * 0.32f);
            float py = b.CenterY + rng.NextFloat(-b.DepthY * 0.32f, b.DepthY * 0.32f);
            byte arch = rng.NextFloat() < 0.5f ? (byte)57 : (byte)58;
            city.Instances.Add(new InstanceRecord(px, py, roofZ, rng.NextInt(0, 4) * (MathF.PI * 0.5f), 0f, 0.7f, 0.7f, 0.7f, arch, 0, 0xFFE2E0DAu, 0.48f));
        }
    }
}
