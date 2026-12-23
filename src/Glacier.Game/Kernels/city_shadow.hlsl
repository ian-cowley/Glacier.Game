// city_shadow.hlsl
// Pillar 19 Phase 2c — Depth-only single-cascade directional shadow map pass (2048x2048 D32_FLOAT).
// Reuses MeshInstance3D (48 B) and CityDrawPushConstants (128 B, ViewProj = LightViewProj).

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
    float4 CameraPosAndFog;
    float4 SunDirAndIntensity;
    float4 FogColorAndAmbient;
    uint   BaseInstance;
    uint   Flags;
    float  TimeSec;
    float  Pad0;
};

#ifdef __spirv__
[[vk::push_constant]]
ConstantBuffer<CityDrawPushConstants> gPush;

[[vk::binding(0, 0)]]
StructuredBuffer<MeshInstance3D> gInstances;
#else
cbuffer CityDrawCB : register(b0)
{
    CityDrawPushConstants gPush;
};

StructuredBuffer<MeshInstance3D> gInstances : register(t0);
#endif

struct VSInput
{
    float3 Position : POSITION;
    float3 Normal   : NORMAL;
    float2 TexCoord : TEXCOORD0;
    float4 Color    : COLOR0;
    uint   InstId   : SV_InstanceID;
};

float3 RotateByQuat(float3 v, float4 q)
{
    float3 t = 2.0 * cross(q.xyz, v);
    return v + q.w * t + cross(q.xyz, t);
}

float4 VSMain(VSInput input) : SV_POSITION
{
    MeshInstance3D inst = gInstances[gPush.BaseInstance + input.InstId];
    float3 scaled = input.Position * inst.Scale;
    float3 worldPos = RotateByQuat(scaled, inst.RotationQuat) + inst.Position;
    return mul(float4(worldPos, 1.0), gPush.ViewProj);
}
