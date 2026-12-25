namespace Glacier.Game.Rendering.Procedural;

using System;
using System.Runtime.CompilerServices;
using Glacier.Game.Rendering;

/// <summary>
/// Geometry basis for Chladni acoustic eigenmodes from the RESONANCE suite.
/// </summary>
public enum ChladniGeometry : byte
{
    Square = 0,
    Circular = 1
}

/// <summary>
/// Curated Chladni resonance presets matching the RESONANCE laboratory suite.
/// </summary>
public enum ChladniPreset
{
    MalteseCross = 0,
    Labyrinth = 1,
    StarburstMandala = 2,
    AcousticButterfly = 3,
    TwinInterference = 4,
    CathedralRose = 5,
    LotusRings = 6,
    CrownHalo = 7
}

/// <summary>
/// Mode indices and blending weights for a Chladni standing-wave pattern.
/// </summary>
public readonly record struct ChladniParameters(
    ChladniGeometry Geometry,
    int M,
    int N,
    float Gamma = -1f,
    float Morph = 0f,
    int M2 = 2,
    int N2 = 4,
    float RidgeSharpness = 6f);

/// <summary>
/// Deterministic, Native AOT-safe Chladni acoustic eigenmode synthesizer for metallic,
/// architectural, and crystalline micro-detail PBR textures.
/// Square modes evaluate over the full symmetric plate <c>[-1, 1]^2</c>, making every
/// integer <c>(m, n)</c> pair strictly C1-periodic and seamlessly tileable.
/// </summary>
public static class ChladniModalGenerator
{
    // First 6 positive zeros j_{m,n} of Bessel J_m(x) for m in [0..6], accurate to < 1e-6.
    private static readonly float[][] BesselZeros =
    [
        [2.4048256f, 5.5200781f, 8.6537279f, 11.7915344f, 14.9309177f, 18.0710640f], // J_0
        [3.8317060f, 7.0155867f, 10.1734681f, 13.3236919f, 16.4706301f, 19.6158585f], // J_1
        [5.1356223f, 8.4172441f, 11.6198412f, 14.7959518f, 17.9598195f, 21.1169971f], // J_2
        [6.3801619f, 9.7610231f, 13.0152007f, 16.2234662f, 19.4094152f, 22.5827296f], // J_3
        [7.5883424f, 11.0647095f, 14.3725367f, 17.6159660f, 20.8269330f, 24.0190195f], // J_4
        [8.7714838f, 12.3386042f, 15.7001741f, 18.9801339f, 22.2177999f, 25.4303412f], // J_5
        [9.9361095f, 13.5892902f, 17.0038197f, 20.3207892f, 23.5860844f, 26.8201520f]  // J_6
    ];

    public static ChladniParameters GetPresetParameters(ChladniPreset preset) => preset switch
    {
        ChladniPreset.MalteseCross      => new(ChladniGeometry.Square, 1, 3, -1.0f, 0.0f, 2, 4, 6.0f),
        ChladniPreset.Labyrinth         => new(ChladniGeometry.Square, 2, 5, -1.0f, 0.0f, 3, 6, 7.0f),
        ChladniPreset.StarburstMandala  => new(ChladniGeometry.Square, 3, 7, -1.0f, 0.0f, 4, 7, 8.0f),
        ChladniPreset.AcousticButterfly => new(ChladniGeometry.Square, 4, 9, -0.78f, 0.0f, 2, 8, 8.0f),
        ChladniPreset.TwinInterference  => new(ChladniGeometry.Square, 2, 5, -0.85f, 0.45f, 4, 7, 7.5f),
        ChladniPreset.CathedralRose     => new(ChladniGeometry.Circular, 4, 2, 0.0f, 0.0f, 6, 3, 6.5f),
        ChladniPreset.LotusRings        => new(ChladniGeometry.Circular, 0, 4, 0.0f, 0.0f, 2, 4, 6.5f),
        ChladniPreset.CrownHalo         => new(ChladniGeometry.Circular, 6, 3, 0.0f, 0.0f, 3, 5, 7.0f),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown Chladni preset.")
    };

    public static PbrMaterialPalette GetPresetPalette(ChladniPreset preset) => preset switch
    {
        ChladniPreset.CathedralRose or ChladniPreset.CrownHalo => new(
            new Color32(42, 34, 48, 255), new Color32(174, 152, 118, 255), new Color32(250, 240, 206, 255),
            0.34f, 0.14f, 0.90f, 2.4f),
        ChladniPreset.LotusRings => new(
            new Color32(22, 36, 46, 255), new Color32(94, 172, 198, 255), new Color32(238, 250, 255, 255),
            0.28f, 0.10f, 0.65f, 2.2f),
        _ => PbrMaterialPalette.BrushedBrass
    };

    /// <summary>
    /// Evaluates the signed Chladni displacement eigenmode field <c>psi</c> across a <c>width x height</c> grid.
    /// </summary>
    public static float[] GenerateEigenmodeField(int width, int height, in ChladniParameters parameters)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        float[] psi = new float[checked(width * height)];
        FillEigenmodeField(psi, width, height, in parameters);
        return psi;
    }

    /// <summary>
    /// Fills <paramref name="psiOut"/> with the signed standing-wave displacement field.
    /// </summary>
    public static void FillEigenmodeField(Span<float> psiOut, int width, int height, in ChladniParameters parameters)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int expected = checked(width * height);
        if (psiOut.Length < expected)
            throw new ArgumentException($"Expected output length >= {expected}, got {psiOut.Length}.", nameof(psiOut));

        float morph = Math.Clamp(parameters.Morph, 0f, 1f);
        float invW = 2f / width;
        float invH = 2f / height;

        for (int y = 0; y < height; y++)
        {
            // Sample at cell center in [-1, 1] shifted to remain strictly periodic at wrap boundaries.
            float v = (y + 0.5f) * invH - 1f;
            int row = y * width;

            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) * invW - 1f;
                float p1 = EvaluateSingleMode(u, v, parameters.Geometry, parameters.M, parameters.N, parameters.Gamma);
                float val = p1;
                if (morph > 1e-5f)
                {
                    float p2 = EvaluateSingleMode(u, v, parameters.Geometry, parameters.M2, parameters.N2, parameters.Gamma);
                    val = p1 + (p2 - p1) * morph;
                }
                psiOut[row + x] = val;
            }
        }
    }

    /// <summary>
    /// Converts a signed eigenmode field into a nodal-line height field in <c>[0, 1]</c>,
    /// peaking along Chladni nodal curves (<c>psi == 0</c>) where crystalline/metallic grains accumulate.
    /// </summary>
    public static void ConvertToNodalRidgeHeight(ReadOnlySpan<float> psi, Span<float> heightOut, float ridgeSharpness = 6f)
    {
        if (heightOut.Length < psi.Length)
            throw new ArgumentException($"Output length {heightOut.Length} is smaller than input length {psi.Length}.", nameof(heightOut));

        float maxAbs = 0f;
        for (int i = 0; i < psi.Length; i++)
        {
            float a = MathF.Abs(psi[i]);
            if (a > maxAbs) maxAbs = a;
        }

        if (maxAbs < 1e-6f)
        {
            heightOut[..psi.Length].Clear();
            return;
        }

        float invMax = 1f / maxAbs;
        float k = Math.Max(0.5f, ridgeSharpness);
        for (int i = 0; i < psi.Length; i++)
        {
            float normAbs = MathF.Abs(psi[i]) * invMax;
            heightOut[i] = MathF.Exp(-k * normAbs);
        }
    }

    /// <summary>
    /// Evaluates a single square or circular Chladni eigenmode at normalized plate coordinates <c>(u, v) in [-1, 1]^2</c>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float EvaluateSingleMode(float u, float v, ChladniGeometry geometry, int m, int n, float gamma)
    {
        if (geometry == ChladniGeometry.Square)
        {
            float c1 = MathF.Cos(m * MathF.PI * u) * MathF.Cos(n * MathF.PI * v);
            float c2 = MathF.Cos(n * MathF.PI * u) * MathF.Cos(m * MathF.PI * v);
            return c1 + gamma * c2;
        }

        float r = MathF.Sqrt(u * u + v * v);
        if (r >= 1f) return 0f;

        int order = Math.Clamp(Math.Abs(m), 0, 6);
        int radialIdx = Math.Clamp(Math.Max(1, n), 1, 6);
        float root = BesselZeros[order][radialIdx - 1];
        float angular = order == 0 ? 1f : MathF.Cos(order * MathF.Atan2(v, u));
        // Smooth radial edge taper keeps circular tiles seamless across boundaries.
        float envelope = 1f - r * r;
        return BesselJ(order, root * r) * angular * envelope;
    }

    /// <summary>
    /// Generates a complete seamlessly tileable PBR texture set for a curated Chladni preset.
    /// </summary>
    public static ProceduralPbrTextureSet GeneratePreset(ChladniPreset preset, int size = 128)
    {
        var parameters = GetPresetParameters(preset);
        var palette = GetPresetPalette(preset);
        return Generate(size, size, in parameters, in palette);
    }

    /// <summary>
    /// Generates a complete seamlessly tileable PBR texture set for custom Chladni mode parameters.
    /// </summary>
    public static ProceduralPbrTextureSet Generate(int width, int height, in ChladniParameters parameters, in PbrMaterialPalette palette)
    {
        float[] psi = GenerateEigenmodeField(width, height, in parameters);
        float[] ridge = new float[psi.Length];
        ConvertToNodalRidgeHeight(psi, ridge, parameters.RidgeSharpness);
        return PbrTextureBaker.BakePbrSet(ridge, width, height, in palette);
    }

    /// <summary>
    /// Evaluates the cylindrical Bessel function of the first kind <c>J_m(x)</c> via power series
    /// (for <c>|x| &lt;= 14</c>) and Hankel asymptotic expansion (for larger arguments).
    /// </summary>
    public static float BesselJ(int m, float x)
    {
        if (x == 0f) return m == 0 ? 1f : 0f;
        int order = Math.Abs(m);
        double ax = Math.Abs((double)x);

        double val;
        if (ax <= 28.0)
        {
            double halfX = ax * 0.5;
            double term = 1.0;
            for (int k = 1; k <= order; k++)
                term *= halfX / k;

            double sum = term;
            double negHalfX2 = -halfX * halfX;
            for (int k = 1; k <= 80; k++)
            {
                term *= negHalfX2 / (k * (k + order));
                sum += term;
                if (Math.Abs(term) <= 1e-13 * Math.Abs(sum))
                    break;
            }
            val = sum;
        }
        else
        {
            double mu = 4.0 * order * order;
            double z8 = 8.0 * ax;
            double t1 = (mu - 1.0) / z8;
            double t2 = t1 * (mu - 9.0) / (2.0 * z8);
            double t3 = t2 * (mu - 25.0) / (3.0 * z8);
            double t4 = t3 * (mu - 49.0) / (4.0 * z8);
            double p = 1.0 - t2 + t4;
            double q = t1 - t3;
            double chi = ax - (order * 0.5 + 0.25) * Math.PI;
            val = Math.Sqrt(2.0 / (Math.PI * ax)) * (p * Math.Cos(chi) - q * Math.Sin(chi));
        }

        if (x < 0f && (order & 1) != 0)
            val = -val;
        if (m < 0 && (order & 1) != 0)
            val = -val;
        return (float)val;
    }
}
