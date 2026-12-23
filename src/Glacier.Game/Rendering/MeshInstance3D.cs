namespace Glacier.Game.Rendering;

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Glacier.Game.WorldGen;

/// <summary>
/// GPU per-instance transform and shading record (exact 48 bytes, 16-byte aligned rows).
/// Matches <c>MeshInstance3D</c> in <c>Kernels/city_instanced.hlsl</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct MeshInstance3D
{
    public Vector3 Position;
    public uint PackedRgba;
    public Quaternion RotationQuat;
    public Vector3 Scale;
    public uint LodAndFlags;

    public MeshInstance3D(Vector3 position, Quaternion rotation, Vector3 scale, uint packedRgba, uint lodAndFlags = 0)
    {
        Position = position;
        PackedRgba = packedRgba;
        RotationQuat = rotation;
        Scale = scale;
        LodAndFlags = lodAndFlags;
    }

    public static MeshInstance3D FromZUpInstance(in InstanceRecord inst, uint lod = 0, uint flags = 0)
    {
        return new MeshInstance3D(
            CityCoordinateFrame.ToGamePosition(new Vector3(inst.X, inst.Y, inst.Z)),
            CityCoordinateFrame.ToGameRotation(inst.YawRadians),
            CityCoordinateFrame.ToGameScale(new Vector3(inst.ScaleX, inst.ScaleY, inst.ScaleZ)),
            inst.PackedRgba,
            (lod & 0x3u) | (flags << 2));
    }
}

/// <summary>
/// Shared 128-byte (32-dword) root constant / push constant ABI for D3D12 &amp; Vulkan city rendering.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct CityDrawPushConstants
{
    public Matrix4x4 ViewProj;           // 64 B
    public Vector4 CameraPosAndFog;      // 16 B: xyz = cam pos, w = exp fog density
    public Vector4 SunDirAndIntensity;   // 16 B: xyz = normalized dir toward sun, w = intensity
    public Vector4 FogColorAndAmbient;   // 16 B: rgb = linear fog color, w = ambient lift
    public uint BaseInstance;            // 4 B
    public uint Flags;                   // 4 B: bit 0 = skip stucco grain
    public float TimeSec;                // 4 B
    public float Pad0;                   // 4 B
}

/// <summary>
/// Shared 80-byte constant/uniform buffer ABI for the 2048x2048 directional shadow cascade.
/// Matches <c>ShadowLightCB</c> in <c>Kernels/city_instanced.hlsl</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct ShadowLightConstants
{
    public Matrix4x4 LightViewProj; // 64 B
    public Vector4 ShadowParams;    // 16 B: x = texelSize, y = bias, z = strength, w = enabled
}

/// <summary>
/// Contiguous draw bucket representing one <c>(ArchetypeId, Lod)</c> instanced draw call.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct DrawBucket(int MeshId, uint StartInstance, uint InstanceCount, byte ArchetypeId, byte Lod);

/// <summary>
/// GPU VFX particle record for volumetric flame/smoke billboards and rising heat-convection plumes (48 B).
/// Matches <c>VfxParticle3D</c> in <c>Kernels/city_vfx.hlsl</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct VfxParticle3D
{
    public Vector3 Position;
    public uint PackedRgba;
    public Vector3 AxisOrVel;
    public float Size;
    public float AgeNorm;
    public float Temperature;
    public float Kind; // 0 = flame/smoke, 1 = heat current plume
    public float Seed;
}

/// <summary>
/// Shared 128-byte (32-dword) push constant ABI for <c>city_vfx.hlsl</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct VfxPushConstants
{
    public Matrix4x4 ViewProj;
    public Vector4 CameraRightAndTime;
    public Vector4 CameraUpAndStrength;
    public Vector4 CameraPosAndPad;
    public uint BaseParticle;
    public uint Flags;
    public float Pad0;
    public float Pad1;
}

/// <summary>
/// Shared 16-byte (4-dword) push constant ABI for <c>city_post_heat.hlsl</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct PostHeatPushConstants
{
    public float TimeSec;
    public float HeatStrength;
    public float ChromaticSplit;
    public float HorizonShimmer;
}

/// <summary>
/// Three-tier LOD mesh IDs registered on <see cref="GpuMeshInstancedRenderer"/>.
/// </summary>
public readonly record struct MeshLodSet(int Lod0MeshId, int Lod1MeshId, int Lod2MeshId)
{
    public int GetMeshId(int lod) => lod switch
    {
        0 => Lod0MeshId,
        1 => Lod1MeshId,
        _ => Lod2MeshId
    };
}

/// <summary>
/// Procedural Y-up geometry builders for LOD2 silhouette proxies and static city terrain/ocean.
/// </summary>
public static class CityGeometryBuilder
{
    /// <summary>
    /// Creates a Y-up unit-aligned colored box resting cleanly on <c>y = 0..heightY</c>.
    /// </summary>
    public static Mesh3D CreateBaseAlignedBox(
        float widthX,
        float heightY,
        float depthZ,
        Color32 color,
        float tintMask = 1.0f,
        float metallic = 0.0f)
    {
        float hx = widthX * 0.5f;
        float hz = depthZ * 0.5f;
        float y0 = 0f;
        float y1 = MathF.Max(0.1f, heightY);
        var uv = new Vector2(tintMask, metallic);

        Vertex3D[] v =
        [
            // +Z
            new(new(-hx, y0,  hz),  Vector3.UnitZ, uv, color),
            new(new( hx, y0,  hz),  Vector3.UnitZ, uv, color),
            new(new( hx, y1,  hz),  Vector3.UnitZ, uv, color),
            new(new(-hx, y1,  hz),  Vector3.UnitZ, uv, color),
            // -Z
            new(new( hx, y0, -hz), -Vector3.UnitZ, uv, color),
            new(new(-hx, y0, -hz), -Vector3.UnitZ, uv, color),
            new(new(-hx, y1, -hz), -Vector3.UnitZ, uv, color),
            new(new( hx, y1, -hz), -Vector3.UnitZ, uv, color),
            // +Y (roof)
            new(new(-hx, y1,  hz),  Vector3.UnitY, new(tintMask * 0.35f, metallic), color),
            new(new( hx, y1,  hz),  Vector3.UnitY, new(tintMask * 0.35f, metallic), color),
            new(new( hx, y1, -hz),  Vector3.UnitY, new(tintMask * 0.35f, metallic), color),
            new(new(-hx, y1, -hz),  Vector3.UnitY, new(tintMask * 0.35f, metallic), color),
            // -Y
            new(new(-hx, y0, -hz), -Vector3.UnitY, uv, color),
            new(new( hx, y0, -hz), -Vector3.UnitY, uv, color),
            new(new( hx, y0,  hz), -Vector3.UnitY, uv, color),
            new(new(-hx, y0,  hz), -Vector3.UnitY, uv, color),
            // +X
            new(new( hx, y0,  hz),  Vector3.UnitX, uv, color),
            new(new( hx, y0, -hz),  Vector3.UnitX, uv, color),
            new(new( hx, y1, -hz),  Vector3.UnitX, uv, color),
            new(new( hx, y1,  hz),  Vector3.UnitX, uv, color),
            // -X
            new(new(-hx, y0, -hz), -Vector3.UnitX, uv, color),
            new(new(-hx, y0,  hz), -Vector3.UnitX, uv, color),
            new(new(-hx, y1,  hz), -Vector3.UnitX, uv, color),
            new(new(-hx, y1, -hz), -Vector3.UnitX, uv, color),
        ];

        uint[] idx = new uint[36];
        for (int f = 0; f < 6; f++)
        {
            uint b = (uint)(f * 4);
            int o = f * 6;
            idx[o + 0] = b + 0; idx[o + 1] = b + 1; idx[o + 2] = b + 2;
            idx[o + 3] = b + 2; idx[o + 4] = b + 3; idx[o + 5] = b + 0;
        }
        return new Mesh3D(v, idx);
    }

    /// <summary>
    /// Builds a subdivided Y-up ocean surface (128x128 inner grid for vertex Gerstner waves + outer horizon skirt to 10 km).
    /// Render with <c>flags = 2u</c> so <c>city_instanced.hlsl</c> applies animated waves and lagoon shading.
    /// </summary>
    public static Mesh3D CreateAnimatedOceanMesh(int gridCells = 112, float innerHalfExtent = 1650f, float outerHalfExtent = 10000f)
    {
        int side = gridCells + 1;
        var verts = new List<Vertex3D>(side * side + 16);
        var idx = new List<uint>(gridCells * gridCells * 6 + 48);
        var col = new Color32(28, 128, 168, 255);
        var uv = new Vector2(0f, 0.72f);

        float step = (innerHalfExtent * 2f) / gridCells;
        for (int gz = 0; gz < side; gz++)
        {
            float z = -innerHalfExtent + gz * step;
            for (int gx = 0; gx < side; gx++)
            {
                float x = -innerHalfExtent + gx * step;
                verts.Add(new Vertex3D(new Vector3(x, 0f, z), Vector3.UnitY, uv, col));
            }
        }
        for (int gz = 0; gz < gridCells; gz++)
        {
            for (int gx = 0; gx < gridCells; gx++)
            {
                uint a = (uint)(gz * side + gx);
                uint b = a + 1;
                uint c = a + (uint)side;
                uint d = c + 1;
                idx.Add(a); idx.Add(c); idx.Add(b);
                idx.Add(b); idx.Add(c); idx.Add(d);
            }
        }

        // Seamless horizon skirt rings outside the subdivided wave grid.
        float i0 = innerHalfExtent;
        float o0 = outerHalfExtent;
        AddFlatQuad(verts, idx, -o0, -o0,  o0, -i0, 0f, col, 0.72f);
        AddFlatQuad(verts, idx, -o0,  i0,  o0,  o0, 0f, col, 0.72f);
        AddFlatQuad(verts, idx, -o0, -i0, -i0,  i0, 0f, col, 0.72f);
        AddFlatQuad(verts, idx,  i0, -i0,  o0,  i0, 0f, col, 0.72f);

        return new Mesh3D(CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(idx));
    }

    /// <summary>
    /// Builds only the static landmass, seawalls, breakwaters, and roads (separated from the animated ocean mesh).
    /// </summary>
    public static Mesh3D CreateIslandAndRoadsMesh(CityData city)
    {
        ArgumentNullException.ThrowIfNull(city);
        var verts = new List<Vertex3D>(4096);
        var idx = new List<uint>(8192);

        if (city.Coastline.Count >= 3)
            AddPolygonExtruded(verts, idx, city.Coastline, -0.8f, city.Blueprint.SeawallElevationZ, new Color32(178, 174, 164, 255), metallic: 0.02f);

        foreach (PierBlock p in city.Piers)
        {
            var boxPts = new List<Point2F>(4)
            {
                new(p.CenterX - p.WidthX * 0.5f, p.CenterY - p.DepthY * 0.5f),
                new(p.CenterX + p.WidthX * 0.5f, p.CenterY - p.DepthY * 0.5f),
                new(p.CenterX + p.WidthX * 0.5f, p.CenterY + p.DepthY * 0.5f),
                new(p.CenterX - p.WidthX * 0.5f, p.CenterY + p.DepthY * 0.5f)
            };
            AddPolygonExtruded(verts, idx, boxPts, -0.8f, p.TopZ, new Color32(196, 194, 186, 255), metallic: 0.04f);
        }

        foreach (RoadSegment r in city.Roads)
        {
            float dx = r.EndX - r.StartX;
            float dy = r.EndY - r.StartY;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 0.25f) continue;
            float nx = (-dy / len) * (r.Width * 0.5f);
            float ny = (dx / len) * (r.Width * 0.5f);
            float y = r.Z + (MathF.Abs(dx) >= MathF.Abs(dy) ? 0.03f : 0.06f);

            Vector3 p0 = CityCoordinateFrame.ToGamePosition(new Vector3(r.StartX - nx, r.StartY - ny, 0f));
            Vector3 p1 = CityCoordinateFrame.ToGamePosition(new Vector3(r.EndX - nx, r.EndY - ny, 0f));
            Vector3 p2 = CityCoordinateFrame.ToGamePosition(new Vector3(r.EndX + nx, r.EndY + ny, 0f));
            Vector3 p3 = CityCoordinateFrame.ToGamePosition(new Vector3(r.StartX + nx, r.StartY + ny, 0f));
            p0.Y = p1.Y = p2.Y = p3.Y = y;

            uint b = (uint)verts.Count;
            var uv = new Vector2(0f, 0.05f);
            var roadCol = new Color32(48, 52, 58, 255);
            verts.Add(new(p0, Vector3.UnitY, uv, roadCol));
            verts.Add(new(p1, Vector3.UnitY, uv, roadCol));
            verts.Add(new(p2, Vector3.UnitY, uv, roadCol));
            verts.Add(new(p3, Vector3.UnitY, uv, roadCol));
            idx.Add(b + 0); idx.Add(b + 1); idx.Add(b + 2);
            idx.Add(b + 0); idx.Add(b + 2); idx.Add(b + 3);
        }

        return new Mesh3D(CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(idx));
    }

    /// <summary>
    /// Builds a single combined static Y-up mesh containing the horizon-wide ocean plane,
    /// coral lagoon ring, raised island seawall landmass, concrete breakwaters, and asphalt roads.
    /// </summary>
    public static Mesh3D CreateOceanAndIslandMesh(CityData city)
    {
        ArgumentNullException.ThrowIfNull(city);
        var verts = new List<Vertex3D>(4096);
        var idx = new List<uint>(8192);

        // 1. Deep sapphire Indian Ocean plane (16 km x 16 km at y = 0).
        AddFlatQuad(verts, idx, -8000f, -8000f, 8000f, 8000f, 0.0f, new Color32(16, 62, 118, 255), metallic: 0.72f);

        // 2. Turquoise coral lagoon shelf around the island (slightly above deep ocean at y = 0.02 m).
        if (city.ReefPolygon.Count >= 3)
            AddPolygonExtruded(verts, idx, city.ReefPolygon, -0.3f, 0.025f, new Color32(38, 178, 192, 255), metallic: 0.65f);

        // 3. Raised island land mass with seawall perimeter.
        if (city.Coastline.Count >= 3)
            AddPolygonExtruded(verts, idx, city.Coastline, -0.4f, city.Blueprint.SeawallElevationZ, new Color32(178, 174, 164, 255), metallic: 0.02f);

        // 4. Concrete breakwater piers & harbour quay.
        foreach (PierBlock p in city.Piers)
        {
            var boxPts = new List<Point2F>(4)
            {
                new(p.CenterX - p.WidthX * 0.5f, p.CenterY - p.DepthY * 0.5f),
                new(p.CenterX + p.WidthX * 0.5f, p.CenterY - p.DepthY * 0.5f),
                new(p.CenterX + p.WidthX * 0.5f, p.CenterY + p.DepthY * 0.5f),
                new(p.CenterX - p.WidthX * 0.5f, p.CenterY + p.DepthY * 0.5f)
            };
            AddPolygonExtruded(verts, idx, boxPts, -0.4f, p.TopZ, new Color32(196, 194, 186, 255), metallic: 0.04f);
        }

        // 5. Asphalt road ribbons lifted slightly above seawall to avoid z-fighting.
        foreach (RoadSegment r in city.Roads)
        {
            float dx = r.EndX - r.StartX;
            float dy = r.EndY - r.StartY;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            if (len < 0.25f) continue;
            float nx = (-dy / len) * (r.Width * 0.5f);
            float ny = (dx / len) * (r.Width * 0.5f);
            float y = r.Z + (MathF.Abs(dx) >= MathF.Abs(dy) ? 0.03f : 0.06f);

            Vector3 p0 = CityCoordinateFrame.ToGamePosition(new Vector3(r.StartX - nx, r.StartY - ny, 0f));
            Vector3 p1 = CityCoordinateFrame.ToGamePosition(new Vector3(r.EndX - nx, r.EndY - ny, 0f));
            Vector3 p2 = CityCoordinateFrame.ToGamePosition(new Vector3(r.EndX + nx, r.EndY + ny, 0f));
            Vector3 p3 = CityCoordinateFrame.ToGamePosition(new Vector3(r.StartX + nx, r.StartY + ny, 0f));
            p0.Y = p1.Y = p2.Y = p3.Y = y;

            uint b = (uint)verts.Count;
            var uv = new Vector2(0f, 0.05f);
            var roadCol = new Color32(48, 52, 58, 255);
            verts.Add(new(p0, Vector3.UnitY, uv, roadCol));
            verts.Add(new(p1, Vector3.UnitY, uv, roadCol));
            verts.Add(new(p2, Vector3.UnitY, uv, roadCol));
            verts.Add(new(p3, Vector3.UnitY, uv, roadCol));
            idx.Add(b + 0); idx.Add(b + 1); idx.Add(b + 2);
            idx.Add(b + 0); idx.Add(b + 2); idx.Add(b + 3);
        }

        return new Mesh3D(CollectionsMarshal.AsSpan(verts), CollectionsMarshal.AsSpan(idx));
    }

    private static void AddFlatQuad(List<Vertex3D> verts, List<uint> idx, float minX, float minZ, float maxX, float maxZ, float y, Color32 col, float metallic)
    {
        uint b = (uint)verts.Count;
        var uv = new Vector2(0f, metallic);
        verts.Add(new(new(minX, y, minZ), Vector3.UnitY, uv, col));
        verts.Add(new(new(maxX, y, minZ), Vector3.UnitY, uv, col));
        verts.Add(new(new(maxX, y, maxZ), Vector3.UnitY, uv, col));
        verts.Add(new(new(minX, y, maxZ), Vector3.UnitY, uv, col));
        idx.Add(b + 0); idx.Add(b + 2); idx.Add(b + 1);
        idx.Add(b + 0); idx.Add(b + 3); idx.Add(b + 2);
    }

    private static void AddPolygonExtruded(List<Vertex3D> verts, List<uint> idx, List<Point2F> polyZUp, float zBot, float zTop, Color32 col, float metallic)
    {
        int n = polyZUp.Count;
        if (n < 3) return;

        // Compute signed area to orient CCW.
        float area = 0f;
        for (int i = 0; i < n; i++)
        {
            Point2F a = polyZUp[i];
            Point2F b = polyZUp[(i + 1) % n];
            area += a.X * b.Y - b.X * a.Y;
        }
        bool ccw = area >= 0f;

        // Simple ear-clipping triangulation for concave harbour notch.
        var order = new List<int>(n);
        for (int i = 0; i < n; i++) order.Add(ccw ? i : (n - 1 - i));

        uint baseTop = (uint)verts.Count;
        var uv = new Vector2(0f, metallic);
        for (int i = 0; i < n; i++)
        {
            Vector3 gp = CityCoordinateFrame.ToGamePosition(new Vector3(polyZUp[i].X, polyZUp[i].Y, zTop));
            verts.Add(new(gp, Vector3.UnitY, uv, col));
        }

        int guard = 0;
        while (order.Count > 3 && guard < n * n + 16)
        {
            guard++;
            bool found = false;
            int m = order.Count;
            for (int i = 0; i < m; i++)
            {
                int i0 = order[(i - 1 + m) % m];
                int i1 = order[i];
                int i2 = order[(i + 1) % m];
                Point2F a = polyZUp[i0], b = polyZUp[i1], c = polyZUp[i2];
                if (Cross2(a, b, c) <= 1e-6f) continue;

                bool inside = false;
                for (int k = 0; k < m; k++)
                {
                    int ik = order[k];
                    if (ik == i0 || ik == i1 || ik == i2) continue;
                    if (PointInTri(polyZUp[ik], a, b, c)) { inside = true; break; }
                }
                if (!inside)
                {
                    idx.Add(baseTop + (uint)i0);
                    idx.Add(baseTop + (uint)i1);
                    idx.Add(baseTop + (uint)i2);
                    order.RemoveAt(i);
                    found = true;
                    break;
                }
            }
            if (!found) break;
        }
        if (order.Count == 3)
        {
            idx.Add(baseTop + (uint)order[0]);
            idx.Add(baseTop + (uint)order[1]);
            idx.Add(baseTop + (uint)order[2]);
        }

        // Side seawall quads.
        var wallCol = new Color32(
            (byte)Math.Max(0, col.R - 32),
            (byte)Math.Max(0, col.G - 32),
            (byte)Math.Max(0, col.B - 32),
            255);
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Point2F a = ccw ? polyZUp[i] : polyZUp[j];
            Point2F b = ccw ? polyZUp[j] : polyZUp[i];
            Vector3 ga0 = CityCoordinateFrame.ToGamePosition(new Vector3(a.X, a.Y, zBot));
            Vector3 gb0 = CityCoordinateFrame.ToGamePosition(new Vector3(b.X, b.Y, zBot));
            Vector3 gb1 = CityCoordinateFrame.ToGamePosition(new Vector3(b.X, b.Y, zTop));
            Vector3 ga1 = CityCoordinateFrame.ToGamePosition(new Vector3(a.X, a.Y, zTop));
            Vector3 norm = Vector3.Normalize(Vector3.Cross(gb0 - ga0, ga1 - ga0));
            if (!float.IsFinite(norm.X)) norm = Vector3.UnitX;

            uint wb = (uint)verts.Count;
            verts.Add(new(ga0, norm, uv, wallCol));
            verts.Add(new(gb0, norm, uv, wallCol));
            verts.Add(new(gb1, norm, uv, wallCol));
            verts.Add(new(ga1, norm, uv, wallCol));
            idx.Add(wb + 0); idx.Add(wb + 1); idx.Add(wb + 2);
            idx.Add(wb + 0); idx.Add(wb + 2); idx.Add(wb + 3);
        }
    }

    private static float Cross2(Point2F a, Point2F b, Point2F c)
        => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static bool PointInTri(Point2F p, Point2F a, Point2F b, Point2F c)
    {
        float c1 = Cross2(a, b, p);
        float c2 = Cross2(b, c, p);
        float c3 = Cross2(c, a, p);
        return !((c1 < 0f || c2 < 0f || c3 < 0f) && (c1 > 0f || c2 > 0f || c3 > 0f));
    }

    /// <summary>
    /// Creates a low-poly sphere mesh for camera-locked procedural sky dome rendering (<c>Flags &amp; 4u</c>).
    /// </summary>
    public static Mesh3D CreateSkyDomeMesh(int lonSegments = 24, int latSegments = 12, float radius = 10500f)
    {
        int lon = Math.Max(8, lonSegments);
        int lat = Math.Max(6, latSegments);
        var verts = new List<Vertex3D>((lon + 1) * (lat + 1));
        var idx = new List<uint>(lon * lat * 6);

        for (int y = 0; y <= lat; y++)
        {
            float v = y / (float)lat;
            float phi = (v - 0.5f) * MathF.PI;
            float cosLat = MathF.Cos(phi);
            float sinLat = MathF.Sin(phi);
            for (int x = 0; x <= lon; x++)
            {
                float u = x / (float)lon;
                float theta = u * MathF.Tau;
                var dir = new Vector3(cosLat * MathF.Sin(theta), sinLat, cosLat * MathF.Cos(theta));
                verts.Add(new Vertex3D(dir * radius, dir, Vector2.Zero, Color32.White));
            }
        }

        int stride = lon + 1;
        for (int y = 0; y < lat; y++)
        {
            for (int x = 0; x < lon; x++)
            {
                uint a = (uint)(y * stride + x);
                uint b = a + 1;
                uint c = (uint)((y + 1) * stride + x);
                uint d = c + 1;
                idx.Add(a); idx.Add(c); idx.Add(b);
                idx.Add(b); idx.Add(c); idx.Add(d);
            }
        }

        return new Mesh3D(verts.ToArray(), idx.ToArray());
    }
}
