// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// Color matrix: the output is r * c0 + g * c1 + b * c2 + a * c3 (premultiplied), clamped so color <= alpha.

sampler2D input : register(s0);
float4 rowR : register(c0);
float4 rowG : register(c1);
float4 rowB : register(c2);
float4 rowA : register(c3);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(input, uv);
    float4 r = saturate(c.r * rowR + c.g * rowG + c.b * rowB + c.a * rowA);
    return float4(min(r.rgb, r.a), r.a);
}
