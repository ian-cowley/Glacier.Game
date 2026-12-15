namespace Glacier.Game.Animation;

using System;
using System.Numerics;
using Glacier.Game.Physics;

public enum AnimationInterpolation : byte
{
    Step = 0,
    Linear = 1,
    CubicHermite = 2
}

public readonly record struct Keyframe<T>(float Time, T Value, T InTangent = default, T OutTangent = default)
    where T : unmanaged;

/// <summary>
/// Scalar float animation curve supporting step, linear, and cubic Hermite interpolation.
/// </summary>
public sealed class AnimationCurveFloat
{
    private readonly Keyframe<float>[] _keys;
    public AnimationInterpolation Interpolation { get; }
    public float Duration => _keys.Length > 0 ? _keys[^1].Time : 0f;

    public AnimationCurveFloat(Keyframe<float>[] keys, AnimationInterpolation interpolation = AnimationInterpolation.Linear)
    {
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        Array.Sort(_keys, static (a, b) => a.Time.CompareTo(b.Time));
        Interpolation = interpolation;
    }

    public float Evaluate(float time)
    {
        if (_keys.Length == 0) return 0f;
        if (_keys.Length == 1 || time <= _keys[0].Time) return _keys[0].Value;
        if (time >= _keys[^1].Time) return _keys[^1].Value;

        int hi = FindUpperIndex(_keys, time);
        int lo = hi - 1;
        ref readonly var k0 = ref _keys[lo];
        ref readonly var k1 = ref _keys[hi];

        float dt = k1.Time - k0.Time;
        if (dt <= 1e-6f || Interpolation == AnimationInterpolation.Step) return k0.Value;

        float t = (time - k0.Time) / dt;
        if (Interpolation == AnimationInterpolation.Linear)
            return k0.Value + (k1.Value - k0.Value) * t;

        float t2 = t * t;
        float t3 = t2 * t;
        float h00 = 2f * t3 - 3f * t2 + 1f;
        float h10 = t3 - 2f * t2 + t;
        float h01 = -2f * t3 + 3f * t2;
        float h11 = t3 - t2;
        return h00 * k0.Value + h10 * dt * k0.OutTangent + h01 * k1.Value + h11 * dt * k1.InTangent;
    }

    internal static int FindUpperIndex<T>(Keyframe<T>[] keys, float time) where T : unmanaged
    {
        int lo = 1;
        int hi = keys.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (keys[mid].Time <= time)
                lo = mid + 1;
            else
                hi = mid - 1;
        }
        return Math.Clamp(lo, 1, keys.Length - 1);
    }
}

/// <summary>
/// 3D vector keyframe curve (positions &amp; scales).
/// </summary>
public sealed class AnimationCurveVector3
{
    private readonly Keyframe<Vector3>[] _keys;
    public AnimationInterpolation Interpolation { get; }
    public float Duration => _keys.Length > 0 ? _keys[^1].Time : 0f;

    public AnimationCurveVector3(Keyframe<Vector3>[] keys, AnimationInterpolation interpolation = AnimationInterpolation.Linear)
    {
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        Array.Sort(_keys, static (a, b) => a.Time.CompareTo(b.Time));
        Interpolation = interpolation;
    }

    public Vector3 Evaluate(float time)
    {
        if (_keys.Length == 0) return Vector3.Zero;
        if (_keys.Length == 1 || time <= _keys[0].Time) return _keys[0].Value;
        if (time >= _keys[^1].Time) return _keys[^1].Value;

        int hi = AnimationCurveFloat.FindUpperIndex(_keys, time);
        ref readonly var k0 = ref _keys[hi - 1];
        ref readonly var k1 = ref _keys[hi];

        float dt = k1.Time - k0.Time;
        if (dt <= 1e-6f || Interpolation == AnimationInterpolation.Step) return k0.Value;

        float t = (time - k0.Time) / dt;
        if (Interpolation == AnimationInterpolation.Linear)
            return Vector3.Lerp(k0.Value, k1.Value, t);

        float t2 = t * t;
        float t3 = t2 * t;
        float h00 = 2f * t3 - 3f * t2 + 1f;
        float h10 = t3 - 2f * t2 + t;
        float h01 = -2f * t3 + 3f * t2;
        float h11 = t3 - t2;
        return h00 * k0.Value + h10 * dt * k0.OutTangent + h01 * k1.Value + h11 * dt * k1.InTangent;
    }
}

/// <summary>
/// Quaternion rotation keyframe curve using shortest-arc Slerp.
/// </summary>
public sealed class AnimationCurveQuaternion
{
    private readonly Keyframe<Quaternion>[] _keys;
    public AnimationInterpolation Interpolation { get; }
    public float Duration => _keys.Length > 0 ? _keys[^1].Time : 0f;

    public AnimationCurveQuaternion(Keyframe<Quaternion>[] keys, AnimationInterpolation interpolation = AnimationInterpolation.Linear)
    {
        _keys = keys ?? throw new ArgumentNullException(nameof(keys));
        Array.Sort(_keys, static (a, b) => a.Time.CompareTo(b.Time));
        Interpolation = interpolation;
    }

    public Quaternion Evaluate(float time)
    {
        if (_keys.Length == 0) return Quaternion.Identity;
        if (_keys.Length == 1 || time <= _keys[0].Time) return Quaternion.Normalize(_keys[0].Value);
        if (time >= _keys[^1].Time) return Quaternion.Normalize(_keys[^1].Value);

        int hi = AnimationCurveFloat.FindUpperIndex(_keys, time);
        ref readonly var k0 = ref _keys[hi - 1];
        ref readonly var k1 = ref _keys[hi];

        float dt = k1.Time - k0.Time;
        if (dt <= 1e-6f || Interpolation == AnimationInterpolation.Step)
            return Quaternion.Normalize(k0.Value);

        float t = (time - k0.Time) / dt;
        return Quaternion.Slerp(Quaternion.Normalize(k0.Value), Quaternion.Normalize(k1.Value), t);
    }
}

/// <summary>
/// Per-bone TRS keyframe curves for skeletal pose evaluation.
/// </summary>
public sealed class BoneTransformTrack
{
    public int BoneIndex { get; }
    public AnimationCurveVector3? Translation { get; }
    public AnimationCurveQuaternion? Rotation { get; }
    public AnimationCurveVector3? Scale { get; }

    public BoneTransformTrack(
        int boneIndex,
        AnimationCurveVector3? translation = null,
        AnimationCurveQuaternion? rotation = null,
        AnimationCurveVector3? scale = null)
    {
        BoneIndex = boneIndex;
        Translation = translation;
        Rotation = rotation;
        Scale = scale;
    }
}

/// <summary>
/// Skeletal keyframe animation clip targeting bones in a <see cref="Skeleton3D"/> or <see cref="Skeleton2D"/>.
/// </summary>
public sealed class SkeletalAnimationClip
{
    public string Name { get; }
    public float Duration { get; }
    public bool Loop { get; }
    public BoneTransformTrack[] Tracks { get; }

    public SkeletalAnimationClip(string name, float duration, BoneTransformTrack[] tracks, bool loop = true)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Duration = Math.Max(0f, duration);
        Tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));
        Loop = loop;
    }

    public float WrapTime(float timeSec)
    {
        if (Duration <= 0f) return 0f;
        if (timeSec < 0f) timeSec = 0f;
        return Loop ? (timeSec % Duration) : Math.Min(timeSec, Duration);
    }
}

/// <summary>
/// 3D bone hierarchy and zero-allocation pose/skinning matrix evaluator.
/// Parent indices must be topologically ordered (`parentIndex &lt; boneIndex`, `-1` for roots).
/// </summary>
public sealed class Skeleton3D
{
    public int BoneCount { get; }
    public int[] ParentIndices { get; }
    public Transform3D[] BindLocalPoses { get; }
    public Matrix4x4[] InverseBindMatrices { get; }

    public Skeleton3D(int[] parentIndices, Transform3D[] bindLocalPoses, Matrix4x4[]? inverseBindMatrices = null)
    {
        ArgumentNullException.ThrowIfNull(parentIndices);
        ArgumentNullException.ThrowIfNull(bindLocalPoses);
        if (parentIndices.Length != bindLocalPoses.Length)
            throw new ArgumentException("ParentIndices and BindLocalPoses lengths must match.");

        BoneCount = parentIndices.Length;
        ParentIndices = (int[])parentIndices.Clone();
        BindLocalPoses = (Transform3D[])bindLocalPoses.Clone();

        if (inverseBindMatrices != null)
        {
            if (inverseBindMatrices.Length != BoneCount)
                throw new ArgumentException("InverseBindMatrices length must match BoneCount.");
            InverseBindMatrices = (Matrix4x4[])inverseBindMatrices.Clone();
        }
        else
        {
            InverseBindMatrices = new Matrix4x4[BoneCount];
            Span<Matrix4x4> world = stackalloc Matrix4x4[BoneCount <= 256 ? BoneCount : 0];
            Matrix4x4[]? heapWorld = BoneCount > 256 ? new Matrix4x4[BoneCount] : null;
            Span<Matrix4x4> worldSpan = heapWorld != null ? heapWorld : world;

            for (int i = 0; i < BoneCount; i++)
            {
                Matrix4x4 local = BindLocalPoses[i].ToMatrix();
                int p = ParentIndices[i];
                worldSpan[i] = p >= 0 ? local * worldSpan[p] : local;
                if (!Matrix4x4.Invert(worldSpan[i], out InverseBindMatrices[i]))
                    InverseBindMatrices[i] = Matrix4x4.Identity;
            }
        }
    }

    /// <summary>
    /// Evaluates local bone transforms, world bone matrices, and GPU-ready skinning matrices into caller-owned spans (zero allocations).
    /// </summary>
    public void EvaluatePose(
        SkeletalAnimationClip clip,
        float timeSec,
        Span<Transform3D> outLocalPoses,
        Span<Matrix4x4> outWorldMatrices,
        Span<Matrix4x4> outSkinningMatrices)
    {
        if (outLocalPoses.Length < BoneCount || outWorldMatrices.Length < BoneCount || outSkinningMatrices.Length < BoneCount)
            throw new ArgumentException("Output pose spans are smaller than BoneCount.");

        BindLocalPoses.CopyTo(outLocalPoses);
        float t = clip.WrapTime(timeSec);

        var tracks = clip.Tracks;
        for (int i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            int b = track.BoneIndex;
            if ((uint)b >= (uint)BoneCount) continue;

            if (track.Translation != null) outLocalPoses[b].Position = track.Translation.Evaluate(t);
            if (track.Rotation != null) outLocalPoses[b].Rotation = track.Rotation.Evaluate(t);
            if (track.Scale != null) outLocalPoses[b].Scale = track.Scale.Evaluate(t);
        }

        for (int i = 0; i < BoneCount; i++)
        {
            Matrix4x4 local = outLocalPoses[i].ToMatrix();
            int p = ParentIndices[i];
            Matrix4x4 world = p >= 0 ? local * outWorldMatrices[p] : local;
            outWorldMatrices[i] = world;
            outSkinningMatrices[i] = InverseBindMatrices[i] * world;
        }
    }
}

/// <summary>
/// 2D skeletal bone hierarchy for cutout / rigged 2D sprites.
/// </summary>
public sealed class Skeleton2D
{
    public readonly record struct BonePose2D(Vector2 Position, float AngleRadians, Vector2 Scale);

    public int BoneCount { get; }
    public int[] ParentIndices { get; }
    public BonePose2D[] BindPoses { get; }

    public Skeleton2D(int[] parentIndices, BonePose2D[] bindPoses)
    {
        ArgumentNullException.ThrowIfNull(parentIndices);
        ArgumentNullException.ThrowIfNull(bindPoses);
        if (parentIndices.Length != bindPoses.Length)
            throw new ArgumentException("ParentIndices and BindPoses lengths must match.");

        BoneCount = parentIndices.Length;
        ParentIndices = (int[])parentIndices.Clone();
        BindPoses = (BonePose2D[])bindPoses.Clone();
    }

    public void EvaluateWorldMatrices(ReadOnlySpan<BonePose2D> localPoses, Span<Matrix3x2> outWorldMatrices)
    {
        if (localPoses.Length < BoneCount || outWorldMatrices.Length < BoneCount)
            throw new ArgumentException("Spans smaller than BoneCount.");

        for (int i = 0; i < BoneCount; i++)
        {
            ref readonly var bp = ref localPoses[i];
            Matrix3x2 local =
                Matrix3x2.CreateScale(bp.Scale) *
                Matrix3x2.CreateRotation(bp.AngleRadians) *
                Matrix3x2.CreateTranslation(bp.Position);
            int p = ParentIndices[i];
            outWorldMatrices[i] = p >= 0 ? local * outWorldMatrices[p] : local;
        }
    }
}
