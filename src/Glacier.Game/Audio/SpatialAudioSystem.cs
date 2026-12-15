namespace Glacier.Game.Audio;

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Glacier.Game.Ecs;
using Glacier.Game.Physics;

/// <summary>
/// 2D spatial audio listener component (attach to an entity alongside <see cref="Position2D"/>).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public record struct AudioListener2D(float MasterGain = 1.0f, float DopplerFactor = 1.0f, float SpeedOfSound = 343.0f);

/// <summary>
/// 3D spatial audio listener component (attach to an entity alongside <see cref="Transform3D"/> or <see cref="LocalToWorld3D"/>).
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public record struct AudioListener3D(float MasterGain = 1.0f, float DopplerFactor = 1.0f, float SpeedOfSound = 343.0f);

/// <summary>
/// Spatialized emitter component supporting distance attenuation, stereo panning, and Doppler pitch shift.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public record struct SpatialAudioEmitter(
    int ClipId,
    float Volume = 1.0f,
    float MinDistance = 1.0f,
    float MaxDistance = 50.0f,
    float Rolloff = 1.0f,
    bool PlayOnSpawn = false,
    bool Loop = false,
    float BasePitch = 1.0f);

/// <summary>
/// ECS system computing inverse-distance attenuation, stereo panning, and Doppler pitch shift
/// for 2D and 3D spatial emitters, dispatching active voices to <see cref="AudioMixer"/>.
/// </summary>
public sealed class SpatialAudioSystem : IScheduledSystem
{
    private readonly AudioMixer _mixer;
    private readonly Dictionary<Entity, ulong> _activeVoices = new();
    private readonly List<Entity> _deadCleanup = new();
    private int _cleanupTickCounter;

    public SpatialAudioSystem(AudioMixer mixer)
    {
        _mixer = mixer ?? throw new ArgumentNullException(nameof(mixer));
    }

    public void Describe(ref SystemAccessBuilder access)
    {
        access.InStage(SystemStage.PostUpdate)
              .Reads<AudioListener2D>()
              .Reads<AudioListener3D>()
              .Reads<Position2D>()
              .Reads<Velocity2D>()
              .Reads<Transform3D>()
              .Reads<LocalToWorld3D>()
              .Reads<Velocity3D>()
              .Writes<SpatialAudioEmitter>();
    }

    public void Update(World world, float deltaTime)
    {
        if (TryGetListener3D(world, out Vector3 listenerPos3, out Vector3 listenerRight3, out Vector3 listenerVel3, out AudioListener3D l3))
        {
            UpdateEmitters3D(world, listenerPos3, listenerRight3, listenerVel3, l3);
        }
        else if (TryGetListener2D(world, out Vector2 listenerPos2, out Vector2 listenerVel2, out AudioListener2D l2))
        {
            UpdateEmitters2D(world, listenerPos2, listenerVel2, l2);
        }

        // Periodic eviction of destroyed entities to prevent unbounded map growth
        if ((++_cleanupTickCounter & 63) == 0 && _activeVoices.Count > 0)
        {
            _deadCleanup.Clear();
            foreach (var kvp in _activeVoices)
            {
                if (!world.IsAlive(kvp.Key))
                {
                    _mixer.StopVoice(kvp.Value);
                    _deadCleanup.Add(kvp.Key);
                }
                else if (!_mixer.IsVoiceActive(kvp.Value))
                {
                    _deadCleanup.Add(kvp.Key);
                }
            }
            for (int i = 0; i < _deadCleanup.Count; i++)
                _activeVoices.Remove(_deadCleanup[i]);
        }
    }

    private void UpdateEmitters3D(World world, Vector3 listenerPos, Vector3 listenerRight, Vector3 listenerVel, in AudioListener3D listener)
    {
        int ltwTypeId = ComponentType<LocalToWorld3D>.Id;
        int velTypeId = ComponentType<Velocity3D>.Id;

        foreach (var chunk in world.Query<SpatialAudioEmitter, Transform3D>())
        {
            var emitters = chunk.Component1Span;
            var transforms = chunk.Component2Span;
            var entities = chunk.Entities;
            bool hasLtw = chunk.Table.Archetype.Mask.Has(ltwTypeId);
            bool hasVel = chunk.Table.Archetype.Mask.Has(velTypeId);
            ReadOnlySpan<LocalToWorld3D> ltwSpan = hasLtw ? chunk.Table.GetSpan<LocalToWorld3D>() : default;
            ReadOnlySpan<Velocity3D> velSpan = hasVel ? chunk.Table.GetSpan<Velocity3D>() : default;

            for (int i = 0; i < emitters.Length; i++)
            {
                ref var em = ref emitters[i];
                Vector3 pos = hasLtw ? ltwSpan[i].Value.Translation : transforms[i].Position;
                Vector3 vel = hasVel ? velSpan[i].Value : Vector3.Zero;

                ComputeSpatialParams(
                    pos - listenerPos, listenerRight, vel, listenerVel,
                    em.MinDistance, em.MaxDistance, em.Rolloff,
                    listener.MasterGain, listener.DopplerFactor, listener.SpeedOfSound,
                    out float atten, out float pan, out float doppler);

                DispatchEmitter(entities[i], ref em, em.Volume * atten, pan, em.BasePitch * doppler);
            }
        }
    }

    private void UpdateEmitters2D(World world, Vector2 listenerPos, Vector2 listenerVel, in AudioListener2D listener)
    {
        int velTypeId = ComponentType<Velocity2D>.Id;

        foreach (var chunk in world.Query<SpatialAudioEmitter, Position2D>())
        {
            var emitters = chunk.Component1Span;
            var positions = chunk.Component2Span;
            var entities = chunk.Entities;
            bool hasVel = chunk.Table.Archetype.Mask.Has(velTypeId);
            ReadOnlySpan<Velocity2D> velSpan = hasVel ? chunk.Table.GetSpan<Velocity2D>() : default;

            for (int i = 0; i < emitters.Length; i++)
            {
                ref var em = ref emitters[i];
                Vector3 delta = new(positions[i].X - listenerPos.X, positions[i].Y - listenerPos.Y, 0f);
                Vector3 vel = hasVel ? new Vector3(velSpan[i].X, velSpan[i].Y, 0f) : Vector3.Zero;
                Vector3 lVel = new(listenerVel.X, listenerVel.Y, 0f);

                ComputeSpatialParams(
                    delta, Vector3.UnitX, vel, lVel,
                    em.MinDistance, em.MaxDistance, em.Rolloff,
                    listener.MasterGain, listener.DopplerFactor, listener.SpeedOfSound,
                    out float atten, out float pan, out float doppler);

                DispatchEmitter(entities[i], ref em, em.Volume * atten, pan, em.BasePitch * doppler);
            }
        }
    }

    private void DispatchEmitter(Entity entity, ref SpatialAudioEmitter em, float finalGain, float pan, float pitch)
    {
        if (em.PlayOnSpawn)
        {
            if (_activeVoices.TryGetValue(entity, out ulong existing))
                _mixer.StopVoice(existing);

            ulong handle = _mixer.Play(em.ClipId, finalGain, pan, pitch, em.Loop);
            if (handle != 0) _activeVoices[entity] = handle;
            em.PlayOnSpawn = false;
        }
        else if (_activeVoices.TryGetValue(entity, out ulong activeHandle))
        {
            if (_mixer.IsVoiceActive(activeHandle))
            {
                _mixer.UpdateVoice(activeHandle, finalGain, pan, pitch);
            }
            else if (em.Loop)
            {
                ulong relaunched = _mixer.Play(em.ClipId, finalGain, pan, pitch, true);
                if (relaunched != 0) _activeVoices[entity] = relaunched;
            }
            else
            {
                _activeVoices.Remove(entity);
            }
        }
        else if (em.Loop)
        {
            ulong handle = _mixer.Play(em.ClipId, finalGain, pan, pitch, true);
            if (handle != 0) _activeVoices[entity] = handle;
        }
    }

    public static void ComputeSpatialParams(
        Vector3 deltaPos,
        Vector3 listenerRight,
        Vector3 sourceVelocity,
        Vector3 listenerVelocity,
        float minDistance,
        float maxDistance,
        float rolloff,
        float masterGain,
        float dopplerFactor,
        float speedOfSound,
        out float gain,
        out float pan,
        out float dopplerPitch)
    {
        float distSq = deltaPos.LengthSquared();
        float dist = MathF.Sqrt(distSq);
        float minD = MathF.Max(0.001f, minDistance);
        float maxD = MathF.Max(minD + 0.001f, maxDistance);

        if (dist >= maxD)
        {
            gain = 0f;
            pan = 0f;
            dopplerPitch = 1f;
            return;
        }

        float clampedDist = MathF.Max(dist, minD);
        float denom = minD + MathF.Max(0f, rolloff) * (clampedDist - minD);
        float atten = denom > 0f ? minD / denom : 1f;
        // Smooth fade to zero right before maxDistance
        if (dist > minD)
        {
            float fade = 1f - MathF.Pow((dist - minD) / (maxD - minD), 4f);
            atten *= MathF.Max(0f, fade);
        }
        gain = MathF.Max(0f, atten * masterGain);

        if (dist > 1e-4f)
        {
            Vector3 dir = deltaPos / dist;
            pan = Math.Clamp(Vector3.Dot(dir, listenerRight), -1f, 1f);

            if (dopplerFactor > 0f && speedOfSound > 1f)
            {
                // Positive radial velocity away from listener lowers pitch
                float vListenerToward = Vector3.Dot(listenerVelocity, dir) * dopplerFactor;
                float vSourceToward = Vector3.Dot(sourceVelocity, -dir) * dopplerFactor;
                float num = MathF.Max(1f, speedOfSound + vListenerToward);
                float den = MathF.Max(1f, speedOfSound - vSourceToward);
                dopplerPitch = Math.Clamp(num / den, 0.5f, 2.0f);
            }
            else
            {
                dopplerPitch = 1f;
            }
        }
        else
        {
            pan = 0f;
            dopplerPitch = 1f;
        }
    }

    private static bool TryGetListener3D(
        World world, out Vector3 pos, out Vector3 right, out Vector3 vel, out AudioListener3D listener)
    {
        int ltwId = ComponentType<LocalToWorld3D>.Id;
        int velId = ComponentType<Velocity3D>.Id;

        foreach (var chunk in world.Query<AudioListener3D, Transform3D>())
        {
            listener = chunk.Component1Span[0];
            if (chunk.Table.Archetype.Mask.Has(ltwId))
            {
                Matrix4x4 m = chunk.Table.GetSpan<LocalToWorld3D>()[0].Value;
                pos = m.Translation;
                Vector3 r = new(m.M11, m.M12, m.M13);
                right = r.LengthSquared() > 1e-6f ? Vector3.Normalize(r) : Vector3.UnitX;
            }
            else
            {
                Transform3D t = chunk.Component2Span[0];
                pos = t.Position;
                right = Vector3.Transform(Vector3.UnitX, t.Rotation);
            }
            vel = chunk.Table.Archetype.Mask.Has(velId) ? chunk.Table.GetSpan<Velocity3D>()[0].Value : Vector3.Zero;
            return true;
        }

        pos = Vector3.Zero;
        right = Vector3.UnitX;
        vel = Vector3.Zero;
        listener = default;
        return false;
    }

    private static bool TryGetListener2D(
        World world, out Vector2 pos, out Vector2 vel, out AudioListener2D listener)
    {
        int velId = ComponentType<Velocity2D>.Id;
        foreach (var chunk in world.Query<AudioListener2D, Position2D>())
        {
            listener = chunk.Component1Span[0];
            Position2D p = chunk.Component2Span[0];
            pos = new Vector2(p.X, p.Y);
            vel = chunk.Table.Archetype.Mask.Has(velId)
                ? new Vector2(chunk.Table.GetSpan<Velocity2D>()[0].X, chunk.Table.GetSpan<Velocity2D>()[0].Y)
                : Vector2.Zero;
            return true;
        }

        pos = Vector2.Zero;
        vel = Vector2.Zero;
        listener = default;
        return false;
    }
}
