namespace Glacier.Game.Rendering;

using System;
using System.Numerics;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Vertex3D
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 TexCoord;
    public Color32 Color;

    public Vertex3D(Vector3 position, Vector3 normal, Vector2 texCoord, Color32 color)
    {
        Position = position;
        Normal = normal;
        TexCoord = texCoord;
        Color = color;
    }
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct MaterialPbr
{
    public Color32 BaseColor;
    public float Metallic;
    public float Roughness;
    public float Ambient;
    public int TextureId;

    public MaterialPbr(Color32 baseColor, float metallic = 0f, float roughness = 0.5f, float ambient = 0.1f, int textureId = 0)
    {
        BaseColor = baseColor;
        Metallic = metallic;
        Roughness = roughness;
        Ambient = ambient;
        TextureId = textureId;
    }

    public static MaterialPbr Default => new(Color32.White, 0f, 0.5f, 0.12f, 0);
}

public enum LightType : byte
{
    Directional = 0,
    Point = 1
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Light3D
{
    public LightType Type;
    public Vector3 Direction;
    public Color32 Color;
    public float Intensity;
    public float Range;

    public static Light3D Sun(Vector3 direction, Color32 color, float intensity = 1.0f) =>
        new() { Type = LightType.Directional, Direction = Vector3.Normalize(direction), Color = color, Intensity = intensity, Range = float.PositiveInfinity };
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct Camera3D
{
    public Vector3 Position;
    public Vector3 Target;
    public Vector3 Up;
    public float FovRadians;
    public float AspectRatio;
    public float NearPlane;
    public float FarPlane;

    public Camera3D(Vector3 position, Vector3 target, float aspectRatio = 16f / 9f, float fovDegrees = 60f, float nearPlane = 0.1f, float farPlane = 1000f)
    {
        Position = position;
        Target = target;
        Up = Vector3.UnitY;
        FovRadians = fovDegrees * (MathF.PI / 180f);
        AspectRatio = aspectRatio;
        NearPlane = nearPlane;
        FarPlane = farPlane;
    }

    public Matrix4x4 GetViewMatrix() => Matrix4x4.CreateLookAt(Position, Target, Up);

    public Matrix4x4 GetProjectionMatrix() =>
        Matrix4x4.CreatePerspectiveFieldOfView(FovRadians, Math.Max(0.01f, AspectRatio), NearPlane, FarPlane);

    public Matrix4x4 GetViewProjectionMatrix() => GetViewMatrix() * GetProjectionMatrix();
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct MeshRenderer3D
{
    public int MeshId;
    public MaterialPbr Material;

    public MeshRenderer3D(int meshId, in MaterialPbr material)
    {
        MeshId = meshId;
        Material = material;
    }
}

/// <summary>
/// Unmanaged 3D triangle mesh storing vertices and 32-bit indices with procedural primitive builders.
/// </summary>
public sealed unsafe class Mesh3D : IDisposable
{
    private Vertex3D* _vertices;
    private uint* _indices;
    private bool _disposed;

    public int VertexCount { get; }
    public int IndexCount { get; }

    public Mesh3D(ReadOnlySpan<Vertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        VertexCount = vertices.Length;
        IndexCount = indices.Length;
        _vertices = (Vertex3D*)NativeMemory.AlignedAlloc(checked((nuint)Math.Max(1, VertexCount) * (nuint)sizeof(Vertex3D)), 64);
        _indices = (uint*)NativeMemory.AlignedAlloc(checked((nuint)Math.Max(1, IndexCount) * (nuint)sizeof(uint)), 64);
        if (!vertices.IsEmpty) vertices.CopyTo(new Span<Vertex3D>(_vertices, VertexCount));
        if (!indices.IsEmpty) indices.CopyTo(new Span<uint>(_indices, IndexCount));
    }

    public ReadOnlySpan<Vertex3D> Vertices => new(_vertices, VertexCount);
    public ReadOnlySpan<uint> Indices => new(_indices, IndexCount);

    public static Mesh3D CreateBox(float width = 1f, float height = 1f, float depth = 1f, Color32? color = null)
    {
        Color32 c = color ?? Color32.White;
        float hx = width * 0.5f, hy = height * 0.5f, hz = depth * 0.5f;
        Vertex3D[] verts =
        [
            // Front (+Z)
            new(new(-hx, -hy, hz), Vector3.UnitZ, new(0, 1), c),
            new(new( hx, -hy, hz), Vector3.UnitZ, new(1, 1), c),
            new(new( hx,  hy, hz), Vector3.UnitZ, new(1, 0), c),
            new(new(-hx,  hy, hz), Vector3.UnitZ, new(0, 0), c),
            // Back (-Z)
            new(new( hx, -hy, -hz), -Vector3.UnitZ, new(0, 1), c),
            new(new(-hx, -hy, -hz), -Vector3.UnitZ, new(1, 1), c),
            new(new(-hx,  hy, -hz), -Vector3.UnitZ, new(1, 0), c),
            new(new( hx,  hy, -hz), -Vector3.UnitZ, new(0, 0), c),
            // Top (+Y)
            new(new(-hx, hy,  hz), Vector3.UnitY, new(0, 1), c),
            new(new( hx, hy,  hz), Vector3.UnitY, new(1, 1), c),
            new(new( hx, hy, -hz), Vector3.UnitY, new(1, 0), c),
            new(new(-hx, hy, -hz), Vector3.UnitY, new(0, 0), c),
            // Bottom (-Y)
            new(new(-hx, -hy, -hz), -Vector3.UnitY, new(0, 1), c),
            new(new( hx, -hy, -hz), -Vector3.UnitY, new(1, 1), c),
            new(new( hx, -hy,  hz), -Vector3.UnitY, new(1, 0), c),
            new(new(-hx, -hy,  hz), -Vector3.UnitY, new(0, 0), c),
            // Right (+X)
            new(new(hx, -hy,  hz), Vector3.UnitX, new(0, 1), c),
            new(new(hx, -hy, -hz), Vector3.UnitX, new(1, 1), c),
            new(new(hx,  hy, -hz), Vector3.UnitX, new(1, 0), c),
            new(new(hx,  hy,  hz), Vector3.UnitX, new(0, 0), c),
            // Left (-X)
            new(new(-hx, -hy, -hz), -Vector3.UnitX, new(0, 1), c),
            new(new(-hx, -hy,  hz), -Vector3.UnitX, new(1, 1), c),
            new(new(-hx,  hy,  hz), -Vector3.UnitX, new(1, 0), c),
            new(new(-hx,  hy, -hz), -Vector3.UnitX, new(0, 0), c),
        ];

        uint[] idx = new uint[36];
        for (int f = 0; f < 6; f++)
        {
            uint b = (uint)(f * 4);
            int o = f * 6;
            idx[o + 0] = b + 0; idx[o + 1] = b + 1; idx[o + 2] = b + 2;
            idx[o + 3] = b + 2; idx[o + 4] = b + 3; idx[o + 5] = b + 0;
        }
        return new Mesh3D(verts, idx);
    }

    ~Mesh3D() => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GC.SuppressFinalize(this);
        if (_vertices != null) { NativeMemory.AlignedFree(_vertices); _vertices = null; }
        if (_indices != null) { NativeMemory.AlignedFree(_indices); _indices = null; }
    }
}
