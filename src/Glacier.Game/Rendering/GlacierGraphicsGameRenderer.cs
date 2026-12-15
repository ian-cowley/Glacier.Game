namespace Glacier.Game.Rendering;

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Glacier.Desktop.Windowing;
using Glacier.Desktop.Windowing.Platform;
using Glacier.Graphics;
using Glacier.Graphics.Codecs.Png;
using Glacier.Graphics.Raster;

/// <summary>
/// Hardware/software renderer backed by Glacier.Graphics and Glacier.Desktop.
/// Provides pure managed C# .NET 10 scanline rasterization with bilinear/nearest UV texture sampling
/// and zero third-party native dependencies.
/// </summary>
public sealed class GlacierGraphicsGameRenderer : ITexturedRenderer
{
    private LinearFramebuffer _framebuffer;
    private CpuGraphicsCanvas _canvas;
    private System.Numerics.Matrix3x2 _transform = System.Numerics.Matrix3x2.Identity;
    private readonly Dictionary<int, Texture2D> _textures = new();
    private readonly HashSet<int> _ownedTextureIds = new();
    private int _nextTextureId = 1;
    private bool _disposed;

    public int Width => _framebuffer.Width;
    public int Height => _framebuffer.Height;
    public LinearFramebuffer Framebuffer => _framebuffer;
    public IGraphicsCanvas Canvas => _canvas;

    public bool IsGpuAccelerated => false;
    public string BackendName => "CPU Scanline UV Rasterizer (Glacier.Graphics)";

    public long TotalDrawCalls { get; private set; }
    public long TotalVerticesRendered { get; private set; }
    public long TotalFramesPresented { get; private set; }
    public ISwapchain? Swapchain { get; set; }

    public GlacierGraphicsGameRenderer(int width = 1280, int height = 720)
    {
        _framebuffer = new LinearFramebuffer(width, height);
        _canvas = new CpuGraphicsCanvas(_framebuffer);
    }

    public int RegisterTexture(Texture2D texture, int? explicitId = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(texture);
        int id = explicitId ?? _nextTextureId++;
        if (id >= _nextTextureId) _nextTextureId = id + 1;
        _textures[id] = texture;
        return id;
    }

    public int CreateTexture(Texture2D texture) => RegisterTexture(texture);

    public int CreateTexture(int width, int height, ReadOnlySpan<byte> rgba8, SamplerDesc sampler = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var tex = new Texture2D(width, height, rgba8, sampler);
        int id = RegisterTexture(tex);
        _ownedTextureIds.Add(id);
        return id;
    }

    public void UpdateTexture(int textureId, ReadOnlySpan<byte> rgba8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_textures.TryGetValue(textureId, out var tex))
        {
            tex.SetPixels(rgba8);
        }
    }

    public void DestroyTexture(int textureId)
    {
        if (_textures.Remove(textureId, out var tex) && _ownedTextureIds.Remove(textureId))
        {
            tex.Dispose();
        }
    }

    public void Initialize(int width, int height)
    {
        if (width != Width || height != Height)
        {
            _canvas.Dispose();
            _framebuffer.Dispose();
            _framebuffer = new LinearFramebuffer(width, height);
            _canvas = new CpuGraphicsCanvas(_framebuffer);
            Swapchain?.Resize(width, height);
        }
    }

    public void Begin(in System.Numerics.Matrix3x2 transform)
    {
        _transform = transform;
        _canvas.Clear(Rgba32.Black);
    }

    public void DrawBatch(ReadOnlySpan<Vertex2D> vertices, ReadOnlySpan<uint> indices)
    {
        DrawBatch(vertices, indices, 0);
    }

    public void DrawBatch(ReadOnlySpan<Vertex2D> vertices, ReadOnlySpan<uint> indices, int textureId)
    {
        TotalDrawCalls++;
        TotalVerticesRendered += vertices.Length;

        int fbWidth = _framebuffer.Width;
        int fbHeight = _framebuffer.Height;
        bool isIdentity = _transform.IsIdentity;
        Texture2D? texture = textureId > 0 && _textures.TryGetValue(textureId, out var found) ? found : null;

        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            uint i0 = indices[i];
            uint i1 = indices[i + 1];
            uint i2 = indices[i + 2];

            if (i0 < (uint)vertices.Length && i1 < (uint)vertices.Length && i2 < (uint)vertices.Length)
            {
                Vertex2D v0 = vertices[(int)i0];
                Vertex2D v1 = vertices[(int)i1];
                Vertex2D v2 = vertices[(int)i2];

                Vector2 p0 = isIdentity ? v0.Position : Vector2.Transform(v0.Position, _transform);
                Vector2 p1 = isIdentity ? v1.Position : Vector2.Transform(v1.Position, _transform);
                Vector2 p2 = isIdentity ? v2.Position : Vector2.Transform(v2.Position, _transform);

                if (texture != null)
                {
                    RasterizeTexturedTriangle(
                        p0, v0.TexCoord, v0.Color,
                        p1, v1.TexCoord, v1.Color,
                        p2, v2.TexCoord, v2.Color,
                        texture, fbWidth, fbHeight);
                }
                else
                {
                    RasterizeTriangle(p0, v0.Color, p1, v1.Color, p2, v2.Color, fbWidth, fbHeight);
                }
            }
        }
    }

    public void DrawInstancedSprites(ReadOnlySpan<SpriteInstanceData> instances)
    {
        if (instances.IsEmpty) return;

        Span<Vertex2D> verts = stackalloc Vertex2D[4];
        Span<uint> idx = [0, 1, 2, 2, 3, 0];

        static Vector2 TransformCorner(float posX, float posY, float ox, float oy, float c, float s, float lx, float ly)
        {
            float rx = lx - ox;
            float ry = ly - oy;
            return new Vector2(posX + rx * c - ry * s, posY + rx * s + ry * c);
        }

        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            float c = MathF.Cos(inst.Rotation);
            float s = MathF.Sin(inst.Rotation);
            float ox = inst.OriginX * inst.Width;
            float oy = inst.OriginY * inst.Height;

            var col = new Color32(inst.ColorRgba);
            verts[0] = new Vertex2D(TransformCorner(inst.PosX, inst.PosY, ox, oy, c, s, 0f, 0f), new Vector2(inst.U0, inst.V0), col);
            verts[1] = new Vertex2D(TransformCorner(inst.PosX, inst.PosY, ox, oy, c, s, inst.Width, 0f), new Vector2(inst.U1, inst.V0), col);
            verts[2] = new Vertex2D(TransformCorner(inst.PosX, inst.PosY, ox, oy, c, s, inst.Width, inst.Height), new Vector2(inst.U1, inst.V1), col);
            verts[3] = new Vertex2D(TransformCorner(inst.PosX, inst.PosY, ox, oy, c, s, 0f, inst.Height), new Vector2(inst.U0, inst.V1), col);
            DrawBatch(verts, idx, (int)inst.TextureIndex);
        }
    }

    private void RasterizeTexturedTriangle(
        Vector2 p0, Vector2 uv0, Color32 c0,
        Vector2 p1, Vector2 uv1, Color32 c1,
        Vector2 p2, Vector2 uv2, Color32 c2,
        Texture2D texture,
        int fbWidth, int fbHeight)
    {
        float area = EdgeFunction(p0, p1, p2);
        if (MathF.Abs(area) < 1e-5f) return;

        if (area < 0f)
        {
            (p1, p2) = (p2, p1);
            (uv1, uv2) = (uv2, uv1);
            (c1, c2) = (c2, c1);
            area = -area;
        }

        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X))));
        int maxX = Math.Min(fbWidth - 1, (int)MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y))));
        int maxY = Math.Min(fbHeight - 1, (int)MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y))));
        if (minX > maxX || minY > maxY) return;

        bool flatTint = c0 == c1 && c0 == c2;
        float dx0 = p2.Y - p1.Y, dy0 = p1.X - p2.X;
        float dx1 = p0.Y - p2.Y, dy1 = p2.X - p0.X;
        float dx2 = p1.Y - p0.Y, dy2 = p0.X - p1.X;

        var startPt = new Vector2(minX + 0.5f, minY + 0.5f);
        float w0Row = EdgeFunction(p1, p2, startPt);
        float w1Row = EdgeFunction(p2, p0, startPt);
        float w2Row = EdgeFunction(p0, p1, startPt);
        float invArea = 1.0f / area;

        for (int y = minY; y <= maxY; y++)
        {
            Span<Rgba32> row = _framebuffer.GetRowSpan(y);
            float w0 = w0Row, w1 = w1Row, w2 = w2Row;

            for (int x = minX; x <= maxX; x++)
            {
                if (w0 >= 0f && w1 >= 0f && w2 >= 0f)
                {
                    float b0 = w0 * invArea;
                    float b1 = w1 * invArea;
                    float b2 = 1.0f - b0 - b1;

                    float u = uv0.X * b0 + uv1.X * b1 + uv2.X * b2;
                    float v = uv0.Y * b0 + uv1.Y * b1 + uv2.Y * b2;
                    Color32 texel = texture.Sample(u, v);

                    byte tr = flatTint ? c0.R : (byte)Math.Clamp((int)(c0.R * b0 + c1.R * b1 + c2.R * b2 + 0.5f), 0, 255);
                    byte tg = flatTint ? c0.G : (byte)Math.Clamp((int)(c0.G * b0 + c1.G * b1 + c2.G * b2 + 0.5f), 0, 255);
                    byte tb = flatTint ? c0.B : (byte)Math.Clamp((int)(c0.B * b0 + c1.B * b1 + c2.B * b2 + 0.5f), 0, 255);
                    byte ta = flatTint ? c0.A : (byte)Math.Clamp((int)(c0.A * b0 + c1.A * b1 + c2.A * b2 + 0.5f), 0, 255);

                    byte a = (byte)((texel.A * ta + 127) / 255);
                    if (a > 0)
                    {
                        byte r = (byte)((texel.R * tr + 127) / 255);
                        byte g = (byte)((texel.G * tg + 127) / 255);
                        byte b = (byte)((texel.B * tb + 127) / 255);
                        var src = new Rgba32(r, g, b, a);
                        row[x] = a == 255 ? src : BlendPixel(row[x], src);
                    }
                }
                w0 += dx0;
                w1 += dx1;
                w2 += dx2;
            }

            w0Row += dy0;
            w1Row += dy1;
            w2Row += dy2;
        }
    }

    private void RasterizeTriangle(
        Vector2 p0, Color32 c0,
        Vector2 p1, Color32 c1,
        Vector2 p2, Color32 c2,
        int fbWidth, int fbHeight)
    {
        float area = EdgeFunction(p0, p1, p2);
        if (MathF.Abs(area) < 1e-5f) return;

        if (area < 0f)
        {
            (p1, p2) = (p2, p1);
            (c1, c2) = (c2, c1);
            area = -area;
        }

        int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X))));
        int maxX = Math.Min(fbWidth - 1, (int)MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X))));
        int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y))));
        int maxY = Math.Min(fbHeight - 1, (int)MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y))));

        if (minX > maxX || minY > maxY) return;

        bool flatColor =
            c0.R == c1.R && c0.G == c1.G && c0.B == c1.B && c0.A == c1.A &&
            c0.R == c2.R && c0.G == c2.G && c0.B == c2.B && c0.A == c2.A;

        float dx0 = p2.Y - p1.Y, dy0 = p1.X - p2.X;
        float dx1 = p0.Y - p2.Y, dy1 = p2.X - p0.X;
        float dx2 = p1.Y - p0.Y, dy2 = p0.X - p1.X;

        var startPt = new Vector2(minX + 0.5f, minY + 0.5f);
        float w0Row = EdgeFunction(p1, p2, startPt);
        float w1Row = EdgeFunction(p2, p0, startPt);
        float w2Row = EdgeFunction(p0, p1, startPt);

        float invArea = 1.0f / area;

        for (int y = minY; y <= maxY; y++)
        {
            Span<Rgba32> row = _framebuffer.GetRowSpan(y);
            float w0 = w0Row;
            float w1 = w1Row;
            float w2 = w2Row;

            if (flatColor)
            {
                var flatRgba = new Rgba32(c0.R, c0.G, c0.B, c0.A);
                if (flatRgba.A == 0) return;

                for (int x = minX; x <= maxX; x++)
                {
                    if (w0 >= 0f && w1 >= 0f && w2 >= 0f)
                    {
                        row[x] = flatRgba.A == 255 ? flatRgba : BlendPixel(row[x], flatRgba);
                    }
                    w0 += dx0;
                    w1 += dx1;
                    w2 += dx2;
                }
            }
            else
            {
                for (int x = minX; x <= maxX; x++)
                {
                    if (w0 >= 0f && w1 >= 0f && w2 >= 0f)
                    {
                        float b0 = w0 * invArea;
                        float b1 = w1 * invArea;
                        float b2 = 1.0f - b0 - b1;
                        byte a = (byte)Math.Clamp((int)(c0.A * b0 + c1.A * b1 + c2.A * b2 + 0.5f), 0, 255);
                        if (a > 0)
                        {
                            byte r = (byte)Math.Clamp((int)(c0.R * b0 + c1.R * b1 + c2.R * b2 + 0.5f), 0, 255);
                            byte g = (byte)Math.Clamp((int)(c0.G * b0 + c1.G * b1 + c2.G * b2 + 0.5f), 0, 255);
                            byte b = (byte)Math.Clamp((int)(c0.B * b0 + c1.B * b1 + c2.B * b2 + 0.5f), 0, 255);
                            var src = new Rgba32(r, g, b, a);
                            row[x] = a == 255 ? src : BlendPixel(row[x], src);
                        }
                    }
                    w0 += dx0;
                    w1 += dx1;
                    w2 += dx2;
                }
            }

            w0Row += dy0;
            w1Row += dy1;
            w2Row += dy2;
        }
    }

    private static float EdgeFunction(Vector2 a, Vector2 b, Vector2 c) =>
        (c.X - a.X) * (b.Y - a.Y) - (c.Y - a.Y) * (b.X - a.X);

    private static Rgba32 BlendPixel(Rgba32 dst, Rgba32 src)
    {
        int invA = 255 - src.A;
        byte r = (byte)((src.R * src.A + dst.R * invA + 127) / 255);
        byte g = (byte)((src.G * src.A + dst.G * invA + 127) / 255);
        byte b = (byte)((src.B * src.A + dst.B * invA + 127) / 255);
        byte a = (byte)(src.A + (dst.A * invA + 127) / 255);
        return new Rgba32(r, g, b, a);
    }

    public void End()
    {
        _canvas.Flush();
    }

    public void Present()
    {
        TotalFramesPresented++;
        if (Swapchain != null && Swapchain.CurrentBackBuffer != IntPtr.Zero &&
            Swapchain.Width == Width && Swapchain.Height == Height)
        {
            unsafe
            {
                ReadOnlySpan<byte> src = _framebuffer.AsByteSpan();
                var dst = new Span<byte>((void*)Swapchain.CurrentBackBuffer, src.Length);
                src.CopyTo(dst);
            }
        }
    }

    public byte[] EncodeToPng() => PngEncoder.Encode(_framebuffer);

    public void SavePng(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, EncodeToPng());
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            foreach (int id in _ownedTextureIds)
            {
                if (_textures.TryGetValue(id, out var tex)) tex.Dispose();
            }
            _ownedTextureIds.Clear();
            _textures.Clear();
            _canvas.Dispose();
            _framebuffer.Dispose();
        }
    }
}

/// <summary>
/// Facilitates hosting Glacier.Game engine using Glacier.Windowing platform windows.
/// </summary>
public static class GlacierGameWindowFactory
{
    public static IWindow CreateGameWindow(string title = "Glacier Game", int width = 1280, int height = 720)
    {
        var options = new WindowOptions
        {
            Title = title,
            Width = width,
            Height = height,
            Resizable = true,
            IsVisible = true,
            EnableRawInput = true
        };
        return WindowFactory.CreateWindow(options);
    }

    public static IWindow CreateHeadlessGameWindow(int width = 1280, int height = 720)
    {
        var options = new WindowOptions
        {
            Title = "Glacier Game Headless",
            Width = width,
            Height = height,
            Resizable = false,
            IsVisible = false
        };
        return WindowFactory.CreateHeadless(options);
    }
}
