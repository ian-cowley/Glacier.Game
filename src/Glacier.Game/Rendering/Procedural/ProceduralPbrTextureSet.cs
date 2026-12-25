namespace Glacier.Game.Rendering.Procedural;

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Glacier.Game.Rendering;

/// <summary>
/// Material ramp and normal-baking parameters for turning a scalar height field
/// into a PBR-ready set of seamless RGBA8 textures.
/// </summary>
public readonly record struct PbrMaterialPalette(
    Color32 LowColor,
    Color32 MidColor,
    Color32 HighColor,
    float LowRoughness,
    float HighRoughness,
    float Metallic = 0f,
    float NormalStrength = 2.5f,
    bool FlipNormalY = false)
{
    public static PbrMaterialPalette OrganicCoral => new(
        LowColor: new Color32(18, 34, 48, 255),
        MidColor: new Color32(44, 152, 168, 255),
        HighColor: new Color32(238, 214, 166, 255),
        LowRoughness: 0.78f,
        HighRoughness: 0.36f,
        Metallic: 0.0f,
        NormalStrength: 3.0f);

    public static PbrMaterialPalette BrushedBrass => new(
        LowColor: new Color32(72, 52, 24, 255),
        MidColor: new Color32(184, 142, 62, 255),
        HighColor: new Color32(246, 224, 148, 255),
        LowRoughness: 0.42f,
        HighRoughness: 0.16f,
        Metallic: 0.92f,
        NormalStrength: 2.2f);
}

/// <summary>
/// Disposable bundle of seamlessly tileable RGBA8 textures (albedo, tangent-space normal,
/// and linear grayscale roughness) synthesized from a scalar height field.
/// </summary>
public sealed class ProceduralPbrTextureSet : IDisposable
{
    private readonly float[] _heightField;
    private bool _disposed;

    public int Width { get; }
    public int Height { get; }
    public Texture2D Albedo { get; }
    public Texture2D Normal { get; }
    public Texture2D Roughness { get; }
    public float Metallic { get; }

    /// <summary>Normalized <c>[0, 1]</c> row-major scalar height field of length <c>Width * Height</c>.</summary>
    public ReadOnlySpan<float> HeightField => _heightField;

    public ProceduralPbrTextureSet(
        int width,
        int height,
        float[] heightField,
        Texture2D albedo,
        Texture2D normal,
        Texture2D roughness,
        float metallic)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(heightField);
        ArgumentNullException.ThrowIfNull(albedo);
        ArgumentNullException.ThrowIfNull(normal);
        ArgumentNullException.ThrowIfNull(roughness);

        int expected = checked(width * height);
        if (heightField.Length != expected)
            throw new ArgumentException($"Expected height field length {expected}, got {heightField.Length}.", nameof(heightField));

        Width = width;
        Height = height;
        _heightField = heightField;
        Albedo = albedo;
        Normal = normal;
        Roughness = roughness;
        Metallic = Math.Clamp(metallic, 0f, 1f);
    }

    /// <summary>
    /// Creates a <see cref="MaterialPbr"/> referencing an uploaded albedo texture ID with
    /// matching metallic and average roughness parameters.
    /// </summary>
    public MaterialPbr ToMaterialPbr(int albedoTextureId, float defaultRoughness = 0.5f, float ambient = 0.12f)
    {
        return new MaterialPbr(
            Color32.White,
            Metallic,
            Math.Clamp(defaultRoughness, 0.04f, 1f),
            Math.Clamp(ambient, 0f, 1f),
            albedoTextureId);
    }

    /// <summary>
    /// Uploads the albedo texture to the renderer and returns the texture handle.
    /// Caller remains responsible for calling <see cref="ITexturedRenderer.DestroyTexture"/> if needed.
    /// </summary>
    public int UploadAlbedo(ITexturedRenderer renderer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(renderer);
        return renderer.CreateTexture(Albedo);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Albedo.Dispose();
        Normal.Dispose();
        Roughness.Dispose();
    }
}

/// <summary>
/// Deterministic, Native AOT-safe PBR map baker that converts periodic scalar height fields
/// into tileable RGBA8 albedo, Sobel tangent-space normal, and roughness textures.
/// </summary>
public static class PbrTextureBaker
{
    public static SamplerDesc TileableSampler => new(TextureFilter.Bilinear, TextureWrap.Repeat, TextureWrap.Repeat);

    /// <summary>
    /// Min-max normalizes a scalar field into <c>[0, 1]</c> in place. Constant fields map to <c>0</c>.
    /// </summary>
    public static void NormalizeHeightField(Span<float> field)
    {
        if (field.IsEmpty) return;

        float min = float.PositiveInfinity;
        float max = float.NegativeInfinity;
        for (int i = 0; i < field.Length; i++)
        {
            float v = field[i];
            if (!float.IsFinite(v)) continue;
            if (v < min) min = v;
            if (v > max) max = v;
        }

        if (!float.IsFinite(min) || max - min < 1e-6f)
        {
            field.Clear();
            return;
        }

        float invRange = 1f / (max - min);
        for (int i = 0; i < field.Length; i++)
        {
            float v = field[i];
            field[i] = float.IsFinite(v) ? Math.Clamp((v - min) * invRange, 0f, 1f) : 0f;
        }
    }

    /// <summary>
    /// Computes a seamlessly tileable tangent-space normal map using a periodic 3x3 Sobel operator.
    /// Encodes OpenGL <c>+Y</c> normals by default (<c>flipGreen = false</c>); set <c>flipGreen = true</c> for DirectX <c>-Y</c>.
    /// </summary>
    public static void ComputeSobelNormalMap(
        ReadOnlySpan<float> height,
        int width,
        int heightPx,
        float strength,
        Span<byte> rgbaOut,
        bool flipGreen = false)
    {
        ValidateDimensions(height.Length, width, heightPx, rgbaOut.Length);
        float scale = strength * 0.125f;
        float ySign = flipGreen ? -1f : 1f;

        for (int y = 0; y < heightPx; y++)
        {
            int ym = y == 0 ? heightPx - 1 : y - 1;
            int yp = y + 1 == heightPx ? 0 : y + 1;
            int rowM = ym * width;
            int row0 = y * width;
            int rowP = yp * width;

            for (int x = 0; x < width; x++)
            {
                int xm = x == 0 ? width - 1 : x - 1;
                int xp = x + 1 == width ? 0 : x + 1;

                float tl = height[rowM + xm];
                float t  = height[rowM + x];
                float tr = height[rowM + xp];
                float l  = height[row0 + xm];
                float r  = height[row0 + xp];
                float bl = height[rowP + xm];
                float b  = height[rowP + x];
                float br = height[rowP + xp];

                // Periodic 3x3 Sobel derivatives
                float dx = (tr + 2f * r + br) - (tl + 2f * l + bl);
                float dy = (bl + 2f * b + br) - (tl + 2f * t + tr);

                float nx = -dx * scale;
                float ny = dy * scale * ySign;
                float nz = 1f;

                float invLen = 1f / MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                nx *= invLen;
                ny *= invLen;
                nz *= invLen;

                int o = (row0 + x) * 4;
                rgbaOut[o]     = EncodeSignedUnit(nx);
                rgbaOut[o + 1] = EncodeSignedUnit(ny);
                rgbaOut[o + 2] = EncodeSignedUnit(nz);
                rgbaOut[o + 3] = 255;
            }
        }
    }

    /// <summary>
    /// Maps a normalized <c>[0, 1]</c> scalar field through a 3-stop RGB ramp into RGBA8 bytes.
    /// </summary>
    public static void BakeAlbedoFromRamp(
        ReadOnlySpan<float> height,
        int width,
        int heightPx,
        Color32 lowColor,
        Color32 midColor,
        Color32 highColor,
        Span<byte> rgbaOut)
    {
        ValidateDimensions(height.Length, width, heightPx, rgbaOut.Length);
        int count = width * heightPx;

        for (int i = 0; i < count; i++)
        {
            float t = Math.Clamp(height[i], 0f, 1f);
            float r, g, b, a;
            if (t < 0.5f)
            {
                float s = t * 2f;
                r = Lerp(lowColor.R, midColor.R, s);
                g = Lerp(lowColor.G, midColor.G, s);
                b = Lerp(lowColor.B, midColor.B, s);
                a = Lerp(lowColor.A, midColor.A, s);
            }
            else
            {
                float s = (t - 0.5f) * 2f;
                r = Lerp(midColor.R, highColor.R, s);
                g = Lerp(midColor.G, highColor.G, s);
                b = Lerp(midColor.B, highColor.B, s);
                a = Lerp(midColor.A, highColor.A, s);
            }

            int o = i * 4;
            rgbaOut[o]     = ToByte(r);
            rgbaOut[o + 1] = ToByte(g);
            rgbaOut[o + 2] = ToByte(b);
            rgbaOut[o + 3] = ToByte(a);
        }
    }

    /// <summary>
    /// Bakes a grayscale linear roughness map into RGBA8 bytes (R = G = B = roughness, A = 255).
    /// </summary>
    public static void BakeRoughnessMap(
        ReadOnlySpan<float> height,
        int width,
        int heightPx,
        float lowRoughness,
        float highRoughness,
        Span<byte> rgbaOut)
    {
        ValidateDimensions(height.Length, width, heightPx, rgbaOut.Length);
        float r0 = Math.Clamp(lowRoughness, 0f, 1f);
        float r1 = Math.Clamp(highRoughness, 0f, 1f);
        int count = width * heightPx;

        for (int i = 0; i < count; i++)
        {
            float t = Math.Clamp(height[i], 0f, 1f);
            byte v = ToByte(Lerp(r0, r1, t) * 255f);
            int o = i * 4;
            rgbaOut[o]     = v;
            rgbaOut[o + 1] = v;
            rgbaOut[o + 2] = v;
            rgbaOut[o + 3] = 255;
        }
    }

    /// <summary>
    /// Bakes a complete <see cref="ProceduralPbrTextureSet"/> (albedo, Sobel normal, and roughness)
    /// from an arbitrary scalar field. The input field is copied and normalized without mutating the caller's span.
    /// </summary>
    public static ProceduralPbrTextureSet BakePbrSet(
        ReadOnlySpan<float> height,
        int width,
        int heightPx,
        in PbrMaterialPalette palette)
    {
        int count = checked(width * heightPx);
        if (height.Length != count)
            throw new ArgumentException($"Expected height field length {count}, got {height.Length}.", nameof(height));

        float[] normalized = new float[count];
        height.CopyTo(normalized);
        NormalizeHeightField(normalized);

        int byteCount = checked(count * 4);
        byte[] albedoBytes = new byte[byteCount];
        byte[] normalBytes = new byte[byteCount];
        byte[] roughBytes = new byte[byteCount];

        BakeAlbedoFromRamp(normalized, width, heightPx, palette.LowColor, palette.MidColor, palette.HighColor, albedoBytes);
        ComputeSobelNormalMap(normalized, width, heightPx, palette.NormalStrength, normalBytes, palette.FlipNormalY);
        BakeRoughnessMap(normalized, width, heightPx, palette.LowRoughness, palette.HighRoughness, roughBytes);

        var sampler = TileableSampler;
        var albedo = new Texture2D(width, heightPx, albedoBytes, sampler);
        var normal = new Texture2D(width, heightPx, normalBytes, sampler);
        var roughness = new Texture2D(width, heightPx, roughBytes, sampler);
        return new ProceduralPbrTextureSet(width, heightPx, normalized, albedo, normal, roughness, palette.Metallic);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte EncodeSignedUnit(float value)
        => (byte)Math.Clamp((int)MathF.Round((value * 0.5f + 0.5f) * 255f), 0, 255);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte ToByte(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);

    private static void ValidateDimensions(int heightLen, int width, int heightPx, int rgbaLen)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPx);
        int expected = checked(width * heightPx);
        if (heightLen != expected)
            throw new ArgumentException($"Expected height length {expected}, got {heightLen}.", nameof(heightLen));
        int expectedBytes = checked(expected * 4);
        if (rgbaLen < expectedBytes)
            throw new ArgumentException($"Output buffer requires at least {expectedBytes} bytes, got {rgbaLen}.", nameof(rgbaLen));
    }
}

/// <summary>
/// Deterministic, zero-allocation 64-bit SplitMix64 PRNG shared by procedural generators.
/// </summary>
internal struct SplitMix64
{
    private ulong _state;

    public SplitMix64(ulong seed) => _state = seed;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong NextUInt64()
    {
        ulong z = (_state += 0x9E3779B97F4A7C15UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float NextFloat01() => (NextUInt64() >> 40) * (1f / 16777216f);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int NextInt(int minInclusive, int maxExclusive)
    {
        ulong range = (ulong)(uint)(maxExclusive - minInclusive);
        return minInclusive + (int)(NextUInt64() % range);
    }
}
