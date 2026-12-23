namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Numerics;
using Glacier.Game.Rendering;

/// <summary>
/// High-performance SoA volumetric flame, smoke, and rising heat-convection plume simulator.
/// Produces GPU <see cref="VfxParticle3D"/> arrays in &lt; 0.5 ms/frame for the 3-pass city VFX pipeline.
/// </summary>
public sealed class CityVfxSystem
{
    private struct Emitter
    {
        public Vector3 Position;
        public float Radius;
        public float Scale;
        public float UpSpeed;
        public float LifeSec;
        public float Kind; // 0 = flame/smoke, 1 = heat plume
    }

    private readonly List<Emitter> _flameEmitters = [];
    private readonly List<Emitter> _heatEmitters = [];
    private readonly CityRng _rng;

    private readonly int _flameCount;
    private readonly Vector3[] _fPos;
    private readonly Vector3[] _fVel;
    private readonly float[] _fAge;
    private readonly float[] _fLife;
    private readonly float[] _fSize;
    private readonly float[] _fSeed;
    private readonly int[] _fEmitter;

    private readonly int _heatCount;
    private readonly Vector3[] _hPos;
    private readonly Vector3[] _hVel;
    private readonly float[] _hAge;
    private readonly float[] _hLife;
    private readonly float[] _hSize;
    private readonly float[] _hSeed;
    private readonly int[] _hEmitter;

    public int FlameCount => _flameCount;
    public int HeatCount => _heatCount;
    public int TotalParticleCount => _flameCount + _heatCount;

    public CityVfxSystem(int flameParticles = 1800, int heatParticles = 600, int seed = 909)
    {
        _rng = new CityRng(seed);
        _flameCount = Math.Max(0, flameParticles);
        _heatCount = Math.Max(0, heatParticles);

        // Scenic Malé Y-up emitters matching Phase 1 landmarks & harbour basin.
        // 1. Hero harbour signal fire barge in clear open water in front of Republic Square & Golden Mosque.
        AddFlameAndHeat(new Vector3(24f, 2.2f, -472f), radius: 2.1f, scale: 4.6f, upSpeed: 9.5f, life: 1.55f);
        AddFlameAndHeat(new Vector3(24f, 3.2f, -472f), radius: 1.3f, scale: 5.8f, upSpeed: 12.0f, life: 1.35f);

        // 2. Waterfront ceremonial torches along Republic Square quay.
        for (int i = 0; i < 10; i++)
        {
            float x = -72f + i * 16f;
            AddFlameAndHeat(new Vector3(x, 4.6f, -408f), radius: 0.25f, scale: 1.05f, upSpeed: 3.2f, life: 0.75f);
        }

        // 3. Seaplane engine exhaust heat plumes near eastern seaplane pontoon.
        for (int s = 0; s < 3; s++)
        {
            _heatEmitters.Add(new Emitter
            {
                Position = new Vector3(276f + s * 22f, 4.2f, -630f),
                Radius = 1.6f,
                Scale = 6.2f,
                UpSpeed = 6.5f,
                LifeSec = 1.8f,
                Kind = 1f
            });
        }

        _fPos = new Vector3[_flameCount];
        _fVel = new Vector3[_flameCount];
        _fAge = new float[_flameCount];
        _fLife = new float[_flameCount];
        _fSize = new float[_flameCount];
        _fSeed = new float[_flameCount];
        _fEmitter = new int[_flameCount];

        for (int i = 0; i < _flameCount; i++)
        {
            // Concentrate 65% of flame particles on the hero harbour fire barge.
            int ei = (i % 10 < 6) ? (i & 1) : _rng.NextInt(0, _flameEmitters.Count);
            _fEmitter[i] = ei;
            RespawnFlame(i, randomAge: true);
        }

        _hPos = new Vector3[_heatCount];
        _hVel = new Vector3[_heatCount];
        _hAge = new float[_heatCount];
        _hLife = new float[_heatCount];
        _hSize = new float[_heatCount];
        _hSeed = new float[_heatCount];
        _hEmitter = new int[_heatCount];

        for (int i = 0; i < _heatCount; i++)
        {
            int ei = (i % 10 < 6) ? (i & 1) : _rng.NextInt(0, _heatEmitters.Count);
            _hEmitter[i] = ei;
            RespawnHeat(i, randomAge: true);
        }
    }

    private void AddFlameAndHeat(Vector3 pos, float radius, float scale, float upSpeed, float life)
    {
        _flameEmitters.Add(new Emitter { Position = pos, Radius = radius, Scale = scale, UpSpeed = upSpeed, LifeSec = life, Kind = 0f });
        _heatEmitters.Add(new Emitter { Position = pos + new Vector3(0f, scale * 0.65f, 0f), Radius = radius * 1.45f, Scale = scale * 1.6f, UpSpeed = upSpeed * 1.25f, LifeSec = life * 1.2f, Kind = 1f });
    }

    public (int FlameWritten, int HeatWritten) Step(float dtSeconds, Span<VfxParticle3D> outFlames, Span<VfxParticle3D> outHeat)
    {
        float windX = 1.65f;
        float windZ = 0.85f;

        int fn = Math.Min(_flameCount, outFlames.Length);
        for (int i = 0; i < fn; i++)
        {
            float age = _fAge[i] + dtSeconds;
            if (age >= _fLife[i]) { RespawnFlame(i, randomAge: false); age = _fAge[i]; }
            else _fAge[i] = age;

            float ageNorm = Math.Clamp(age / _fLife[i], 0f, 1f);
            float swirl = MathF.Sin(age * 4.2f + _fSeed[i] * 12.0f) * 1.2f;
            _fPos[i] += (_fVel[i] + new Vector3(windX * ageNorm + swirl, 0f, windZ * ageNorm)) * dtSeconds;
            float temp = Math.Clamp(1.0f - ageNorm * 1.25f, 0f, 1f);
            float sz = _fSize[i] * (0.72f + ageNorm * 1.45f);

            outFlames[i] = new VfxParticle3D
            {
                Position = _fPos[i],
                PackedRgba = 0xFFFFFFFFu,
                AxisOrVel = _fVel[i],
                Size = sz,
                AgeNorm = ageNorm,
                Temperature = temp,
                Kind = 0f,
                Seed = _fSeed[i]
            };
        }

        int hn = Math.Min(_heatCount, outHeat.Length);
        for (int i = 0; i < hn; i++)
        {
            float age = _hAge[i] + dtSeconds;
            if (age >= _hLife[i]) { RespawnHeat(i, randomAge: false); age = _hAge[i]; }
            else _hAge[i] = age;

            float ageNorm = Math.Clamp(age / _hLife[i], 0f, 1f);
            _hPos[i] += (_hVel[i] + new Vector3(windX * ageNorm * 1.2f, 0f, windZ * ageNorm * 1.2f)) * dtSeconds;
            float strength = (1f - ageNorm * 0.65f) * 0.92f;
            float sz = _hSize[i] * (0.85f + ageNorm * 1.25f);

            outHeat[i] = new VfxParticle3D
            {
                Position = _hPos[i],
                PackedRgba = 0xFFFFFFFFu,
                AxisOrVel = _hVel[i],
                Size = sz,
                AgeNorm = ageNorm,
                Temperature = strength,
                Kind = 1f,
                Seed = _hSeed[i]
            };
        }

        return (fn, hn);
    }

    private void RespawnFlame(int i, bool randomAge)
    {
        Emitter em = _flameEmitters[_fEmitter[i]];
        float ang = _rng.NextFloat(0f, MathF.PI * 2f);
        float r = MathF.Sqrt(_rng.NextFloat()) * em.Radius;
        _fLife[i] = em.LifeSec * _rng.NextFloat(0.75f, 1.30f);
        _fAge[i] = randomAge ? _rng.NextFloat(0f, _fLife[i]) : 0f;
        _fSize[i] = em.Scale * _rng.NextFloat(0.65f, 1.15f);
        _fSeed[i] = _rng.NextFloat();
        _fVel[i] = new Vector3(_rng.NextFloat(-0.9f, 0.9f), em.UpSpeed * _rng.NextFloat(0.8f, 1.25f), _rng.NextFloat(-0.9f, 0.9f));
        _fPos[i] = em.Position + new Vector3(MathF.Cos(ang) * r, 0f, MathF.Sin(ang) * r) + _fVel[i] * (_fAge[i] * 0.45f);
    }

    private void RespawnHeat(int i, bool randomAge)
    {
        Emitter em = _heatEmitters[_hEmitter[i]];
        float ang = _rng.NextFloat(0f, MathF.PI * 2f);
        float r = MathF.Sqrt(_rng.NextFloat()) * em.Radius;
        _hLife[i] = em.LifeSec * _rng.NextFloat(0.75f, 1.25f);
        _hAge[i] = randomAge ? _rng.NextFloat(0f, _hLife[i]) : 0f;
        _hSize[i] = em.Scale * _rng.NextFloat(0.75f, 1.25f);
        _hSeed[i] = _rng.NextFloat();
        _hVel[i] = new Vector3(_rng.NextFloat(-0.6f, 0.6f), em.UpSpeed * _rng.NextFloat(0.85f, 1.2f), _rng.NextFloat(-0.6f, 0.6f));
        _hPos[i] = em.Position + new Vector3(MathF.Cos(ang) * r, 0f, MathF.Sin(ang) * r) + _hVel[i] * (_hAge[i] * 0.55f);
    }
}
