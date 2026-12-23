// city_instanced.hlsl
// Pillar 19 Phase 2 / 2b / 2d — Real-time GPU-instanced 3D city, procedural Maldives sky/clouds,
// animated 4-wave Gerstner ocean with 4-octave capillary normals & Fresnel sky reflections,
// ground contact AO, architectural floor-band detail, and aerial perspective.
// Shared ABI: MeshInstance3D (48 B), CityDrawPushConstants (128 B), Vertex3D (36 B).

struct MeshInstance3D
{
    float3 Position;
    uint   PackedRgba;
    float4 RotationQuat; // (x, y, z, w)
    float3 Scale;
    uint   LodAndFlags;
};

struct CityDrawPushConstants
{
    row_major float4x4 ViewProj;
    float4 CameraPosAndFog;    // xyz = camera world pos, w = exponential fog density
    float4 SunDirAndIntensity; // xyz = normalized sun dir (toward sun), w = intensity
    float4 FogColorAndAmbient; // rgb = linear coastal horizon fog, w = ambient lift
    uint   BaseInstance;
    uint   Flags;              // bit 0: skip stucco grain, bit 1: animated Gerstner ocean, bit 2: sky dome
    float  TimeSec;
    float  Pad0;
};

struct ShadowLightCB
{
    row_major float4x4 LightViewProj;
    float4 ShadowParams; // x = texelSize (1/2048), y = bias, z = strength, w = enabled (0 or 1)
};

#ifdef __spirv__
[[vk::push_constant]]
ConstantBuffer<CityDrawPushConstants> gPush;

[[vk::binding(0, 0)]]
StructuredBuffer<MeshInstance3D> gInstances;

[[vk::binding(1, 0)]]
ConstantBuffer<ShadowLightCB> gShadow;

[[vk::binding(2, 0)]]
Texture2D<float> gShadowMap;

[[vk::binding(3, 0)]]
SamplerState gShadowSampler;
#else
cbuffer CityDrawCB : register(b0)
{
    CityDrawPushConstants gPush;
};

cbuffer ShadowCB : register(b1)
{
    ShadowLightCB gShadow;
};

StructuredBuffer<MeshInstance3D> gInstances : register(t0);
Texture2D<float> gShadowMap : register(t1);
SamplerState gShadowSampler : register(s0);
#endif

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float2 TexCoord : TEXCOORD0; // x = tintMask (1 for facade_tint), y = metallic
    float4 Color    : COLOR0;    // RGBA8 UNORM sRGB vertex color
    uint   InstId   : SV_InstanceID;
};

struct PSInput
{
    float4 ClipPos   : SV_POSITION;
    float3 WorldPos  : TEXCOORD0;
    float3 WorldNorm : TEXCOORD1;
    float2 Params    : TEXCOORD2; // x = tintMask, y = metallic (or wave crest in ocean mode)
    float3 BaseCol   : COLOR0;    // linear RGB vertex color
    float3 InstCol   : COLOR1;    // linear RGB instance tint
};

float3 SrgbToLinear(float3 c)
{
    return pow(max(c, 0.0), 2.2);
}

float3 LinearToSrgb(float3 c)
{
    return pow(max(c, 0.0), 1.0 / 2.2);
}

float3 UnpackRgbaLinear(uint packed)
{
    float r = (float)((packed >>  0) & 0xFFu) * (1.0 / 255.0);
    float g = (float)((packed >>  8) & 0xFFu) * (1.0 / 255.0);
    float b = (float)((packed >> 16) & 0xFFu) * (1.0 / 255.0);
    return SrgbToLinear(float3(r, g, b));
}

float3 RotateByQuat(float3 v, float4 q)
{
    float3 t = 2.0 * cross(q.xyz, v);
    return v + q.w * t + cross(q.xyz, t);
}

float3 AcesFilm(float3 x)
{
    const float a = 2.51;
    const float b = 0.03;
    const float c = 2.43;
    const float d = 0.59;
    const float e = 0.14;
    return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
}

float Hash21(float2 p)
{
    p = frac(p * float2(127.1, 311.7));
    p += dot(p, p + 34.53);
    return frac(p.x * p.y);
}

float ValueNoise2D(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = Hash21(i);
    float b = Hash21(i + float2(1.0, 0.0));
    float c = Hash21(i + float2(0.0, 1.0));
    float d = Hash21(i + float2(1.0, 1.0));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float CloudFbm(float2 p)
{
    float v = 0.62 * ValueNoise2D(p);
    p = float2(p.x * 1.62 - p.y * 1.18, p.x * 1.18 + p.y * 1.62) + float2(11.3, 7.1);
    v += 0.38 * ValueNoise2D(p);
    return v;
}

// Procedural tropical Maldives sky dome with Mie sun scattering & 2-octave cumulus wisps.
float3 EvalTropicalSky(float3 rayDir, float3 sunDir, float timeSec)
{
    float3 d = normalize(rayDir);
    float up = saturate(d.y);
    float sunAmt = max(dot(d, sunDir), 0.0);

    float3 zenith  = float3(0.055, 0.21, 0.56);
    float3 midSky  = float3(0.20, 0.52, 0.84);
    float3 horizon = lerp(float3(0.64, 0.80, 0.90), float3(0.96, 0.82, 0.64), pow(sunAmt, 2.2) * 0.65);

    float3 sky = up < 0.38
        ? lerp(horizon, midSky, smoothstep(0.0, 0.38, up))
        : lerp(midSky, zenith, smoothstep(0.38, 1.0, up));

    // Below horizon reflects calm turquoise haze for seamless distance blending.
    if (d.y < 0.0)
    {
        sky = lerp(horizon, float3(0.06, 0.24, 0.38), saturate(-d.y * 4.0));
    }

    // Smooth Mie scattering halo + crisp solar disc.
    float haloWide  = pow(sunAmt, 12.0) * 0.28;
    float haloTight = pow(sunAmt, 160.0) * 0.95;
    float sunDisc   = smoothstep(0.9992, 0.99975, sunAmt) * 6.5;
    sky += float3(1.0, 0.84, 0.58) * haloWide + float3(1.0, 0.93, 0.78) * (haloTight + sunDisc);

    // Soft 2-octave cumulus wisps projected onto high curved cloud deck.
    float cloudMask = smoothstep(0.02, 0.22, d.y);
    if (cloudMask > 0.002)
    {
        float2 cuv = d.xz / max(0.09, d.y + 0.16);
        float drift = timeSec * 0.012;
        float n = CloudFbm(cuv * 1.15 + float2(drift, drift * 0.45));
        float density = smoothstep(0.50, 0.78, n) * cloudMask * 0.78;

        // Sunlit top vs pale cool blue underside approximation.
        float litShift = CloudFbm((cuv + sunDir.xz * 0.07) * 1.15 + float2(drift, drift * 0.45));
        float topLit = saturate((n - litShift) * 2.6 + 0.58 + pow(sunAmt, 3.0) * 0.32);
        float3 cShadow = float3(0.58, 0.70, 0.84);
        float3 cBright = float3(1.18, 1.10, 0.98) + float3(0.45, 0.28, 0.10) * pow(sunAmt, 5.0);
        float3 cloudCol = lerp(cShadow, cBright, topLit);
        sky = lerp(sky, cloudCol, density);
    }

    return sky;
}

// 3x3 PCF directional shadow visibility (1.0 = fully lit, 0.0 = shadowed).
float SampleShadowVisibility(float3 worldPos, float3 worldNorm)
{
    if (gShadow.ShadowParams.w < 0.5) return 1.0;

    float4 clip = mul(float4(worldPos + worldNorm * 0.45, 1.0), gShadow.LightViewProj);
    if (clip.w <= 1e-5) return 1.0;
    float3 ndc = clip.xyz / clip.w;
    if (ndc.z < 0.0 || ndc.z > 1.0) return 1.0;

    float edge = max(abs(ndc.x), abs(ndc.y));
    if (edge > 0.99) return 1.0;

    float2 uv = float2(ndc.x * 0.5 + 0.5, 0.5 - ndc.y * 0.5);
    float texel = gShadow.ShadowParams.x;
    float bias = gShadow.ShadowParams.y;
    float cmpZ = ndc.z - bias;

    float sum = 0.0;
    [unroll]
    for (int oy = -1; oy <= 1; oy++)
    {
        [unroll]
        for (int ox = -1; ox <= 1; ox++)
        {
            float d = gShadowMap.SampleLevel(gShadowSampler, uv + float2(ox, oy) * texel, 0.0);
            sum += (cmpZ <= d) ? 1.0 : 0.0;
        }
    }
    float pcf = sum * (1.0 / 9.0);
    float fade = smoothstep(0.98, 0.82, edge);
    return lerp(1.0, pcf, fade);
}

// 4-wave Gerstner displacement matching CityTrafficSystem.SampleOceanWave identically.
void EvalOceanWave(float2 xz, float timeSec, out float height, out float3 norm, out float crest)
{
    // Calm waves inside the sheltered north harbour basin.
    float dxH = max(0.0, abs(xz.x) - 210.0);
    float dzH = (xz.y < -390.0 && xz.y > -640.0) ? 0.0 : min(abs(xz.y + 390.0), abs(xz.y + 640.0));
    float harbourDist = sqrt(dxH * dxH + dzH * dzH);
    float harbourDamp = lerp(0.32, 1.0, saturate(harbourDist / 90.0));

    float2 d0 = float2( 0.84,  0.54);
    float2 d1 = float2(-0.42,  0.91);
    float2 d2 = float2( 0.94, -0.34);
    float2 d3 = float2(-0.78, -0.63);

    float k0 = 0.085, w0 = 1.15, a0 = 0.34 * harbourDamp;
    float k1 = 0.165, w1 = 1.68, a1 = 0.18 * harbourDamp;
    float k2 = 0.290, w2 = 2.25, a2 = 0.09 * harbourDamp;
    float k3 = 0.440, w3 = 2.85, a3 = 0.05 * harbourDamp;

    float p0 = dot(d0, xz) * k0 + timeSec * w0;
    float p1 = dot(d1, xz) * k1 + timeSec * w1;
    float p2 = dot(d2, xz) * k2 + timeSec * w2;
    float p3 = dot(d3, xz) * k3 + timeSec * w3;

    height = a0 * sin(p0) + a1 * sin(p1) + a2 * sin(p2) + a3 * sin(p3);

    float dHdx = a0 * k0 * d0.x * cos(p0) + a1 * k1 * d1.x * cos(p1) + a2 * k2 * d2.x * cos(p2) + a3 * k3 * d3.x * cos(p3);
    float dHdz = a0 * k0 * d0.y * cos(p0) + a1 * k1 * d1.y * cos(p1) + a2 * k2 * d2.y * cos(p2) + a3 * k3 * d3.y * cos(p3);
    norm = normalize(float3(-dHdx, 1.0, -dHdz));
    crest = saturate((height - 0.18 * harbourDamp) / max(0.08, 0.35 * harbourDamp));
}

PSInput VSMain(VSInput input)
{
    PSInput o;

    // Camera-locked procedural sky dome (Flags bit 2).
    if ((gPush.Flags & 4u) != 0u)
    {
        float3 worldPos = input.Position + gPush.CameraPosAndFog.xyz;
        o.ClipPos = mul(float4(worldPos, 1.0), gPush.ViewProj);
        o.WorldPos = worldPos;
        o.WorldNorm = normalize(input.Position);
        o.Params = float2(0.0, 0.0);
        o.BaseCol = float3(1.0, 1.0, 1.0);
        o.InstCol = float3(1.0, 1.0, 1.0);
        return o;
    }

    MeshInstance3D inst = gInstances[gPush.BaseInstance + input.InstId];

    float3 scaled = input.Position * inst.Scale;
    float3 rotated = RotateByQuat(scaled, inst.RotationQuat);
    float3 worldPos = rotated + inst.Position;

    float3 invScale = 1.0 / max(abs(inst.Scale), float3(0.001, 0.001, 0.001));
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

    o.ClipPos = mul(float4(worldPos, 1.0), gPush.ViewProj);
    o.WorldPos = worldPos;
    o.WorldNorm = worldNorm;
    o.Params = outParams;
    o.BaseCol = SrgbToLinear(input.Color.rgb);
    o.InstCol = UnpackRgbaLinear(inst.PackedRgba);
    return o;
}

float4 PSMain(PSInput input) : SV_TARGET
{
    float3 L = normalize(gPush.SunDirAndIntensity.xyz);

    // Sky dome renders directly without shadows or fog.
    if ((gPush.Flags & 4u) != 0u)
    {
        float3 skyCol = EvalTropicalSky(normalize(input.WorldNorm), L, gPush.TimeSec);
        return float4(LinearToSrgb(AcesFilm(skyCol)), 1.0);
    }

    float3 N = normalize(input.WorldNorm);
    float3 camToPos = input.WorldPos - gPush.CameraPosAndFog.xyz;
    float dist = length(camToPos);
    float3 viewRay = camToPos / max(dist, 1e-4);
    float3 V = -viewRay;

    float shadowVis = SampleShadowVisibility(input.WorldPos, N);
    float sunVis = lerp(1.0 - gShadow.ShadowParams.z, 1.0, shadowVis);

    float3 lit;

    if ((gPush.Flags & 2u) != 0u)
    {
        // Tropical Indian Ocean: luminous reef turquoise -> jewel cyan -> deep sapphire.
        float ex = input.WorldPos.x / 1040.0;
        float ez = input.WorldPos.z / 720.0;
        float rad = sqrt(ex * ex + ez * ez);
        float lagoonT = saturate((rad - 0.78) / 0.88);

        float3 shallowCol = float3(0.014, 0.44, 0.50);
        float3 midCol     = float3(0.008, 0.21, 0.36);
        float3 deepCol    = float3(0.004, 0.045, 0.14);
        float3 waterBase  = lagoonT < 0.45
            ? lerp(shallowCol, midCol, lagoonT / 0.45)
            : lerp(midCol, deepCol, (lagoonT - 0.45) / 0.55);

        // 4-octave rotated-domain capillary normal perturbation, distance-attenuated to prevent sparkle aliasing.
        float2 p = input.WorldPos.xz;
        float t = gPush.TimeSec;
        float rippleFade = 1.0 / (1.0 + dist * 0.0045);

        float2 p0 = p * 0.45 + float2(t * 0.52, t * 0.31);
        float2 p1 = float2(p.x * 0.82 - p.y * 0.57, p.x * 0.57 + p.y * 0.82) * 1.15 + float2(-t * 0.68, t * 0.44);
        float2 p2 = float2(p.x * 0.39 + p.y * 0.92, -p.x * 0.92 + p.y * 0.39) * 2.75 + float2(t * 0.95, -t * 0.62);
        float2 p3 = float2(p.x * 0.71 - p.y * 0.71, p.x * 0.71 + p.y * 0.71) * 5.80 + float2(-t * 1.35, -t * 0.88);

        float nx = sin(p0.x) * cos(p0.y) * 0.085
                 + sin(p1.x + cos(p1.y) * 0.5) * 0.055
                 + sin(p2.x) * 0.032
                 + cos(p3.x - p3.y) * 0.018;
        float nz = cos(p0.y) * sin(p0.x * 0.9) * 0.085
                 + cos(p1.y + sin(p1.x) * 0.5) * 0.055
                 + cos(p2.y) * 0.032
                 + sin(p3.x + p3.y) * 0.018;

        N = normalize(N + float3(nx, 0.0, nz) * (1.28 * rippleFade));

        float3 H = normalize(L + V);
        float ndl = saturate(dot(N, L));
        float ndv = saturate(dot(N, V));
        float fresnel = 0.03 + 0.97 * pow(1.0 - ndv, 5.0);

        // Reflect actual procedural tropical sky & cumulus clouds.
        float3 reflDir = reflect(-V, N);
        reflDir.y = max(reflDir.y, 0.02);
        float3 skyRefl = EvalTropicalSky(reflDir, L, t);

        // Dual-lobe solar glitter: crisp pinpoint sparkle + warm broad sheen.
        float ndh = saturate(dot(N, H));
        float specPin   = pow(ndh, 380.0) * 5.2 * ndl;
        float specSheen = pow(ndh, 48.0) * 0.42 * ndl;
        float3 sunGlint = float3(1.0, 0.92, 0.74) * (specPin + specSheen) * sunVis;

        // Subtle subsurface emerald glow through thin sun-backlit wave crests.
        float crest = saturate(input.Params.y);
        float sss = pow(saturate(dot(V, normalize(-L + N * 0.45))), 3.0) * (0.25 + crest * 0.95);
        float3 sssCol = float3(0.03, 0.58, 0.52) * sss * (0.55 + 0.45 * sunVis);

        // Organic noise-modulated shoreline & wave-crest seafoam.
        float foamNoise = ValueNoise2D(p * 0.35 + float2(t * 0.25, -t * 0.18));
        float shoreBand = smoothstep(0.76, 0.825, rad) * (1.0 - smoothstep(0.835, 0.93, rad));
        float foamMask = saturate((crest * 0.52 + shoreBand * 0.88) * smoothstep(0.28, 0.78, foamNoise));

        // Localized warm flickering harbour firelight reflecting right around the barge at (24, 5, -472).
        float3 firePos = float3(24.0, 5.0, -472.0);
        float fDist = length(input.WorldPos - firePos);
        float fAtt = 1.0 / (1.0 + fDist * fDist * 0.0036);
        float3 fLight = float3(1.0, 0.40, 0.07) * fAtt * (1.75 + 0.38 * sin(t * 9.0 + nx * 9.0));

        float3 diffuse = waterBase * lerp(0.80, 1.25, crest) * (0.34 + gPush.SunDirAndIntensity.w * ndl * 0.86 * sunVis) + sssCol;
        lit = lerp(diffuse, skyRefl, saturate(fresnel * 0.86)) + sunGlint + fLight * 0.95;
        lit = lerp(lit, float3(0.86, 0.93, 0.96), foamMask * 0.42);
    }
    else
    {
        float3 H = normalize(L + V);
        float tintMask = saturate(input.Params.x);
        float metallic = saturate(input.Params.y);

        float3 albedo = lerp(input.BaseCol, input.BaseCol * input.InstCol, tintMask);

        // Distance-faded procedural architectural floor-band cornice & stucco detail on tinted facades.
        float detailFade = 1.0 - smoothstep(140.0, 260.0, dist);
        if ((gPush.Flags & 1u) == 0u && tintMask > 0.25 && detailFade > 0.005)
        {
            float grain = sin(input.WorldPos.x * 0.73) * cos(input.WorldPos.y * 0.91) * sin(input.WorldPos.z * 0.67);
            float floorBand = sin(input.WorldPos.y * 2.1);
            float cornice = smoothstep(0.68, 0.96, floorBand) * 0.075;
            float windowBand = (1.0 - smoothstep(-0.35, 0.35, floorBand)) * smoothstep(0.12, 0.38, abs(sin((input.WorldPos.x + input.WorldPos.z) * 0.92)));
            float wallMask = saturate(1.0 - abs(N.y));
            albedo *= (1.0 + grain * 0.045 * detailFade);
            albedo *= (1.0 - (cornice + windowBand * 0.14) * wallMask * detailFade);
            metallic = saturate(metallic + windowBand * 0.28 * wallMask * detailFade);
        }

        // Ground contact AO + subtle hemisphere normal AO for cinema-like grounded depth.
        float groundAo = lerp(0.60, 1.0, smoothstep(0.0, 5.5, input.WorldPos.y));
        float hemiAo = lerp(0.76, 1.0, saturate(N.y * 0.5 + 0.5));
        float ao = groundAo * hemiAo;

        float ndl = saturate(dot(N, L));
        float sunInt = gPush.SunDirAndIntensity.w;
        float3 sunColor = float3(1.06, 0.92, 0.76) * sunInt;

        float hemi = N.y * 0.5 + 0.5;
        float3 skyCol = float3(0.42, 0.70, 0.98);
        float3 seaBounce = float3(0.12, 0.44, 0.54);
        float3 ambient = lerp(seaBounce, skyCol, hemi) * gPush.FogColorAndAmbient.w * ao;

        // Warm harbour fire bounce on nearby quays, boats & facades.
        float3 firePos = float3(24.0, 6.0, -472.0);
        float3 toFire = firePos - input.WorldPos;
        float fDistSq = dot(toFire, toFire);
        float fNdl = saturate(dot(N, toFire * rsqrt(max(fDistSq, 1.0))));
        float fAtt = 1.0 / (1.0 + fDistSq * 0.00040);
        float3 fireBounce = float3(1.0, 0.44, 0.12) * fAtt * fNdl * 1.35;

        float shininess = lerp(24.0, 96.0, metallic);
        float specPow = pow(saturate(dot(N, H)), shininess);
        float3 specTint = lerp(float3(1.0, 0.95, 0.86), albedo, metallic * 0.85);
        float3 specular = specTint * specPow * lerp(0.08, 1.45, metallic) * ndl;

        float fresnel = pow(1.0 - saturate(dot(N, V)), 4.0);
        float3 envReflect = skyCol * fresnel * lerp(0.03, 0.38, metallic) * ao;

        lit = albedo * (ambient + sunColor * ndl * sunVis + fireBounce) + specular * sunVis + envReflect;
    }

    // Aerial perspective blended seamlessly into the procedural sky horizon with height falloff.
    float fogDensity = gPush.CameraPosAndFog.w;
    float heightFalloff = exp(-max(0.0, input.WorldPos.y) * 0.008);
    float fogFactor = saturate((1.0 - exp(-dist * fogDensity * lerp(0.65, 1.15, heightFalloff))) * 0.95);
    float3 fogCol = EvalTropicalSky(viewRay, L, gPush.TimeSec);
    float3 finalLin = lerp(lit, fogCol, fogFactor);
    float3 mapped = AcesFilm(finalLin);
    return float4(LinearToSrgb(mapped), 1.0);
}
