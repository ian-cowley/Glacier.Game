namespace Glacier.Game.Tests;

using System;
using System.Diagnostics;
using Glacier.Game.Rendering;
using Glacier.Game.Rendering.Procedural;
using Xunit;

public sealed class ProceduralScienceTextureTests
{
    [Fact]
    public void GrayScott_AllPresetsStayAliveFiniteAndBounded()
    {
        foreach (GrayScottPreset preset in Enum.GetValues<GrayScottPreset>())
        {
            using var pbr = GrayScottTuringGenerator.GeneratePreset(preset, size: 64, steps: 900, seed: 42);
            Assert.Equal(64, pbr.Width);
            Assert.Equal(64, pbr.Height);
            Assert.Equal(TextureWrap.Repeat, pbr.Albedo.Sampler.WrapU);
            Assert.Equal(TextureWrap.Repeat, pbr.Albedo.Sampler.WrapV);
            Assert.Equal(TextureWrap.Repeat, pbr.Normal.Sampler.WrapU);
            Assert.Equal(TextureWrap.Repeat, pbr.Roughness.Sampler.WrapU);

            var p = GrayScottTuringGenerator.GetPresetParameters(preset);
            var sim = new GrayScottTuringGenerator(64, 64, p, seed: 42);
            sim.Step(900);

            var fieldV = sim.FieldV;
            double sum = 0.0;
            for (int i = 0; i < fieldV.Length; i++)
            {
                float v = fieldV[i];
                Assert.True(float.IsFinite(v), $"Preset {preset} produced non-finite V at index {i}");
                Assert.InRange(v, 0f, 1f);
                sum += v;
            }

            double mean = sum / fieldV.Length;
            double varSum = 0.0;
            for (int i = 0; i < fieldV.Length; i++)
            {
                double d = fieldV[i] - mean;
                varSum += d * d;
            }
            double std = Math.Sqrt(varSum / fieldV.Length);

            Assert.True(std > 0.02, $"Preset {preset} collapsed/extinct: std={std:F4}, mean={mean:F4}");
            AssertValidNormalMap(pbr.Normal);
            AssertValidRoughnessMap(pbr.Roughness, GrayScottTuringGenerator.GetPresetPalette(preset));
        }
    }

    [Fact]
    public void GrayScott_DeterminismAndSeedDivergence()
    {
        using var a = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Coral, size: 48, steps: 400, seed: 12345);
        using var b = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Coral, size: 48, steps: 400, seed: 12345);
        using var c = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Coral, size: 48, steps: 400, seed: 99999);

        Assert.True(a.Albedo.AsBytes().SequenceEqual(b.Albedo.AsBytes()));
        Assert.True(a.Normal.AsBytes().SequenceEqual(b.Normal.AsBytes()));
        Assert.True(a.Roughness.AsBytes().SequenceEqual(b.Roughness.AsBytes()));
        Assert.False(a.Albedo.AsBytes().SequenceEqual(c.Albedo.AsBytes()));
    }

    [Fact]
    public void GrayScott_PresetsDivergeSignificantly()
    {
        using var coral = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Coral, size: 48, steps: 700, seed: 42);
        using var labyrinth = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Labyrinth, size: 48, steps: 700, seed: 42);
        using var mitosis = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Mitosis, size: 48, steps: 700, seed: 42);
        using var rust = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.RustWeathering, size: 48, steps: 700, seed: 42);

        Assert.True(MeanAbsDiff(coral.HeightField, labyrinth.HeightField) > 0.08f);
        Assert.True(MeanAbsDiff(coral.HeightField, mitosis.HeightField) > 0.08f);
        Assert.True(MeanAbsDiff(labyrinth.HeightField, rust.HeightField) > 0.08f);
    }

    [Fact]
    public void GrayScott_NinePointIsotropicStencil_ConservesAndStaysSeamless()
    {
        var params9 = GrayScottTuringGenerator.GetPresetParameters(GrayScottPreset.Labyrinth) with
        {
            Stencil = LaplacianStencil.NinePointIsotropic
        };

        var sim = new GrayScottTuringGenerator(64, 64, params9, seed: 7);
        sim.Step(600);

        var palette = GrayScottTuringGenerator.GetPresetPalette(GrayScottPreset.Labyrinth);
        using var pbr = sim.BakePbrTextures(in palette);

        float seamRatio = ComputeSeamToInteriorRatio(pbr.HeightField, 64, 64);
        Assert.True(seamRatio < 2.2f, $"Expected seamless wraparound ratio < 2.2, got {seamRatio:F3}");
        AssertValidNormalMap(pbr.Normal);
    }

    [Fact]
    public void GrayScott_FivePointStencil_IsSeamlessAcrossToroidalEdges()
    {
        using var pbr = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Fingerprint, size: 64, steps: 800, seed: 11);
        float seamRatio = ComputeSeamToInteriorRatio(pbr.HeightField, 64, 64);
        Assert.True(seamRatio < 2.2f, $"Expected seamless wraparound ratio < 2.2, got {seamRatio:F3}");
    }

    [Fact]
    public void GrayScott_InvalidCflAndArguments_Throw()
    {
        var unstable = new GrayScottParameters(Feed: 0.05f, Kill: 0.06f, Du: 0.35f, Dv: 0.08f, Dt: 1.0f);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GrayScottTuringGenerator(32, 32, unstable));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GrayScottTuringGenerator(4, 32, GrayScottTuringGenerator.GetPresetParameters(GrayScottPreset.Coral)));
    }

    [Fact]
    public void Chladni_BesselFunctionMatchesKnownZerosAndIdentities()
    {
        Assert.Equal(1f, ChladniModalGenerator.BesselJ(0, 0f), 6);
        Assert.Equal(0f, ChladniModalGenerator.BesselJ(1, 0f), 6);
        Assert.True(MathF.Abs(ChladniModalGenerator.BesselJ(0, 2.4048256f)) < 1e-5f);
        Assert.True(MathF.Abs(ChladniModalGenerator.BesselJ(1, 3.8317060f)) < 1e-5f);
        Assert.True(MathF.Abs(ChladniModalGenerator.BesselJ(4, 11.0647095f)) < 1e-4f);
        Assert.True(MathF.Abs(ChladniModalGenerator.BesselJ(6, 20.3207892f)) < 1e-4f);
    }

    [Fact]
    public void Chladni_AllPresetsProduceValidSeamlessPbrSets()
    {
        foreach (ChladniPreset preset in Enum.GetValues<ChladniPreset>())
        {
            using var pbr = ChladniModalGenerator.GeneratePreset(preset, size: 64);
            Assert.Equal(64, pbr.Width);
            Assert.Equal(64, pbr.Height);

            double sum = 0.0;
            for (int i = 0; i < pbr.HeightField.Length; i++)
            {
                float h = pbr.HeightField[i];
                Assert.True(float.IsFinite(h));
                Assert.InRange(h, 0f, 1f);
                sum += h;
            }
            double mean = sum / pbr.HeightField.Length;
            Assert.True(mean > 0.05 && mean < 0.95, $"Preset {preset} degenerate height mean={mean:F4}");

            // Every square Chladni mode evaluated on [-1, 1]^2 is strictly C1-periodic.
            float seamRatio = ComputeSeamToInteriorRatio(pbr.HeightField, 64, 64);
            Assert.True(seamRatio < 2.0f, $"Chladni preset {preset} seam ratio too high: {seamRatio:F3}");

            AssertValidNormalMap(pbr.Normal);
            AssertValidRoughnessMap(pbr.Roughness, ChladniModalGenerator.GetPresetPalette(preset));
        }
    }

    [Fact]
    public void SobelNormalMap_FlatFieldIsUnitZ_AndFlipGreenInvertsY()
    {
        float[] flat = new float[16 * 16];
        Array.Fill(flat, 0.5f);
        byte[] normFlat = new byte[16 * 16 * 4];
        PbrTextureBaker.ComputeSobelNormalMap(flat, 16, 16, strength: 4f, normFlat);

        for (int i = 0; i < 16 * 16; i++)
        {
            int o = i * 4;
            Assert.Equal(128, normFlat[o]);
            Assert.Equal(128, normFlat[o + 1]);
            Assert.Equal(255, normFlat[o + 2]);
            Assert.Equal(255, normFlat[o + 3]);
        }

        float[] slope = new float[16 * 16];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                slope[y * 16 + x] = MathF.Sin(y * 2f * MathF.PI / 16f) * 0.5f + 0.5f;

        byte[] normGl = new byte[16 * 16 * 4];
        byte[] normDx = new byte[16 * 16 * 4];
        PbrTextureBaker.ComputeSobelNormalMap(slope, 16, 16, strength: 3f, normGl, flipGreen: false);
        PbrTextureBaker.ComputeSobelNormalMap(slope, 16, 16, strength: 3f, normDx, flipGreen: true);

        int maxDelta = 0;
        for (int i = 0; i < 16 * 16; i++)
        {
            int o = i * 4;
            Assert.Equal(normGl[o], normDx[o]);         // X unchanged
            Assert.Equal(normGl[o + 2], normDx[o + 2]); // Z unchanged
            float gy = normGl[o + 1] / 255f * 2f - 1f;
            float dy = normDx[o + 1] / 255f * 2f - 1f;
            Assert.True(MathF.Abs(gy + dy) < 0.02f, $"flipGreen mismatch: gl={gy}, dx={dy}");
            maxDelta = Math.Max(maxDelta, Math.Abs(normGl[o + 1] - normDx[o + 1]));
        }
        Assert.True(maxDelta > 40, "Expected slope normal map to contain non-trivial Y derivatives.");
    }

    [Fact]
    public void SelfHealingField_RegrowsStrictlyInwardAndConverges()
    {
        using var targetPbr = ChladniModalGenerator.GeneratePreset(ChladniPreset.StarburstMandala, size: 48);
        var healer = new SelfHealingField(48, 48, targetPbr.HeightField, healRate: 0.25f, fireRate: 1.0f, aliveThreshold: 0.1f, seed: 7);

        Assert.Equal(0f, healer.ComputeRmse(), 5);
        Assert.Equal(1f, healer.ComputeMeanIntegrity(), 5);

        // Inflict a large circular wound (radius 7) centered at (0, 0) to also verify periodic wrapping.
        healer.ApplyCircularDamage(0, 0, radius: 7, residualIntegrity: 0f);
        float damagedRmse = healer.ComputeRmse();
        Assert.True(damagedRmse > 0.10f, $"Expected significant damage RMSE, got {damagedRmse:F4}");

        // After 1 step, the deep interior center (0, 0) must still be dormant (zero living 3x3 neighbors).
        healer.Step(1);
        Assert.Equal(0f, healer.IntegrityField[0], 5);

        // Over successive steps, the wound front heals strictly inward and RMSE shrinks monotonically.
        float prevRmse = healer.ComputeRmse();
        healer.Step(15);
        float midRmse = healer.ComputeRmse();
        Assert.True(midRmse < prevRmse, $"Expected healing progress: mid={midRmse:F4} >= prev={prevRmse:F4}");

        healer.Step(180);
        float finalRmse = healer.ComputeRmse();
        float finalIntegrity = healer.ComputeMeanIntegrity();
        Assert.True(finalRmse < 0.005f, $"Expected near-complete regeneration, got RMSE={finalRmse:F5}");
        Assert.True(finalIntegrity > 0.995f, $"Expected integrity ~1.0, got {finalIntegrity:F5}");
    }

    [Fact]
    public void SelfHealingField_IsDeterministicWithSameSeed()
    {
        using var targetPbr = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Coral, size: 32, steps: 200, seed: 42);
        var a = new SelfHealingField(32, 32, targetPbr.HeightField, healRate: 0.22f, fireRate: 0.55f, seed: 555);
        var b = new SelfHealingField(32, 32, targetPbr.HeightField, healRate: 0.22f, fireRate: 0.55f, seed: 555);

        a.ApplyRectDamage(8, 8, 10, 10);
        b.ApplyRectDamage(8, 8, 10, 10);
        a.Step(25);
        b.Step(25);

        Assert.True(a.CurrentField.SequenceEqual(b.CurrentField));
        Assert.True(a.IntegrityField.SequenceEqual(b.IntegrityField));
    }

    [Fact]
    public void ProceduralPbrTextureSet_IntegratesWithRendererAndHitsThroughputTarget()
    {
        var sw = Stopwatch.StartNew();
        using var pbr = GrayScottTuringGenerator.GeneratePreset(GrayScottPreset.Coral, size: 128, steps: 600, seed: 42);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 2000, $"128x128 Gray-Scott 600 steps + PBR bake too slow: {sw.ElapsedMilliseconds} ms");

        using var renderer = new GlacierGraphicsGameRenderer(256, 256);
        int texId = pbr.UploadAlbedo(renderer);
        var mat = pbr.ToMaterialPbr(texId, defaultRoughness: 0.55f);
        Assert.Equal(texId, mat.TextureId);

        using var batch = new SpriteBatch(renderer, maxQuads: 16);
        batch.Begin();
        batch.DrawSprite(texId, 0, 0, 256, 256, Color32.White);
        batch.End();
        renderer.Present();

        byte[] png = renderer.EncodeToPng();
        Assert.True(png.Length > 256);
        Assert.Equal(0x89, png[0]);
        renderer.DestroyTexture(texId);
    }

    private static void AssertValidNormalMap(Texture2D normal)
    {
        var bytes = normal.AsBytes();
        int count = normal.Width * normal.Height;
        for (int i = 0; i < count; i++)
        {
            int o = i * 4;
            float nx = bytes[o] / 255f * 2f - 1f;
            float ny = bytes[o + 1] / 255f * 2f - 1f;
            float nz = bytes[o + 2] / 255f * 2f - 1f;
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            Assert.True(MathF.Abs(len - 1f) < 0.03f, $"Non-unit normal at pixel {i}: ({nx:F3}, {ny:F3}, {nz:F3}), len={len:F4}");
            Assert.True(nz > 0f, $"Tangent-space normal Z must point outward (+Z) at pixel {i}, got {nz:F4}");
            Assert.Equal(255, bytes[o + 3]);
        }
    }

    private static void AssertValidRoughnessMap(Texture2D roughness, in PbrMaterialPalette palette)
    {
        var bytes = roughness.AsBytes();
        float minR = MathF.Min(palette.LowRoughness, palette.HighRoughness) - 0.01f;
        float maxR = MathF.Max(palette.LowRoughness, palette.HighRoughness) + 0.01f;
        int count = roughness.Width * roughness.Height;
        for (int i = 0; i < count; i++)
        {
            int o = i * 4;
            Assert.Equal(bytes[o], bytes[o + 1]);
            Assert.Equal(bytes[o], bytes[o + 2]);
            Assert.Equal(255, bytes[o + 3]);
            float r = bytes[o] / 255f;
            Assert.InRange(r, minR, maxR);
        }
    }

    private static float MeanAbsDiff(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        double sum = 0.0;
        for (int i = 0; i < a.Length; i++)
            sum += Math.Abs(a[i] - b[i]);
        return (float)(sum / a.Length);
    }

    private static float ComputeSeamToInteriorRatio(ReadOnlySpan<float> field, int width, int height)
    {
        double seamSum = 0.0;
        int seamCount = 0;
        for (int y = 0; y < height; y++)
        {
            seamSum += Math.Abs(field[y * width] - field[y * width + (width - 1)]);
            seamCount++;
        }
        for (int x = 0; x < width; x++)
        {
            seamSum += Math.Abs(field[x] - field[(height - 1) * width + x]);
            seamCount++;
        }

        double interiorSum = 0.0;
        int interiorCount = 0;
        for (int y = 0; y < height - 1; y++)
        {
            for (int x = 0; x < width - 1; x++)
            {
                float c = field[y * width + x];
                interiorSum += Math.Abs(c - field[y * width + x + 1]);
                interiorSum += Math.Abs(c - field[(y + 1) * width + x]);
                interiorCount += 2;
            }
        }

        double seamMean = seamSum / Math.Max(1, seamCount);
        double interiorMean = interiorSum / Math.Max(1, interiorCount);
        if (interiorMean < 1e-6) return 0f;
        return (float)(seamMean / interiorMean);
    }
}
