// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// Multiply blend of two inputs: the implicit input and a second brush (s1), mixed by c0.x.

sampler2D input : register(s0);
sampler2D overlay : register(s1);
float4 amount : register(c0);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 a = tex2D(input, uv);
    float4 b = tex2D(overlay, uv);
    return lerp(a, a * b, amount.x);
}
