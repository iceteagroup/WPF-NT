// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// Ripple: displaces the texture coordinates radially by a sine wave around a center.
// c0.xy: center (texture coordinates); c1: amplitude, frequency, phase.

sampler2D input : register(s0);
float4 center : register(c0);
float4 wave : register(c1);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 d = uv - center.xy;
    float dist = length(d);
    float2 dir = d / max(dist, 0.0001);
    float2 displaced = uv + dir * sin(dist * wave.y - wave.z) * wave.x;
    return tex2D(input, displaced);
}
