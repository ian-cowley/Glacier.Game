// city_metal.metal
// Pillar 19 — Complete Apple Silicon Metal Shading Language (MSL 3.1 / 4) port of:
//   - city_shadow.hlsl    (2048x2048 D32F directional shadow map)
//   - city_instanced.hlsl (GPU-instanced city, procedural Maldives sky, 4-wave Gerstner ocean)
//   - city_vfx.hlsl       (camera-facing blackbody flames/smoke & heat-convection plumes)
//   - city_post_heat.hlsl (5-tap FXAA 3.11 Console, heat refraction, bloom lift, vignette)
//
// Strictly FP32/integer with packed_float3 ABI matching C# structs byte-for-byte.

#include <metal_stdlib>
using namespace metal;

// Exact 48-byte ABI matching C# MeshInstance3D.
struct MeshInstance3D
{
    packed_float3 Position;
    uint          PackedRgba;
    float4        RotationQuat; // (x, y, z, w)
    packed_float3 Scale;
    uint          LodAndFlags;
};

// Exact 128-byte ABI matching C# CityDrawPushConstants.
struct CityDrawPushConstants
{
    float4x4 ViewProj;
    float4   CameraPosAndFog;    // xyz = camera world pos, w = exponential fog density
    float4   SunDirAndIntensity; // xyz = normalized sun dir (toward sun), w = intensity
    float4   FogColorAndAmbient; // rgb = linear coastal horizon fog, w = ambient lift
    uint     BaseInstance;
    uint     Flags;              // bit 0: skip stucco grain, bit 1: Gerstner ocean, bit 2: sky dome
    float    TimeSec;
    float    Pad0;
};

// Exact 80-byte ABI matching C# ShadowLightConstants.
struct ShadowLightCB
{
    float4x4 LightViewProj;
    float4   ShadowParams; // x = texelSize (1/2048), y = bias, z = strength, w = enabled
};

// Exact 48-byte ABI matching C# VfxParticle3D.
struct VfxParticle3D
{
    packed_float3 Position;
    uint          PackedRgba;
    packed_float3 AxisOrVel;
    float         Size;
    float         AgeNorm;     // 0 = birth, 1 = dead
    float         Temperature; // 1 = white-yellow core, 0.5 = orange flame, 0 = dark smoke
    float         Kind;        // 0 = flame/smoke, 1 = heat distortion plume
    float         Seed;
};

// Exact 128-byte ABI matching C# VfxPushConstants.
struct VfxPushConstants
{
    float4x4 ViewProj;
    float4   CameraRightAndTime;
    float4   CameraUpAndStrength;
    float4   CameraPosAndPad;
    uint     BaseParticle;
    uint     Flags;
    float    Pad0;
    float    Pad1;
};

// Exact 16-byte ABI matching C# PostHeatPushConstants.
struct PostHeatPushConstants
{
    float TimeSec;
    float HeatStrength;
    float ChromaticSplit;
    float HorizonShimmer;
};

// Exact 36-byte Vertex3D layout via MTLVertexDescriptor.
struct CityVSInput
{
    float3 Position [[attribute(0)]];
    float3 Normal   [[attribute(1)]];
    float2 TexCoord [[attribute(2)]]; // x = tintMask, y = metallic
    float4 Color    [[attribute(3)]]; // RGBA8 UNORM sRGB vertex color
};

struct CityPSInput
{
    float4 ClipPos   [[position]];
    float3 WorldPos;
    float3 WorldNorm;
    float2 Params;   // x = tintMask, y = metallic (or wave crest in ocean mode)
    float3 BaseCol;  // linear RGB vertex color
    float3 InstCol;  // linear RGB instance tint
};

struct VfxPSInput
{
    float4 ClipPos [[position]];
    float2 Uv;
    float4 Params; // x = ageNorm, y = temp, z = kind, w = seed
};

struct PostPSInput
{
    float4 ClipPos [[position]];
    float2 Uv;
};

static inline float3 SrgbToLinear(float3 c)
{
    return pow(max(c, float3(0.0f)), float3(2.2f));
}

static inline float3 LinearToSrgb(float3 c)
{
    return pow(max(c, float3(0.0f)), float3(1.0f / 2.2f));
}

static inline float3 UnpackRgbaLinear(uint packed)
{
    float r = float((packed >>  0u) & 0xFFu) * (1.0f / 255.0f);
    float g = float((packed >>  8u) & 0xFFu) * (1.0f / 255.0f);
    float b = float((packed >> 16u) & 0xFFu) * (1.0f / 255.0f);
    return SrgbToLinear(float3(r, g, b));
}

static inline float3 RotateByQuat(float3 v, float4 q)
{
    float3 t = 2.0f * cross(q.xyz, v);
    return v + q.w * t + cross(q.xyz, t);
}

static inline float3 AcesFilm(float3 x)
{
    constexpr float a = 2.51f;
    constexpr float b = 0.03f;
    constexpr float c = 2.43f;
    constexpr float d = 0.59f;
    constexpr float e = 0.14f;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0f, 1.0f);
}

static inline float Hash21(float2 p)
{
    p = fract(p * float2(127.1f, 311.7f));
    p += dot(p, p + 34.53f);
    return fract(p.x * p.y);
}

static inline float VfxHash21(float2 p)
{
    p = fract(p * float2(123.34f, 456.21f));
    p += dot(p, p + 45.32f);
    return fract(p.x * p.y);
}

static inline float ValueNoise2D(float2 p)
{
    float2 i = floor(p);
    float2 f = fract(p);
    f = f * f * (3.0f - 2.0f * f);
    float a = Hash21(i);
    float b = Hash21(i + float2(1.0f, 0.0f));
    float c = Hash21(i + float2(0.0f, 1.0f));
    float d = Hash21(i + float2(1.0f, 1.0f));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

static inline float VfxSmoothNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = fract(p);
    f = f * f * (3.0f - 2.0f * f);
    float a = VfxHash21(i);
    float b = VfxHash21(i + float2(1.0f, 0.0f));
    float c = VfxHash21(i + float2(0.0f, 1.0f));
    float d = VfxHash21(i + float2(1.0f, 1.0f));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

static inline float CloudFbm(float2 p)
{
    float v = 0.62f * ValueNoise2D(p);
    p = float2(p.x * 1.62f - p.y * 1.18f, p.x * 1.18f + p.y * 1.62f) + float2(11.3f, 7.1f);
    v += 0.38f * ValueNoise2D(p);
    return v;
}

static inline float3 EvalTropicalSky(float3 rayDir, float3 sunDir, float timeSec)
{
    float3 d = normalize(rayDir);
    float up = clamp(d.y, 0.0f, 1.0f);
    float sunAmt = max(dot(d, sunDir), 0.0f);

    float3 zenith  = float3(0.055f, 0.21f, 0.56f);
    float3 midSky  = float3(0.20f, 0.52f, 0.84f);
    float3 horizon = mix(float3(0.64f, 0.80f, 0.90f), float3(0.96f, 0.82f, 0.64f), pow(sunAmt, 2.2f) * 0.65f);

    float3 sky = up < 0.38f
        ? mix(horizon, midSky, smoothstep(0.0f, 0.38f, up))
        : mix(midSky, zenith, smoothstep(0.38f, 1.0f, up));

    if (d.y < 0.0f)
    {
        sky = mix(horizon, float3(0.06f, 0.24f, 0.38f), clamp(-d.y * 4.0f, 0.0f, 1.0f));
    }

    float haloWide  = pow(sunAmt, 12.0f) * 0.28f;
    float haloTight = pow(sunAmt, 160.0f) * 0.95f;
    float sunDisc   = smoothstep(0.9992f, 0.99975f, sunAmt) * 6.5f;
    sky += float3(1.0f, 0.84f, 0.58f) * haloWide + float3(1.0f, 0.93f, 0.78f) * (haloTight + sunDisc);

    float cloudMask = smoothstep(0.02f, 0.22f, d.y);
    if (cloudMask > 0.002f)
    {
        float2 cuv = d.xz / max(0.09f, d.y + 0.16f);
        float drift = timeSec * 0.012f;
        float n = CloudFbm(cuv * 1.15f + float2(drift, drift * 0.45f));
        float density = smoothstep(0.50f, 0.78f, n) * cloudMask * 0.78f;

        float litShift = CloudFbm((cuv + sunDir.xz * 0.07f) * 1.15f + float2(drift, drift * 0.45f));
        float topLit = clamp((n - litShift) * 2.6f + 0.58f + pow(sunAmt, 3.0f) * 0.32f, 0.0f, 1.0f);
        float3 cShadow = float3(0.58f, 0.70f, 0.84f);
        float3 cBright = float3(1.18f, 1.10f, 0.98f) + float3(0.45f, 0.28f, 0.10f) * pow(sunAmt, 5.0f);
        float3 cloudCol = mix(cShadow, cBright, topLit);
        sky = mix(sky, cloudCol, density);
    }

    return sky;
}

static inline float SampleShadowVisibility(
    float3 worldPos,
    float3 worldNorm,
    constant ShadowLightCB& gShadow,
    depth2d<float> gShadowMap,
    sampler gShadowSampler)
{
    if (gShadow.ShadowParams.w < 0.5f) return 1.0f;

    float4 clip = gShadow.LightViewProj * float4(worldPos + worldNorm * 0.45f, 1.0f);
    if (clip.w <= 1e-5f) return 1.0f;
    float3 ndc = clip.xyz / clip.w;
    if (ndc.z < 0.0f || ndc.z > 1.0f) return 1.0f;

    float edge = max(fabs(ndc.x), fabs(ndc.y));
    if (edge > 0.99f) return 1.0f;

    float2 uv = float2(ndc.x * 0.5f + 0.5f, 0.5f - ndc.y * 0.5f);
    float texel = gShadow.ShadowParams.x;
    float bias = gShadow.ShadowParams.y;
    float cmpZ = ndc.z - bias;

    float sum = 0.0f;
    for (int oy = -1; oy <= 1; oy++)
    {
        for (int ox = -1; ox <= 1; ox++)
        {
            float d = gShadowMap.sample(gShadowSampler, uv + float2(float(ox), float(oy)) * texel);
            sum += (cmpZ <= d) ? 1.0f : 0.0f;
        }
    }
    float pcf = sum * (1.0f / 9.0f);
    float fade = smoothstep(0.98f, 0.82f, edge);
    return mix(1.0f, pcf, fade);
}

static inline void EvalOceanWave(
    float2 xz,
    float timeSec,
    thread float& height,
    thread float3& norm,
    thread float& crest)
{
    float dxH = max(0.0f, fabs(xz.x) - 210.0f);
    float dzH = (xz.y < -390.0f && xz.y > -640.0f) ? 0.0f : min(fabs(xz.y + 390.0f), fabs(xz.y + 640.0f));
    float harbourDist = sqrt(dxH * dxH + dzH * dzH);
    float harbourDamp = mix(0.32f, 1.0f, clamp(harbourDist / 90.0f, 0.0f, 1.0f));

    float2 d0 = float2( 0.84f,  0.54f);
    float2 d1 = float2(-0.42f,  0.91f);
    float2 d2 = float2( 0.94f, -0.34f);
    float2 d3 = float2(-0.78f, -0.63f);

    float k0 = 0.085f, w0 = 1.15f, a0 = 0.34f * harbourDamp;
    float k1 = 0.165f, w1 = 1.68f, a1 = 0.18f * harbourDamp;
    float k2 = 0.290f, w2 = 2.25f, a2 = 0.09f * harbourDamp;
    float k3 = 0.440f, w3 = 2.85f, a3 = 0.05f * harbourDamp;

    float p0 = dot(d0, xz) * k0 + timeSec * w0;
    float p1 = dot(d1, xz) * k1 + timeSec * w1;
    float p2 = dot(d2, xz) * k2 + timeSec * w2;
    float p3 = dot(d3, xz) * k3 + timeSec * w3;

    height = a0 * sin(p0) + a1 * sin(p1) + a2 * sin(p2) + a3 * sin(p3);

    float dHdx = a0 * k0 * d0.x * cos(p0) + a1 * k1 * d1.x * cos(p1) + a2 * k2 * d2.x * cos(p2) + a3 * k3 * d3.x * cos(p3);
    float dHdz = a0 * k0 * d0.y * cos(p0) + a1 * k1 * d1.y * cos(p1) + a2 * k2 * d2.y * cos(p2) + a3 * k3 * d3.y * cos(p3);
    norm = normalize(float3(-dHdx, 1.0f, -dHdz));
    crest = clamp((height - 0.18f * harbourDamp) / max(0.08f, 0.35f * harbourDamp), 0.0f, 1.0f);
}

static inline float Luma(float3 c)
{
    return dot(c, float3(0.299f, 0.587f, 0.114f));
}

// --- PASS 0: 2048x2048 Directional Shadow Map ---
vertex float4 city_shadow_vs(
    CityVSInput input [[stage_in]],
    uint instId [[instance_id]],
    constant CityDrawPushConstants& gPush [[buffer(1)]],
    device const MeshInstance3D* gInstances [[buffer(2)]])
{
    MeshInstance3D inst = gInstances[gPush.BaseInstance + instId];
    float3 instScale = float3(inst.Scale);
    float3 instPos = float3(inst.Position);
    float3 scaled = input.Position * instScale;
    float3 worldPos = RotateByQuat(scaled, inst.RotationQuat) + instPos;
    return gPush.ViewProj * float4(worldPos, 1.0f);
}

// --- PASS 1: Opaque City, Procedural Maldives Sky Dome & Gerstner Ocean ---
vertex CityPSInput city_inst_vs(
    CityVSInput input [[stage_in]],
    uint instId [[instance_id]],
    constant CityDrawPushConstants& gPush [[buffer(1)]],
    device const MeshInstance3D* gInstances [[buffer(2)]])
{
    CityPSInput o;

    if ((gPush.Flags & 4u) != 0u)
    {
        float3 worldPos = input.Position + gPush.CameraPosAndFog.xyz;
        o.ClipPos = gPush.ViewProj * float4(worldPos, 1.0f);
        o.WorldPos = worldPos;
        o.WorldNorm = normalize(input.Position);
        o.Params = float2(0.0f, 0.0f);
        o.BaseCol = float3(1.0f, 1.0f, 1.0f);
        o.InstCol = float3(1.0f, 1.0f, 1.0f);
        return o;
    }

    MeshInstance3D inst = gInstances[gPush.BaseInstance + instId];
    float3 instScale = float3(inst.Scale);
    float3 instPos = float3(inst.Position);

    float3 scaled = input.Position * instScale;
    float3 rotated = RotateByQuat(scaled, inst.RotationQuat);
    float3 worldPos = rotated + instPos;

    float3 invScale = 1.0f / max(fabs(instScale), float3(0.001f));
    float3 worldNorm = normalize(RotateByQuat(input.Normal * invScale, inst.RotationQuat));
    float2 outParams = input.TexCoord;

    if ((gPush.Flags & 2u) != 0u)
    {
        float wh, wc;
        float3 wn;
        EvalOceanWave(worldPos.xz, gPush.TimeSec, wh, wn, wc);
        worldPos.y += wh;
        worldNorm = wn;
        outParams.y = wc;
    }

    o.ClipPos = gPush.ViewProj * float4(worldPos, 1.0f);
    o.WorldPos = worldPos;
    o.WorldNorm = worldNorm;
    o.Params = outParams;
    o.BaseCol = SrgbToLinear(input.Color.rgb);
    o.InstCol = UnpackRgbaLinear(inst.PackedRgba);
    return o;
}

fragment float4 city_inst_ps(
    CityPSInput input [[stage_in]],
    constant CityDrawPushConstants& gPush [[buffer(0)]],
    constant ShadowLightCB& gShadow [[buffer(1)]],
    depth2d<float> gShadowMap [[texture(0)]])
{
    constexpr sampler gLinearClamp(filter::linear, address::clamp_to_edge);
    float3 L = normalize(gPush.SunDirAndIntensity.xyz);

    if ((gPush.Flags & 4u) != 0u)
    {
        float3 skyCol = EvalTropicalSky(normalize(input.WorldNorm), L, gPush.TimeSec);
        return float4(LinearToSrgb(AcesFilm(skyCol)), 1.0f);
    }

    float3 N = normalize(input.WorldNorm);
    float3 camToPos = input.WorldPos - gPush.CameraPosAndFog.xyz;
    float dist = length(camToPos);
    float3 viewRay = camToPos / max(dist, 1e-4f);
    float3 V = -viewRay;

    float shadowVis = SampleShadowVisibility(input.WorldPos, N, gShadow, gShadowMap, gLinearClamp);
    float sunVis = mix(1.0f - gShadow.ShadowParams.z, 1.0f, shadowVis);

    float3 lit;

    if ((gPush.Flags & 2u) != 0u)
    {
        float ex = input.WorldPos.x / 1040.0f;
        float ez = input.WorldPos.z / 720.0f;
        float rad = sqrt(ex * ex + ez * ez);
        float lagoonT = clamp((rad - 0.78f) / 0.88f, 0.0f, 1.0f);

        float3 shallowCol = float3(0.014f, 0.44f, 0.50f);
        float3 midCol     = float3(0.008f, 0.21f, 0.36f);
        float3 deepCol    = float3(0.004f, 0.045f, 0.14f);
        float3 waterBase  = lagoonT < 0.45f
            ? mix(shallowCol, midCol, lagoonT / 0.45f)
            : mix(midCol, deepCol, (lagoonT - 0.45f) / 0.55f);

        float2 p = input.WorldPos.xz;
        float t = gPush.TimeSec;
        float rippleFade = 1.0f / (1.0f + dist * 0.0045f);

        float2 p0 = p * 0.45f + float2(t * 0.52f, t * 0.31f);
        float2 p1 = float2(p.x * 0.82f - p.y * 0.57f, p.x * 0.57f + p.y * 0.82f) * 1.15f + float2(-t * 0.68f, t * 0.44f);
        float2 p2 = float2(p.x * 0.39f + p.y * 0.92f, -p.x * 0.92f + p.y * 0.39f) * 2.75f + float2(t * 0.95f, -t * 0.62f);
        float2 p3 = float2(p.x * 0.71f - p.y * 0.71f, p.x * 0.71f + p.y * 0.71f) * 5.80f + float2(-t * 1.35f, -t * 0.88f);

        float nx = sin(p0.x) * cos(p0.y) * 0.085f
                 + sin(p1.x + cos(p1.y) * 0.5f) * 0.055f
                 + sin(p2.x) * 0.032f
                 + cos(p3.x - p3.y) * 0.018f;
        float nz = cos(p0.y) * sin(p0.x * 0.9f) * 0.085f
                 + cos(p1.y + sin(p1.x) * 0.5f) * 0.055f
                 + cos(p2.y) * 0.032f
                 + sin(p3.x + p3.y) * 0.018f;

        N = normalize(N + float3(nx, 0.0f, nz) * (1.28f * rippleFade));

        float3 H = normalize(L + V);
        float ndl = clamp(dot(N, L), 0.0f, 1.0f);
        float ndv = clamp(dot(N, V), 0.0f, 1.0f);
        float fresnel = 0.03f + 0.97f * pow(1.0f - ndv, 5.0f);

        float3 reflDir = reflect(-V, N);
        reflDir.y = max(reflDir.y, 0.02f);
        float3 skyRefl = EvalTropicalSky(reflDir, L, t);

        float ndh = clamp(dot(N, H), 0.0f, 1.0f);
        float specPin   = pow(ndh, 380.0f) * 5.2f * ndl;
        float specSheen = pow(ndh, 48.0f) * 0.42f * ndl;
        float3 sunGlint = float3(1.0f, 0.92f, 0.74f) * (specPin + specSheen) * sunVis;

        float crest = clamp(input.Params.y, 0.0f, 1.0f);
        float sss = pow(clamp(dot(V, normalize(-L + N * 0.45f)), 0.0f, 1.0f), 3.0f) * (0.25f + crest * 0.95f);
        float3 sssCol = float3(0.03f, 0.58f, 0.52f) * sss * (0.55f + 0.45f * sunVis);

        float foamNoise = ValueNoise2D(p * 0.35f + float2(t * 0.25f, -t * 0.18f));
        float shoreBand = smoothstep(0.76f, 0.825f, rad) * (1.0f - smoothstep(0.835f, 0.93f, rad));
        float foamMask = clamp((crest * 0.52f + shoreBand * 0.88f) * smoothstep(0.28f, 0.78f, foamNoise), 0.0f, 1.0f);

        float3 firePos = float3(24.0f, 5.0f, -472.0f);
        float fDist = length(input.WorldPos - firePos);
        float fAtt = 1.0f / (1.0f + fDist * fDist * 0.0036f);
        float3 fLight = float3(1.0f, 0.40f, 0.07f) * fAtt * (1.75f + 0.38f * sin(t * 9.0f + nx * 9.0f));

        float3 diffuse = waterBase * mix(0.80f, 1.25f, crest) * (0.34f + gPush.SunDirAndIntensity.w * ndl * 0.86f * sunVis) + sssCol;
        lit = mix(diffuse, skyRefl, clamp(fresnel * 0.86f, 0.0f, 1.0f)) + sunGlint + fLight * 0.95f;
        lit = mix(lit, float3(0.86f, 0.93f, 0.96f), foamMask * 0.42f);
    }
    else
    {
        float3 H = normalize(L + V);
        float tintMask = clamp(input.Params.x, 0.0f, 1.0f);
        float metallic = clamp(input.Params.y, 0.0f, 1.0f);

        float3 albedo = mix(input.BaseCol, input.BaseCol * input.InstCol, tintMask);

        float detailFade = 1.0f - smoothstep(140.0f, 260.0f, dist);
        if ((gPush.Flags & 1u) == 0u && tintMask > 0.25f && detailFade > 0.005f)
        {
            float grain = sin(input.WorldPos.x * 0.73f) * cos(input.WorldPos.y * 0.91f) * sin(input.WorldPos.z * 0.67f);
            float floorBand = sin(input.WorldPos.y * 2.1f);
            float cornice = smoothstep(0.68f, 0.96f, floorBand) * 0.075f;
            float windowBand = (1.0f - smoothstep(-0.35f, 0.35f, floorBand)) * smoothstep(0.12f, 0.38f, fabs(sin((input.WorldPos.x + input.WorldPos.z) * 0.92f)));
            float wallMask = clamp(1.0f - fabs(N.y), 0.0f, 1.0f);
            albedo *= (1.0f + grain * 0.045f * detailFade);
            albedo *= (1.0f - (cornice + windowBand * 0.14f) * wallMask * detailFade);
            metallic = clamp(metallic + windowBand * 0.28f * wallMask * detailFade, 0.0f, 1.0f);
        }

        float groundAo = mix(0.60f, 1.0f, smoothstep(0.0f, 5.5f, input.WorldPos.y));
        float hemiAo = mix(0.76f, 1.0f, clamp(N.y * 0.5f + 0.5f, 0.0f, 1.0f));
        float ao = groundAo * hemiAo;

        float ndl = clamp(dot(N, L), 0.0f, 1.0f);
        float sunInt = gPush.SunDirAndIntensity.w;
        float3 sunColor = float3(1.06f, 0.92f, 0.76f) * sunInt;

        float hemi = N.y * 0.5f + 0.5f;
        float3 skyCol = float3(0.42f, 0.70f, 0.98f);
        float3 seaBounce = float3(0.12f, 0.44f, 0.54f);
        float3 ambient = mix(seaBounce, skyCol, hemi) * gPush.FogColorAndAmbient.w * ao;

        float3 firePos = float3(24.0f, 6.0f, -472.0f);
        float3 toFire = firePos - input.WorldPos;
        float fDistSq = dot(toFire, toFire);
        float fNdl = clamp(dot(N, toFire * rsqrt(max(fDistSq, 1.0f))), 0.0f, 1.0f);
        float fAtt = 1.0f / (1.0f + fDistSq * 0.00040f);
        float3 fireBounce = float3(1.0f, 0.44f, 0.12f) * fAtt * fNdl * 1.35f;

        float shininess = mix(24.0f, 96.0f, metallic);
        float specPow = pow(clamp(dot(N, H), 0.0f, 1.0f), shininess);
        float3 specTint = mix(float3(1.0f, 0.95f, 0.86f), albedo, metallic * 0.85f);
        float3 specular = specTint * specPow * mix(0.08f, 1.45f, metallic) * ndl;

        float fresnel = pow(1.0f - clamp(dot(N, V), 0.0f, 1.0f), 4.0f);
        float3 envReflect = skyCol * fresnel * mix(0.03f, 0.38f, metallic) * ao;

        lit = albedo * (ambient + sunColor * ndl * sunVis + fireBounce) + specular * sunVis + envReflect;
    }

    float fogDensity = gPush.CameraPosAndFog.w;
    float heightFalloff = exp(-max(0.0f, input.WorldPos.y) * 0.008f);
    float fogFactor = clamp((1.0f - exp(-dist * fogDensity * mix(0.65f, 1.15f, heightFalloff))) * 0.95f, 0.0f, 1.0f);
    float3 fogCol = EvalTropicalSky(viewRay, L, gPush.TimeSec);
    float3 finalLin = mix(lit, fogCol, fogFactor);
    float3 mapped = AcesFilm(finalLin);
    return float4(LinearToSrgb(mapped), 1.0f);
}

// --- PASS 2a/2b: Volumetric Flames/Smoke & Rising Heat-Convection Plumes ---
vertex VfxPSInput city_vfx_vs(
    uint vertId [[vertex_id]],
    uint instId [[instance_id]],
    constant VfxPushConstants& gVfx [[buffer(0)]],
    device const VfxParticle3D* gParticles [[buffer(1)]])
{
    constexpr float2 kCorners[6] = {
        float2(-0.5f, -0.5f), float2( 0.5f, -0.5f), float2( 0.5f,  0.5f),
        float2(-0.5f, -0.5f), float2( 0.5f,  0.5f), float2(-0.5f,  0.5f)
    };
    constexpr float2 kUvs[6] = {
        float2(0.0f, 1.0f), float2(1.0f, 1.0f), float2(1.0f, 0.0f),
        float2(0.0f, 1.0f), float2(1.0f, 0.0f), float2(0.0f, 0.0f)
    };

    VfxParticle3D p = gParticles[gVfx.BaseParticle + instId];
    float2 c = kCorners[vertId];
    float stretch = (p.Kind > 0.5f) ? 1.85f : mix(1.45f, 1.15f, p.AgeNorm);

    float3 right = gVfx.CameraRightAndTime.xyz * (p.Size * c.x);
    float3 up = gVfx.CameraUpAndStrength.xyz * (p.Size * stretch * c.y);
    float3 worldPos = float3(p.Position) + right + up;

    VfxPSInput o;
    o.ClipPos = gVfx.ViewProj * float4(worldPos, 1.0f);
    o.Uv = kUvs[vertId];
    o.Params = float4(p.AgeNorm, p.Temperature, p.Kind, p.Seed);
    return o;
}

fragment float4 city_vfx_flame_ps(
    VfxPSInput input [[stage_in]],
    constant VfxPushConstants& gVfx [[buffer(0)]])
{
    float2 q = input.Uv * 2.0f - 1.0f;
    float t = gVfx.CameraRightAndTime.w;
    float age = clamp(input.Params.x, 0.0f, 1.0f);
    float temp = clamp(input.Params.y, 0.0f, 1.0f);
    float seed = input.Params.w;

    float2 nUv = float2(q.x * 2.6f + seed * 7.1f, q.y * 2.8f + t * 3.8f + seed * 3.7f);
    float turb = VfxSmoothNoise(nUv) * 0.65f + VfxSmoothNoise(nUv * 2.3f + float2(1.7f, t * 2.2f)) * 0.35f;

    float widthScale = mix(1.0f, 1.95f, age * (1.0f - temp));
    float dist = length(float2(q.x * widthScale, q.y));
    float edge = 1.0f - smoothstep(0.14f, 0.90f, dist - (turb - 0.44f) * 0.58f);
    if (edge <= 0.005f) discard_fragment();

    float heat = clamp(temp * (1.20f - dist * 0.58f) + (turb - 0.48f) * 0.42f, 0.0f, 1.0f);
    float3 smokeCol = float3(0.11f, 0.10f, 0.12f);
    float3 redCol   = float3(0.95f, 0.20f, 0.02f);
    float3 orgCol   = float3(1.08f, 0.54f, 0.08f);
    float3 coreCol  = float3(1.35f, 1.18f, 0.82f);

    float3 col = heat < 0.30f
        ? mix(smokeCol, redCol, heat / 0.30f)
        : heat < 0.65f
            ? mix(redCol, orgCol, (heat - 0.30f) / 0.35f)
            : mix(orgCol, coreCol, (heat - 0.65f) / 0.35f);

    float fade = (1.0f - smoothstep(0.58f, 1.0f, age)) * smoothstep(0.0f, 0.07f, age + 0.04f);
    float alpha = clamp(edge * fade * mix(0.16f, 0.50f, temp), 0.0f, 1.0f);
    return float4(col, alpha);
}

fragment float4 city_vfx_heat_ps(
    VfxPSInput input [[stage_in]],
    constant VfxPushConstants& gVfx [[buffer(0)]])
{
    float2 q = input.Uv * 2.0f - 1.0f;
    float t = gVfx.CameraRightAndTime.w;
    float age = clamp(input.Params.x, 0.0f, 1.0f);
    float strength = clamp(input.Params.y, 0.0f, 1.0f);
    float seed = input.Params.w;

    float r = length(q);
    float mask = (1.0f - smoothstep(0.08f, 0.98f, r)) * (1.0f - smoothstep(0.55f, 1.0f, age));
    if (mask <= 0.005f) discard_fragment();

    float2 nUv = float2(q.x * 4.2f + seed * 11.0f, q.y * 5.2f + t * 6.0f + seed * 5.0f);
    float wave = sin(q.y * 10.0f + t * 8.5f + seed * 12.0f) * 0.35f;
    float nx = (VfxSmoothNoise(nUv) - 0.5f) + wave;
    float ny = (VfxSmoothNoise(nUv + float2(7.3f, 13.1f)) - 0.5f) + wave * 0.45f;

    float du = 0.5f + nx * mask * strength;
    float dv = 0.5f + ny * mask * strength;
    return float4(clamp(du, 0.0f, 1.0f), clamp(dv, 0.0f, 1.0f), mask * strength, mask * 0.65f);
}

// --- PASS 3: Full-Screen FXAA 3.11 Console & Heat Refraction Composite ---
vertex PostPSInput city_post_vs(uint vertId [[vertex_id]])
{
    float2 uv = float2(float((vertId << 1u) & 2u), float(vertId & 2u));
    PostPSInput o;
    o.Uv = uv;
    o.ClipPos = float4(uv.x * 2.0f - 1.0f, 1.0f - uv.y * 2.0f, 0.0f, 1.0f);
    return o;
}

fragment float4 city_post_ps(
    PostPSInput input [[stage_in]],
    constant PostHeatPushConstants& gPost [[buffer(0)]],
    texture2d<float> gSceneColor [[texture(0)]],
    texture2d<float> gHeatMask [[texture(1)]])
{
    constexpr sampler gLinearClamp(filter::linear, address::clamp_to_edge);
    float2 uv = input.Uv;
    float2 texSize = float2(float(gSceneColor.get_width()), float(gSceneColor.get_height()));
    float2 invRes = 1.0f / max(texSize, float2(1.0f));

    float4 heat = gHeatMask.sample(gLinearClamp, uv);
    float mask = clamp(heat.b, 0.0f, 1.0f);

    float2 offset = (heat.rg - 0.5f) * 2.0f * gPost.HeatStrength;

    if (gPost.HorizonShimmer > 0.0001f)
    {
        float hBand = smoothstep(0.32f, 0.50f, uv.y) * (1.0f - smoothstep(0.50f, 0.72f, uv.y));
        float wave = sin(uv.y * 140.0f + gPost.TimeSec * 6.5f + sin(uv.x * 48.0f) * 2.0f);
        offset.x += wave * hBand * gPost.HorizonShimmer;
    }

    float2 sampleUv = clamp(uv + offset, float2(0.001f), float2(0.999f));

    float2 d = invRes * 0.5f;
    float3 rgbNW = gSceneColor.sample(gLinearClamp, clamp(sampleUv + float2(-d.x, -d.y), float2(0.001f), float2(0.999f))).rgb;
    float3 rgbNE = gSceneColor.sample(gLinearClamp, clamp(sampleUv + float2( d.x, -d.y), float2(0.001f), float2(0.999f))).rgb;
    float3 rgbSW = gSceneColor.sample(gLinearClamp, clamp(sampleUv + float2(-d.x,  d.y), float2(0.001f), float2(0.999f))).rgb;
    float3 rgbSE = gSceneColor.sample(gLinearClamp, clamp(sampleUv + float2( d.x,  d.y), float2(0.001f), float2(0.999f))).rgb;
    float3 rgbM  = gSceneColor.sample(gLinearClamp, sampleUv).rgb;

    float lNW = Luma(rgbNW);
    float lNE = Luma(rgbNE);
    float lSW = Luma(rgbSW);
    float lSE = Luma(rgbSE);
    float lM  = Luma(rgbM);

    float lumaMin = min(lM, min(min(lNW, lNE), min(lSW, lSE)));
    float lumaMax = max(lM, max(max(lNW, lNE), max(lSW, lSE)));

    float2 dir;
    dir.x = -((lNW + lNE) - (lSW + lSE));
    dir.y =  ((lNW + lSW) - (lNE + lSE));

    float dirReduce = max((lNW + lNE + lSW + lSE) * (0.25f * 0.125f), 1.0f / 128.0f);
    float rcpDirMin = 1.0f / (min(fabs(dir.x), fabs(dir.y)) + dirReduce);
    dir = clamp(dir * rcpDirMin, float2(-4.0f), float2(4.0f)) * invRes;

    float3 rgbA = 0.5f * (
        gSceneColor.sample(gLinearClamp, clamp(sampleUv + dir * (1.0f / 3.0f - 0.5f), float2(0.001f), float2(0.999f))).rgb +
        gSceneColor.sample(gLinearClamp, clamp(sampleUv + dir * (2.0f / 3.0f - 0.5f), float2(0.001f), float2(0.999f))).rgb);
    float3 rgbB = rgbA * 0.5f + 0.25f * (
        gSceneColor.sample(gLinearClamp, clamp(sampleUv + dir * -0.5f, float2(0.001f), float2(0.999f))).rgb +
        gSceneColor.sample(gLinearClamp, clamp(sampleUv + dir *  0.5f, float2(0.001f), float2(0.999f))).rgb);

    float lB = Luma(rgbB);
    float3 col = (lB < lumaMin || lB > lumaMax) ? rgbA : rgbB;

    if (mask > 0.02f)
    {
        float2 ca = offset * gPost.ChromaticSplit;
        float3 splitCol;
        splitCol.r = gSceneColor.sample(gLinearClamp, clamp(sampleUv + ca, float2(0.001f), float2(0.999f))).r;
        splitCol.g = rgbM.g;
        splitCol.b = gSceneColor.sample(gLinearClamp, clamp(sampleUv - ca, float2(0.001f), float2(0.999f))).b;
        col = mix(col, splitCol, clamp(mask * 1.6f, 0.0f, 1.0f));
    }

    float3 avg = (rgbNW + rgbNE + rgbSW + rgbSE + rgbM) * 0.2f;
    col += max(avg - 0.82f, float3(0.0f)) * 0.28f * float3(1.06f, 0.96f, 0.82f);
    col += float3(0.04f, 0.02f, 0.0f) * mask * 0.45f;

    float2 p = uv * 2.0f - 1.0f;
    float vig = 1.0f - 0.11f * dot(p, p);
    col *= clamp(vig, 0.0f, 1.0f);

    return float4(clamp(col, 0.0f, 1.0f), 1.0f);
}
