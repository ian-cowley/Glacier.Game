namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Glacier.Game.Physics;

/// <summary>
/// 2D point in canonical right-handed Z-up meters (XY horizontal plane).
/// </summary>
public readonly record struct Point2F(float X, float Y);

/// <summary>
/// Canonical building footprint record in right-handed Z-up meters.
/// </summary>
public readonly record struct BuildingRecord(
    int Id,
    float CenterX,
    float CenterY,
    float Z0,
    float WidthX,
    float DepthY,
    float HeightZ,
    float YawRadians,
    byte ArchetypeId,
    uint Seed,
    uint PackedRgba);

/// <summary>
/// Full-precision instanced world object record in right-handed Z-up meters.
/// </summary>
public readonly record struct InstanceRecord(
    float X,
    float Y,
    float Z,
    float YawRadians,
    float PitchRadians,
    float ScaleX,
    float ScaleY,
    float ScaleZ,
    byte ArchetypeId,
    byte LodFlags,
    uint PackedRgba,
    float Roughness);

/// <summary>
/// Road or promenade segment in canonical right-handed Z-up meters.
/// </summary>
public readonly record struct RoadSegment(
    int Id,
    float StartX,
    float StartY,
    float EndX,
    float EndY,
    float Width,
    float Z,
    byte Kind);

/// <summary>
/// Rectangular concrete pier / breakwater structure in canonical Z-up meters.
/// </summary>
public readonly record struct PierBlock(
    string Name,
    float CenterX,
    float CenterY,
    float WidthX,
    float DepthY,
    float TopZ);

/// <summary>
/// Exact 12-byte quantized instance record matching the Pillar 19 .glaciercity budget.
/// Layout: u16 QX, QY, QZ, QRot, u8 QScale, ArchId, u16 ColorLod.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public readonly record struct QuantizedInstance12(
    ushort QX,
    ushort QY,
    ushort QZ,
    ushort QRot,
    byte QScale,
    byte ArchId,
    ushort ColorLod)
{
    public static QuantizedInstance12 Quantize(in InstanceRecord src, CityBounds bounds)
    {
        ushort qx = QuantizeU16(src.X, bounds.MinX, bounds.MaxX);
        ushort qy = QuantizeU16(src.Y, bounds.MinY, bounds.MaxY);
        ushort qz = QuantizeU16(src.Z, bounds.MinZ, bounds.MaxZ);

        float twoPi = MathF.PI * 2f;
        float yawNorm = src.YawRadians % twoPi;
        if (yawNorm < 0f) yawNorm += twoPi;
        byte qYaw = (byte)Math.Clamp((int)MathF.Round((yawNorm / twoPi) * 255f), 0, 255);

        float pitchClamped = Math.Clamp((src.PitchRadians + 0.5f * MathF.PI) / MathF.PI, 0f, 1f);
        byte qPitch = (byte)Math.Clamp((int)MathF.Round(pitchClamped * 255f), 0, 255);
        ushort qRot = (ushort)(qYaw | (qPitch << 8));

        float avgScale = (src.ScaleX + src.ScaleY + src.ScaleZ) / 3f;
        float scaleNorm = Math.Clamp((avgScale - bounds.MinScale) / Math.Max(1e-5f, bounds.MaxScale - bounds.MinScale), 0f, 1f);
        byte qScale = (byte)Math.Clamp((int)MathF.Round(scaleNorm * 255f), 0, 255);

        // RGB565-style color packing in low 14 bits (5-5-4) + 2-bit LOD flags in top bits.
        uint r5 = ((src.PackedRgba >> 0) & 0xFF) >> 3;
        uint g5 = ((src.PackedRgba >> 8) & 0xFF) >> 3;
        uint b4 = ((src.PackedRgba >> 16) & 0xFF) >> 4;
        uint lod2 = (uint)(src.LodFlags & 0x03);
        ushort colorLod = (ushort)(r5 | (g5 << 5) | (b4 << 10) | (lod2 << 14));

        return new QuantizedInstance12(qx, qy, qz, qRot, qScale, src.ArchetypeId, colorLod);
    }

    public InstanceRecord Dequantize(CityBounds bounds, float defaultRoughness = 0.65f)
    {
        float x = DequantizeU16(QX, bounds.MinX, bounds.MaxX);
        float y = DequantizeU16(QY, bounds.MinY, bounds.MaxY);
        float z = DequantizeU16(QZ, bounds.MinZ, bounds.MaxZ);

        float yaw = ((QRot & 0xFF) / 255f) * (MathF.PI * 2f);
        float pitch = ((((QRot >> 8) & 0xFF) / 255f) * MathF.PI) - 0.5f * MathF.PI;
        float scale = bounds.MinScale + (QScale / 255f) * (bounds.MaxScale - bounds.MinScale);

        byte r = (byte)(((ColorLod >> 0) & 0x1F) * 255 / 31);
        byte g = (byte)(((ColorLod >> 5) & 0x1F) * 255 / 31);
        byte b = (byte)(((ColorLod >> 10) & 0x0F) * 255 / 15);
        byte lod = (byte)((ColorLod >> 14) & 0x03);
        uint rgba = (uint)(r | (g << 8) | (b << 16) | (255u << 24));

        return new InstanceRecord(x, y, z, yaw, pitch, scale, scale, scale, ArchId, lod, rgba, defaultRoughness);
    }

    private static ushort QuantizeU16(float value, float min, float max)
    {
        float t = Math.Clamp((value - min) / Math.Max(1e-5f, max - min), 0f, 1f);
        return (ushort)Math.Clamp((int)MathF.Round(t * 65535f), 0, 65535);
    }

    private static float DequantizeU16(ushort q, float min, float max)
        => min + (q / 65535f) * (max - min);
}

/// <summary>
/// Complete generated city dataset in canonical right-handed Z-up meters.
/// </summary>
public sealed class CityData
{
    public CityBlueprint Blueprint { get; set; } = new();
    public List<MaterialRecipe> Materials { get; set; } = [];
    public List<Point2F> Coastline { get; set; } = [];
    public List<Point2F> ReefPolygon { get; set; } = [];
    public List<Point2F> HarbourBasin { get; set; } = [];
    public List<PierBlock> Piers { get; set; } = [];
    public List<RoadSegment> Roads { get; set; } = [];
    public List<BuildingRecord> Buildings { get; set; } = [];
    public List<InstanceRecord> Instances { get; set; } = [];
}

/// <summary>
/// Single source of truth for the canonical Z-up (Sculta / Baku) to Y-up (Glacier.Game) swizzle:
/// (x, y, z)_Zup -> (x, z, -y)_Yup.
/// </summary>
public static class CityCoordinateFrame
{
    public static Vector3 ToGamePosition(Vector3 zUp) => new(zUp.X, zUp.Z, -zUp.Y);

    public static Vector3 ToGameNormal(Vector3 zUpNormal) => new(zUpNormal.X, zUpNormal.Z, -zUpNormal.Y);

    public static Vector3 ToGameScale(Vector3 zUpScale) => new(zUpScale.X, zUpScale.Z, zUpScale.Y);

    public static Quaternion ToGameRotation(float yawRadiansZUp)
        => Quaternion.CreateFromAxisAngle(Vector3.UnitY, yawRadiansZUp);

    public static Transform3D ToGameTransform(in InstanceRecord inst)
        => new(
            ToGamePosition(new Vector3(inst.X, inst.Y, inst.Z)),
            ToGameRotation(inst.YawRadians),
            ToGameScale(new Vector3(inst.ScaleX, inst.ScaleY, inst.ScaleZ)));

    public static uint PackRgba(ColorRgb c, byte alpha = 255)
    {
        byte r = (byte)Math.Clamp((int)MathF.Round(c.R * 255f), 0, 255);
        byte g = (byte)Math.Clamp((int)MathF.Round(c.G * 255f), 0, 255);
        byte b = (byte)Math.Clamp((int)MathF.Round(c.B * 255f), 0, 255);
        return (uint)(r | (g << 8) | (b << 16) | (alpha << 24));
    }

    public static ColorRgb UnpackRgb(uint packedRgba)
        => new(
            ((packedRgba >> 0) & 0xFF) / 255f,
            ((packedRgba >> 8) & 0xFF) / 255f,
            ((packedRgba >> 16) & 0xFF) / 255f);
}
