// Tiefenunschärfe. Ergebnis wie bei Skyrim, gelesen wird aber nur, was am jeweiligen Bildpunkt gebraucht wird.
Texture2D<float4> picture : register(t0);
Texture2D<float4> soft : register(t1);
Texture2D<float> depths : register(t2);
Texture2D<float> focus : register(t3);
SamplerState s0 : register(s0);
SamplerState s1 : register(s1);
SamplerState s2 : register(s2);
SamplerState s3 : register(s3);
cbuffer Own : register(b2) { float4 c[4]; }
cbuffer Frame : register(b12) { float4 f[45]; }

static const float SKY = 0.999999;
static const float2 AROUND[8] = { float2(-3, -3), float2(-3, 0), float2(-3, 3), float2(3, -3), float2(3, 0), float2(3, 3), float2(0, -3), float2(0, 3) };

float2 inside(float2 uv)
{
    return min(max(uv * f[43].xy, 0), float2(f[44].z, f[43].y));
}

float4 main(float4 place : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 at = inside(uv), from = c[0].z > 0.5 ? at : uv;
    float3 color = picture.SampleLevel(s0, from, 0).xyz;
    float z = depths.SampleLevel(s2, at, 0);
    if (!(z > 0.00001)) return float4(color, 1);

    // Mitten im Himmel bleibt alles scharf, an seinem Rand wird gemittelt.
    float sky = 0;
    if (c[2].w != 0 && z > SKY)
    {
        float sum = z;
        sky = 1.0 / 9;
        [unroll] for (int i = 0; i < 8; i++)
        {
            float there = depths.SampleLevel(s2, inside(uv + AROUND[i] * c[0].xy), 0);
            sum += there;
            sky += there > SKY ? 1.0 / 9 : 0;
        }
        if (sum > 8.99999) return float4(color, 1);
        z = sum * 0.111111;
    }

    float2 range = float2(c[2].x, c[1].x);
    float center = c[1].y;
    if (c[3].z > 0)
    {
        center = focus.SampleLevel(s3, 0, 0);
        range = saturate(center * c[3].z - c[3].w) * (float2(c[2].w, c[1].y) - range) + range;
    }

    bool close = z <= 0.01;
    float2 planes = close ? c[3].xy : c[1].zw;
    z = (close ? z * 100 : z * 1.01 - 0.01) * 2 - 1;
    float distance = 2 * planes.x * planes.y / (planes.x + planes.y - z * (planes.y - planes.x));
    float amount = saturate((distance - center) / range.y) * ((1 - sky * 0.5) * range.x);
    if (amount == 0) return float4(color, 1);
    return float4(amount * (soft.SampleLevel(s1, from, 0).xyz - color) + color, 1);
}
