namespace Glacier.Game.Rendering.Procedural;

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Glacier.Game.Rendering;

/// <summary>
/// Curated sinusoidal neural field presets inspired by EINSTEIN-SIREN.
/// </summary>
public enum SirenFieldPreset
{
    WaterCaustics = 0,
    PlasmaGlow = 1,
    OpticalLensing = 2
}

/// <summary>
/// Compact, deterministic, Native AOT-safe sinusoidal representation network (SIREN)
/// evaluator: <c>h = sin(omega0 * (W * x + b))</c> with Sitzmann et al. (2020) weight initialization.
/// Evaluates over periodic torus coordinates <c>(cos 2pi*u, sin 2pi*u, cos 2pi*v, sin 2pi*v)</c>
/// for strictly C-infinity seamless tileable 2D procedural fields (caustics, plasma, optical lensing).
/// </summary>
public sealed class SirenNeuralField
{
    private readonly float[][] _weights;
    private readonly float[][] _biases;
    private readonly float[] _bufA;
    private readonly float[] _bufB;

    public int InputDim { get; }
    public int HiddenWidth { get; }
    public int HiddenLayerCount { get; }
    public int OutputDim { get; }
    public float Omega0 { get; }
    public int ParameterCount { get; }

    /// <summary>Total weight + bias footprint in bytes (32-bit float storage).</summary>
    public int WeightByteSize => checked(ParameterCount * sizeof(float));

    /// <summary>
    /// Creates a new SIREN network with exact Sitzmann initialization:
    /// first layer <c>U(-1 / in, 1 / in)</c>, hidden layers <c>U(-sqrt(6 / in) / omega0, sqrt(6 / in) / omega0)</c>.
    /// </summary>
    public SirenNeuralField(
        int inputDim = 4,
        int hiddenWidth = 48,
        int hiddenLayerCount = 2,
        int outputDim = 1,
        float omega0 = 8.0f,
        ulong seed = 42)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(inputDim, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(hiddenWidth, 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(hiddenLayerCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(outputDim, 1);
        if (!float.IsFinite(omega0) || omega0 <= 0f)
            throw new ArgumentOutOfRangeException(nameof(omega0), "Omega0 must be finite and positive.");

        InputDim = inputDim;
        HiddenWidth = hiddenWidth;
        HiddenLayerCount = hiddenLayerCount;
        OutputDim = outputDim;
        Omega0 = omega0;

        int totalLayers = hiddenLayerCount + 1;
        _weights = new float[totalLayers][];
        _biases = new float[totalLayers][];

        var rng = new SplitMix64(seed);
        int paramCount = 0;

        for (int layer = 0; layer < totalLayers; layer++)
        {
            int inF = layer == 0 ? inputDim : hiddenWidth;
            int outF = layer == totalLayers - 1 ? outputDim : hiddenWidth;

            float[] w = new float[checked(outF * inF)];
            float[] b = new float[outF];

            // Sitzmann et al. (2020) uniform bounds preserving activation variance across layers.
            float bound = layer == 0
                ? 1f / inF
                : MathF.Sqrt(6f / inF) / omega0;

            for (int i = 0; i < w.Length; i++)
                w[i] = (rng.NextFloat01() * 2f - 1f) * bound;

            float biasBound = layer == 0 ? 0.5f / omega0 : 0.25f / omega0;
            for (int i = 0; i < b.Length; i++)
                b[i] = (rng.NextFloat01() * 2f - 1f) * biasBound;

            _weights[layer] = w;
            _biases[layer] = b;
            paramCount = checked(paramCount + w.Length + b.Length);
        }

        ParameterCount = paramCount;
        _bufA = new float[hiddenWidth];
        _bufB = new float[hiddenWidth];
    }

    /// <summary>
    /// Creates a deterministic preset SIREN field (~20 KB default weight footprint)
    /// using 6D periodic space-time torus coordinates <c>(cos u, sin u, cos v, sin v, cos t, sin t)</c>.
    /// </summary>
    public static SirenNeuralField CreatePreset(SirenFieldPreset preset, ulong seed = 42) => preset switch
    {
        SirenFieldPreset.WaterCaustics  => new SirenNeuralField(inputDim: 6, hiddenWidth: 48, hiddenLayerCount: 3, outputDim: 1, omega0: 9.0f, seed: seed ^ 0xC40571C5UL),
        SirenFieldPreset.PlasmaGlow     => new SirenNeuralField(inputDim: 6, hiddenWidth: 48, hiddenLayerCount: 3, outputDim: 1, omega0: 6.0f, seed: seed ^ 0x91A54A60UL),
        SirenFieldPreset.OpticalLensing => new SirenNeuralField(inputDim: 6, hiddenWidth: 48, hiddenLayerCount: 3, outputDim: 1, omega0: 7.5f, seed: seed ^ 0xE1457E14UL),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown SIREN field preset.")
    };

    /// <summary>
    /// Returns a curated PBR palette suited to each SIREN preset.
    /// </summary>
    public static PbrMaterialPalette GetPresetPalette(SirenFieldPreset preset) => preset switch
    {
        SirenFieldPreset.WaterCaustics => new(
            new Color32(8, 36, 62, 255), new Color32(28, 134, 178, 255), new Color32(216, 252, 255, 255),
            0.22f, 0.06f, 0.0f, 2.4f),
        SirenFieldPreset.PlasmaGlow => new(
            new Color32(18, 8, 34, 255), new Color32(168, 44, 186, 255), new Color32(255, 224, 128, 255),
            0.40f, 0.12f, 0.2f, 1.8f),
        SirenFieldPreset.OpticalLensing => new(
            new Color32(6, 8, 16, 255), new Color32(198, 118, 48, 255), new Color32(255, 246, 222, 255),
            0.32f, 0.08f, 0.72f, 2.6f),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unknown SIREN field preset.")
    };

    /// <summary>
    /// Copies all weights and biases row-by-row into a flat span for serialization or checkpointing.
    /// </summary>
    public void SaveWeights(Span<float> destination)
    {
        if (destination.Length < ParameterCount)
            throw new ArgumentException($"Destination span requires {ParameterCount} floats, got {destination.Length}.", nameof(destination));

        int offset = 0;
        for (int layer = 0; layer < _weights.Length; layer++)
        {
            _weights[layer].CopyTo(destination[offset..]);
            offset += _weights[layer].Length;
            _biases[layer].CopyTo(destination[offset..]);
            offset += _biases[layer].Length;
        }
    }

    /// <summary>
    /// Loads flat row-major weights and biases (e.g., from a trained EINSTEIN-SIREN surrogate)
    /// without reflection or managed JSON overhead.
    /// </summary>
    public void LoadWeights(ReadOnlySpan<float> source)
    {
        if (source.Length != ParameterCount)
            throw new ArgumentException($"Expected exactly {ParameterCount} floats, got {source.Length}.", nameof(source));

        int offset = 0;
        for (int layer = 0; layer < _weights.Length; layer++)
        {
            int wLen = _weights[layer].Length;
            int bLen = _biases[layer].Length;
            for (int i = 0; i < wLen; i++)
            {
                float v = source[offset + i];
                if (!float.IsFinite(v))
                    throw new ArgumentException($"Non-finite weight detected at index {offset + i}.", nameof(source));
            }
            source.Slice(offset, wLen).CopyTo(_weights[layer]);
            offset += wLen;

            for (int i = 0; i < bLen; i++)
            {
                float v = source[offset + i];
                if (!float.IsFinite(v))
                    throw new ArgumentException($"Non-finite bias detected at index {offset + i}.", nameof(source));
            }
            source.Slice(offset, bLen).CopyTo(_biases[layer]);
            offset += bLen;
        }
    }

    /// <summary>
    /// Runs a single forward pass of the SIREN network.
    /// </summary>
    public void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        if (input.Length != InputDim)
            throw new ArgumentException($"Expected input length {InputDim}, got {input.Length}.", nameof(input));
        if (output.Length < OutputDim)
            throw new ArgumentException($"Expected output length >= {OutputDim}, got {output.Length}.", nameof(output));

        int totalLayers = _weights.Length;
        float omega = Omega0;

        // First layer: input -> _bufA with sin(omega0 * (W*x + b))
        LinearForward(input, _weights[0], _biases[0], _bufA, InputDim, HiddenWidth, applySine: true, omega);

        ReadOnlySpan<float> cur = _bufA;
        Span<float> next = _bufB;
        bool useA = true;

        for (int layer = 1; layer < totalLayers - 1; layer++)
        {
            LinearForward(cur, _weights[layer], _biases[layer], next, HiddenWidth, HiddenWidth, applySine: true, omega);
            useA = !useA;
            cur = useA ? _bufA : _bufB;
            next = useA ? _bufB : _bufA;
        }

        // Final layer: linear projection without activation
        int last = totalLayers - 1;
        LinearForward(cur, _weights[last], _biases[last], output, HiddenWidth, OutputDim, applySine: false, 1f);
    }

    /// <summary>
    /// Evaluates a seamlessly tileable 2D scalar field by embedding UV into periodic torus coordinates.
    /// Uses <c>InputDim == 4</c> or <c>6</c> (appending <c>cos/sin(2pi * timePhase)</c> when <c>InputDim &gt;= 6</c>).
    /// </summary>
    public float[] EvaluateTileable2D(int width, int height, float timePhase = 0f, bool ridgeSharpen = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (InputDim != 4 && InputDim != 6)
            throw new InvalidOperationException($"EvaluateTileable2D requires InputDim of 4 or 6, got {InputDim}.");

        float[] field = new float[checked(width * height)];
        Span<float> input = stackalloc float[InputDim];
        Span<float> output = stackalloc float[OutputDim];

        float twoPi = 2f * MathF.PI;
        float cosT = MathF.Cos(twoPi * timePhase);
        float sinT = MathF.Sin(twoPi * timePhase);

        for (int y = 0; y < height; y++)
        {
            float angleV = twoPi * (y + 0.5f) / height;
            float cosV = MathF.Cos(angleV);
            float sinV = MathF.Sin(angleV);
            int row = y * width;

            for (int x = 0; x < width; x++)
            {
                float angleU = twoPi * (x + 0.5f) / width;
                input[0] = MathF.Cos(angleU);
                input[1] = MathF.Sin(angleU);
                input[2] = cosV;
                input[3] = sinV;
                if (InputDim == 6)
                {
                    input[4] = cosT;
                    input[5] = sinT;
                }

                Evaluate(input, output);
                float val = output[0];
                if (ridgeSharpen)
                    val = MathF.Exp(-2.8f * MathF.Abs(val));

                field[row + x] = val;
            }
        }

        PbrTextureBaker.NormalizeHeightField(field);
        return field;
    }

    /// <summary>
    /// Evaluates a preset SIREN field and shapes it into a tileable scalar height map.
    /// </summary>
    public static float[] EvaluatePresetField(SirenFieldPreset preset, int width, int height, float timePhase = 0f, ulong seed = 42)
    {
        var net = CreatePreset(preset, seed);
        bool sharpen = preset == SirenFieldPreset.WaterCaustics;
        float[] field = net.EvaluateTileable2D(width, height, timePhase, ridgeSharpen: sharpen);

        if (preset == SirenFieldPreset.OpticalLensing)
        {
            // Modulate smoothly with a periodic toroidal Einstein-ring interference envelope.
            float twoPi = 2f * MathF.PI;
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height - 0.5f;
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    float u = (x + 0.5f) / width - 0.5f;
                    float r = MathF.Sqrt(u * u + v * v);
                    float ring = MathF.Exp(-42f * (r - 0.28f) * (r - 0.28f));
                    float warp = 0.5f + 0.5f * MathF.Cos(twoPi * r * 3f + timePhase * twoPi);
                    field[row + x] = Math.Clamp(0.45f * field[row + x] + 0.40f * ring + 0.15f * warp, 0f, 1f);
                }
            }
            PbrTextureBaker.NormalizeHeightField(field);
        }
        else if (preset == SirenFieldPreset.PlasmaGlow)
        {
            for (int i = 0; i < field.Length; i++)
                field[i] = MathF.Pow(Math.Clamp(field[i], 0f, 1f), 0.72f);
        }

        return field;
    }

    /// <summary>
    /// Generates a complete seamlessly tileable PBR texture set for a curated SIREN preset.
    /// </summary>
    public static ProceduralPbrTextureSet GeneratePreset(SirenFieldPreset preset, int size = 128, float timePhase = 0f, ulong seed = 42)
    {
        float[] field = EvaluatePresetField(preset, size, size, timePhase, seed);
        var palette = GetPresetPalette(preset);
        return PbrTextureBaker.BakePbrSet(field, size, size, in palette);
    }

    /// <summary>
    /// Bakes this SIREN network's tileable 2D output into a complete PBR texture set.
    /// </summary>
    public ProceduralPbrTextureSet BakePbrTextures(int width, int height, in PbrMaterialPalette palette, float timePhase = 0f, bool ridgeSharpen = false)
    {
        float[] field = EvaluateTileable2D(width, height, timePhase, ridgeSharpen);
        return PbrTextureBaker.BakePbrSet(field, width, height, in palette);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void LinearForward(
        ReadOnlySpan<float> input,
        float[] weights,
        float[] biases,
        Span<float> output,
        int inF,
        int outF,
        bool applySine,
        float omega)
    {
        int vecSize = Vector<float>.Count;
        for (int o = 0; o < outF; o++)
        {
            int wRow = o * inF;
            float sum = biases[o];

            int i = 0;
            if (inF >= vecSize)
            {
                var vAcc = Vector<float>.Zero;
                int simdEnd = inF - vecSize;
                while (i <= simdEnd)
                {
                    var vIn = new Vector<float>(input.Slice(i, vecSize));
                    var vW = new Vector<float>(weights, wRow + i);
                    vAcc += vIn * vW;
                    i += vecSize;
                }
                sum += Vector.Sum(vAcc);
            }

            for (; i < inF; i++)
                sum += input[i] * weights[wRow + i];

            output[o] = applySine ? MathF.Sin(omega * sum) : sum;
        }
    }
}
