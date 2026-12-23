// city_post_heat.hlsl
// Pillar 19 Phase 2b / 2d — Full-screen heat current refraction, 5-tap FXAA 3.11 Console,
// zero-extra-fetch highlight bloom lift, RGB chromatic dispersion in plumes, and subtle cinema vignette.
// Reads Pass 1+2a SceneColor (t0) and Pass 2b HeatMask (t1).

struct PostHeatPushConstants
{
    float TimeSec;
    float HeatStrength;
    float ChromaticSplit;
    float HorizonShimmer;
};

#ifdef __spirv__
[[vk::push_constant]]
ConstantBuffer<PostHeatPushConstants> gPost;

[[vk::binding(0, 0)]] Texture2D<float4> gSceneColor;
[[vk::binding(1, 0)]] Texture2D<float4> gHeatMask;
[[vk::binding(2, 0)]] SamplerState      gLinearClamp;
#else
cbuffer PostCB : register(b0)
{
    PostHeatPushConstants gPost;
};

Texture2D<float4> gSceneColor : register(t0);
Texture2D<float4> gHeatMask   : register(t1);
SamplerState      gLinearClamp : register(s0);
#endif

struct PSInput
{
    float4 ClipPos : SV_POSITION;
    float2 Uv      : TEXCOORD0;
};

PSInput VSMain(uint vertId : SV_VertexID)
{
    float2 uv = float2((vertId << 1) & 2, vertId & 2);
    PSInput o;
    o.Uv = uv;
    o.ClipPos = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
    return o;
}

float Luma(float3 c)
{
    return dot(c, float3(0.299, 0.587, 0.114));
}

float4 PSMain(PSInput input) : SV_TARGET
{
    float2 uv = input.Uv;
    uint texW, texH;
    gSceneColor.GetDimensions(texW, texH);
    float2 invRes = 1.0 / max(float2((float)texW, (float)texH), float2(1.0, 1.0));

    float4 heat = gHeatMask.Sample(gLinearClamp, uv);
    float mask = saturate(heat.b);

    // Subtle rising convection distortion offset from HeatMask (centered at 0.5).
    float2 offset = (heat.rg - 0.5) * 2.0 * gPost.HeatStrength;

    // Tiny ambient tropical horizon shimmer.
    if (gPost.HorizonShimmer > 0.0001)
    {
        float hBand = smoothstep(0.32, 0.50, uv.y) * (1.0 - smoothstep(0.50, 0.72, uv.y));
        float wave = sin(uv.y * 140.0 + gPost.TimeSec * 6.5 + sin(uv.x * 48.0) * 2.0);
        offset.x += wave * hBand * gPost.HorizonShimmer;
    }

    float2 sampleUv = clamp(uv + offset, float2(0.001, 0.001), float2(0.999, 0.999));

    // 5-tap FXAA 3.11 Console around sampleUv (zero extra passes, zero extra VRAM).
    float2 d = invRes * 0.5;
    float3 rgbNW = gSceneColor.Sample(gLinearClamp, clamp(sampleUv + float2(-d.x, -d.y), 0.001, 0.999)).rgb;
    float3 rgbNE = gSceneColor.Sample(gLinearClamp, clamp(sampleUv + float2( d.x, -d.y), 0.001, 0.999)).rgb;
    float3 rgbSW = gSceneColor.Sample(gLinearClamp, clamp(sampleUv + float2(-d.x,  d.y), 0.001, 0.999)).rgb;
    float3 rgbSE = gSceneColor.Sample(gLinearClamp, clamp(sampleUv + float2( d.x,  d.y), 0.001, 0.999)).rgb;
    float3 rgbM  = gSceneColor.Sample(gLinearClamp, sampleUv).rgb;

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

    float dirReduce = max((lNW + lNE + lSW + lSE) * (0.25 * 0.125), 1.0 / 128.0);
    float rcpDirMin = 1.0 / (min(abs(dir.x), abs(dir.y)) + dirReduce);
    dir = clamp(dir * rcpDirMin, float2(-4.0, -4.0), float2(4.0, 4.0)) * invRes;

    float3 rgbA = 0.5 * (
        gSceneColor.Sample(gLinearClamp, clamp(sampleUv + dir * (1.0 / 3.0 - 0.5), 0.001, 0.999)).rgb +
        gSceneColor.Sample(gLinearClamp, clamp(sampleUv + dir * (2.0 / 3.0 - 0.5), 0.001, 0.999)).rgb);
    float3 rgbB = rgbA * 0.5 + 0.25 * (
        gSceneColor.Sample(gLinearClamp, clamp(sampleUv + dir * -0.5, 0.001, 0.999)).rgb +
        gSceneColor.Sample(gLinearClamp, clamp(sampleUv + dir *  0.5, 0.001, 0.999)).rgb);

    float lB = Luma(rgbB);
    float3 col = (lB < lumaMin || lB > lumaMax) ? rgbA : rgbB;

    // Inside active convection plumes, blend RGB chromatic dispersion for crisp heat distortion.
    if (mask > 0.02)
    {
        float2 ca = offset * gPost.ChromaticSplit;
        float3 splitCol;
        splitCol.r = gSceneColor.Sample(gLinearClamp, clamp(sampleUv + ca, 0.001, 0.999)).r;
        splitCol.g = rgbM.g;
        splitCol.b = gSceneColor.Sample(gLinearClamp, clamp(sampleUv - ca, 0.001, 0.999)).b;
        col = lerp(col, splitCol, saturate(mask * 1.6));
    }

    // Reuse the 5 FXAA taps for a zero-extra-fetch subtle warm highlight bloom lift.
    float3 avg = (rgbNW + rgbNE + rgbSW + rgbSE + rgbM) * 0.2;
    col += max(avg - 0.82, 0.0) * 0.28 * float3(1.06, 0.96, 0.82);

    // Subtle warm shimmer lift inside intense convection columns.
    col += float3(0.04, 0.02, 0.0) * mask * 0.45;

    // Gentle cinema vignette.
    float2 p = uv * 2.0 - 1.0;
    float vig = 1.0 - 0.11 * dot(p, p);
    col *= saturate(vig);

    return float4(saturate(col), 1.0);
}
