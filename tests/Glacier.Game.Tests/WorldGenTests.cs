namespace Glacier.Game.Tests;

using System;
using System.IO;
using System.Numerics;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;
using Glacier.Game.Rendering;
using Glacier.Game.WorldGen;
using Xunit;

public sealed class WorldGenTests
{
    [Fact]
    public void CoordinateFrame_ZUpToYUp_MapsRoofNormalToPlusY_AndPreservesYaw()
    {
        // Canonical Z-up roof normal (0, 0, 1) must map to Y-up (0, 1, 0) in Glacier.Game.
        Vector3 gameUp = CityCoordinateFrame.ToGameNormal(Vector3.UnitZ);
        Assert.Equal(Vector3.UnitY, gameUp);

        // Right-handed swizzle: (x, y, z) -> (x, z, -y)
        Vector3 gamePos = CityCoordinateFrame.ToGamePosition(new Vector3(12f, 34f, 5f));
        Assert.Equal(new Vector3(12f, 5f, -34f), gamePos);

        // Preserves handedness: +X cross +Y = +Z in Z-up; mapped X cross Y' = Z' -> (1,0,0) x (0,0,-1) = (0,1,0) == +Y.
        Vector3 gx = CityCoordinateFrame.ToGameNormal(Vector3.UnitX);
        Vector3 gy = CityCoordinateFrame.ToGameNormal(Vector3.UnitY);
        Assert.Equal(gameUp, Vector3.Cross(gx, gy));

        // Transform yaw rotates around +Y in Glacier.Game.
        var inst = new InstanceRecord(10f, 20f, 1.4f, MathF.PI * 0.5f, 0f, 1f, 2f, 3f, 0, 0, 0xFFFFFFFFu, 0.7f);
        Transform3D tr = CityCoordinateFrame.ToGameTransform(in inst);
        Assert.Equal(new Vector3(10f, 1.4f, -20f), tr.Position);
        Assert.Equal(new Vector3(1f, 3f, 2f), tr.Scale);

        Vector3 rotatedUp = Vector3.Transform(Vector3.UnitY, tr.Rotation);
        Assert.True(Vector3.Distance(Vector3.UnitY, rotatedUp) < 1e-5f);
    }

    [Fact]
    public void MalePhase0_GeneratesAtLeast1000Buildings_WithZeroOverlaps_AndDeterministicSeed()
    {
        CityBlueprint bpA = CityBlueprint.CreateMaleMaldivesPhase0(seed: 1901);
        CityBlueprint bpB = CityBlueprint.CreateMaleMaldivesPhase0(seed: 1901);

        CityData cityA = CityParcelGenerator.Generate(bpA);
        CityData cityB = CityParcelGenerator.Generate(bpB);

        Assert.True(cityA.Buildings.Count >= 1000, $"Expected >= 1000 buildings, got {cityA.Buildings.Count}");
        Assert.Equal(cityA.Buildings.Count, cityB.Buildings.Count);
        Assert.Equal(cityA.Instances.Count, cityB.Instances.Count);
        Assert.Equal(cityA.Buildings[0], cityB.Buildings[0]);
        Assert.Equal(cityA.Buildings[^1], cityB.Buildings[^1]);

        int overlaps = CollisionFreeScatterer.VerifyZeroBuildingOverlaps(cityA);
        Assert.Equal(0, overlaps);
    }

    [Fact]
    public void CityBundle_RoundTripsParquet_Under2MbBudget_AndSpawnsEcsEntities()
    {
        CityBlueprint bp = CityBlueprint.CreateMaleMaldivesPhase0(seed: 1901);
        CityData city = CityParcelGenerator.Generate(bp);

        string tempBundle = Path.Combine(Path.GetTempPath(), $"male_phase0_test_{Guid.NewGuid():N}.glaciercity");
        try
        {
            long bytes = CityBundleWriter.WriteBundle(city, tempBundle);
            Assert.True(bytes > 0 && bytes < 2 * 1024 * 1024, $"Expected bundle < 2 MB, got {bytes} bytes");

            CityData loaded = CityBundleLoader.Load(tempBundle);
            Assert.Equal(city.Blueprint.Name, loaded.Blueprint.Name);
            Assert.Equal(city.Buildings.Count, loaded.Buildings.Count);
            Assert.Equal(city.Instances.Count, loaded.Instances.Count);
            Assert.Equal(city.Roads.Count, loaded.Roads.Count);

            // Spot-check quantization accuracy on the Mosque landmark (archetype 4 at (0, 84, 1.4)).
            InstanceRecord mosque = Assert.Single(loaded.Instances, i => i.ArchetypeId == 4);
            Assert.InRange(mosque.X, -0.1f, 0.1f);
            Assert.InRange(mosque.Y, 83.9f, 84.1f);
            Assert.InRange(mosque.Z, 1.35f, 1.45f);

            using var world = new World();
            int spawned = CityBundleLoader.SpawnIntoWorld(world, loaded);
            Assert.Equal(loaded.Instances.Count, spawned);
        }
        finally
        {
            if (File.Exists(tempBundle)) File.Delete(tempBundle);
        }
    }

    [Fact]
    public void OsmFootprintImporter_ParsesMaleGeoJson_ToZUpMeters_WithZeroOverlaps()
    {
        const string sampleGeoJson = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": { "highway": "primary" },
              "geometry": {
                "type": "LineString",
                "coordinates": [[73.5080, 4.1750], [73.5095, 4.1750]]
              }
            },
            {
              "type": "Feature",
              "properties": { "building": "yes", "building:levels": "5" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[73.5082, 4.1752], [73.5083, 4.1752], [73.5083, 4.1753], [73.5082, 4.1753], [73.5082, 4.1752]]]
              }
            },
            {
              "type": "Feature",
              "properties": { "building": "commercial", "height": "18m" },
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[73.5088, 4.1752], [73.5089, 4.1752], [73.5089, 4.1753], [73.5088, 4.1753], [73.5088, 4.1752]]]
              }
            }
          ]
        }
        """;

        CityData city = OsmFootprintImporter.ImportGeoJson(sampleGeoJson, originLon: 73.5085, originLat: 4.1752);
        Assert.Single(city.Roads);
        Assert.Equal(2, city.Buildings.Count);
        Assert.Equal(0, CollisionFreeScatterer.VerifyZeroBuildingOverlaps(city));
        Assert.InRange(city.Buildings[0].HeightZ, 15.0f, 16.0f);
        Assert.InRange(city.Buildings[1].HeightZ, 17.5f, 18.5f);
    }

    [Fact]
    public void MalePhase1_Generates12KBuildings_880KInstances_ZeroOverlaps_Under15Mb()
    {
        CityBlueprint bp = CityBlueprint.CreateMaleMaldivesPhase1(seed: 1902);
        CityData city = CityParcelGenerator.Generate(bp);

        Assert.Equal(64, bp.Archetypes.Count);
        Assert.True(city.Buildings.Count >= 12000, $"Expected >= 12,000 buildings, got {city.Buildings.Count}");
        Assert.True(city.Instances.Count >= 880000, $"Expected >= 880,000 instances, got {city.Instances.Count}");
        Assert.Equal(0, CollisionFreeScatterer.VerifyZeroBuildingOverlaps(city));

        string tempBundle = Path.Combine(Path.GetTempPath(), $"male_phase1_test_{Guid.NewGuid():N}.glaciercity");
        try
        {
            long bytes = CityBundleWriter.WriteBundle(city, tempBundle);
            Assert.True(bytes > 0 && bytes < 15L * 1024 * 1024, $"Expected bundle < 15 MB, got {bytes:N0} bytes");
        }
        finally
        {
            if (File.Exists(tempBundle)) File.Delete(tempBundle);
        }
    }

    [Fact]
    public void TrafficBoatsMaintainClearanceFromFireBarge()
    {
        CityData city = CityParcelGenerator.Generate(CityBlueprint.CreateMaleMaldivesPhase1(1902));
        var traffic = new CityTrafficSystem(city, vehicleCount: 0, boatCount: 90, seed: 777);
        var inst = new MeshInstance3D[traffic.TotalAgentCount];
        var arch = new byte[traffic.TotalAgentCount];

        for (int frame = 0; frame < 300; frame++)
        {
            int n = traffic.Step(1f / 30f, inst, arch);
            Assert.Equal(90, n);
            for (int i = 0; i < n; i++)
            {
                Vector3 p = inst[i].Position;
                Quaternion q = inst[i].RotationQuat;
                Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z));
                Assert.True(float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W));
                float dx = p.X - CityTrafficSystem.FireBargeX;
                float dz = p.Z - CityTrafficSystem.FireBargeZ;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                Assert.True(dist >= 34.9f, $"Boat {i} at frame {frame} entered fire barge zone (dist={dist:F2}m < 34.9m)");
            }
        }
    }

    [Fact]
    public void TrafficVehiclesStayFiniteAndDistributedAcrossRoads()
    {
        CityData city = CityParcelGenerator.Generate(CityBlueprint.CreateMaleMaldivesPhase1(1902));
        var traffic = new CityTrafficSystem(city, vehicleCount: 600, boatCount: 90, seed: 777);
        var inst = new MeshInstance3D[traffic.TotalAgentCount];
        var arch = new byte[traffic.TotalAgentCount];

        for (int frame = 0; frame < 300; frame++)
        {
            int n = traffic.Step(1f / 30f, inst, arch);
            Assert.Equal(690, n);
            for (int i = 0; i < 600; i++)
            {
                Vector3 p = inst[i].Position;
                Quaternion q = inst[i].RotationQuat;
                Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z), $"Vehicle {i} non-finite pos at frame {frame}");
                Assert.True(float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W), $"Vehicle {i} non-finite rot at frame {frame}");
                Assert.True(MathF.Abs(p.X) < 1200f && MathF.Abs(p.Z) < 1200f, $"Vehicle {i} escaped island bounds at frame {frame}: {p}");
            }
        }
    }
}
