// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// Grayscale: luminance of the (premultiplied) input, alpha kept.

sampler2D input : register(s0);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(input, uv);
    float g = dot(c.rgb, float3(0.299, 0.587, 0.114));
    return float4(g, g, g, c.a);
}
