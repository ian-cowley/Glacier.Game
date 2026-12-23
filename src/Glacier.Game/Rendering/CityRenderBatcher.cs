namespace Glacier.Game.Rendering;

using System;
using System.Numerics;
using Glacier.Game.WorldGen;

/// <summary>
/// Frustum-culling and 3-tier LOD bucketizer packing up to 64 archetypes x 3 LODs (&lt;= 192 draw calls)
/// into a contiguous zero-allocation <see cref="MeshInstance3D"/> staging buffer.
/// </summary>
public sealed class CityRenderBatcher
{
    public const int MaxArchetypes = 64;
    public const int LodCount = 3;
    public const int MaxBuckets = MaxArchetypes * LodCount; // 192

    private readonly MeshLodSet[] _lods;
    private readonly float[] _boundRadii;
    private readonly bool[] _isTinyClutter;
    private readonly bool[] _isFoliage;
    private readonly bool[] _isVehicle;
    private readonly int[] _bucketCounts = new int[MaxBuckets];
    private readonly int[] _bucketStarts = new int[MaxBuckets];
    private readonly int[] _bucketWrite = new int[MaxBuckets];
    private readonly DrawBucket[] _drawBuckets = new DrawBucket[MaxBuckets];
    private readonly Vector4[] _frustumPlanes = new Vector4[6];

    private MeshInstance3D[] _packedOutput;
    private int _activeBucketCount;

    public float Lod1Distance { get; set; } = 450f;
    public float Lod2Distance { get; set; } = 900f;
    public float FoliageCullDistance { get; set; } = 550f;
    public float VehicleCullDistance { get; set; } = 520f;
    public float TinyClutterCullDistance { get; set; } = 220f;
    public float FarCullDistance { get; set; } = 2400f;

    public int TotalVisibleInstances { get; private set; }
    public int TotalDrawCalls => _activeBucketCount;

    public ReadOnlySpan<MeshInstance3D> PackedInstances => _packedOutput.AsSpan(0, TotalVisibleInstances);
    public ReadOnlySpan<DrawBucket> ActiveBuckets => _drawBuckets.AsSpan(0, _activeBucketCount);

    public CityRenderBatcher(MeshLodSet[] archetypeLods, CityBlueprint blueprint, int maxCapacity = 200_000)
    {
        ArgumentNullException.ThrowIfNull(archetypeLods);
        ArgumentNullException.ThrowIfNull(blueprint);

        _lods = new MeshLodSet[MaxArchetypes];
        _boundRadii = new float[MaxArchetypes];
        _isTinyClutter = new bool[MaxArchetypes];
        _isFoliage = new bool[MaxArchetypes];
        _isVehicle = new bool[MaxArchetypes];

        for (int i = 0; i < Math.Min(MaxArchetypes, archetypeLods.Length); i++)
        {
            _lods[i] = archetypeLods[i];
            if (i < blueprint.Archetypes.Count)
            {
                var a = blueprint.Archetypes[i];
                float maxDim = MathF.Max(a.BaseWidthX, MathF.Max(a.BaseDepthY, a.BaseHeightZ));
                _boundRadii[i] = maxDim * 0.72f + 1.0f;
                _isTinyClutter[i] = (a.Category == "prop") && maxDim < 7.0f;
                _isFoliage[i] = a.Category == "foliage";
                _isVehicle[i] = a.Category == "vehicle";
            }
            else
            {
                _boundRadii[i] = 10f;
            }
        }

        _packedOutput = new MeshInstance3D[Math.Max(1024, maxCapacity)];
    }

    /// <summary>
    /// Frustum-culls, assigns LOD tiers, and packs static + dynamic instances into &lt;= 192 contiguous draw buckets.
    /// </summary>
    public void BuildFrameBuckets(
        in Camera3D camera,
        ReadOnlySpan<MeshInstance3D> staticInstances,
        ReadOnlySpan<byte> staticArchIds,
        ReadOnlySpan<MeshInstance3D> dynamicInstances,
        ReadOnlySpan<byte> dynamicArchIds)
    {
        int totalInput = staticInstances.Length + dynamicInstances.Length;
        if (_packedOutput.Length < totalInput)
            Array.Resize(ref _packedOutput, Math.Max(_packedOutput.Length * 2, totalInput));

        ExtractFrustumPlanes(camera.GetViewProjectionMatrix(), _frustumPlanes);
        Vector3 camPos = camera.Position;
        float farSq = FarCullDistance * FarCullDistance;
        float foliageSq = FoliageCullDistance * FoliageCullDistance;
        float vehicleSq = VehicleCullDistance * VehicleCullDistance;
        float tinySq = TinyClutterCullDistance * TinyClutterCullDistance;
        float lod1Sq = Lod1Distance * Lod1Distance;
        float lod2Sq = Lod2Distance * Lod2Distance;

        Array.Clear(_bucketCounts, 0, MaxBuckets);

        // Pass 1: count visible instances per (arch, lod) bucket.
        CountPass(staticInstances, staticArchIds, camPos, farSq, foliageSq, vehicleSq, tinySq, lod1Sq, lod2Sq);
        CountPass(dynamicInstances, dynamicArchIds, camPos, farSq, foliageSq, vehicleSq, tinySq, lod1Sq, lod2Sq);

        // Prefix sum to compute contiguous bucket starts.
        int cursor = 0;
        _activeBucketCount = 0;
        for (int b = 0; b < MaxBuckets; b++)
        {
            int count = _bucketCounts[b];
            _bucketStarts[b] = cursor;
            _bucketWrite[b] = cursor;
            if (count > 0)
            {
                byte arch = (byte)(b / LodCount);
                byte lod = (byte)(b % LodCount);
                _drawBuckets[_activeBucketCount++] = new DrawBucket(_lods[arch].GetMeshId(lod), (uint)cursor, (uint)count, arch, lod);
                cursor += count;
            }
        }
        TotalVisibleInstances = cursor;

        // Pass 2: scatter visible instances into contiguous buckets.
        ScatterPass(staticInstances, staticArchIds, camPos, farSq, foliageSq, vehicleSq, tinySq, lod1Sq, lod2Sq);
        ScatterPass(dynamicInstances, dynamicArchIds, camPos, farSq, foliageSq, vehicleSq, tinySq, lod1Sq, lod2Sq);
    }

    private void CountPass(
        ReadOnlySpan<MeshInstance3D> instances,
        ReadOnlySpan<byte> archIds,
        Vector3 camPos,
        float farSq,
        float foliageSq,
        float vehicleSq,
        float tinySq,
        float lod1Sq,
        float lod2Sq)
    {
        int n = Math.Min(instances.Length, archIds.Length);
        for (int i = 0; i < n; i++)
        {
            byte arch = archIds[i];
            if (arch >= MaxArchetypes) continue;
            ref readonly MeshInstance3D inst = ref instances[i];
            float distSq = Vector3.DistanceSquared(inst.Position, camPos);
            if (distSq > farSq) continue;
            if (_isFoliage[arch] && distSq > foliageSq) continue;
            if (_isVehicle[arch] && distSq > vehicleSq) continue;
            if (_isTinyClutter[arch] && distSq > tinySq) continue;
            if (!IsSphereInFrustum(inst.Position, _boundRadii[arch])) continue;

            int lod = distSq < lod1Sq ? 0 : (distSq < lod2Sq ? 1 : 2);
            _bucketCounts[arch * LodCount + lod]++;
        }
    }

    private void ScatterPass(
        ReadOnlySpan<MeshInstance3D> instances,
        ReadOnlySpan<byte> archIds,
        Vector3 camPos,
        float farSq,
        float foliageSq,
        float vehicleSq,
        float tinySq,
        float lod1Sq,
        float lod2Sq)
    {
        int n = Math.Min(instances.Length, archIds.Length);
        for (int i = 0; i < n; i++)
        {
            byte arch = archIds[i];
            if (arch >= MaxArchetypes) continue;
            ref readonly MeshInstance3D inst = ref instances[i];
            float distSq = Vector3.DistanceSquared(inst.Position, camPos);
            if (distSq > farSq) continue;
            if (_isFoliage[arch] && distSq > foliageSq) continue;
            if (_isVehicle[arch] && distSq > vehicleSq) continue;
            if (_isTinyClutter[arch] && distSq > tinySq) continue;
            if (!IsSphereInFrustum(inst.Position, _boundRadii[arch])) continue;

            int lod = distSq < lod1Sq ? 0 : (distSq < lod2Sq ? 1 : 2);
            int dst = _bucketWrite[arch * LodCount + lod]++;
            _packedOutput[dst] = inst;
        }
    }

    private bool IsSphereInFrustum(Vector3 center, float radius)
    {
        for (int p = 0; p < 6; p++)
        {
            Vector4 pl = _frustumPlanes[p];
            if (pl.X * center.X + pl.Y * center.Y + pl.Z * center.Z + pl.W < -radius)
                return false;
        }
        return true;
    }

    private static void ExtractFrustumPlanes(Matrix4x4 m, Vector4[] planes)
    {
        // Row-vector convention used by System.Numerics.Matrix4x4.
        planes[0] = NormalizePlane(new Vector4(m.M14 + m.M11, m.M24 + m.M21, m.M34 + m.M31, m.M44 + m.M41)); // Left
        planes[1] = NormalizePlane(new Vector4(m.M14 - m.M11, m.M24 - m.M21, m.M34 - m.M31, m.M44 - m.M41)); // Right
        planes[2] = NormalizePlane(new Vector4(m.M14 + m.M12, m.M24 + m.M22, m.M34 + m.M32, m.M44 + m.M42)); // Bottom
        planes[3] = NormalizePlane(new Vector4(m.M14 - m.M12, m.M24 - m.M22, m.M34 - m.M32, m.M44 - m.M42)); // Top
        planes[4] = NormalizePlane(new Vector4(m.M13,         m.M23,         m.M33,         m.M43));         // Near
        planes[5] = NormalizePlane(new Vector4(m.M14 - m.M13, m.M24 - m.M23, m.M34 - m.M33, m.M44 - m.M43)); // Far
    }

    private static Vector4 NormalizePlane(Vector4 p)
    {
        float len = MathF.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
        return len > 1e-6f ? p / len : p;
    }
}
