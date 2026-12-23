namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json.Serialization;

/// <summary>
/// Display sRGB color triplet in [0, 1].
/// </summary>
public readonly record struct ColorRgb(float R, float G, float B);

/// <summary>
/// Axis-aligned canonical right-handed Z-up bounds used to quantize instance rows in Parquet.
/// </summary>
public sealed class CityBounds
{
    public float MinX { get; set; }
    public float MaxX { get; set; }
    public float MinY { get; set; }
    public float MaxY { get; set; }
    public float MinZ { get; set; }
    public float MaxZ { get; set; }
    public float MinScale { get; set; } = 0.25f;
    public float MaxScale { get; set; } = 2.0f;
}

/// <summary>
/// Descriptor for a parametric Sculta archetype in the city kit.
/// </summary>
public sealed class ArchetypeCatalogEntry
{
    public byte Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string ScriptFile { get; set; } = string.Empty;
    public string GlbFile { get; set; } = string.Empty;
    public float BaseWidthX { get; set; }
    public float BaseDepthY { get; set; }
    public float BaseHeightZ { get; set; }
    public bool SupportsTint { get; set; }
}

/// <summary>
/// Procedural PBR material recipe stored in materials.json.
/// </summary>
public sealed class MaterialRecipe
{
    public string Name { get; set; } = string.Empty;
    public float R { get; set; }
    public float G { get; set; }
    public float B { get; set; }
    public float Metallic { get; set; }
    public float Roughness { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// Root city generation configuration stored as city.json inside a .glaciercity bundle.
/// </summary>
public sealed class CityBlueprint
{
    public string Name { get; set; } = "Male_Maldives_Phase0";
    public string Theme { get; set; } = "tropical_island_capital";
    public int Seed { get; set; } = 1901;
    public float IslandHalfWidthX { get; set; } = 310f;
    public float IslandHalfDepthY { get; set; } = 220f;
    public float SeawallElevationZ { get; set; } = 1.4f;
    public float HarbourHalfWidthX { get; set; } = 105f;
    public float HarbourDepthY { get; set; } = 95f;
    public int TargetMinBuildings { get; set; } = 1000;
    public int TargetMaxBuildings { get; set; } = 1250;
    public int TargetMinInstances { get; set; } = 0;
    public float SunElevationDeg { get; set; } = 26f;
    public float SunAzimuthDeg { get; set; } = 225f;
    public CityBounds QuantizationBounds { get; set; } = new()
    {
        MinX = -460f,
        MaxX = 460f,
        MinY = -360f,
        MaxY = 360f,
        MinZ = -2f,
        MaxZ = 60f,
        MinScale = 0.25f,
        MaxScale = 2.0f
    };
    public List<ColorRgb> PastelPalette { get; set; } = [];
    public List<ColorRgb> CarPalette { get; set; } = [];
    public List<ArchetypeCatalogEntry> Archetypes { get; set; } = [];

    /// <summary>
    /// Creates the deterministic Phase 0 Malé, Maldives blueprint (12 archetypes, 1,000+ buildings).
    /// </summary>
    public static CityBlueprint CreateMaleMaldivesPhase0(int seed = 1901)
    {
        return new CityBlueprint
        {
            Name = "Male_Maldives_Phase0",
            Theme = "male_maldives",
            Seed = seed,
            IslandHalfWidthX = 310f,
            IslandHalfDepthY = 220f,
            SeawallElevationZ = 1.4f,
            HarbourHalfWidthX = 105f,
            HarbourDepthY = 95f,
            TargetMinBuildings = 1000,
            TargetMaxBuildings = 1250,
            SunElevationDeg = 26f,
            SunAzimuthDeg = 222f,
            QuantizationBounds = new CityBounds
            {
                MinX = -460f,
                MaxX = 460f,
                MinY = -360f,
                MaxY = 360f,
                MinZ = -2f,
                MaxZ = 60f,
                MinScale = 0.25f,
                MaxScale = 2.0f
            },
            PastelPalette =
            [
                new(0.95f, 0.72f, 0.65f), // coral blush
                new(0.67f, 0.87f, 0.80f), // seafoam mint
                new(0.68f, 0.82f, 0.94f), // lagoon sky blue
                new(0.96f, 0.91f, 0.80f), // warm cream
                new(0.93f, 0.79f, 0.50f), // island ochre
                new(0.89f, 0.59f, 0.48f), // sunbaked terracotta
                new(0.76f, 0.86f, 0.74f), // pale sage
                new(0.82f, 0.78f, 0.91f), // soft lavender
                new(0.95f, 0.94f, 0.91f), // coral limewash white
                new(0.96f, 0.84f, 0.70f)  // apricot stucco
            ],
            CarPalette =
            [
                new(0.92f, 0.93f, 0.95f),
                new(0.86f, 0.29f, 0.24f),
                new(0.18f, 0.52f, 0.78f),
                new(0.94f, 0.74f, 0.20f),
                new(0.22f, 0.64f, 0.50f),
                new(0.32f, 0.36f, 0.42f)
            ],
            Archetypes =
            [
                new() { Id = 0,  Name = "00_res_pastel_balcony",    Category = "residential", ScriptFile = "00_res_pastel_balcony.sculta",    GlbFile = "00_res_pastel_balcony.glb",    BaseWidthX = 8.6f,  BaseDepthY = 8.6f,  BaseHeightZ = 16.9f, SupportsTint = true  },
                new() { Id = 1,  Name = "01_res_stepped_terrace",   Category = "residential", ScriptFile = "01_res_stepped_terrace.sculta",   GlbFile = "01_res_stepped_terrace.glb",   BaseWidthX = 8.2f,  BaseDepthY = 9.0f,  BaseHeightZ = 18.0f, SupportsTint = true  },
                new() { Id = 2,  Name = "02_res_narrow_townhouse",  Category = "residential", ScriptFile = "02_res_narrow_townhouse.sculta",  GlbFile = "02_res_narrow_townhouse.glb",  BaseWidthX = 6.3f,  BaseDepthY = 9.0f,  BaseHeightZ = 15.0f, SupportsTint = true  },
                new() { Id = 3,  Name = "03_commercial_waterfront", Category = "commercial",  ScriptFile = "03_commercial_waterfront.sculta", GlbFile = "03_commercial_waterfront.glb", BaseWidthX = 10.2f, BaseDepthY = 9.8f,  BaseHeightZ = 14.1f, SupportsTint = true  },
                new() { Id = 4,  Name = "04_landmark_mosque",       Category = "landmark",    ScriptFile = "04_landmark_mosque.sculta",       GlbFile = "04_landmark_mosque.glb",       BaseWidthX = 22.0f, BaseDepthY = 22.0f, BaseHeightZ = 27.2f, SupportsTint = false },
                new() { Id = 5,  Name = "05_harbour_control",       Category = "landmark",    ScriptFile = "05_harbour_control.sculta",       GlbFile = "05_harbour_control.glb",       BaseWidthX = 10.4f, BaseDepthY = 10.4f, BaseHeightZ = 21.1f, SupportsTint = false },
                new() { Id = 6,  Name = "06_dhoni_boat",            Category = "boat",        ScriptFile = "06_dhoni_boat.sculta",            GlbFile = "06_dhoni_boat.glb",            BaseWidthX = 12.0f, BaseDepthY = 3.3f,  BaseHeightZ = 2.9f,  SupportsTint = false },
                new() { Id = 7,  Name = "07_harbour_ferry",         Category = "boat",        ScriptFile = "07_harbour_ferry.sculta",         GlbFile = "07_harbour_ferry.glb",         BaseWidthX = 16.0f, BaseDepthY = 4.5f,  BaseHeightZ = 4.1f,  SupportsTint = false },
                new() { Id = 8,  Name = "08_compact_car",           Category = "vehicle",     ScriptFile = "08_compact_car.sculta",           GlbFile = "08_compact_car.glb",           BaseWidthX = 4.0f,  BaseDepthY = 1.8f,  BaseHeightZ = 1.5f,  SupportsTint = true  },
                new() { Id = 9,  Name = "09_coconut_palm",          Category = "foliage",     ScriptFile = "09_coconut_palm.sculta",          GlbFile = "09_coconut_palm.glb",          BaseWidthX = 5.6f,  BaseDepthY = 5.6f,  BaseHeightZ = 8.4f,  SupportsTint = false },
                new() { Id = 10, Name = "10_street_lamp",           Category = "prop",        ScriptFile = "10_street_lamp.sculta",           GlbFile = "10_street_lamp.glb",           BaseWidthX = 1.3f,  BaseDepthY = 0.6f,  BaseHeightZ = 5.5f,  SupportsTint = false },
                new() { Id = 11, Name = "11_rooftop_ac_tank",       Category = "prop",        ScriptFile = "11_rooftop_ac_tank.sculta",       GlbFile = "11_rooftop_ac_tank.glb",       BaseWidthX = 2.4f,  BaseDepthY = 1.4f,  BaseHeightZ = 1.5f,  SupportsTint = false }
            ]
        };
    }

    /// <summary>
    /// Creates the full-scale Phase 1 Malé, Maldives blueprint (64 archetypes, 12,000+ buildings, 880,000+ instances).
    /// </summary>
    public static CityBlueprint CreateMaleMaldivesPhase1(int seed = 1902)
    {
        return new CityBlueprint
        {
            Name = "Male_Maldives_Phase1",
            Theme = "male_maldives",
            Seed = seed,
            IslandHalfWidthX = 860f,
            IslandHalfDepthY = 560f,
            SeawallElevationZ = 1.4f,
            HarbourHalfWidthX = 210f,
            HarbourDepthY = 145f,
            TargetMinBuildings = 12000,
            TargetMaxBuildings = 12600,
            TargetMinInstances = 880000,
            SunElevationDeg = 22f,
            SunAzimuthDeg = 222f,
            QuantizationBounds = new CityBounds
            {
                MinX = -1250f,
                MaxX = 1250f,
                MinY = -880f,
                MaxY = 880f,
                MinZ = -2f,
                MaxZ = 95f,
                MinScale = 0.25f,
                MaxScale = 2.0f
            },
            PastelPalette =
            [
                new(0.95f, 0.72f, 0.65f),
                new(0.67f, 0.87f, 0.80f),
                new(0.68f, 0.82f, 0.94f),
                new(0.96f, 0.91f, 0.80f),
                new(0.93f, 0.79f, 0.50f),
                new(0.89f, 0.59f, 0.48f),
                new(0.76f, 0.86f, 0.74f),
                new(0.82f, 0.78f, 0.91f),
                new(0.95f, 0.94f, 0.91f),
                new(0.96f, 0.84f, 0.70f),
                new(0.72f, 0.88f, 0.88f),
                new(0.93f, 0.76f, 0.80f)
            ],
            CarPalette =
            [
                new(0.92f, 0.93f, 0.95f),
                new(0.86f, 0.29f, 0.24f),
                new(0.18f, 0.52f, 0.78f),
                new(0.94f, 0.74f, 0.20f),
                new(0.22f, 0.64f, 0.50f),
                new(0.32f, 0.36f, 0.42f),
                new(0.88f, 0.48f, 0.16f),
                new(0.16f, 0.18f, 0.22f)
            ],
            Archetypes =
            [
                new() { Id = 0,  Name = "00_res_balcony_4f",          Category = "residential", ScriptFile = "00_res_balcony_4f.sculta",          GlbFile = "00_res_balcony_4f.glb",          BaseWidthX = 8.46f,  BaseDepthY = 8.46f,  BaseHeightZ = 13.60f, SupportsTint = true  },
                new() { Id = 1,  Name = "01_res_balcony_5f",          Category = "residential", ScriptFile = "01_res_balcony_5f.sculta",          GlbFile = "01_res_balcony_5f.glb",          BaseWidthX = 8.46f,  BaseDepthY = 8.46f,  BaseHeightZ = 16.45f, SupportsTint = true  },
                new() { Id = 2,  Name = "02_res_balcony_6f",          Category = "residential", ScriptFile = "02_res_balcony_6f.sculta",          GlbFile = "02_res_balcony_6f.glb",          BaseWidthX = 8.96f,  BaseDepthY = 8.97f,  BaseHeightZ = 19.30f, SupportsTint = true  },
                new() { Id = 3,  Name = "03_res_balcony_7f",          Category = "residential", ScriptFile = "03_res_balcony_7f.sculta",          GlbFile = "03_res_balcony_7f.glb",          BaseWidthX = 9.46f,  BaseDepthY = 8.96f,  BaseHeightZ = 22.15f, SupportsTint = true  },
                new() { Id = 4,  Name = "04_res_setback_5f",          Category = "residential", ScriptFile = "04_res_setback_5f.sculta",          GlbFile = "04_res_setback_5f.glb",          BaseWidthX = 8.46f,  BaseDepthY = 8.46f,  BaseHeightZ = 16.45f, SupportsTint = true  },
                new() { Id = 5,  Name = "05_res_setback_6f",          Category = "residential", ScriptFile = "05_res_setback_6f.sculta",          GlbFile = "05_res_setback_6f.glb",          BaseWidthX = 8.96f,  BaseDepthY = 8.96f,  BaseHeightZ = 19.30f, SupportsTint = true  },
                new() { Id = 6,  Name = "06_res_setback_8f",          Category = "residential", ScriptFile = "06_res_setback_8f.sculta",          GlbFile = "06_res_setback_8f.glb",          BaseWidthX = 9.96f,  BaseDepthY = 9.46f,  BaseHeightZ = 25.00f, SupportsTint = true  },
                new() { Id = 7,  Name = "07_res_setback_9f",          Category = "residential", ScriptFile = "07_res_setback_9f.sculta",          GlbFile = "07_res_setback_9f.glb",          BaseWidthX = 10.46f, BaseDepthY = 9.96f,  BaseHeightZ = 27.85f, SupportsTint = true  },
                new() { Id = 8,  Name = "08_res_louver_5f",           Category = "residential", ScriptFile = "08_res_louver_5f.sculta",           GlbFile = "08_res_louver_5f.glb",           BaseWidthX = 7.96f,  BaseDepthY = 8.52f,  BaseHeightZ = 16.45f, SupportsTint = true  },
                new() { Id = 9,  Name = "09_res_louver_6f",           Category = "residential", ScriptFile = "09_res_louver_6f.sculta",           GlbFile = "09_res_louver_6f.glb",           BaseWidthX = 8.46f,  BaseDepthY = 9.02f,  BaseHeightZ = 19.30f, SupportsTint = true  },
                new() { Id = 10, Name = "10_res_louver_8f",           Category = "residential", ScriptFile = "10_res_louver_8f.sculta",           GlbFile = "10_res_louver_8f.glb",           BaseWidthX = 9.46f,  BaseDepthY = 9.52f,  BaseHeightZ = 25.00f, SupportsTint = true  },
                new() { Id = 11, Name = "11_res_louver_10f",          Category = "residential", ScriptFile = "11_res_louver_10f.sculta",          GlbFile = "11_res_louver_10f.glb",          BaseWidthX = 10.96f, BaseDepthY = 10.02f, BaseHeightZ = 30.70f, SupportsTint = true  },
                new() { Id = 12, Name = "12_res_bay_4f",              Category = "residential", ScriptFile = "12_res_bay_4f.sculta",              GlbFile = "12_res_bay_4f.glb",              BaseWidthX = 6.66f,  BaseDepthY = 8.73f,  BaseHeightZ = 13.60f, SupportsTint = true  },
                new() { Id = 13, Name = "13_res_bay_5f",              Category = "residential", ScriptFile = "13_res_bay_5f.sculta",              GlbFile = "13_res_bay_5f.glb",              BaseWidthX = 6.96f,  BaseDepthY = 8.93f,  BaseHeightZ = 16.45f, SupportsTint = true  },
                new() { Id = 14, Name = "14_res_bay_6f",              Category = "residential", ScriptFile = "14_res_bay_6f.sculta",              GlbFile = "14_res_bay_6f.glb",              BaseWidthX = 7.46f,  BaseDepthY = 9.23f,  BaseHeightZ = 19.30f, SupportsTint = true  },
                new() { Id = 15, Name = "15_res_bay_7f",              Category = "residential", ScriptFile = "15_res_bay_7f.sculta",              GlbFile = "15_res_bay_7f.glb",              BaseWidthX = 8.26f,  BaseDepthY = 9.53f,  BaseHeightZ = 22.15f, SupportsTint = true  },
                new() { Id = 16, Name = "16_comm_awning_arcade",      Category = "commercial",  ScriptFile = "16_comm_awning_arcade.sculta",      GlbFile = "16_comm_awning_arcade.glb",      BaseWidthX = 10.30f, BaseDepthY = 9.80f,  BaseHeightZ = 15.01f, SupportsTint = true  },
                new() { Id = 17, Name = "17_comm_cafe_corner",        Category = "commercial",  ScriptFile = "17_comm_cafe_corner.sculta",        GlbFile = "17_comm_cafe_corner.glb",        BaseWidthX = 9.80f,  BaseDepthY = 10.30f, BaseHeightZ = 11.91f, SupportsTint = true  },
                new() { Id = 18, Name = "18_comm_boutique_hotel",     Category = "commercial",  ScriptFile = "18_comm_boutique_hotel.sculta",     GlbFile = "18_comm_boutique_hotel.glb",     BaseWidthX = 11.30f, BaseDepthY = 10.80f, BaseHeightZ = 21.21f, SupportsTint = true  },
                new() { Id = 19, Name = "19_comm_harbour_mart",       Category = "commercial",  ScriptFile = "19_comm_harbour_mart.sculta",       GlbFile = "19_comm_harbour_mart.glb",       BaseWidthX = 10.80f, BaseDepthY = 10.30f, BaseHeightZ = 15.01f, SupportsTint = true  },
                new() { Id = 20, Name = "20_comm_office_glass_6f",    Category = "commercial",  ScriptFile = "20_comm_office_glass_6f.sculta",    GlbFile = "20_comm_office_glass_6f.glb",    BaseWidthX = 11.30f, BaseDepthY = 10.30f, BaseHeightZ = 20.05f, SupportsTint = true  },
                new() { Id = 21, Name = "21_comm_office_glass_8f",    Category = "commercial",  ScriptFile = "21_comm_office_glass_8f.sculta",    GlbFile = "21_comm_office_glass_8f.glb",    BaseWidthX = 12.30f, BaseDepthY = 10.80f, BaseHeightZ = 26.25f, SupportsTint = true  },
                new() { Id = 22, Name = "22_comm_bank_tower_9f",      Category = "commercial",  ScriptFile = "22_comm_bank_tower_9f.sculta",      GlbFile = "22_comm_bank_tower_9f.glb",      BaseWidthX = 11.80f, BaseDepthY = 11.30f, BaseHeightZ = 29.35f, SupportsTint = true  },
                new() { Id = 23, Name = "23_comm_hotel_glass_7f",     Category = "commercial",  ScriptFile = "23_comm_hotel_glass_7f.sculta",     GlbFile = "23_comm_hotel_glass_7f.glb",     BaseWidthX = 12.80f, BaseDepthY = 9.80f,  BaseHeightZ = 23.15f, SupportsTint = true  },
                new() { Id = 24, Name = "24_comm_fish_market",        Category = "commercial",  ScriptFile = "24_comm_fish_market.sculta",        GlbFile = "24_comm_fish_market.glb",        BaseWidthX = 14.60f, BaseDepthY = 10.60f, BaseHeightZ = 6.55f,  SupportsTint = true  },
                new() { Id = 25, Name = "25_comm_port_warehouse",     Category = "commercial",  ScriptFile = "25_comm_port_warehouse.sculta",     GlbFile = "25_comm_port_warehouse.glb",     BaseWidthX = 15.60f, BaseDepthY = 11.60f, BaseHeightZ = 9.50f,  SupportsTint = true  },
                new() { Id = 26, Name = "26_comm_pier_kiosk",         Category = "commercial",  ScriptFile = "26_comm_pier_kiosk.sculta",         GlbFile = "26_comm_pier_kiosk.glb",         BaseWidthX = 7.30f,  BaseDepthY = 7.30f,  BaseHeightZ = 4.13f,  SupportsTint = true  },
                new() { Id = 27, Name = "27_comm_dive_shop",          Category = "commercial",  ScriptFile = "27_comm_dive_shop.sculta",          GlbFile = "27_comm_dive_shop.glb",          BaseWidthX = 8.80f,  BaseDepthY = 8.10f,  BaseHeightZ = 4.13f,  SupportsTint = true  },
                new() { Id = 28, Name = "28_landmark_mosque",         Category = "landmark",    ScriptFile = "28_landmark_mosque.sculta",         GlbFile = "28_landmark_mosque.glb",         BaseWidthX = 24.00f, BaseDepthY = 24.00f, BaseHeightZ = 31.60f, SupportsTint = false },
                new() { Id = 29, Name = "29_landmark_ministry_tower", Category = "landmark",    ScriptFile = "29_landmark_ministry_tower.sculta", GlbFile = "29_landmark_ministry_tower.glb", BaseWidthX = 20.00f, BaseDepthY = 16.00f, BaseHeightZ = 48.02f, SupportsTint = false },
                new() { Id = 30, Name = "30_landmark_harbour_control",Category = "landmark",    ScriptFile = "30_landmark_harbour_control.sculta",GlbFile = "30_landmark_harbour_control.glb",BaseWidthX = 11.08f, BaseDepthY = 11.08f, BaseHeightZ = 23.36f, SupportsTint = false },
                new() { Id = 31, Name = "31_landmark_lighthouse",     Category = "landmark",    ScriptFile = "31_landmark_lighthouse.sculta",     GlbFile = "31_landmark_lighthouse.glb",     BaseWidthX = 6.80f,  BaseDepthY = 6.80f,  BaseHeightZ = 21.70f, SupportsTint = false },
                new() { Id = 32, Name = "32_landmark_pavilion",       Category = "landmark",    ScriptFile = "32_landmark_pavilion.sculta",       GlbFile = "32_landmark_pavilion.glb",       BaseWidthX = 14.00f, BaseDepthY = 14.00f, BaseHeightZ = 12.10f, SupportsTint = false },
                new() { Id = 33, Name = "33_landmark_footbridge",     Category = "landmark",    ScriptFile = "33_landmark_footbridge.sculta",     GlbFile = "33_landmark_footbridge.glb",     BaseWidthX = 44.76f, BaseDepthY = 4.64f,  BaseHeightZ = 8.02f,  SupportsTint = false },
                new() { Id = 34, Name = "34_dhoni_fishing",           Category = "boat",        ScriptFile = "34_dhoni_fishing.sculta",           GlbFile = "34_dhoni_fishing.glb",           BaseWidthX = 12.09f, BaseDepthY = 3.28f,  BaseHeightZ = 2.85f,  SupportsTint = false },
                new() { Id = 35, Name = "35_dhoni_dive",              Category = "boat",        ScriptFile = "35_dhoni_dive.sculta",              GlbFile = "35_dhoni_dive.glb",              BaseWidthX = 13.90f, BaseDepthY = 3.78f,  BaseHeightZ = 3.28f,  SupportsTint = false },
                new() { Id = 36, Name = "36_dhoni_cargo",             Category = "boat",        ScriptFile = "36_dhoni_cargo.sculta",             GlbFile = "36_dhoni_cargo.glb",             BaseWidthX = 15.70f, BaseDepthY = 4.26f,  BaseHeightZ = 3.71f,  SupportsTint = false },
                new() { Id = 37, Name = "37_harbour_ferry",           Category = "boat",        ScriptFile = "37_harbour_ferry.sculta",           GlbFile = "37_harbour_ferry.glb",           BaseWidthX = 15.96f, BaseDepthY = 4.48f,  BaseHeightZ = 4.10f,  SupportsTint = false },
                new() { Id = 38, Name = "38_speedboat",               Category = "boat",        ScriptFile = "38_speedboat.sculta",               GlbFile = "38_speedboat.glb",               BaseWidthX = 8.83f,  BaseDepthY = 2.76f,  BaseHeightZ = 1.79f,  SupportsTint = false },
                new() { Id = 39, Name = "39_liveaboard_yacht",        Category = "boat",        ScriptFile = "39_liveaboard_yacht.sculta",        GlbFile = "39_liveaboard_yacht.glb",        BaseWidthX = 21.72f, BaseDepthY = 5.92f,  BaseHeightZ = 5.55f,  SupportsTint = false },
                new() { Id = 40, Name = "40_tugboat",                 Category = "boat",        ScriptFile = "40_tugboat.sculta",                 GlbFile = "40_tugboat.glb",                 BaseWidthX = 12.00f, BaseDepthY = 5.40f,  BaseHeightZ = 5.70f,  SupportsTint = false },
                new() { Id = 41, Name = "41_container_barge",         Category = "boat",        ScriptFile = "41_container_barge.sculta",         GlbFile = "41_container_barge.glb",         BaseWidthX = 22.00f, BaseDepthY = 7.60f,  BaseHeightZ = 6.40f,  SupportsTint = false },
                new() { Id = 42, Name = "42_sailboat",                Category = "boat",        ScriptFile = "42_sailboat.sculta",                GlbFile = "42_sailboat.glb",                BaseWidthX = 11.20f, BaseDepthY = 3.20f,  BaseHeightZ = 11.50f, SupportsTint = false },
                new() { Id = 43, Name = "43_seaplane",                Category = "boat",        ScriptFile = "43_seaplane.sculta",                GlbFile = "43_seaplane.glb",                BaseWidthX = 11.20f, BaseDepthY = 16.40f, BaseHeightZ = 6.40f,  SupportsTint = false },
                new() { Id = 44, Name = "44_motorbike",               Category = "vehicle",     ScriptFile = "44_motorbike.sculta",               GlbFile = "44_motorbike.glb",               BaseWidthX = 1.96f,  BaseDepthY = 0.72f,  BaseHeightZ = 1.11f,  SupportsTint = true  },
                new() { Id = 45, Name = "45_scooter",                 Category = "vehicle",     ScriptFile = "45_scooter.sculta",                 GlbFile = "45_scooter.glb",                 BaseWidthX = 1.60f,  BaseDepthY = 0.66f,  BaseHeightZ = 1.14f,  SupportsTint = true  },
                new() { Id = 46, Name = "46_compact_car",             Category = "vehicle",     ScriptFile = "46_compact_car.sculta",             GlbFile = "46_compact_car.glb",             BaseWidthX = 4.00f,  BaseDepthY = 1.80f,  BaseHeightZ = 1.45f,  SupportsTint = true  },
                new() { Id = 47, Name = "47_taxi",                    Category = "vehicle",     ScriptFile = "47_taxi.sculta",                    GlbFile = "47_taxi.glb",                    BaseWidthX = 4.10f,  BaseDepthY = 1.84f,  BaseHeightZ = 1.59f,  SupportsTint = false },
                new() { Id = 48, Name = "48_minivan",                 Category = "vehicle",     ScriptFile = "48_minivan.sculta",                 GlbFile = "48_minivan.glb",                 BaseWidthX = 4.66f,  BaseDepthY = 1.98f,  BaseHeightZ = 1.81f,  SupportsTint = true  },
                new() { Id = 49, Name = "49_pickup_truck",            Category = "vehicle",     ScriptFile = "49_pickup_truck.sculta",            GlbFile = "49_pickup_truck.glb",            BaseWidthX = 4.80f,  BaseDepthY = 2.00f,  BaseHeightZ = 1.73f,  SupportsTint = true  },
                new() { Id = 50, Name = "50_delivery_truck",          Category = "vehicle",     ScriptFile = "50_delivery_truck.sculta",          GlbFile = "50_delivery_truck.glb",          BaseWidthX = 6.10f,  BaseDepthY = 2.26f,  BaseHeightZ = 2.89f,  SupportsTint = true  },
                new() { Id = 51, Name = "51_city_minibus",            Category = "vehicle",     ScriptFile = "51_city_minibus.sculta",            GlbFile = "51_city_minibus.glb",            BaseWidthX = 6.86f,  BaseDepthY = 2.26f,  BaseHeightZ = 2.66f,  SupportsTint = false },
                new() { Id = 52, Name = "52_coconut_palm",            Category = "foliage",     ScriptFile = "52_coconut_palm.sculta",            GlbFile = "52_coconut_palm.glb",            BaseWidthX = 6.74f,  BaseDepthY = 5.98f,  BaseHeightZ = 8.42f,  SupportsTint = false },
                new() { Id = 53, Name = "53_double_palm",             Category = "foliage",     ScriptFile = "53_double_palm.sculta",             GlbFile = "53_double_palm.glb",             BaseWidthX = 6.75f,  BaseDepthY = 4.62f,  BaseHeightZ = 7.74f,  SupportsTint = false },
                new() { Id = 54, Name = "54_banyan_tree",             Category = "foliage",     ScriptFile = "54_banyan_tree.sculta",             GlbFile = "54_banyan_tree.glb",             BaseWidthX = 7.80f,  BaseDepthY = 6.30f,  BaseHeightZ = 8.00f,  SupportsTint = false },
                new() { Id = 55, Name = "55_street_lamp",             Category = "prop",        ScriptFile = "55_street_lamp.sculta",             GlbFile = "55_street_lamp.glb",             BaseWidthX = 1.24f,  BaseDepthY = 0.48f,  BaseHeightZ = 5.52f,  SupportsTint = false },
                new() { Id = 56, Name = "56_twin_lamp",               Category = "prop",        ScriptFile = "56_twin_lamp.sculta",               GlbFile = "56_twin_lamp.glb",               BaseWidthX = 2.58f,  BaseDepthY = 0.52f,  BaseHeightZ = 5.64f,  SupportsTint = false },
                new() { Id = 57, Name = "57_rooftop_ac_tank",         Category = "prop",        ScriptFile = "57_rooftop_ac_tank.sculta",         GlbFile = "57_rooftop_ac_tank.glb",         BaseWidthX = 2.40f,  BaseDepthY = 1.40f,  BaseHeightZ = 1.52f,  SupportsTint = false },
                new() { Id = 58, Name = "58_solar_array",             Category = "prop",        ScriptFile = "58_solar_array.sculta",             GlbFile = "58_solar_array.glb",             BaseWidthX = 3.76f,  BaseDepthY = 1.00f,  BaseHeightZ = 0.81f,  SupportsTint = false },
                new() { Id = 59, Name = "59_satellite_dish",          Category = "prop",        ScriptFile = "59_satellite_dish.sculta",          GlbFile = "59_satellite_dish.glb",          BaseWidthX = 1.44f,  BaseDepthY = 0.95f,  BaseHeightZ = 1.66f,  SupportsTint = false },
                new() { Id = 60, Name = "60_mooring_bollard",         Category = "prop",        ScriptFile = "60_mooring_bollard.sculta",         GlbFile = "60_mooring_bollard.glb",         BaseWidthX = 0.52f,  BaseDepthY = 0.52f,  BaseHeightZ = 0.72f,  SupportsTint = false },
                new() { Id = 61, Name = "61_cafe_umbrella",           Category = "prop",        ScriptFile = "61_cafe_umbrella.sculta",           GlbFile = "61_cafe_umbrella.glb",           BaseWidthX = 3.30f,  BaseDepthY = 3.30f,  BaseHeightZ = 2.67f,  SupportsTint = true  },
                new() { Id = 62, Name = "62_seawall_barrier",         Category = "prop",        ScriptFile = "62_seawall_barrier.sculta",         GlbFile = "62_seawall_barrier.glb",         BaseWidthX = 2.44f,  BaseDepthY = 0.62f,  BaseHeightZ = 0.72f,  SupportsTint = false },
                new() { Id = 63, Name = "63_bench_planter",           Category = "prop",        ScriptFile = "63_bench_planter.sculta",           GlbFile = "63_bench_planter.glb",           BaseWidthX = 2.20f,  BaseDepthY = 1.00f,  BaseHeightZ = 1.34f,  SupportsTint = false }
            ]
        };
    }

    public static List<MaterialRecipe> CreateDefaultMaterialRecipes() =>
    [
        new() { Name = "facade_tint",       R = 0.90f, G = 0.78f, B = 0.72f, Metallic = 0.00f, Roughness = 0.70f, Notes = "Per-instance tinted tropical stucco" },
        new() { Name = "seawall_concrete",  R = 0.72f, G = 0.71f, B = 0.68f, Metallic = 0.00f, Roughness = 0.85f, Notes = "Weathered coral-concrete seawall" },
        new() { Name = "road_asphalt",      R = 0.18f, G = 0.19f, B = 0.21f, Metallic = 0.00f, Roughness = 0.88f, Notes = "Sun-warmed coastal asphalt" },
        new() { Name = "mosque_marble",     R = 0.95f, G = 0.94f, B = 0.91f, Metallic = 0.00f, Roughness = 0.38f, Notes = "White marble cladding" },
        new() { Name = "mosque_gold",       R = 0.94f, G = 0.72f, B = 0.22f, Metallic = 0.88f, Roughness = 0.20f, Notes = "Anodized golden dome" },
        new() { Name = "lagoon_water",      R = 0.06f, G = 0.56f, B = 0.64f, Metallic = 0.05f, Roughness = 0.08f, Notes = "Shallow turquoise reef water" },
        new() { Name = "deep_ocean",        R = 0.02f, G = 0.14f, B = 0.32f, Metallic = 0.05f, Roughness = 0.10f, Notes = "Indian Ocean deep water" },
        new() { Name = "coral_sand",        R = 0.89f, G = 0.84f, B = 0.70f, Metallic = 0.00f, Roughness = 0.92f, Notes = "Submerged sandy reef shelf" }
    ];
}

/// <summary>
/// Deterministic Xoshiro256** PRNG seeded via SplitMix64 (avoids weak LCG lattice artifacts).
/// </summary>
public sealed class CityRng
{
    private ulong _s0, _s1, _s2, _s3;

    public CityRng(int seed)
    {
        ulong z = unchecked((ulong)(uint)seed) + 0x9E3779B97F4A7C15UL;
        _s0 = SplitMix64(ref z);
        _s1 = SplitMix64(ref z);
        _s2 = SplitMix64(ref z);
        _s3 = SplitMix64(ref z);
    }

    private static ulong SplitMix64(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15UL;
        ulong z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private static ulong RotL(ulong x, int k) => (x << k) | (x >> (64 - k));

    public ulong NextUInt64()
    {
        ulong result = RotL(_s1 * 5UL, 7) * 9UL;
        ulong t = _s1 << 17;
        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= t;
        _s3 = RotL(_s3, 45);
        return result;
    }

    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    public float NextFloat() => (NextUInt64() >> 40) * (1.0f / (1U << 24));

    public float NextFloat(float min, float max) => min + (max - min) * NextFloat();

    public int NextInt(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive) return minInclusive;
        ulong span = (ulong)(uint)(maxExclusive - minInclusive);
        return minInclusive + (int)(NextUInt64() % span);
    }
}

/// <summary>
/// Geometry and metadata exported for Baku (Blender 5.3) scene construction.
/// </summary>
public sealed class IslandMeta
{
    public string Name { get; set; } = string.Empty;
    public float SeawallElevationZ { get; set; }
    public float SunElevationDeg { get; set; }
    public float SunAzimuthDeg { get; set; }
    public float[] CoastlineXy { get; set; } = [];
    public float[] ReefXy { get; set; } = [];
    public float[] HarbourBasinXy { get; set; } = [];
    public List<PierMeta> Piers { get; set; } = [];
    public List<RoadMeta> Roads { get; set; } = [];
    public List<ArchetypeCatalogEntry> Archetypes { get; set; } = [];
    public int BuildingCount { get; set; }
    public int InstanceCount { get; set; }
    public int InstanceFloatStride { get; set; } = 12;
}

public sealed class PierMeta
{
    public string Name { get; set; } = string.Empty;
    public float CenterX { get; set; }
    public float CenterY { get; set; }
    public float WidthX { get; set; }
    public float DepthY { get; set; }
    public float TopZ { get; set; }
}

public sealed class RoadMeta
{
    public float StartX { get; set; }
    public float StartY { get; set; }
    public float EndX { get; set; }
    public float EndY { get; set; }
    public float Width { get; set; }
    public float Z { get; set; }
    public byte Kind { get; set; }
}

/// <summary>
/// Native-AOT-safe System.Text.Json source-generation context for WorldGen manifests.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CityBlueprint))]
[JsonSerializable(typeof(List<MaterialRecipe>))]
[JsonSerializable(typeof(IslandMeta))]
public partial class CityBlueprintJsonContext : JsonSerializerContext
{
}
