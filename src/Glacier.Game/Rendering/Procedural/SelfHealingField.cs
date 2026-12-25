namespace Glacier.Game.Rendering.Procedural;

using System;
using System.Runtime.CompilerServices;
using Glacier.Game.Rendering;

/// <summary>
/// Deterministic, periodic, Sobel-perception cellular regeneration field inspired by
/// the Growing Neural Cellular Automaton (NCA) architecture from PROJECT GENESIS.
/// Uses a 3x3 alive-mask neighborhood check, periodic Sobel gradients, and stochastic
/// local update firing so wounds heal organically inward from intact boundaries.
/// </summary>
public sealed class SelfHealingField
{
    private readonly float[] _target;
    private float[] _current;
    private float[] _next;
    private float[] _integrity;
    private float[] _integrityNext;
    private SplitMix64 _rng;

    public int Width { get; }
    public int Height { get; }
    public float AliveThreshold { get; }
    public float HealRate { get; }
    public float FireRate { get; }

    /// <summary>Current regenerated scalar height field, row-major length <c>Width * Height</c>.</summary>
    public ReadOnlySpan<float> CurrentField => _current;

    /// <summary>Undamaged reference template field.</summary>
    public ReadOnlySpan<float> TargetField => _target;

    /// <summary>Per-cell health/integrity state in <c>[0, 1]</c>.</summary>
    public ReadOnlySpan<float> IntegrityField => _integrity;

    public SelfHealingField(
        int width,
        int height,
        ReadOnlySpan<float> targetField,
        float healRate = 0.22f,
        float fireRate = 0.65f,
        float aliveThreshold = 0.1f,
        ulong seed = 1337)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 3);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 3);
        int count = checked(width * height);
        if (targetField.Length != count)
            throw new ArgumentException($"Expected target field length {count}, got {targetField.Length}.", nameof(targetField));

        Width = width;
        Height = height;
        HealRate = Math.Clamp(healRate, 0.01f, 1.0f);
        FireRate = Math.Clamp(fireRate, 0.05f, 1.0f);
        AliveThreshold = Math.Clamp(aliveThreshold, 0.01f, 0.99f);
        _rng = new SplitMix64(seed);

        _target = new float[count];
        _current = new float[count];
        _next = new float[count];
        _integrity = new float[count];
        _integrityNext = new float[count];

        for (int i = 0; i < count; i++)
        {
            float v = float.IsFinite(targetField[i]) ? Math.Clamp(targetField[i], 0f, 1f) : 0f;
            _target[i] = v;
            _current[i] = v;
            _integrity[i] = 1f;
        }
    }

    /// <summary>
    /// Inflicts a seamlessly wrapped circular wound centered at <paramref name="centerX"/>, <paramref name="centerY"/>.
    /// </summary>
    public void ApplyCircularDamage(int centerX, int centerY, int radius, float residualIntegrity = 0f)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        float res = Math.Clamp(residualIntegrity, 0f, 1f);
        int r2 = radius * radius;

        for (int dy = -radius; dy <= radius; dy++)
        {
            int y = WrapIndex(centerY + dy, Height);
            int row = y * Width;
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx * dx + dy * dy > r2) continue;
                int x = WrapIndex(centerX + dx, Width);
                int idx = row + x;
                _integrity[idx] = MathF.Min(_integrity[idx], res);
                _current[idx] *= res;
            }
        }
    }

    /// <summary>
    /// Inflicts a seamlessly wrapped rectangular slice wound.
    /// </summary>
    public void ApplyRectDamage(int x0, int y0, int rectWidth, int rectHeight, float residualIntegrity = 0f)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rectWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rectHeight);
        float res = Math.Clamp(residualIntegrity, 0f, 1f);

        for (int dy = 0; dy < rectHeight; dy++)
        {
            int y = WrapIndex(y0 + dy, Height);
            int row = y * Width;
            for (int dx = 0; dx < rectWidth; dx++)
            {
                int x = WrapIndex(x0 + dx, Width);
                int idx = row + x;
                _integrity[idx] = MathF.Min(_integrity[idx], res);
                _current[idx] *= res;
            }
        }
    }

    /// <summary>
    /// Advances regeneration by <paramref name="iterations"/> local perception-and-repair steps.
    /// Cells whose 3x3 neighborhood has zero alive cells (<c>integrity &lt;= AliveThreshold</c>) remain dormant,
    /// forcing wounds to regrow strictly inward from living borders.
    /// </summary>
    public void Step(int iterations = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(iterations);
        int w = Width;
        int h = Height;
        float thresh = AliveThreshold;
        float heal = HealRate;
        float fire = FireRate;

        for (int iter = 0; iter < iterations; iter++)
        {
            for (int y = 0; y < h; y++)
            {
                int ym = y == 0 ? h - 1 : y - 1;
                int yp = y + 1 == h ? 0 : y + 1;
                int rM = ym * w;
                int r0 = y * w;
                int rP = yp * w;

                for (int x = 0; x < w; x++)
                {
                    int xm = x == 0 ? w - 1 : x - 1;
                    int xp = x + 1 == w ? 0 : x + 1;
                    int idx = r0 + x;

                    float aTL = _integrity[rM + xm];
                    float aT  = _integrity[rM + x];
                    float aTR = _integrity[rM + xp];
                    float aL  = _integrity[r0 + xm];
                    float aC  = _integrity[idx];
                    float aR  = _integrity[r0 + xp];
                    float aBL = _integrity[rP + xm];
                    float aB  = _integrity[rP + x];
                    float aBR = _integrity[rP + xp];

                    float maxAlive = Max9(aTL, aT, aTR, aL, aC, aR, aBL, aB, aBR);
                    if (maxAlive <= thresh)
                    {
                        _integrityNext[idx] = aC;
                        _next[idx] = _current[idx];
                        continue;
                    }

                    // Stochastic update gate matching Growing NCA fire-rate behavior.
                    if (fire < 1f && _rng.NextFloat01() > fire)
                    {
                        _integrityNext[idx] = aC;
                        _next[idx] = _current[idx];
                        continue;
                    }

                    // Sobel perception of the local integrity gradient accelerates healing along active wound fronts.
                    float gx = (aTR + 2f * aR + aBR) - (aTL + 2f * aL + aBL);
                    float gy = (aBL + 2f * aB + aBR) - (aTL + 2f * aT + aTR);
                    float gradMag = MathF.Sqrt(gx * gx + gy * gy) * 0.25f;

                    float neighborMean = (aTL + aT + aTR + aL + aR + aBL + aB + aBR) * 0.125f;
                    float frontSupport = MathF.Max(neighborMean, maxAlive * 0.55f);
                    float dIntegrity = heal * (0.5f + 0.5f * MathF.Min(gradMag, 1f)) * (frontSupport - aC * 0.25f);

                    float newIntegrity = Math.Clamp(aC + MathF.Max(0f, dIntegrity), 0f, 1f);
                    if (newIntegrity > 0.995f) newIntegrity = 1f;

                    // Value reconstructs monotonically toward target weighted by local integrity and neighbor diffusion.
                    float cur = _current[idx];
                    float target = _target[idx];
                    float diffused = (cur + neighborMean * target) / (1f + neighborMean);
                    float blendTarget = target * newIntegrity + diffused * (1f - newIntegrity);
                    float newVal = cur + (blendTarget - cur) * Math.Clamp(heal + newIntegrity * 0.5f, 0f, 1f);
                    if (newIntegrity >= 1f)
                        newVal = target;

                    _integrityNext[idx] = newIntegrity;
                    _next[idx] = Math.Clamp(newVal, 0f, 1f);
                }
            }

            (_current, _next) = (_next, _current);
            (_integrity, _integrityNext) = (_integrityNext, _integrity);
        }
    }

    /// <summary>
    /// Computes the root-mean-square error between <see cref="CurrentField"/> and <see cref="TargetField"/>.
    /// </summary>
    public float ComputeRmse()
    {
        double sumSq = 0.0;
        for (int i = 0; i < _target.Length; i++)
        {
            double d = _current[i] - _target[i];
            sumSq += d * d;
        }
        return (float)Math.Sqrt(sumSq / _target.Length);
    }

    /// <summary>
    /// Returns the mean cell integrity across the entire field in <c>[0, 1]</c>.
    /// </summary>
    public float ComputeMeanIntegrity()
    {
        double sum = 0.0;
        for (int i = 0; i < _integrity.Length; i++)
            sum += _integrity[i];
        return (float)(sum / _integrity.Length);
    }

    /// <summary>
    /// Bakes the current regeneration state into a complete seamless PBR texture set.
    /// </summary>
    public ProceduralPbrTextureSet BakePbrTextures(in PbrMaterialPalette palette)
        => PbrTextureBaker.BakePbrSet(_current, Width, Height, in palette);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Max9(float a, float b, float c, float d, float e, float f, float g, float h, float i)
    {
        float m = a > b ? a : b;
        if (c > m) m = c;
        if (d > m) m = d;
        if (e > m) m = e;
        if (f > m) m = f;
        if (g > m) m = g;
        if (h > m) m = h;
        if (i > m) m = i;
        return m;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int WrapIndex(int value, int size)
    {
        int m = value % size;
        return m < 0 ? m + size : m;
    }
}
