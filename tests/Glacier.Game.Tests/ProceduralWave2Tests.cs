namespace Glacier.Game.Tests;

using System;
using System.Diagnostics;
using Glacier.Game.Rendering;
using Glacier.Game.Rendering.Procedural;
using Xunit;

public sealed class ProceduralWave2Tests
{
    [Fact]
    public void SirenNeuralField_PresetsStayCompactSeamlessFiniteAndDivergent()
    {
        foreach (SirenFieldPreset preset in Enum.GetValues<SirenFieldPreset>())
        {
            var net = SirenNeuralField.CreatePreset(preset, seed: 42);
            // Default 6 -> 48 -> 48 -> 48 -> 1 network fits comfortably in ~20 KB.
            Assert.True(net.WeightByteSize <= 24 * 1024, $"Preset {preset} weight size exceeded 24 KB: {net.WeightByteSize} B");

            using var pbr = SirenNeuralField.GeneratePreset(preset, size: 64, timePhase: 0.15f, seed: 42);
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
            double varSum = 0.0;
            for (int i = 0; i < pbr.HeightField.Length; i++)
            {
                double d = pbr.HeightField[i] - mean;
                varSum += d * d;
            }
            double std = Math.Sqrt(varSum / pbr.HeightField.Length);
            Assert.True(std > 0.08, $"Preset {preset} degenerate variance: std={std:F4}");

            // Torus embedding (cos 2pi*u, sin 2pi*u, cos 2pi*v, sin 2pi*v) guarantees C-infinity seamlessness.
            float seamRatio = ComputeSeamToInteriorRatio(pbr.HeightField, 64, 64);
            Assert.True(seamRatio < 1.8f, $"SIREN preset {preset} seam ratio too high: {seamRatio:F3}");

            AssertValidNormalMap(pbr.Normal);
        }

        using var caustics = SirenNeuralField.GeneratePreset(SirenFieldPreset.WaterCaustics, size: 48, timePhase: 0f, seed: 42);
        using var plasma = SirenNeuralField.GeneratePreset(SirenFieldPreset.PlasmaGlow, size: 48, timePhase: 0f, seed: 42);
        using var lens = SirenNeuralField.GeneratePreset(SirenFieldPreset.OpticalLensing, size: 48, timePhase: 0f, seed: 42);

        Assert.True(MeanAbsDiff(caustics.HeightField, plasma.HeightField) > 0.10f);
        Assert.True(MeanAbsDiff(caustics.HeightField, lens.HeightField) > 0.10f);
    }

    [Fact]
    public void SirenNeuralField_TimePhaseAnimatesSmoothlyAndWeightsRoundTrip()
    {
        var netA = SirenNeuralField.CreatePreset(SirenFieldPreset.WaterCaustics, seed: 99);
        var f0 = netA.EvaluateTileable2D(32, 32, timePhase: 0.0f);
        var f0Repeat = netA.EvaluateTileable2D(32, 32, timePhase: 1.0f); // exact period-1 loop!
        var fMid = netA.EvaluateTileable2D(32, 32, timePhase: 0.5f);

        // cos/sin(2pi*t) guarantees exact seamless animation looping from t=0 to t=1.
        for (int i = 0; i < f0.Length; i++)
            Assert.True(MathF.Abs(f0[i] - f0Repeat[i]) < 1e-4f, $"Loop mismatch at {i}: {f0[i]} vs {f0Repeat[i]}");

        Assert.True(MeanAbsDiff(f0, fMid) > 0.02f, "Expected timePhase=0.5 to animate the field.");

        // Weight serialization round-trip preserves exact evaluation.
        float[] weights = new float[netA.ParameterCount];
        netA.SaveWeights(weights);

        var netB = SirenNeuralField.CreatePreset(SirenFieldPreset.WaterCaustics, seed: 12345);
        netB.LoadWeights(weights);
        var fB = netB.EvaluateTileable2D(32, 32, timePhase: 0.0f);
        Assert.True(f0.AsSpan().SequenceEqual(fB));

        // Non-finite weight injection rejected.
        weights[0] = float.NaN;
        Assert.Throws<ArgumentException>(() => netB.LoadWeights(weights));
    }

    [Fact]
    public void SirenNeuralField_ThroughputSanity()
    {
        var sw = Stopwatch.StartNew();
        using var pbr = SirenNeuralField.GeneratePreset(SirenFieldPreset.WaterCaustics, size: 128, timePhase: 0.25f, seed: 42);
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 2000, $"128x128 SIREN synthesis too slow: {sw.ElapsedMilliseconds} ms");
        Assert.Equal(128, pbr.Albedo.Width);
    }

    [Fact]
    public void ProceduralMaterialPack_AllPresetsBuildUploadAndRender()
    {
        using var renderer = new GlacierGraphicsGameRenderer(128, 128);
        using var batch = new SpriteBatch(renderer, maxQuads: 16);

        foreach (ProceduralMaterialPreset preset in Enum.GetValues<ProceduralMaterialPreset>())
        {
            using var instance = ProceduralMaterialPack.Create(preset, size: 48, seed: 42);
            int texId = instance.UploadAndCreateMaterial(renderer, out MaterialPbr mat);

            Assert.True(texId > 0);
            Assert.Equal(texId, mat.TextureId);
            Assert.InRange(mat.Metallic, 0f, 1f);
            Assert.InRange(mat.Roughness, 0.04f, 1f);

            batch.Begin();
            batch.DrawSprite(texId, 0, 0, 128, 128, Color32.White);
            batch.End();
            renderer.Present();
            renderer.DestroyTexture(texId);

            if (preset == ProceduralMaterialPreset.SelfHealingArmor)
            {
                Assert.NotNull(instance.HealingField);
                instance.HealingField!.ApplyCircularDamage(16, 16, radius: 5);
                float damagedRmse = instance.HealingField.ComputeRmse();
                Assert.True(damagedRmse > 0.05f);

                Assert.True(instance.StepSelfHealing(60, out var healedTextures));
                using (healedTextures)
                {
                    Assert.NotNull(healedTextures);
                    Assert.True(instance.HealingField.ComputeRmse() < damagedRmse);
                }
            }
            else
            {
                Assert.Null(instance.HealingField);
                Assert.False(instance.StepSelfHealing(1, out _));
            }
        }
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
            Assert.True(MathF.Abs(len - 1f) < 0.03f);
            Assert.True(nz > 0f);
            Assert.Equal(255, bytes[o + 3]);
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
