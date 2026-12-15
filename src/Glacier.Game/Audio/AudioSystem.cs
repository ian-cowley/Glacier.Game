namespace Glacier.Game.Audio;

using System;
using System.Collections.Generic;
using Glacier.Game.Ecs;

/// <summary>
/// Audio component representing sound triggers on entities.
/// Zero-heap unmanaged struct layout compatible with ECS Archetype tables.
/// </summary>
public record struct AudioEmitter(int ClipId, bool PlayOnSpawn = false, bool Loop = false, float Volume = 1.0f);

/// <summary>
/// ECS system that ticks audio emitter components and dispatches to AudioManager with per-emitter volume and loop scheduling.
/// Uses full generational <see cref="Entity"/> keys to prevent recycled-index cooldown collisions.
/// </summary>
public sealed class AudioSystem : IScheduledSystem
{
    private readonly AudioManager _audio;
    private readonly Dictionary<Entity, float> _loopCooldowns = new();
    private readonly List<Entity> _deadKeys = new();
    private int _sweepCounter;

    public AudioSystem(AudioManager audio)
    {
        _audio = audio ?? throw new ArgumentNullException(nameof(audio));
    }

    public void Describe(ref SystemAccessBuilder access)
    {
        access.InStage(SystemStage.PostUpdate).Writes<AudioEmitter>();
    }

    public void Update(World world, float dt)
    {
        foreach (var chunk in world.Query<AudioEmitter>())
        {
            var span = chunk.Component1Span;
            var entities = chunk.Entities;
            for (int i = 0; i < span.Length; i++)
            {
                ref var emitter = ref span[i];
                Entity entity = entities[i];

                if (emitter.PlayOnSpawn)
                {
                    _audio.PlayClip(emitter.ClipId, emitter.Volume);
                    emitter.PlayOnSpawn = false;
                    if (emitter.Loop)
                    {
                        _loopCooldowns[entity] = GetLoopPeriodSeconds(emitter.ClipId);
                    }
                }
                else if (emitter.Loop)
                {
                    float remaining = _loopCooldowns.TryGetValue(entity, out float prev) ? prev - dt : 0f;
                    if (remaining <= 0f)
                    {
                        _audio.PlayClip(emitter.ClipId, emitter.Volume);
                        _loopCooldowns[entity] = GetLoopPeriodSeconds(emitter.ClipId);
                    }
                    else
                    {
                        _loopCooldowns[entity] = remaining;
                    }
                }
            }
        }

        if ((++_sweepCounter & 63) == 0 && _loopCooldowns.Count > 0)
        {
            _deadKeys.Clear();
            foreach (var kvp in _loopCooldowns)
            {
                if (!world.IsAlive(kvp.Key))
                    _deadKeys.Add(kvp.Key);
            }
            for (int i = 0; i < _deadKeys.Count; i++)
                _loopCooldowns.Remove(_deadKeys[i]);
        }
    }

    private float GetLoopPeriodSeconds(int clipId)
    {
        float dur = _audio.GetClip(clipId)?.DurationSec ?? 0f;
        return dur > 0f ? dur : 0.016f;
    }
}
