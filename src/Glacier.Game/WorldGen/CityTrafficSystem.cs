namespace Glacier.Game.WorldGen;

using System;
using System.Collections.Generic;
using System.Numerics;
using Glacier.Game.Rendering;

/// <summary>
/// High-performance Structure-of-Arrays (SoA) live traffic and harbour craft simulator.
/// Advances 5,000+ moving vehicles and 200+ lagoon boats in &lt; 1 ms/frame and writes
/// Y-up <see cref="MeshInstance3D"/> records directly into the dynamic instance buffer slice.
/// </summary>
public sealed class CityTrafficSystem
{
    public const float FireBargeX = 24f;
    public const float FireBargeZ = -472f;
    public const float FireBargeClearanceRadius = 35f;
    public const float FireBargeAvoidOuterRadius = 56f;

    // Road vehicle SoA arrays
    private readonly int _vehicleCount;
    private readonly int[] _vRoadIdx;
    private readonly float[] _vT;
    private readonly float[] _vSpeed; // normalized t units/sec (signed)
    private readonly float[] _vLaneOff;
    private readonly byte[] _vArchId;
    private readonly uint[] _vRgba;

    // Road segment lookup (canonical Z-up)
    private readonly RoadSegment[] _roads;
    private readonly float[] _roadLen;
    private readonly float[] _roadDirX;
    private readonly float[] _roadDirY;
    private readonly float[] _roadNrmX;
    private readonly float[] _roadNrmY;
    private readonly float[] _roadYaw;
    private readonly int[] _nextAtEnd;
    private readonly bool[] _nextAtEndFwd;
    private readonly int[] _nextAtStart;
    private readonly bool[] _nextAtStartFwd;

    // Harbour/lagoon boat SoA arrays (elliptical closed channel loops)
    private readonly int _boatCount;
    private readonly float[] _bAngle;
    private readonly float[] _bAngVel;
    private readonly float[] _bRadiusX;
    private readonly float[] _bRadiusY;
    private readonly float[] _bCenterY;
    private readonly byte[] _bArchId;
    private readonly float[] _bScale;
    private float _elapsedTime;

    public int VehicleCount => _vehicleCount;
    public int BoatCount => _boatCount;
    public int TotalAgentCount => _vehicleCount + _boatCount;

    /// <summary>
    /// Evaluates the exact same 4-wave Gerstner displacement as <c>city_instanced.hlsl</c> for buoyant boat coupling.
    /// </summary>
    public static void SampleOceanWave(float x, float z, float timeSec, out float height, out Vector3 normal)
    {
        float dxH = MathF.Max(0f, MathF.Abs(x) - 210f);
        float dzH = (z < -390f && z > -640f) ? 0f : MathF.Min(MathF.Abs(z + 390f), MathF.Abs(z + 640f));
        float harbourDist = MathF.Sqrt(dxH * dxH + dzH * dzH);
        float tDamp = Math.Clamp(harbourDist / 90f, 0f, 1f);
        float harbourDamp = 0.32f + (1f - 0.32f) * tDamp;

        float k0 = 0.085f, w0 = 1.15f, a0 = 0.34f * harbourDamp;
        float k1 = 0.165f, w1 = 1.68f, a1 = 0.18f * harbourDamp;
        float k2 = 0.290f, w2 = 2.25f, a2 = 0.09f * harbourDamp;
        float k3 = 0.440f, w3 = 2.85f, a3 = 0.05f * harbourDamp;

        float p0 = (0.84f * x + 0.54f * z) * k0 + timeSec * w0;
        float p1 = (-0.42f * x + 0.91f * z) * k1 + timeSec * w1;
        float p2 = (0.94f * x - 0.34f * z) * k2 + timeSec * w2;
        float p3 = (-0.78f * x - 0.63f * z) * k3 + timeSec * w3;

        height = a0 * MathF.Sin(p0) + a1 * MathF.Sin(p1) + a2 * MathF.Sin(p2) + a3 * MathF.Sin(p3);
        float dHdx = a0 * k0 * 0.84f * MathF.Cos(p0) + a1 * k1 * (-0.42f) * MathF.Cos(p1)
                   + a2 * k2 * 0.94f * MathF.Cos(p2) + a3 * k3 * (-0.78f) * MathF.Cos(p3);
        float dHdz = a0 * k0 * 0.54f * MathF.Cos(p0) + a1 * k1 * 0.91f * MathF.Cos(p1)
                   + a2 * k2 * (-0.34f) * MathF.Cos(p2) + a3 * k3 * (-0.63f) * MathF.Cos(p3);
        normal = Vector3.Normalize(new Vector3(-dHdx, 1f, -dHdz));
    }

    public CityTrafficSystem(CityData city, int vehicleCount = 5000, int boatCount = 240, int seed = 777)
    {
        ArgumentNullException.ThrowIfNull(city);
        var rng = new CityRng(seed);

        var usableRoads = new List<RoadSegment>(city.Roads.Count);
        foreach (RoadSegment r in city.Roads)
        {
            float dx = r.EndX - r.StartX;
            float dy = r.EndY - r.StartY;
            if (dx * dx + dy * dy >= 1225f) usableRoads.Add(r); // prefer >= 35 m segments
        }
        if (usableRoads.Count == 0)
        {
            foreach (RoadSegment r in city.Roads)
            {
                float dx = r.EndX - r.StartX;
                float dy = r.EndY - r.StartY;
                if (dx * dx + dy * dy >= 100f) usableRoads.Add(r);
            }
        }
        if (usableRoads.Count == 0)
            usableRoads.Add(new RoadSegment(0, -100f, 0f, 100f, 0f, 8f, city.Blueprint.SeawallElevationZ + 0.04f, 1));

        _roads = usableRoads.ToArray();
        _roadLen = new float[_roads.Length];
        _roadDirX = new float[_roads.Length];
        _roadDirY = new float[_roads.Length];
        _roadNrmX = new float[_roads.Length];
        _roadNrmY = new float[_roads.Length];
        _roadYaw = new float[_roads.Length];
        _nextAtEnd = new int[_roads.Length];
        _nextAtEndFwd = new bool[_roads.Length];
        _nextAtStart = new int[_roads.Length];
        _nextAtStartFwd = new bool[_roads.Length];

        float totalRoadLen = 0f;
        for (int i = 0; i < _roads.Length; i++)
        {
            RoadSegment r = _roads[i];
            float dx = r.EndX - r.StartX;
            float dy = r.EndY - r.StartY;
            float len = MathF.Sqrt(dx * dx + dy * dy);
            _roadLen[i] = len;
            _roadDirX[i] = dx / len;
            _roadDirY[i] = dy / len;
            _roadNrmX[i] = -_roadDirY[i];
            _roadNrmY[i] = _roadDirX[i];
            _roadYaw[i] = MathF.Atan2(dy, dx);
            totalRoadLen += len;
        }

        // Precompute smooth connected-road handoffs at both endpoints (within 22 m, smallest turn angle).
        const float maxConnDist2 = 22f * 22f;
        for (int i = 0; i < _roads.Length; i++)
        {
            FindBestNextRoad(i, atEnd: true, maxConnDist2, out _nextAtEnd[i], out _nextAtEndFwd[i]);
            FindBestNextRoad(i, atEnd: false, maxConnDist2, out _nextAtStart[i], out _nextAtStartFwd[i]);
        }

        bool isPhase1 = city.Blueprint.Archetypes.Count >= 64;
        _vehicleCount = Math.Max(0, vehicleCount);
        _vRoadIdx = new int[_vehicleCount];
        _vT = new float[_vehicleCount];
        _vSpeed = new float[_vehicleCount];
        _vLaneOff = new float[_vehicleCount];
        _vArchId = new byte[_vehicleCount];
        _vRgba = new uint[_vehicleCount];

        // Length-weighted allocation with staggered t positions so roads never clump or stack.
        var roadCounts = new int[_roads.Length];
        var cdf = new float[_roads.Length];
        float accumLen = 0f;
        for (int i = 0; i < _roads.Length; i++)
        {
            accumLen += _roadLen[i];
            cdf[i] = accumLen / MathF.Max(1f, totalRoadLen);
        }
        for (int v = 0; v < _vehicleCount; v++)
        {
            float target = (v + 0.5f) / _vehicleCount;
            int ri = 0;
            while (ri < _roads.Length - 1 && cdf[ri] < target) ri++;
            _vRoadIdx[v] = ri;
            roadCounts[ri]++;
        }

        var roadCursor = new int[_roads.Length];
        var palette = city.Blueprint.CarPalette;
        for (int i = 0; i < _vehicleCount; i++)
        {
            int ri = _vRoadIdx[i];
            RoadSegment r = _roads[ri];
            int k = roadCursor[ri]++;
            int cnt = Math.Max(1, roadCounts[ri]);
            float jitter = (rng.NextFloat() - 0.5f) * 0.45f;
            bool forward = (k & 1) == 0;
            float speedMps = rng.NextFloat(5.5f, 14.5f);
            _vT[i] = Math.Clamp((k + 0.5f + jitter) / cnt, 0.02f, 0.98f);
            _vSpeed[i] = (forward ? 1f : -1f) * (speedMps / _roadLen[ri]);
            _vLaneOff[i] = (forward ? 1f : -1f) * MathF.Min(1.9f, r.Width * 0.24f);

            if (isPhase1)
            {
                float u = rng.NextFloat();
                _vArchId[i] = u < 0.38f ? (byte)44 : u < 0.62f ? (byte)45 : u < 0.78f ? (byte)46 : u < 0.88f ? (byte)47 : u < 0.94f ? (byte)48 : (byte)51;
            }
            else
            {
                _vArchId[i] = (byte)Math.Min(8, city.Blueprint.Archetypes.Count - 1);
            }

            ColorRgb c = palette.Count > 0 ? palette[rng.NextInt(0, palette.Count)] : new ColorRgb(0.9f, 0.3f, 0.25f);
            _vRgba[i] = CityCoordinateFrame.PackRgba(c);
        }

        _boatCount = Math.Max(0, boatCount);
        _bAngle = new float[_boatCount];
        _bAngVel = new float[_boatCount];
        _bRadiusX = new float[_boatCount];
        _bRadiusY = new float[_boatCount];
        _bCenterY = new float[_boatCount];
        _bArchId = new byte[_boatCount];
        _bScale = new float[_boatCount];

        float hw = city.Blueprint.IslandHalfWidthX;
        float hd = city.Blueprint.IslandHalfDepthY;
        for (int i = 0; i < _boatCount; i++)
        {
            bool outerRing = (i % 5) != 0;
            if (outerRing)
            {
                float ring = rng.NextFloat(1.16f, 1.72f);
                _bRadiusX[i] = hw * ring;
                _bRadiusY[i] = hd * ring;
                _bCenterY[i] = 0f;
            }
            else
            {
                // Harbour channel oval right outside the north quay.
                _bRadiusX[i] = city.Blueprint.HarbourHalfWidthX * rng.NextFloat(0.45f, 0.88f);
                _bRadiusY[i] = rng.NextFloat(28f, 62f);
                _bCenterY[i] = hd - city.Blueprint.HarbourDepthY * 0.35f;
            }
            float perimeter = 2f * MathF.PI * MathF.Sqrt(0.5f * (_bRadiusX[i] * _bRadiusX[i] + _bRadiusY[i] * _bRadiusY[i]));
            float speedMps = rng.NextFloat(2.5f, 7.5f) * ((i & 1) == 0 ? 1f : -1f);
            _bAngle[i] = rng.NextFloat(0f, MathF.PI * 2f);
            _bAngVel[i] = (speedMps / MathF.Max(20f, perimeter)) * (MathF.PI * 2f);
            _bScale[i] = rng.NextFloat(0.92f, 1.15f);

            if (isPhase1)
            {
                float u = rng.NextFloat();
                _bArchId[i] = u < 0.45f ? (byte)34 : u < 0.65f ? (byte)37 : u < 0.82f ? (byte)38 : u < 0.93f ? (byte)42 : (byte)39;
            }
            else
            {
                _bArchId[i] = (i % 4 == 0) ? (byte)Math.Min(7, city.Blueprint.Archetypes.Count - 1) : (byte)Math.Min(6, city.Blueprint.Archetypes.Count - 1);
            }
        }
    }

    private void FindBestNextRoad(int roadIdx, bool atEnd, float maxDist2, out int nextRoad, out bool nextForward)
    {
        RoadSegment r = _roads[roadIdx];
        float px = atEnd ? r.EndX : r.StartX;
        float py = atEnd ? r.EndY : r.StartY;
        float outX = atEnd ? _roadDirX[roadIdx] : -_roadDirX[roadIdx];
        float outY = atEnd ? _roadDirY[roadIdx] : -_roadDirY[roadIdx];

        nextRoad = -1;
        nextForward = true;
        float bestScore = -2f;

        for (int j = 0; j < _roads.Length; j++)
        {
            if (j == roadIdx) continue;
            RoadSegment c = _roads[j];

            // Option 1: enter candidate at Start moving forward.
            float dxs = c.StartX - px;
            float dys = c.StartY - py;
            float ds2 = dxs * dxs + dys * dys;
            if (ds2 <= maxDist2)
            {
                float dot = outX * _roadDirX[j] + outY * _roadDirY[j];
                if (dot > -0.55f)
                {
                    float score = dot - ds2 * 0.0005f;
                    if (score > bestScore) { bestScore = score; nextRoad = j; nextForward = true; }
                }
            }

            // Option 2: enter candidate at End moving backward.
            float dxe = c.EndX - px;
            float dye = c.EndY - py;
            float de2 = dxe * dxe + dye * dye;
            if (de2 <= maxDist2)
            {
                float dot = outX * -_roadDirX[j] + outY * -_roadDirY[j];
                if (dot > -0.55f)
                {
                    float score = dot - de2 * 0.0005f;
                    if (score > bestScore) { bestScore = score; nextRoad = j; nextForward = false; }
                }
            }
        }
    }

    private bool EvalBoatPosition(int i, float angle, out float gx, out float gz)
    {
        float rx = _bRadiusX[i];
        float ry = _bRadiusY[i];
        float x = MathF.Cos(angle) * rx;
        float y = _bCenterY[i] + MathF.Sin(angle) * ry;
        gx = x;
        gz = -y;

        float dx = gx - FireBargeX;
        float dz = gz - FireBargeZ;
        float d2 = dx * dx + dz * dz;
        const float outer2 = FireBargeAvoidOuterRadius * FireBargeAvoidOuterRadius;
        if (d2 < outer2)
        {
            float d = MathF.Sqrt(MathF.Max(d2, 1e-4f));
            if (d < 1e-3f)
            {
                dx = 1f;
                dz = 0f;
                d = 1f;
            }
            float t = d / FireBargeAvoidOuterRadius;
            float dNew = FireBargeClearanceRadius + (FireBargeAvoidOuterRadius - FireBargeClearanceRadius) * (t * t);
            float scale = dNew / d;
            gx = FireBargeX + dx * scale;
            gz = FireBargeZ + dz * scale;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Advances all road vehicles and harbour boats and writes Y-up <see cref="MeshInstance3D"/> records
    /// plus their archetype IDs into the caller-supplied spans.
    /// </summary>
    public int Step(float dtSeconds, Span<MeshInstance3D> outInstances, Span<byte> outArchetypeIds)
    {
        _elapsedTime += dtSeconds;
        int writeCap = Math.Min(TotalAgentCount, Math.Min(outInstances.Length, outArchetypeIds.Length));
        int cursor = 0;

        int vLimit = Math.Min(_vehicleCount, writeCap);
        for (int i = 0; i < vLimit; i++)
        {
            int ri = _vRoadIdx[i];
            float t = _vT[i] + _vSpeed[i] * dtSeconds;
            if (t >= 1f)
            {
                int next = _nextAtEnd[ri];
                if (next >= 0)
                {
                    float speedMps = MathF.Abs(_vSpeed[i]) * _roadLen[ri];
                    float excessM = MathF.Min((t - 1f) * _roadLen[ri], _roadLen[next] * 0.5f);
                    bool nextFwd = _nextAtEndFwd[ri];
                    ri = next;
                    _vRoadIdx[i] = ri;
                    _vSpeed[i] = (nextFwd ? 1f : -1f) * (speedMps / _roadLen[ri]);
                    _vLaneOff[i] = (nextFwd ? 1f : -1f) * MathF.Min(1.9f, _roads[ri].Width * 0.24f);
                    t = nextFwd ? (excessM / _roadLen[ri]) : (1f - excessM / _roadLen[ri]);
                }
                else
                {
                    t = 1f - (t - 1f);
                    _vSpeed[i] = -_vSpeed[i];
                    _vLaneOff[i] = -_vLaneOff[i];
                }
            }
            else if (t <= 0f)
            {
                int next = _nextAtStart[ri];
                if (next >= 0)
                {
                    float speedMps = MathF.Abs(_vSpeed[i]) * _roadLen[ri];
                    float excessM = MathF.Min(-t * _roadLen[ri], _roadLen[next] * 0.5f);
                    bool nextFwd = _nextAtStartFwd[ri];
                    ri = next;
                    _vRoadIdx[i] = ri;
                    _vSpeed[i] = (nextFwd ? 1f : -1f) * (speedMps / _roadLen[ri]);
                    _vLaneOff[i] = (nextFwd ? 1f : -1f) * MathF.Min(1.9f, _roads[ri].Width * 0.24f);
                    t = nextFwd ? (excessM / _roadLen[ri]) : (1f - excessM / _roadLen[ri]);
                }
                else
                {
                    t = -t;
                    _vSpeed[i] = -_vSpeed[i];
                    _vLaneOff[i] = -_vLaneOff[i];
                }
            }
            _vT[i] = Math.Clamp(t, 0f, 1f);

            RoadSegment r = _roads[ri];
            float d = _vT[i] * _roadLen[ri];
            float lane = _vLaneOff[i];
            float zUpX = r.StartX + _roadDirX[ri] * d + _roadNrmX[ri] * lane;
            float zUpY = r.StartY + _roadDirY[ri] * d + _roadNrmY[ri] * lane;
            float yaw = _vSpeed[i] >= 0f ? _roadYaw[ri] : _roadYaw[ri] + MathF.PI;

            outInstances[cursor] = new MeshInstance3D(
                new Vector3(zUpX, r.Z + 0.04f, -zUpY),
                Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw),
                Vector3.One,
                _vRgba[i],
                0);
            outArchetypeIds[cursor] = _vArchId[i];
            cursor++;
        }

        int bLimit = Math.Min(_boatCount, writeCap - cursor);
        for (int i = 0; i < bLimit; i++)
        {
            float a = _bAngle[i] + _bAngVel[i] * dtSeconds;
            _bAngle[i] = a;
            bool avoided = EvalBoatPosition(i, a, out float gx, out float gz);
            float yaw;
            if (avoided)
            {
                float da = MathF.Sign(_bAngVel[i]) * 0.008f;
                EvalBoatPosition(i, a + da, out float gx2, out float gz2);
                yaw = MathF.Atan2(-(gz2 - gz), gx2 - gx);
            }
            else
            {
                float rx = _bRadiusX[i];
                float ry = _bRadiusY[i];
                float tx = -MathF.Sin(a) * rx * MathF.Sign(_bAngVel[i]);
                float ty = MathF.Cos(a) * ry * MathF.Sign(_bAngVel[i]);
                yaw = MathF.Atan2(ty, tx);
            }
            float s = _bScale[i];

            SampleOceanWave(gx, gz, _elapsedTime, out float waveH, out Vector3 waveN);
            Quaternion qYaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
            Vector3 tiltAxis = Vector3.Cross(Vector3.UnitY, waveN);
            float tiltSin = tiltAxis.Length();
            Quaternion qTilt = tiltSin > 1e-4f
                ? Quaternion.CreateFromAxisAngle(tiltAxis / tiltSin, MathF.Asin(Math.Clamp(tiltSin, 0f, 0.35f)) * 0.65f)
                : Quaternion.Identity;

            outInstances[cursor] = new MeshInstance3D(
                new Vector3(gx, waveH + 0.02f, gz),
                qTilt * qYaw,
                new Vector3(s, s, s),
                0xFFEEEEEEu,
                0);
            outArchetypeIds[cursor] = _bArchId[i];
            cursor++;
        }

        return cursor;
    }
}
