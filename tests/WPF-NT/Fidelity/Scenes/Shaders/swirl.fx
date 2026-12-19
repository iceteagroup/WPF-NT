// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// Swirl: rotates the texture coordinates around the center by an angle that falls off with the distance
// (sincos, rsq, and texture coordinates outside 0..1). c0.xy: center; c0.z: strength; c0.w: radius.

sampler2D input : register(s0);
float4 p : register(c0);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 d = uv - p.xy;
    float r = length(d);
    float angle = p.z * saturate(1 - r / p.w);
    float s, c;
    sincos(angle, s, c);
    float2 rotated = float2(d.x * c - d.y * s, d.x * s + d.y * c);
    return tex2D(input, p.xy + rotated);
}
