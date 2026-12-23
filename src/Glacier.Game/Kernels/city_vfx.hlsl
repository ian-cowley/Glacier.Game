// city_vfx.hlsl
// Pillar 19 Phase 2b — GPU camera-facing volumetric flame/smoke & rising heat-convection plumes.
// Shared ABI: VfxParticle3D (48 B), VfxPushConstants (128 B).

struct VfxParticle3D
{
    float3 Position;
    uint   PackedRgba;
    float3 AxisOrVel;
    float  Size;
    float  AgeNorm;     // 0 = birth, 1 = dead
    float  Temperature; // 1 = white-yellow core, 0.5 = orange flame, 0 = dark smoke
    float  Kind;        // 0 = flame/smoke, 1 = heat distortion plume
    float  Seed;
};

struct VfxPushConstants
{
    row_major float4x4 ViewProj;
    float4 CameraRightAndTime;
    float4 CameraUpAndStrength;
    float4 CameraPosAndPad;
    uint   BaseParticle;
    uint   Flags;
    float  Pad0;
    float  Pad1;
};

#ifdef __spirv__
[[vk::push_constant]]
ConstantBuffer<VfxPushConstants> gVfx;

[[vk::binding(0, 0)]]
StructuredBuffer<VfxParticle3D> gParticles;
#else
cbuffer VfxCB : register(b0)
{
    VfxPushConstants gVfx;
};

StructuredBuffer<VfxParticle3D> gParticles : register(t0);
#endif

struct PSInput
{
    float4 ClipPos : SV_POSITION;
    float2 Uv      : TEXCOORD0;
    float4 Params  : TEXCOORD1; // x = ageNorm, y = temp, z = kind, w = seed
};

PSInput VSMain(uint vertId : SV_VertexID, uint instId : SV_InstanceID)
{
    static const float2 kCorners[6] = {
        float2(-0.5, -0.5), float2( 0.5, -0.5), float2( 0.5,  0.5),
        float2(-0.5, -0.5), float2( 0.5,  0.5), float2(-0.5,  0.5)
    };
    static const float2 kUvs[6] = {
        float2(0.0, 1.0), float2(1.0, 1.0), float2(1.0, 0.0),
        float2(0.0, 1.0), float2(1.0, 0.0), float2(0.0, 0.0)
    };

    VfxParticle3D p = gParticles[gVfx.BaseParticle + instId];
    float2 c = kCorners[vertId];
    float stretch = (p.Kind > 0.5) ? 1.85 : lerp(1.45, 1.15, p.AgeNorm);

    float3 right = gVfx.CameraRightAndTime.xyz * (p.Size * c.x);
    float3 up = gVfx.CameraUpAndStrength.xyz * (p.Size * stretch * c.y);
    float3 worldPos = p.Position + right + up;

    PSInput o;
    o.ClipPos = mul(float4(worldPos, 1.0), gVfx.ViewProj);
    o.Uv = kUvs[vertId];
    o.Params = float4(p.AgeNorm, p.Temperature, p.Kind, p.Seed);
    return o;
}

float Hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float SmoothNoise(float2 p)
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

float4 PSFlame(PSInput input) : SV_TARGET
{
    float2 q = input.Uv * 2.0 - 1.0;
    float t = gVfx.CameraRightAndTime.w;
    float age = saturate(input.Params.x);
    float temp = saturate(input.Params.y);
    float seed = input.Params.w;

    float2 nUv = float2(q.x * 2.6 + seed * 7.1, q.y * 2.8 + t * 3.8 + seed * 3.7);
    float turb = SmoothNoise(nUv) * 0.65 + SmoothNoise(nUv * 2.3 + float2(1.7, t * 2.2)) * 0.35;

    float widthScale = lerp(1.0, 1.95, age * (1.0 - temp));
    float dist = length(float2(q.x * widthScale, q.y));
    float edge = 1.0 - smoothstep(0.14, 0.90, dist - (turb - 0.44) * 0.58);
    if (edge <= 0.005) discard;

    // Blackbody fire ramp: bright white-gold core -> vivid orange -> crimson -> dark smoky tips.
    float heat = saturate(temp * (1.20 - dist * 0.58) + (turb - 0.48) * 0.42);
    float3 smokeCol = float3(0.11, 0.10, 0.12);
    float3 redCol   = float3(0.95, 0.20, 0.02);
    float3 orgCol   = float3(1.08, 0.54, 0.08);
    float3 coreCol  = float3(1.35, 1.18, 0.82);

    float3 col = heat < 0.30
        ? lerp(smokeCol, redCol, heat / 0.30)
        : heat < 0.65
            ? lerp(redCol, orgCol, (heat - 0.30) / 0.35)
            : lerp(orgCol, coreCol, (heat - 0.65) / 0.35);

    float fade = (1.0 - smoothstep(0.58, 1.0, age)) * smoothstep(0.0, 0.07, age + 0.04);
    float alpha = saturate(edge * fade * lerp(0.16, 0.50, temp));
    return float4(col, alpha);
}

float4 PSHeat(PSInput input) : SV_TARGET
{
    float2 q = input.Uv * 2.0 - 1.0;
    float t = gVfx.CameraRightAndTime.w;
    float age = saturate(input.Params.x);
    float strength = saturate(input.Params.y);
    float seed = input.Params.w;

    float r = length(q);
    float mask = (1.0 - smoothstep(0.08, 0.98, r)) * (1.0 - smoothstep(0.55, 1.0, age));
    if (mask <= 0.005) discard;

    // Rising scrolling convection ripples encoded into (R, G) around 0.5 neutral.
    float2 nUv = float2(q.x * 4.2 + seed * 11.0, q.y * 5.2 + t * 6.0 + seed * 5.0);
    float wave = sin(q.y * 10.0 + t * 8.5 + seed * 12.0) * 0.35;
    float nx = (SmoothNoise(nUv) - 0.5) + wave;
    float ny = (SmoothNoise(nUv + float2(7.3, 13.1)) - 0.5) + wave * 0.45;

    float du = 0.5 + nx * mask * strength;
    float dv = 0.5 + ny * mask * strength;
    return float4(saturate(du), saturate(dv), mask * strength, mask * 0.65);
}
