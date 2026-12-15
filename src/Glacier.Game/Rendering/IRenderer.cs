namespace Glacier.Game.Rendering;

using System;
using System.Numerics;
using System.Runtime.InteropServices;

/// <summary>
/// 64-byte GPU-ready instanced sprite descriptor matching HLSL/GLSL StructuredBuffer layout.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SpriteInstanceData
{
    public float PosX;
    public float PosY;
    public float Width;
    public float Height;
    public float OriginX;
    public float OriginY;
    public float Rotation;
    public float LayerDepth;
    public float U0;
    public float V0;
    public float U1;
    public float V1;
    public uint ColorRgba;
    public uint TextureIndex;
    public uint Flags;
    public uint Pad;

    public SpriteInstanceData(
        float x, float y, float width, float height,
        Color32 color, uint textureIndex = 0,
        float u0 = 0f, float v0 = 0f, float u1 = 1f, float v1 = 1f,
        float rotation = 0f, float originX = 0f, float originY = 0f, float layerDepth = 0f)
    {
        PosX = x;
        PosY = y;
        Width = width;
        Height = height;
        OriginX = originX;
        OriginY = originY;
        Rotation = rotation;
        LayerDepth = layerDepth;
        U0 = u0;
        V0 = v0;
        U1 = u1;
        V1 = v1;
        ColorRgba = color.Rgba;
        TextureIndex = textureIndex;
        Flags = 0;
        Pad = 0;
    }
}

/// <summary>
/// Rendering abstraction supporting headless testing, CPU UV rasterization, and hardware GPU backends.
/// </summary>
public interface IRenderer : IDisposable
{
    int Width { get; }
    int Height { get; }

    void Initialize(int width, int height);
    void Begin(in Matrix3x2 transform);
    void DrawBatch(ReadOnlySpan<Vertex2D> vertices, ReadOnlySpan<uint> indices);
    void DrawBatch(ReadOnlySpan<Vertex2D> vertices, ReadOnlySpan<uint> indices, int textureId)
    {
        DrawBatch(vertices, indices);
    }
    void End();
    void Present();
}

/// <summary>
/// Extended renderer contract supporting texture uploads, instanced sprite batches, and honest GPU capability status.
/// </summary>
public interface ITexturedRenderer : IRenderer
{
    bool IsGpuAccelerated { get; }
    string BackendName { get; }

    int CreateTexture(Texture2D texture);
    int CreateTexture(int width, int height, ReadOnlySpan<byte> rgba8, SamplerDesc sampler = default);
    void UpdateTexture(int textureId, ReadOnlySpan<byte> rgba8);
    void DestroyTexture(int textureId);
    void DrawInstancedSprites(ReadOnlySpan<SpriteInstanceData> instances);
}
