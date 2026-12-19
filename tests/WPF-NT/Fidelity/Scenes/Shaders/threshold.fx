// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// Threshold: discards pixels whose green is below c0.x (texkill), paints bright ones red (cmp).

sampler2D input : register(s0);
float4 limits : register(c0);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(input, uv);
    clip(c.g - limits.x * c.a);
    return c.g > limits.y * c.a ? float4(c.a, 0, 0, c.a) : c;
}
