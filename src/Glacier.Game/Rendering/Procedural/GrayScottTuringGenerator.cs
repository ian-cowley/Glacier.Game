namespace Glacier.Game.Rendering.Procedural;

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Glacier.Game.Rendering;

/// <summary>
/// Curated Gray-Scott reaction-diffusion parameter landmarks verified from the
/// PROJECT GENESIS 2,304-world Turing phase sweep.
/// </summary>
public enum GrayScottPreset
{
    Mitosis = 0,
    Coral = 1,
    Labyrinth = 2,
    Solitons = 3,
    ZebraStripes = 4,
    Fingerprint = 5,
    SpiralChaos = 6,
    NegativeHoles = 7,
    BubbleFoam = 8,
    RustWeathering = 9
}

/// <summary>
/// Laplacian discretization stencil used for periodic toroidal Gray-Scott integration.
/// </summary>
public enum LaplacianStencil : byte
{
    /// <summary>Standard 5-point periodic stencil: (N + S + E + W - 4C).</summary>
    FivePoint = 0,

    /// <summary>Isotropic 9-point Mehrstellen stencil: (4*(N+S+E+W) + (NW+NE+SW+SE) - 20C) / 6.</summary>
    NinePointIsotropic = 1
}

/// <summary>
/// Immutable parameter bundle for a Gray-Scott reaction-diffusion simulation.
/// </summary>
public readonly record struct GrayScottParameters(
    float Feed,
    float Kill,
    float Du = 0.16f,
    float Dv = 0.08f,
    float Dt = 1.0f,
    int DefaultSteps = 1000,
    LaplacianStencil Stencil = LaplacianStencil.FivePoint);

/// <summary>
/// Fast, deterministic, Native AOT-safe, SIMD-accelerated toroidal Gray-Scott reaction-diffusion
/// synthesizer producing seamlessly tileable organic and geological PBR textures.
/// </summary>
public sealed class GrayScottTuringGenerator
{
    private float[] _u;
    private float[] _v;
    private float[] _uNext;
    private float[] _vNext;

    public int Width { get; }
    public int Height { get; }
    public GrayScottParameters Parameters { get; }

    /// <summary>Current concentration field U (substrate), row-major length <c>Width * Height</c>.</summary>
    public ReadOnlySpan<float> FieldU => _u;

    /// <summary>Current concentration field V (activator / pattern), row-major length <c>Width * Height</c>.</summary>
    public ReadOnlySpan<float> FieldV => _v;

    public GrayScottTuringGenerator(int width, int height, GrayScottParameters parameters, ulong seed = 42)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 8);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 8);
        if (!float.IsFinite(parameters.Feed) || parameters.Feed < 0f || parameters.Feed > 0.2f)
            throw new ArgumentOutOfRangeException(nameof(parameters), "Feed rate F must be finite and within [0, 0.2].");
        if (!float.IsFinite(parameters.Kill) || parameters.Kill < 0f || parameters.Kill > 0.2f)
            throw new ArgumentOutOfRangeException(nameof(parameters), "Kill rate k must be finite and within [0, 0.2].");
        if (!float.IsFinite(parameters.Du) || parameters.Du <= 0f || !float.IsFinite(parameters.Dv) || parameters.Dv <= 0f)
            throw new ArgumentOutOfRangeException(nameof(parameters), "Diffusion coefficients Du and Dv must be finite and positive.");
        if (!float.IsFinite(parameters.Dt) || parameters.Dt <= 0f)
            throw new ArgumentOutOfRangeException(nameof(parameters), "Time step Dt must be finite and positive.");

        // Explicit Euler 2D stability guard against blow-up.
        float maxLaplacianGain = parameters.Stencil == LaplacianStencil.FivePoint ? 8f : (32f / 6f);
        float maxDiff = MathF.Max(parameters.Du, parameters.Dv) * parameters.Dt * maxLaplacianGain;
        if (maxDiff > 2.0f)
            throw new ArgumentOutOfRangeException(nameof(parameters), $"Explicit Euler stability violated: max diffusion CFL = {maxDiff:F3} > 2.0.");

        Width = width;
        Height = height;
        Parameters = parameters;

        int count = checked(width * height);
        _u = new float[count];
        _v = new float[count];
        _uNext = new float[count];
        _vNext = new float[count];

        Reset(seed);
    }

    /// <summary>
    /// Returns the curated (F, k) reaction-diffusion parameters for a preset.
    /// </summary>
    public static GrayScottParameters GetPresetParameters(GrayScottPreset preset) => preset switch
    {
        GrayScottPreset.Mitosis        => new(0.0367f, 0.0649f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.Coral          => new(0.0545f, 0.0620f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.Labyrinth      => new(0.0370f, 0.0600f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.Solitons       => new(0.0300f, 0.0620f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.ZebraStripes   => new(0.0420f, 0.0600f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.Fingerprint    => new(0.0500f, 0.0610f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.SpiralChaos    => new(0.0140f, 0.0540f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.NegativeHoles  => new(0.0620f, 0.0610f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.BubbleFoam     => new(0.0740f, 0.0610f, 0.16f, 0.08f, 1.0f, 1100),
        GrayScottPreset.RustWeathering => new(0.0260f, 0.0610f, 0.16f, 0.08f, 1.0f, 1100),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown Gray-Scott preset.")
    };

    /// <summary>
    /// Returns a material palette tailored to the biological or geological look of each preset.
    /// </summary>
    public static PbrMaterialPalette GetPresetPalette(GrayScottPreset preset) => preset switch
    {
        GrayScottPreset.Mitosis => new(
            new Color32(10, 22, 34, 255), new Color32(28, 168, 164, 255), new Color32(184, 248, 228, 255),
            0.62f, 0.24f, 0.0f, 2.8f),
        GrayScottPreset.Coral => PbrMaterialPalette.OrganicCoral,
        GrayScottPreset.Labyrinth => new(
            new Color32(20, 26, 28, 255), new Color32(118, 146, 132, 255), new Color32(236, 232, 214, 255),
            0.84f, 0.44f, 0.0f, 3.6f),
        GrayScottPreset.Solitons => new(
            new Color32(12, 16, 30, 255), new Color32(62, 112, 216, 255), new Color32(212, 242, 255, 255),
            0.55f, 0.18f, 0.1f, 2.6f),
        GrayScottPreset.ZebraStripes => new(
            new Color32(24, 22, 20, 255), new Color32(142, 130, 112, 255), new Color32(242, 236, 222, 255),
            0.80f, 0.52f, 0.0f, 2.8f),
        GrayScottPreset.Fingerprint => new(
            new Color32(34, 28, 24, 255), new Color32(152, 128, 102, 255), new Color32(232, 214, 188, 255),
            0.82f, 0.48f, 0.0f, 3.4f),
        GrayScottPreset.SpiralChaos => new(
            new Color32(14, 20, 32, 255), new Color32(72, 164, 208, 255), new Color32(244, 194, 96, 255),
            0.48f, 0.22f, 0.15f, 2.4f),
        GrayScottPreset.NegativeHoles => new(
            new Color32(226, 224, 218, 255), new Color32(138, 140, 136, 255), new Color32(42, 46, 52, 255),
            0.35f, 0.86f, 0.0f, 3.8f),
        GrayScottPreset.BubbleFoam => new(
            new Color32(28, 42, 54, 255), new Color32(128, 178, 198, 255), new Color32(244, 250, 255, 255),
            0.52f, 0.14f, 0.0f, 3.0f),
        GrayScottPreset.RustWeathering => new(
            new Color32(52, 58, 66, 255), new Color32(148, 72, 34, 255), new Color32(214, 132, 52, 255),
            0.38f, 0.92f, 0.55f, 3.5f),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown Gray-Scott preset.")
    };

    /// <summary>
    /// Resets the grid to <c>U = 1, V = 0</c> and places seamlessly wrapped seed clusters
    /// plus deterministic micro-perturbation so patterns bloom rapidly across the torus.
    /// </summary>
    public void Reset(ulong seed = 42)
    {
        var rng = new SplitMix64(seed);
        Array.Fill(_u, 1f);
        Array.Clear(_v);

        int seedRadius = Math.Max(2, Math.Min(Width, Height) / 14);
        int clusterCount = Math.Clamp((Width * Height) / (48 * 48) * 5 + 4, 5, 24);

        // Place central anchor plus wrapped distributed seeds so high-k regimes stay alive across the full tile.
        SeedWrappedPatch(Width / 2, Height / 2, seedRadius);
        for (int s = 0; s < clusterCount; s++)
        {
            int cx = rng.NextInt(0, Width);
            int cy = rng.NextInt(0, Height);
            SeedWrappedPatch(cx, cy, Math.Max(2, seedRadius - (s & 1)));
        }

        // Small deterministic noise breaks exact symmetry cleanly.
        for (int i = 0; i < _u.Length; i++)
        {
            _u[i] = Math.Clamp(_u[i] + (rng.NextFloat01() - 0.5f) * 0.04f, 0f, 1f);
            _v[i] = Math.Clamp(_v[i] + rng.NextFloat01() * 0.02f, 0f, 1f);
        }
    }

    /// <summary>
    /// Seeds a toroidal square activator patch wrapped seamlessly across tile edges.
    /// </summary>
    public void SeedWrappedPatch(int centerX, int centerY, int halfSize)
    {
        int r = Math.Max(1, halfSize);
        for (int dy = -r; dy <= r; dy++)
        {
            int y = WrapIndex(centerY + dy, Height);
            int row = y * Width;
            for (int dx = -r; dx <= r; dx++)
            {
                int x = WrapIndex(centerX + dx, Width);
                _u[row + x] = 0.50f;
                _v[row + x] = 0.25f;
            }
        }
    }

    /// <summary>
    /// Advances the toroidal PDE by <paramref name="steps"/> explicit Euler iterations.
    /// </summary>
    public void Step(int steps)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(steps);
        if (steps == 0) return;

        float du = Parameters.Du;
        float dv = Parameters.Dv;
        float f = Parameters.Feed;
        float fk = Parameters.Feed + Parameters.Kill;
        float dt = Parameters.Dt;
        bool useNinePoint = Parameters.Stencil == LaplacianStencil.NinePointIsotropic;

        for (int s = 0; s < steps; s++)
        {
            if (useNinePoint)
                StepNinePoint(_u, _v, _uNext, _vNext, Width, Height, du, dv, f, fk, dt);
            else
                StepFivePoint(_u, _v, _uNext, _vNext, Width, Height, du, dv, f, fk, dt);

            (_u, _uNext) = (_uNext, _u);
            (_v, _vNext) = (_vNext, _v);
        }
    }

    /// <summary>
    /// Bakes the current activator field <c>V</c> into a complete seamless PBR texture set.
    /// </summary>
    public ProceduralPbrTextureSet BakePbrTextures(in PbrMaterialPalette palette)
        => PbrTextureBaker.BakePbrSet(_v, Width, Height, in palette);

    /// <summary>
    /// Convenience entry point that runs a preset to pattern maturity and bakes a tileable PBR texture set.
    /// </summary>
    public static ProceduralPbrTextureSet GeneratePreset(
        GrayScottPreset preset,
        int size = 128,
        int? steps = null,
        ulong seed = 42,
        LaplacianStencil stencil = LaplacianStencil.FivePoint)
    {
        var p = GetPresetParameters(preset) with { Stencil = stencil };
        int simSteps = steps ?? p.DefaultSteps;
        var sim = new GrayScottTuringGenerator(size, size, p, seed);
        sim.Step(simSteps);
        var palette = GetPresetPalette(preset);
        return sim.BakePbrTextures(in palette);
    }

    private static void StepFivePoint(
        float[] u,
        float[] v,
        float[] uOut,
        float[] vOut,
        int w,
        int h,
        float du,
        float dv,
        float f,
        float fk,
        float dt)
    {
        int vecSize = Vector<float>.Count;
        var vDu = new Vector<float>(du);
        var vDv = new Vector<float>(dv);
        var vF = new Vector<float>(f);
        var vFk = new Vector<float>(fk);
        var vDt = new Vector<float>(dt);
        var vFour = new Vector<float>(4f);
        var vOne = Vector<float>.One;
        var vZero = Vector<float>.Zero;

        for (int y = 0; y < h; y++)
        {
            int ym = y == 0 ? h - 1 : y - 1;
            int yp = y + 1 == h ? 0 : y + 1;
            int rM = ym * w;
            int r0 = y * w;
            int rP = yp * w;

            // Left boundary column (x = 0, wrapped to w - 1)
            UpdateCellFivePoint(u, v, uOut, vOut, rM, r0, rP, 0, w - 1, 1, du, dv, f, fk, dt);

            // SIMD interior columns [1 .. w - 2]
            int x = 1;
            int simdEnd = w - 1 - vecSize;
            while (x <= simdEnd)
            {
                var uC = new Vector<float>(u, r0 + x);
                var vC = new Vector<float>(v, r0 + x);

                var lapU = (new Vector<float>(u, rM + x) + new Vector<float>(u, rP + x)
                          + new Vector<float>(u, r0 + x - 1) + new Vector<float>(u, r0 + x + 1)) - vFour * uC;
                var lapV = (new Vector<float>(v, rM + x) + new Vector<float>(v, rP + x)
                          + new Vector<float>(v, r0 + x - 1) + new Vector<float>(v, r0 + x + 1)) - vFour * vC;

                var uvv = uC * vC * vC;
                var un = uC + (vDu * lapU - uvv + vF * (vOne - uC)) * vDt;
                var vn = vC + (vDv * lapV + uvv - vFk * vC) * vDt;

                Vector.Min(Vector.Max(un, vZero), vOne).CopyTo(uOut, r0 + x);
                Vector.Min(Vector.Max(vn, vZero), vOne).CopyTo(vOut, r0 + x);
                x += vecSize;
            }

            // Scalar tail before right edge
            for (; x < w - 1; x++)
            {
                UpdateCellFivePoint(u, v, uOut, vOut, rM, r0, rP, x, x - 1, x + 1, du, dv, f, fk, dt);
            }

            // Right boundary column (x = w - 1, wrapped to 0)
            UpdateCellFivePoint(u, v, uOut, vOut, rM, r0, rP, w - 1, w - 2, 0, du, dv, f, fk, dt);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void UpdateCellFivePoint(
        float[] u,
        float[] v,
        float[] uOut,
        float[] vOut,
        int rM,
        int r0,
        int rP,
        int x,
        int xm,
        int xp,
        float du,
        float dv,
        float f,
        float fk,
        float dt)
    {
        float uC = u[r0 + x];
        float vC = v[r0 + x];
        float lapU = (u[rM + x] + u[rP + x] + u[r0 + xm] + u[r0 + xp]) - 4f * uC;
        float lapV = (v[rM + x] + v[rP + x] + v[r0 + xm] + v[r0 + xp]) - 4f * vC;
        float uvv = uC * vC * vC;

        uOut[r0 + x] = Math.Clamp(uC + (du * lapU - uvv + f * (1f - uC)) * dt, 0f, 1f);
        vOut[r0 + x] = Math.Clamp(vC + (dv * lapV + uvv - fk * vC) * dt, 0f, 1f);
    }

    private static void StepNinePoint(
        float[] u,
        float[] v,
        float[] uOut,
        float[] vOut,
        int w,
        int h,
        float du,
        float dv,
        float f,
        float fk,
        float dt)
    {
        const float inv6 = 1f / 6f;
        int vecSize = Vector<float>.Count;
        var vDu = new Vector<float>(du);
        var vDv = new Vector<float>(dv);
        var vF = new Vector<float>(f);
        var vFk = new Vector<float>(fk);
        var vDt = new Vector<float>(dt);
        var vFour = new Vector<float>(4f);
        var vTwenty = new Vector<float>(20f);
        var vInv6 = new Vector<float>(inv6);
        var vOne = Vector<float>.One;
        var vZero = Vector<float>.Zero;

        for (int y = 0; y < h; y++)
        {
            int ym = y == 0 ? h - 1 : y - 1;
            int yp = y + 1 == h ? 0 : y + 1;
            int rM = ym * w;
            int r0 = y * w;
            int rP = yp * w;

            UpdateCellNinePoint(u, v, uOut, vOut, rM, r0, rP, 0, w - 1, 1, du, dv, f, fk, dt, inv6);

            int x = 1;
            int simdEnd = w - 1 - vecSize;
            while (x <= simdEnd)
            {
                var uC = new Vector<float>(u, r0 + x);
                var vC = new Vector<float>(v, r0 + x);

                var uOrtho = new Vector<float>(u, rM + x) + new Vector<float>(u, rP + x)
                           + new Vector<float>(u, r0 + x - 1) + new Vector<float>(u, r0 + x + 1);
                var uDiag  = new Vector<float>(u, rM + x - 1) + new Vector<float>(u, rM + x + 1)
                           + new Vector<float>(u, rP + x - 1) + new Vector<float>(u, rP + x + 1);
                var lapU = (vFour * uOrtho + uDiag - vTwenty * uC) * vInv6;

                var vOrtho = new Vector<float>(v, rM + x) + new Vector<float>(v, rP + x)
                           + new Vector<float>(v, r0 + x - 1) + new Vector<float>(v, r0 + x + 1);
                var vDiag  = new Vector<float>(v, rM + x - 1) + new Vector<float>(v, rM + x + 1)
                           + new Vector<float>(v, rP + x - 1) + new Vector<float>(v, rP + x + 1);
                var lapV = (vFour * vOrtho + vDiag - vTwenty * vC) * vInv6;

                var uvv = uC * vC * vC;
                var un = uC + (vDu * lapU - uvv + vF * (vOne - uC)) * vDt;
                var vn = vC + (vDv * lapV + uvv - vFk * vC) * vDt;

                Vector.Min(Vector.Max(un, vZero), vOne).CopyTo(uOut, r0 + x);
                Vector.Min(Vector.Max(vn, vZero), vOne).CopyTo(vOut, r0 + x);
                x += vecSize;
            }

            for (; x < w - 1; x++)
            {
                UpdateCellNinePoint(u, v, uOut, vOut, rM, r0, rP, x, x - 1, x + 1, du, dv, f, fk, dt, inv6);
            }

            UpdateCellNinePoint(u, v, uOut, vOut, rM, r0, rP, w - 1, w - 2, 0, du, dv, f, fk, dt, inv6);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void UpdateCellNinePoint(
        float[] u,
        float[] v,
        float[] uOut,
        float[] vOut,
        int rM,
        int r0,
        int rP,
        int x,
        int xm,
        int xp,
        float du,
        float dv,
        float f,
        float fk,
        float dt,
        float inv6)
    {
        float uC = u[r0 + x];
        float vC = v[r0 + x];

        float uOrtho = u[rM + x] + u[rP + x] + u[r0 + xm] + u[r0 + xp];
        float uDiag  = u[rM + xm] + u[rM + xp] + u[rP + xm] + u[rP + xp];
        float lapU = (4f * uOrtho + uDiag - 20f * uC) * inv6;

        float vOrtho = v[rM + x] + v[rP + x] + v[r0 + xm] + v[r0 + xp];
        float vDiag  = v[rM + xm] + v[rM + xp] + v[rP + xm] + v[rP + xp];
        float lapV = (4f * vOrtho + vDiag - 20f * vC) * inv6;

        float uvv = uC * vC * vC;
        uOut[r0 + x] = Math.Clamp(uC + (du * lapU - uvv + f * (1f - uC)) * dt, 0f, 1f);
        vOut[r0 + x] = Math.Clamp(vC + (dv * lapV + uvv - fk * vC) * dt, 0f, 1f);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WrapIndex(int value, int size)
    {
        int m = value % size;
        return m < 0 ? m + size : m;
    }
}
