// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// Hard shadow: the input over its silhouette offset by c0.xy pixels (needs padding), using the
// DdxUvDdyUv register (c5) to convert pixels into texture coordinates.

sampler2D input : register(s0);
float4 offset : register(c0);
float4 ddxDdy : register(c5);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 step = float2(ddxDdy.x, ddxDdy.w);
    float4 c = tex2D(input, uv);
    float4 s = tex2D(input, uv - offset.xy * step);
    return c + (1 - c.a) * float4(0, 0, 0.2, 0.6) * s.a;
}
