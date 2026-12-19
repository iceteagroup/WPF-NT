// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.
// target: ps_3_0
// Horizontal box blur with a loop and a dynamic branch (ps_3_0: loops, if, int constants, vPos-free).
// c0.x: radius in pixels (integer); c5: DdxUvDdyUv.

sampler2D input : register(s0);
float4 settings : register(c0);
float4 ddxDdy : register(c5);

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 sum = 0;
    float count = 0;
    [loop] for (int i = -8; i <= 8; i++)
    {
        if (abs(i) <= settings.x)
        {
            sum += tex2Dlod(input, float4(uv.x + i * ddxDdy.x, uv.y, 0, 0));
            count += 1;
        }
    }

    float4 c = sum / count;
    [branch] if (c.a < 0.05)
    {
        c = 0;
    }

    return c;
}
