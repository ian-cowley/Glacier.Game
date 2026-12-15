namespace Glacier.Game.Rendering;

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

/// <summary>
/// High-throughput, zero-allocation batched quad and sprite renderer.
/// Supports both classic Vertex2D/index batching and GPU-native 64-byte SpriteInstanceData streaming.
/// </summary>
public sealed unsafe class SpriteBatch : IDisposable
{
    private const int DefaultMaxQuads = 65536;

    private readonly IRenderer _renderer;
    private readonly int _maxQuads;
    private Vertex2D* _vertices;
    private uint* _indices;
    private SpriteInstanceData* _instances;
    private int _quadCount;
    private int _instanceCount;
    private int _currentTextureId;
    private bool _inBatch;
    private bool _disposed;

    public int QuadCount => _quadCount;
    public int InstanceCount => _instanceCount;
    public int MaxQuads => _maxQuads;
    public int CurrentTextureId => _currentTextureId;

    public SpriteBatch(IRenderer renderer, int maxQuads = DefaultMaxQuads)
    {
        _renderer = renderer;
        _maxQuads = Math.Max(16, maxQuads);

        nuint vertexBytes = checked((nuint)sizeof(Vertex2D) * (nuint)(uint)_maxQuads * 4u);
        nuint indexBytes = checked((nuint)sizeof(uint) * (nuint)(uint)_maxQuads * 6u);
        nuint instanceBytes = checked((nuint)sizeof(SpriteInstanceData) * (nuint)(uint)_maxQuads);

        _vertices = (Vertex2D*)NativeMemory.AllocZeroed(vertexBytes);
        _indices = (uint*)NativeMemory.AllocZeroed(indexBytes);
        _instances = (SpriteInstanceData*)NativeMemory.AlignedAlloc(instanceBytes, 64);

        for (int i = 0; i < _maxQuads; i++)
        {
            uint vBase = (uint)(i * 4);
            int idx = i * 6;
            _indices[idx + 0] = vBase + 0;
            _indices[idx + 1] = vBase + 1;
            _indices[idx + 2] = vBase + 2;
            _indices[idx + 3] = vBase + 2;
            _indices[idx + 4] = vBase + 3;
            _indices[idx + 5] = vBase + 0;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Begin(in Matrix3x2? transform = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_inBatch) throw new InvalidOperationException("Begin() called while already in a batch.");
        _inBatch = true;
        _quadCount = 0;
        _instanceCount = 0;
        _currentTextureId = 0;
        _renderer.Begin(transform ?? Matrix3x2.Identity);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DrawQuad(float x, float y, float width, float height, Color32 color)
    {
        DrawSprite(0, x, y, width, height, 0f, 0f, 1f, 1f, color);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DrawSprite(int textureId, float x, float y, float width, float height, Color32 color)
    {
        DrawSprite(textureId, x, y, width, height, 0f, 0f, 1f, 1f, color);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DrawSprite(int textureId, float x, float y, float width, float height, float u0, float v0, float u1, float v1, Color32 color)
    {
        if (!_inBatch) throw new InvalidOperationException("DrawSprite called outside Begin/End block.");

        if (_renderer is ITexturedRenderer texRenderer && texRenderer.IsGpuAccelerated)
        {
            if (_instanceCount >= _maxQuads)
            {
                Flush();
            }
            _instances[_instanceCount++] = new SpriteInstanceData(x, y, width, height, color, (uint)Math.Max(0, textureId), u0, v0, u1, v1);
            return;
        }

        if (_quadCount > 0 && textureId != _currentTextureId)
        {
            Flush();
        }
        _currentTextureId = textureId;

        if (_quadCount >= _maxQuads)
        {
            Flush();
        }

        int vIdx = _quadCount * 4;
        _vertices[vIdx + 0] = new Vertex2D(x, y, u0, v0, color);
        _vertices[vIdx + 1] = new Vertex2D(x + width, y, u1, v0, color);
        _vertices[vIdx + 2] = new Vertex2D(x + width, y + height, u1, v1, color);
        _vertices[vIdx + 3] = new Vertex2D(x, y + height, u0, v1, color);

        _quadCount++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DrawSprite(
        int textureId,
        float x, float y, float width, float height,
        float rotationRadians, float originX, float originY,
        Color32 color,
        float u0 = 0f, float v0 = 0f, float u1 = 1f, float v1 = 1f,
        bool flipX = false, bool flipY = false, float layerDepth = 0f)
    {
        if (!_inBatch) throw new InvalidOperationException("DrawSprite called outside Begin/End block.");

        if (flipX) (u0, u1) = (u1, u0);
        if (flipY) (v0, v1) = (v1, v0);

        if (_renderer is ITexturedRenderer texRenderer && texRenderer.IsGpuAccelerated)
        {
            if (_instanceCount >= _maxQuads) Flush();
            _instances[_instanceCount++] = new SpriteInstanceData(
                x, y, width, height, color, (uint)Math.Max(0, textureId),
                u0, v0, u1, v1, rotationRadians, originX, originY, layerDepth);
            return;
        }

        if (MathF.Abs(rotationRadians) < 1e-6f && originX == 0f && originY == 0f)
        {
            DrawSprite(textureId, x, y, width, height, u0, v0, u1, v1, color);
            return;
        }

        if (_quadCount > 0 && textureId != _currentTextureId) Flush();
        _currentTextureId = textureId;
        if (_quadCount >= _maxQuads) Flush();

        float c = MathF.Cos(rotationRadians);
        float s = MathF.Sin(rotationRadians);
        float ox = originX * width;
        float oy = originY * height;

        Vector2 TransformCorner(float lx, float ly)
        {
            float rx = lx - ox;
            float ry = ly - oy;
            return new Vector2(x + rx * c - ry * s, y + rx * s + ry * c);
        }

        int vIdx = _quadCount * 4;
        _vertices[vIdx + 0] = new Vertex2D(TransformCorner(0f, 0f), new Vector2(u0, v0), color);
        _vertices[vIdx + 1] = new Vertex2D(TransformCorner(width, 0f), new Vector2(u1, v0), color);
        _vertices[vIdx + 2] = new Vertex2D(TransformCorner(width, height), new Vector2(u1, v1), color);
        _vertices[vIdx + 3] = new Vertex2D(TransformCorner(0f, height), new Vector2(u0, v1), color);
        _quadCount++;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void DrawInstanced(ReadOnlySpan<SpriteInstanceData> instances)
    {
        if (!_inBatch) throw new InvalidOperationException("DrawInstanced called outside Begin/End block.");
        if (_renderer is ITexturedRenderer texRenderer)
        {
            Flush();
            texRenderer.DrawInstancedSprites(instances);
            return;
        }

        for (int i = 0; i < instances.Length; i++)
        {
            ref readonly var inst = ref instances[i];
            DrawSprite((int)inst.TextureIndex, inst.PosX, inst.PosY, inst.Width, inst.Height,
                inst.Rotation, inst.OriginX, inst.OriginY, new Color32(inst.ColorRgba),
                inst.U0, inst.V0, inst.U1, inst.V1);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Flush()
    {
        if (_instanceCount > 0 && _renderer is ITexturedRenderer texRenderer)
        {
            texRenderer.DrawInstancedSprites(new ReadOnlySpan<SpriteInstanceData>(_instances, _instanceCount));
            _instanceCount = 0;
        }

        if (_quadCount == 0) return;

        var vSpan = new ReadOnlySpan<Vertex2D>(_vertices, _quadCount * 4);
        var iSpan = new ReadOnlySpan<uint>(_indices, _quadCount * 6);
        _renderer.DrawBatch(vSpan, iSpan, _currentTextureId);

        _quadCount = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void End()
    {
        if (!_inBatch) throw new InvalidOperationException("End() called without preceding Begin().");
        Flush();
        _renderer.End();
        _inBatch = false;
    }

    ~SpriteBatch() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);

        if (_vertices != null)
        {
            NativeMemory.Free(_vertices);
            _vertices = null;
        }

        if (_indices != null)
        {
            NativeMemory.Free(_indices);
            _indices = null;
        }

        if (_instances != null)
        {
            NativeMemory.AlignedFree(_instances);
            _instances = null;
        }
    }
}
