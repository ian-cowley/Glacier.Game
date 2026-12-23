namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Numerics;
using Glacier.Game.Physics;

/// <summary>
/// Deterministic Malé-inspired coastal island generator producing 1,000+ buildings,
/// carved north harbour basin, seawall piers, roads, landmarks, rooftop clutter, palms, lamps,
/// traffic cars, and harbour dhonis/ferries with zero building overlaps.
/// </summary>
public static partial class CityParcelGenerator
{
    public static CityData Generate(CityBlueprint blueprint)
    {
        ArgumentNullException.ThrowIfNull(blueprint);
        if (blueprint.Archetypes.Count >= 64)
            return GeneratePhase1(blueprint);
        var rng = new CityRng(blueprint.Seed);
        var city = new CityData
        {
            Blueprint = blueprint,
            Materials = CityBlueprint.CreateDefaultMaterialRecipes()
        };

        float seawallZ = blueprint.SeawallElevationZ;
        float hw = blueprint.IslandHalfWidthX;   // ~310 m
        float hd = blueprint.IslandHalfDepthY;   // ~220 m
        float harbourHw = blueprint.HarbourHalfWidthX; // ~105 m
        float harbourSouthY = hd - blueprint.HarbourDepthY; // ~125 m
        float harbourNorthY = hd + 45f; // outer edge of carved basin

        // 1. Coral reef sandy shelf & organic island coastline (with carved north harbour notch).
        BuildCoastlineAndHarbour(city, hw, hd, harbourHw, harbourSouthY, harbourNorthY);

        // 2. Breakwater piers framing the north harbour basin with a central entrance gap.
        city.Piers.Add(new PierBlock("WestBreakwater", -harbourHw - 2f, harbourNorthY - 40f, 12f, 92f, seawallZ + 0.3f));
        city.Piers.Add(new PierBlock("EastBreakwater", harbourHw + 2f, harbourNorthY - 40f, 12f, 92f, seawallZ + 0.3f));
        city.Piers.Add(new PierBlock("NorthArmWest", -68f, harbourNorthY + 6f, 80f, 10f, seawallZ + 0.4f));
        city.Piers.Add(new PierBlock("NorthArmEast", 68f, harbourNorthY + 6f, 80f, 10f, seawallZ + 0.4f));
        city.Piers.Add(new PierBlock("HarbourQuay", 0f, harbourSouthY - 4f, harbourHw * 2f + 16f, 12f, seawallZ + 0.05f));

        // 3. Road network: north waterfront promenade + primary grid avenues + interior streets.
        float[] xs = [-250f, -195f, -140f, -85f, -35f, 35f, 85f, 140f, 195f, 250f];
        float[] ys = [-165f, -120f, -75f, -30f, 15f, 60f, 108f];
        using var scatter = new CollisionFreeScatterer(roadCellSize: 24f, bvhCapacity: 4096);
        int roadId = 0;

        void TryAddRoad(float x0, float y0, float x1, float y1, float width, byte kind)
        {
            var seg = new RoadSegment(roadId++, x0, y0, x1, y1, width, seawallZ + 0.04f, kind);
            city.Roads.Add(seg);
            scatter.AddRoadSegment(in seg, extraClearance: 0.45f);
        }

        // East-west avenues clipped inside the island boundary.
        for (int yi = 0; yi < ys.Length; yi++)
        {
            float y = ys[yi];
            float width = (yi == ys.Length - 1 || yi == 3) ? 9.0f : 5.6f;
            byte kind = (yi == ys.Length - 1) ? (byte)2 : (yi == 3 ? (byte)1 : (byte)0);
            if (!TryClipHorizontalLineToIsland(y, hw - 14f, hd - 14f, harbourHw + 10f, harbourSouthY - 6f, out float xMin, out float xMax))
                continue;
            TryAddRoad(xMin, y, xMax, y, width, kind);
        }

        // North-south streets clipped inside the island boundary (avoiding harbour notch).
        for (int xi = 0; xi < xs.Length; xi++)
        {
            float x = xs[xi];
            float width = (MathF.Abs(x) <= 40f) ? 8.0f : 5.4f;
            byte kind = (MathF.Abs(x) <= 40f) ? (byte)1 : (byte)0;
            if (!TryClipVerticalLineToIsland(x, hw - 14f, hd - 14f, harbourHw + 10f, harbourSouthY - 6f, out float yMin, out float yMax))
                continue;
            TryAddRoad(x, yMin, x, yMax, width, kind);
        }

        // Coastal outer promenade arcs (south, west, east).
        int ringSegs = 28;
        for (int i = 0; i < ringSegs; i++)
        {
            float a0 = (i / (float)ringSegs) * MathF.PI * 2f;
            float a1 = ((i + 1) / (float)ringSegs) * MathF.PI * 2f;
            Point2F p0 = CoastPoint(a0, hw - 12f, hd - 12f);
            Point2F p1 = CoastPoint(a1, hw - 12f, hd - 12f);
            // Skip across the carved north harbour opening.
            if ((p0.Y > harbourSouthY - 8f && MathF.Abs(p0.X) < harbourHw + 12f) ||
                (p1.Y > harbourSouthY - 8f && MathF.Abs(p1.X) < harbourHw + 12f))
                continue;
            TryAddRoad(p0.X, p0.Y, p1.X, p1.Y, 7.6f, 2);
        }

        // 4. Place Hero Landmarks FIRST so nothing collides with them.
        int buildingId = 0;
        var archList = blueprint.Archetypes;

        // Grand Golden-Dome Mosque facing north across the harbour plaza.
        PlaceBuilding(
            city, scatter, ref buildingId, archList[4],
            centerX: 0f, centerY: 84f, z0: seawallZ,
            scaleX: 1.0f, scaleY: 1.0f, scaleZ: 1.0f,
            yawRad: 0f, rng: rng, packedColor: 0xFFF0F5F8u, checkRoads: false);

        // Harbour Control Tower on the main east harbour quay.
        PlaceBuilding(
            city, scatter, ref buildingId, archList[5],
            centerX: harbourHw - 14f, centerY: harbourSouthY - 8f, z0: seawallZ,
            scaleX: 1.0f, scaleY: 1.0f, scaleZ: 1.0f,
            yawRad: -MathF.PI * 0.5f, rng: rng, packedColor: 0xFFE4E2DDu, checkRoads: false);

        // 5. Dense Malé urban blocks (targeting 1,000–1,250 non-overlapping buildings).
        float[] blockXs = [-298f, -250f, -195f, -140f, -85f, -35f, 35f, 85f, 140f, 195f, 250f, 298f];
        float[] blockYs = [-205f, -165f, -120f, -75f, -30f, 15f, 60f, 108f, 185f];

        for (int bi = 0; bi < blockXs.Length - 1; bi++)
        {
            for (int bj = 0; bj < blockYs.Length - 1; bj++)
            {
                float x0 = blockXs[bi] + 3.6f;
                float x1 = blockXs[bi + 1] - 3.6f;
                float y0 = blockYs[bj] + 3.6f;
                float y1 = blockYs[bj + 1] - 3.6f;
                if (x1 - x0 < 7f || y1 - y0 < 7f) continue;

                // Leave a landscaped plaza directly in front of the Grand Mosque.
                if (x0 < 28f && x1 > -28f && y0 < 104f && y1 > 64f)
                    continue;

                float cursorY = y0;
                while (cursorY + 6.5f <= y1 && city.Buildings.Count < blueprint.TargetMaxBuildings)
                {
                    float rowStep = rng.NextFloat(8.6f, 10.6f);
                    float cy = cursorY + rowStep * 0.5f;
                    float cursorX = x0;
                    while (cursorX + 6.0f <= x1 && city.Buildings.Count < blueprint.TargetMaxBuildings)
                    {
                        bool isHarbourFront = cy > harbourSouthY - 34f && MathF.Abs(cursorX) < harbourHw + 35f;
                        byte archId = isHarbourFront && rng.NextFloat() < 0.62f
                            ? (byte)3
                            : PickResidentialArchetype(rng);

                        ArchetypeCatalogEntry arch = archList[archId];
                        float sx = rng.NextFloat(0.76f, 1.02f);
                        float sy = rng.NextFloat(0.78f, 1.02f);
                        float sz = archId == 3
                            ? rng.NextFloat(0.72f, 1.12f)
                            : rng.NextFloat(0.55f, 1.28f);

                        float lotW = arch.BaseWidthX * sx;
                        float cx = cursorX + lotW * 0.5f;
                        float yaw = (rng.NextInt(0, 4)) * (MathF.PI * 0.5f);

                        if (IsInsideLand(cx, cy, hw - 18f, hd - 18f, harbourHw + 6f, harbourSouthY - 4f))
                        {
                            ColorRgb col = blueprint.PastelPalette[rng.NextInt(0, blueprint.PastelPalette.Count)];
                            // Subtle per-building value jitter to eliminate Lego monotony.
                            float j = rng.NextFloat(0.92f, 1.06f);
                            col = new ColorRgb(
                                Math.Clamp(col.R * j, 0f, 1f),
                                Math.Clamp(col.G * j, 0f, 1f),
                                Math.Clamp(col.B * j, 0f, 1f));

                            PlaceBuilding(
                                city, scatter, ref buildingId, arch,
                                cx, cy, seawallZ, sx, sy, sz, yaw, rng,
                                CityCoordinateFrame.PackRgba(col), checkRoads: true);
                        }

                        cursorX += MathF.Max(lotW + rng.NextFloat(0.8f, 1.8f), 6.2f);
                    }
                    cursorY += rowStep;
                }
            }
        }

        // Second tight-infill pass if under target minimum (classic Malé density!).
        int attempts = 0;
        while (city.Buildings.Count < blueprint.TargetMinBuildings && attempts < 18000)
        {
            attempts++;
            float cx = rng.NextFloat(-hw + 22f, hw - 22f);
            float cy = rng.NextFloat(-hd + 22f, hd - 22f);
            if (!IsInsideLand(cx, cy, hw - 18f, hd - 18f, harbourHw + 6f, harbourSouthY - 4f))
                continue;
            // Keep mosque plaza open.
            if (MathF.Abs(cx) < 28f && cy > 64f && cy < 104f)
                continue;

            byte archId = PickResidentialArchetype(rng);
            ArchetypeCatalogEntry arch = archList[archId];
            float sx = rng.NextFloat(0.62f, 0.88f);
            float sy = rng.NextFloat(0.64f, 0.88f);
            float sz = rng.NextFloat(0.50f, 1.25f);
            float yaw = rng.NextInt(0, 4) * (MathF.PI * 0.5f);
            ColorRgb col = blueprint.PastelPalette[rng.NextInt(0, blueprint.PastelPalette.Count)];

            PlaceBuilding(
                city, scatter, ref buildingId, arch,
                cx, cy, seawallZ, sx, sy, sz, yaw, rng,
                CityCoordinateFrame.PackRgba(col), checkRoads: true);
        }

        // 6. Scatter rooftop AC + water tanks (archetype 11) on residential & commercial roofs.
        int rooftopCount = city.Buildings.Count;
        for (int i = 0; i < rooftopCount; i++)
        {
            BuildingRecord b = city.Buildings[i];
            if (b.ArchetypeId > 3) continue; // skip landmarks
            int props = rng.NextInt(1, 3);
            float roofZ = b.Z0 + b.HeightZ - (b.ArchetypeId == 0 ? 1.85f : b.ArchetypeId == 1 ? 1.15f : b.ArchetypeId == 2 ? 0.90f : 2.0f);
            for (int p = 0; p < props; p++)
            {
                float offX = rng.NextFloat(-b.WidthX * 0.24f, b.WidthX * 0.24f);
                float offY = rng.NextFloat(-b.DepthY * 0.24f, b.DepthY * 0.24f);
                float sc = rng.NextFloat(0.75f, 1.05f);
                float yaw = rng.NextInt(0, 4) * (MathF.PI * 0.5f);
                city.Instances.Add(new InstanceRecord(
                    b.CenterX + offX, b.CenterY + offY, roofZ,
                    yaw, 0f, sc, sc, sc, 11, 0, 0xFFE6E4DEu, 0.52f));
            }
        }

        // 7. Waterfront palms (archetype 9) & street lamps (archetype 10) around promenade + plaza.
        ScatterWaterfrontProps(city, scatter, rng, hw, hd, harbourHw, harbourSouthY, seawallZ, ref buildingId);

        // 8. Parked & moving compact cars (archetype 8) aligned along road segments.
        ScatterCars(city, blueprint, rng, seawallZ);

        // 9. Traditional Maldivian dhonis (6) & ferries (7) inside the harbour basin + offshore channels.
        ScatterBoats(city, scatter, rng, hw, hd, harbourHw, harbourSouthY, harbourNorthY, ref buildingId);

        return city;
    }

    private static void PlaceBuilding(
        CityData city,
        CollisionFreeScatterer scatter,
        ref int buildingId,
        ArchetypeCatalogEntry arch,
        float centerX,
        float centerY,
        float z0,
        float scaleX,
        float scaleY,
        float scaleZ,
        float yawRad,
        CityRng rng,
        uint packedColor,
        bool checkRoads)
    {
        float w = arch.BaseWidthX * scaleX;
        float d = arch.BaseDepthY * scaleY;
        float h = arch.BaseHeightZ * scaleZ;

        var rec = new BuildingRecord(
            buildingId, centerX, centerY, z0, w, d, h, yawRad, arch.Id,
            (uint)rng.NextUInt64(), packedColor);
        AABB3D box = CollisionFreeScatterer.BuildingToWorldAabb(in rec, shrink: -0.15f);

        if (checkRoads)
        {
            if (!scatter.TryReserveFootprint(buildingId, in box, checkRoads: true))
                return;
        }
        else
        {
            scatter.ForceReserve(buildingId, in box);
        }

        city.Buildings.Add(rec);
        city.Instances.Add(new InstanceRecord(
            centerX, centerY, z0, yawRad, 0f, scaleX, scaleY, scaleZ,
            arch.Id, 0, packedColor, 0.70f));
        buildingId++;
    }

    private static void ScatterWaterfrontProps(
        CityData city,
        CollisionFreeScatterer scatter,
        CityRng rng,
        float hw,
        float hd,
        float harbourHw,
        float harbourSouthY,
        float seawallZ,
        ref int idCounter)
    {
        // Mosque plaza palms & lamps framing the approach.
        float[] plazaXs = [-24f, -16f, 16f, 24f];
        foreach (float px in plazaXs)
        {
            city.Instances.Add(new InstanceRecord(px, 68f, seawallZ, rng.NextFloat(0, MathF.PI * 2f), 0f,
                rng.NextFloat(0.9f, 1.25f), rng.NextFloat(0.9f, 1.25f), rng.NextFloat(0.9f, 1.25f),
                9, 0, 0xFF338A38u, 0.62f));
            city.Instances.Add(new InstanceRecord(px * 0.75f, 102f, seawallZ, rng.NextFloat(0, MathF.PI * 2f), 0f,
                rng.NextFloat(0.95f, 1.3f), rng.NextFloat(0.95f, 1.3f), rng.NextFloat(0.95f, 1.3f),
                9, 0, 0xFF338A38u, 0.62f));
        }

        // Harbour quay promenade lamps & palms.
        for (float x = -harbourHw + 10f; x <= harbourHw - 10f; x += 14f)
        {
            city.Instances.Add(new InstanceRecord(x, harbourSouthY - 3f, seawallZ, -MathF.PI * 0.5f, 0f,
                1f, 1f, 1f, 10, 0, 0xFFFFE599u, 0.32f));
            if (MathF.Abs(x) > 18f)
            {
                city.Instances.Add(new InstanceRecord(x + 6f, harbourSouthY - 6.5f, seawallZ, rng.NextFloat(0, MathF.PI * 2f), 0f,
                    rng.NextFloat(0.85f, 1.2f), rng.NextFloat(0.85f, 1.2f), rng.NextFloat(0.85f, 1.2f),
                    9, 0, 0xFF338A38u, 0.62f));
            }
        }

        // Perimeter coral seawall palms & lamps.
        int perimeterSteps = 92;
        for (int i = 0; i < perimeterSteps; i++)
        {
            float ang = (i / (float)perimeterSteps) * MathF.PI * 2f;
            Point2F pt = CoastPoint(ang, hw - 6.5f, hd - 6.5f);
            if (pt.Y > harbourSouthY - 6f && MathF.Abs(pt.X) < harbourHw + 8f)
                continue;

            if (i % 2 == 0)
            {
                float s = rng.NextFloat(0.82f, 1.28f);
                var box = new AABB3D(new Vector3(pt.X - 1.0f, pt.Y - 1.0f, seawallZ), new Vector3(pt.X + 1.0f, pt.Y + 1.0f, seawallZ + 8f));
                if (scatter.TryReserveFootprint(idCounter++, in box, checkRoads: false))
                {
                    city.Instances.Add(new InstanceRecord(pt.X, pt.Y, seawallZ, rng.NextFloat(0, MathF.PI * 2f), 0f,
                        s, s, s, 9, 0, 0xFF338A38u, 0.62f));
                }
            }
            else
            {
                city.Instances.Add(new InstanceRecord(pt.X, pt.Y, seawallZ, ang + MathF.PI, 0f,
                    1f, 1f, 1f, 10, 0, 0xFFFFE599u, 0.32f));
            }
        }
    }

    private static void ScatterCars(CityData city, CityBlueprint blueprint, CityRng rng, float seawallZ)
    {
        for (int i = 0; i < city.Roads.Count; i++)
        {
            RoadSegment r = city.Roads[i];
            float dx = r.EndX - r.StartX;
            float dy = r.EndY - r.StartY;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 16f) continue;

            float dirX = dx / len;
            float dirY = dy / len;
            float nrmX = -dirY;
            float nrmY = dirX;
            float yaw = MathF.Atan2(dy, dx);

            int carSlots = Math.Clamp((int)(len / 26f), 1, 12);
            for (int s = 0; s < carSlots; s++)
            {
                if (rng.NextFloat() > 0.58f) continue;
                float t = (s + rng.NextFloat(0.2f, 0.8f)) / carSlots;
                float side = rng.NextFloat() < 0.5f ? -1.4f : 1.4f;
                float px = r.StartX + dx * t + nrmX * side;
                float py = r.StartY + dy * t + nrmY * side;
                float carYaw = side > 0 ? yaw : yaw + MathF.PI;
                ColorRgb col = blueprint.CarPalette[rng.NextInt(0, blueprint.CarPalette.Count)];
                city.Instances.Add(new InstanceRecord(
                    px, py, seawallZ + 0.04f, carYaw, 0f, 1f, 1f, 1f,
                    8, 0, CityCoordinateFrame.PackRgba(col), 0.30f));
            }
        }
    }

    private static void ScatterBoats(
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
        // Moored dhonis lined neatly along the inner harbour quay & west basin.
        for (float x = -harbourHw + 16f; x <= harbourHw - 24f; x += 13f)
        {
            if (MathF.Abs(x) < 12f) continue;
            bool isFerry = MathF.Abs(x) > 58f && x > 0f;
            byte arch = isFerry ? (byte)7 : (byte)6;
            float len = isFerry ? 16.5f : 12.2f;
            float wid = isFerry ? 5.2f : 4.0f;
            float by = harbourSouthY + (isFerry ? 18f : 14f) + rng.NextFloat(-2f, 2f);
            float yaw = MathF.PI * 0.5f + rng.NextFloat(-0.08f, 0.08f);
            var box = new AABB3D(new Vector3(x - wid * 0.5f, by - len * 0.5f, 0f), new Vector3(x + wid * 0.5f, by + len * 0.5f, 4f));
            if (scatter.TryReserveFootprint(idCounter++, in box, checkRoads: false))
            {
                city.Instances.Add(new InstanceRecord(x, by, 0.0f, yaw, 0f, 1f, 1f, 1f, arch, 0, 0xFFEEEEEEu, 0.42f));
            }
        }

        // Boats moored inside the north harbour basin + cruising outside in the turquoise lagoon.
        int targetExtra = 46;
        int placed = 0;
        for (int attempt = 0; attempt < 900 && placed < targetExtra; attempt++)
        {
            bool inBasin = attempt % 2 == 0;
            float bx, by, yaw;
            if (inBasin)
            {
                bx = rng.NextFloat(-harbourHw + 14f, harbourHw - 14f);
                by = rng.NextFloat(harbourSouthY + 26f, harbourNorthY - 12f);
                yaw = rng.NextFloat(0f, MathF.PI * 2f);
            }
            else
            {
                float ang = rng.NextFloat(0f, MathF.PI * 2f);
                float dist = rng.NextFloat(1.18f, 1.55f);
                bx = MathF.Cos(ang) * hw * dist;
                by = MathF.Sin(ang) * hd * dist;
                yaw = ang + MathF.PI * 0.5f + rng.NextFloat(-0.25f, 0.25f);
            }

            bool isFerry = rng.NextFloat() < 0.22f;
            byte arch = isFerry ? (byte)7 : (byte)6;
            float r = isFerry ? 9.5f : 7.0f;
            var box = new AABB3D(new Vector3(bx - r, by - r, 0f), new Vector3(bx + r, by + r, 4.5f));
            if (scatter.TryReserveFootprint(idCounter++, in box, checkRoads: false))
            {
                float sc = rng.NextFloat(0.88f, 1.15f);
                city.Instances.Add(new InstanceRecord(bx, by, 0.0f, yaw, 0f, sc, sc, sc, arch, 0, 0xFFEEEEEEu, 0.42f));
                placed++;
            }
        }
    }

    private static byte PickResidentialArchetype(CityRng rng)
    {
        float u = rng.NextFloat();
        if (u < 0.44f) return 0; // pastel balcony
        if (u < 0.76f) return 1; // stepped terrace
        return 2;                // narrow townhouse
    }

    private static void BuildCoastlineAndHarbour(
        CityData city,
        float hw,
        float hd,
        float harbourHw,
        float harbourSouthY,
        float harbourNorthY)
    {
        // Coral reef shelf polygon (smooth oval extending ~95 m beyond seawall).
        const int reefSegs = 64;
        for (int i = 0; i < reefSegs; i++)
        {
            float a = (i / (float)reefSegs) * MathF.PI * 2f;
            float wobble = 1.0f + 0.06f * MathF.Sin(a * 3f + 0.4f) + 0.03f * MathF.Cos(a * 5f);
            city.ReefPolygon.Add(new Point2F(MathF.Cos(a) * (hw + 95f) * wobble, MathF.Sin(a) * (hd + 85f) * wobble));
        }

        // Island land polygon walking CCW from east of the harbour opening around south and back to west of harbour.
        float angleEast = MathF.Atan2(harbourSouthY / hd, harbourHw / hw);
        float angleWest = MathF.PI - angleEast;
        // Walk from angleWest around through PI -> 3*PI/2 -> 2*PI -> angleEast.
        const int arcSegs = 56;
        for (int i = 0; i <= arcSegs; i++)
        {
            float t = i / (float)arcSegs;
            float a = angleWest + t * ((MathF.PI * 2f + angleEast) - angleWest);
            city.Coastline.Add(CoastPoint(a, hw, hd));
        }
        // Carve the north harbour notch inward along the seawall quay.
        city.Coastline.Add(new Point2F(harbourHw, harbourSouthY));
        city.Coastline.Add(new Point2F(-harbourHw, harbourSouthY));

        // Harbour basin water outline polygon.
        city.HarbourBasin.Add(new Point2F(-harbourHw, harbourSouthY));
        city.HarbourBasin.Add(new Point2F(harbourHw, harbourSouthY));
        city.HarbourBasin.Add(new Point2F(harbourHw, harbourNorthY));
        city.HarbourBasin.Add(new Point2F(-harbourHw, harbourNorthY));
    }

    private static Point2F CoastPoint(float angleRad, float hw, float hd)
    {
        float wobble = 1.0f + 0.032f * MathF.Sin(angleRad * 3f + 0.5f) + 0.018f * MathF.Cos(angleRad * 7f);
        return new Point2F(MathF.Cos(angleRad) * hw * wobble, MathF.Sin(angleRad) * hd * wobble);
    }

    private static bool IsInsideLand(float x, float y, float hw, float hd, float harbourHw, float harbourSouthY)
    {
        if (y > harbourSouthY && MathF.Abs(x) < harbourHw)
            return false;
        float nx = x / hw;
        float ny = y / hd;
        return (nx * nx + ny * ny) <= 0.96f;
    }

    private static bool TryClipHorizontalLineToIsland(
        float y, float hw, float hd, float harbourHw, float harbourSouthY,
        out float xMin, out float xMax)
    {
        xMin = xMax = 0f;
        float ny = y / hd;
        float rem = 1.0f - ny * ny;
        if (rem <= 0.04f) return false;
        float halfSpan = hw * MathF.Sqrt(rem);
        xMin = -halfSpan;
        xMax = halfSpan;
        if (y > harbourSouthY)
        {
            // Keep road out of harbour basin; clamp to western half for simplicity if overlapping.
            if (xMax > -harbourHw) xMax = -harbourHw;
            return xMax - xMin > 16f;
        }
        return xMax - xMin > 16f;
    }

    private static bool TryClipVerticalLineToIsland(
        float x, float hw, float hd, float harbourHw, float harbourSouthY,
        out float yMin, out float yMax)
    {
        yMin = yMax = 0f;
        float nx = x / hw;
        float rem = 1.0f - nx * nx;
        if (rem <= 0.04f) return false;
        float halfSpan = hd * MathF.Sqrt(rem);
        yMin = -halfSpan;
        yMax = MathF.Abs(x) < harbourHw ? MathF.Min(halfSpan, harbourSouthY) : halfSpan;
        return yMax - yMin > 16f;
    }
}
