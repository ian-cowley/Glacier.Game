namespace Glacier.Game.Rendering;

using System;
using System.Runtime.InteropServices;
using Glacier.Graphics;
using Glacier.Graphics.Codecs.Jpeg;
using Glacier.Graphics.Codecs.Png;

public enum TextureFilter : byte
{
    Nearest = 0,
    Bilinear = 1
}

public enum TextureWrap : byte
{
    Clamp = 0,
    Repeat = 1
}

public readonly record struct SamplerDesc(
    TextureFilter Filter = TextureFilter.Bilinear,
    TextureWrap WrapU = TextureWrap.Clamp,
    TextureWrap WrapV = TextureWrap.Clamp);

/// <summary>
/// Unmanaged 64-byte aligned RGBA8 texture asset compatible with both CPU UV sampling
/// and GPU descriptor-array uploads.
/// </summary>
public sealed unsafe class Texture2D : IDisposable
{
    private byte* _pixels;
    private bool _disposed;

    public int Width { get; }
    public int Height { get; }
    public SamplerDesc Sampler { get; set; }
    public nuint ByteSize => checked((nuint)Width * (nuint)Height * 4u);

    public Texture2D(int width, int height, SamplerDesc sampler = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        Sampler = sampler;
        nuint bytes = checked((nuint)width * (nuint)height * 4u);
        _pixels = (byte*)NativeMemory.AlignedAlloc(bytes, 64);
        NativeMemory.Clear(_pixels, bytes);
    }

    public Texture2D(int width, int height, ReadOnlySpan<byte> rgba8, SamplerDesc sampler = default)
        : this(width, height, sampler)
    {
        SetPixels(rgba8);
    }

    public void SetPixels(ReadOnlySpan<byte> rgba8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int expected = checked(Width * Height * 4);
        if (rgba8.Length != expected)
            throw new ArgumentException($"Expected {expected} RGBA bytes, got {rgba8.Length}.", nameof(rgba8));

        rgba8.CopyTo(new Span<byte>(_pixels, expected));
    }

    public ReadOnlySpan<byte> AsBytes()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new ReadOnlySpan<byte>(_pixels, checked(Width * Height * 4));
    }

    public ReadOnlySpan<Rgba32> AsRgba32()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new ReadOnlySpan<Rgba32>(_pixels, checked(Width * Height));
    }

    public static Texture2D FromPng(ReadOnlySpan<byte> pngBytes, SamplerDesc sampler = default)
    {
        var fb = PngDecoder.Decode(pngBytes);
        return new Texture2D(fb.Width, fb.Height, fb.AsByteSpan(), sampler);
    }

    public static Texture2D FromJpeg(ReadOnlyMemory<byte> jpegBytes, SamplerDesc sampler = default)
    {
        var fb = JpegDecoder.Decode(jpegBytes);
        return new Texture2D(fb.Width, fb.Height, fb.AsByteSpan(), sampler);
    }

    public Color32 Sample(float u, float v)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        u = Sampler.WrapU == TextureWrap.Repeat ? u - MathF.Floor(u) : Math.Clamp(u, 0f, 1f);
        v = Sampler.WrapV == TextureWrap.Repeat ? v - MathF.Floor(v) : Math.Clamp(v, 0f, 1f);

        if (Sampler.Filter == TextureFilter.Nearest || (Width == 1 && Height == 1))
        {
            int px = Math.Clamp((int)(u * Width), 0, Width - 1);
            int py = Math.Clamp((int)(v * Height), 0, Height - 1);
            return ReadPixel(px, py);
        }

        float fx = u * Width - 0.5f;
        float fy = v * Height - 0.5f;
        int x0 = (int)MathF.Floor(fx);
        int y0 = (int)MathF.Floor(fy);
        float tx = fx - x0;
        float ty = fy - y0;

        int x1 = x0 + 1;
        int y1 = y0 + 1;
        x0 = WrapOrClampIndex(x0, Width, Sampler.WrapU);
        x1 = WrapOrClampIndex(x1, Width, Sampler.WrapU);
        y0 = WrapOrClampIndex(y0, Height, Sampler.WrapV);
        y1 = WrapOrClampIndex(y1, Height, Sampler.WrapV);

        Color32 c00 = ReadPixel(x0, y0);
        Color32 c10 = ReadPixel(x1, y0);
        Color32 c01 = ReadPixel(x0, y1);
        Color32 c11 = ReadPixel(x1, y1);

        float w00 = (1f - tx) * (1f - ty);
        float w10 = tx * (1f - ty);
        float w01 = (1f - tx) * ty;
        float w11 = tx * ty;

        byte r = (byte)Math.Clamp((int)(c00.R * w00 + c10.R * w10 + c01.R * w01 + c11.R * w11 + 0.5f), 0, 255);
        byte g = (byte)Math.Clamp((int)(c00.G * w00 + c10.G * w10 + c01.G * w01 + c11.G * w11 + 0.5f), 0, 255);
        byte b = (byte)Math.Clamp((int)(c00.B * w00 + c10.B * w10 + c01.B * w01 + c11.B * w11 + 0.5f), 0, 255);
        byte a = (byte)Math.Clamp((int)(c00.A * w00 + c10.A * w10 + c01.A * w01 + c11.A * w11 + 0.5f), 0, 255);
        return new Color32(r, g, b, a);
    }

    private static int WrapOrClampIndex(int idx, int size, TextureWrap wrap)
    {
        if (wrap == TextureWrap.Repeat)
        {
            int m = idx % size;
            return m < 0 ? m + size : m;
        }
        return Math.Clamp(idx, 0, size - 1);
    }

    private Color32 ReadPixel(int x, int y)
    {
        int offset = ((y * Width) + x) * 4;
        return new Color32(_pixels[offset], _pixels[offset + 1], _pixels[offset + 2], _pixels[offset + 3]);
    }

    ~Texture2D() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);
        if (_pixels != null)
        {
            NativeMemory.AlignedFree(_pixels);
            _pixels = null;
        }
    }
}
