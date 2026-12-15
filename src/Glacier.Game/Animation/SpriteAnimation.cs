namespace Glacier.Game.Animation;

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glacier.Game.Ecs;
using Glacier.Game.Rendering;

/// <summary>
/// Normalized UV rectangle inside a sprite sheet texture.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct SpriteUvRect(float U0, float V0, float U1, float V1);

/// <summary>
/// Sprite sheet atlas mapping discrete frame indices to UV rectangles.
/// </summary>
public sealed class SpriteSheetAtlas
{
    private readonly SpriteUvRect[] _frames;

    public int TextureId { get; }
    public int Columns { get; }
    public int Rows { get; }
    public int FrameCount => _frames.Length;

    public SpriteSheetAtlas(int textureId, int columns, int rows)
    {
        if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns));
        if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));

        TextureId = textureId;
        Columns = columns;
        Rows = rows;
        _frames = new SpriteUvRect[columns * rows];

        float cellW = 1.0f / columns;
        float cellH = 1.0f / rows;
        int idx = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                _frames[idx++] = new SpriteUvRect(c * cellW, r * cellH, (c + 1) * cellW, (r + 1) * cellH);
            }
        }
    }

    public SpriteSheetAtlas(int textureId, SpriteUvRect[] customFrames)
    {
        TextureId = textureId;
        Columns = customFrames.Length;
        Rows = 1;
        _frames = (SpriteUvRect[])customFrames.Clone();
    }

    public SpriteUvRect GetFrame(int frameIndex)
    {
        if (_frames.Length == 0) return new SpriteUvRect(0f, 0f, 1f, 1f);
        int clamped = Math.Clamp(frameIndex, 0, _frames.Length - 1);
        return _frames[clamped];
    }
}

/// <summary>
/// Immutable frame-based 2D sprite animation clip.
/// </summary>
public sealed class SpriteAnimationClip
{
    public string Name { get; }
    public SpriteSheetAtlas Atlas { get; }
    public int[] FrameIndices { get; }
    public float FrameDurationSeconds { get; }
    public bool Loop { get; }
    public float TotalDuration => FrameIndices.Length * FrameDurationSeconds;

    public SpriteAnimationClip(
        string name,
        SpriteSheetAtlas atlas,
        int[] frameIndices,
        float frameDurationSeconds = 0.1f,
        bool loop = true)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        Atlas = atlas ?? throw new ArgumentNullException(nameof(atlas));
        if (frameIndices == null || frameIndices.Length == 0)
            throw new ArgumentException("FrameIndices must be non-empty.", nameof(frameIndices));
        if (frameDurationSeconds <= 0f)
            throw new ArgumentOutOfRangeException(nameof(frameDurationSeconds));

        FrameIndices = (int[])frameIndices.Clone();
        FrameDurationSeconds = frameDurationSeconds;
        Loop = loop;
    }

    public SpriteUvRect Sample(float elapsedSeconds, out int atlasFrameIndex, out bool finished)
    {
        float total = TotalDuration;
        if (elapsedSeconds < 0f) elapsedSeconds = 0f;

        if (!Loop && elapsedSeconds >= total)
        {
            finished = true;
            atlasFrameIndex = FrameIndices[^1];
            return Atlas.GetFrame(atlasFrameIndex);
        }

        finished = false;
        float wrapped = Loop && total > 0f ? elapsedSeconds % total : Math.Min(elapsedSeconds, total - 1e-6f);
        int step = Math.Clamp((int)(wrapped / FrameDurationSeconds), 0, FrameIndices.Length - 1);
        atlasFrameIndex = FrameIndices[step];
        return Atlas.GetFrame(atlasFrameIndex);
    }
}

/// <summary>
/// Registry storing named <see cref="SpriteAnimationClip"/> instances by compact integer ClipId.
/// </summary>
public sealed class SpriteAnimationLibrary
{
    private readonly List<SpriteAnimationClip> _clips = new();
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);

    public int Register(SpriteAnimationClip clip)
    {
        ArgumentNullException.ThrowIfNull(clip);
        int id = _clips.Count;
        _clips.Add(clip);
        _byName[clip.Name] = id;
        return id;
    }

    public SpriteAnimationClip? Get(int clipId) =>
        (uint)clipId < (uint)_clips.Count ? _clips[clipId] : null;

    public bool TryGetClipId(string name, out int clipId) => _byName.TryGetValue(name, out clipId);
}

/// <summary>
/// Unmanaged renderable 2D sprite component with atlas UVs, flip flags, tint, and layer depth.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SpriteComponent : IEquatable<SpriteComponent>
{
    public int TextureId;
    public float Width;
    public float Height;
    public float U0;
    public float V0;
    public float U1;
    public float V1;
    public Color32 Tint;
    public float LayerDepth;
    public byte FlipX;
    public byte FlipY;
    public ushort Reserved;

    public SpriteComponent(
        int textureId,
        float width,
        float height,
        Color32? tint = null,
        float u0 = 0f, float v0 = 0f, float u1 = 1f, float v1 = 1f,
        float layerDepth = 0f,
        bool flipX = false,
        bool flipY = false)
    {
        TextureId = textureId;
        Width = width;
        Height = height;
        U0 = u0;
        V0 = v0;
        U1 = u1;
        V1 = v1;
        Tint = tint ?? Color32.White;
        LayerDepth = layerDepth;
        FlipX = flipX ? (byte)1 : (byte)0;
        FlipY = flipY ? (byte)1 : (byte)0;
        Reserved = 0;
    }

    public bool Equals(SpriteComponent other) =>
        TextureId == other.TextureId && Width.Equals(other.Width) && Height.Equals(other.Height) &&
        U0.Equals(other.U0) && V0.Equals(other.V0) && U1.Equals(other.U1) && V1.Equals(other.V1) &&
        Tint.Equals(other.Tint) && LayerDepth.Equals(other.LayerDepth) &&
        FlipX == other.FlipX && FlipY == other.FlipY;
}

/// <summary>
/// Unmanaged ECS animation playback state driving <see cref="SpriteComponent"/> UVs.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct SpriteAnimator : IEquatable<SpriteAnimator>
{
    public int ClipId;
    public float ElapsedTime;
    public float Speed;
    public int CurrentAtlasFrame;
    public byte Playing;
    public byte Finished;
    public ushort Reserved;

    public SpriteAnimator(int clipId, float speed = 1.0f, bool playing = true)
    {
        ClipId = clipId;
        ElapsedTime = 0f;
        Speed = speed;
        CurrentAtlasFrame = 0;
        Playing = playing ? (byte)1 : (byte)0;
        Finished = 0;
        Reserved = 0;
    }

    public void Play(int clipId, bool resetTime = true)
    {
        ClipId = clipId;
        if (resetTime) ElapsedTime = 0f;
        Playing = 1;
        Finished = 0;
    }

    public bool Equals(SpriteAnimator other) =>
        ClipId == other.ClipId && ElapsedTime.Equals(other.ElapsedTime) &&
        Speed.Equals(other.Speed) && CurrentAtlasFrame == other.CurrentAtlasFrame &&
        Playing == other.Playing && Finished == other.Finished;
}

/// <summary>
/// Advances <see cref="SpriteAnimator"/> timelines and updates target <see cref="SpriteComponent"/> UVs and TextureIds.
/// </summary>
public sealed class SpriteAnimatorSystem : IScheduledSystem
{
    private readonly SpriteAnimationLibrary _library;

    public SpriteAnimatorSystem(SpriteAnimationLibrary library)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
    }

    public void Describe(ref SystemAccessBuilder access)
    {
        access.InStage(SystemStage.Update)
              .Writes<SpriteAnimator>()
              .Writes<SpriteComponent>();
    }

    public void Update(World world, float deltaTime)
    {
        if (deltaTime < 0f) deltaTime = 0f;

        foreach (var chunk in world.Query<SpriteAnimator, SpriteComponent>())
        {
            var animators = chunk.Component1Span;
            var sprites = chunk.Component2Span;

            for (int i = 0; i < animators.Length; i++)
            {
                ref var anim = ref animators[i];
                var clip = _library.Get(anim.ClipId);
                if (clip == null) continue;

                if (anim.Playing != 0)
                {
                    anim.ElapsedTime += deltaTime * anim.Speed;
                }

                SpriteUvRect uv = clip.Sample(anim.ElapsedTime, out int atlasFrame, out bool finished);
                anim.CurrentAtlasFrame = atlasFrame;
                anim.Finished = finished ? (byte)1 : (byte)0;
                if (finished) anim.Playing = 0;

                ref var sprite = ref sprites[i];
                sprite.TextureId = clip.Atlas.TextureId;
                sprite.U0 = uv.U0;
                sprite.V0 = uv.V0;
                sprite.U1 = uv.U1;
                sprite.V1 = uv.V1;
            }
        }
    }
}
