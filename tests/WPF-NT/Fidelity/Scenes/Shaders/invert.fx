// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// Invert: inverts the color channels of the premultiplied input (alpha minus color), alpha kept.

sampler2D input : register(s0);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(input, uv);
    return float4(c.a - c.rgb, c.a);
}
