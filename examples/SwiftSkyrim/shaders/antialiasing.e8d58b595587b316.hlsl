// Kantenglättung (TAA). Ergebnis wie bei Skyrim, die Nachbarn werden aber zu viert statt einzeln gelesen.
Texture2D<float3> now : register(t0);
Texture2D<float4> old : register(t1);
Texture2D<float2> motion : register(t2);
Texture2D<float> depths : register(t3);
Texture2D<float2> hint : register(t4);
Texture2D<float4> plain : register(t5);
SamplerState s0 : register(s0);
SamplerState s1 : register(s1);
SamplerState s2 : register(s2);
SamplerState s3 : register(s3);
SamplerState s4 : register(s4);
SamplerState s5 : register(s5);
cbuffer Own : register(b2) { float4 c[6]; }
cbuffer Frame : register(b12) { float4 f[45]; }

static const float2 WAY[8] = { float2(1, 1), float2(1, -1), float2(-1, -1), float2(1, 0), float2(0, -1), float2(-1, 1), float2(-1, 0), float2(0, 1) };
static const int ORDER[8] = { 7, 6, 5, 4, 3, 1, 2, 0 };

float2 inside(float2 uv)
{
    return min(float2(f[44].z, f[43].y), max(uv * f[43].xy, 0));
}

// Skyrim dreht die Richtung von Bild zu Bild. Danach liegt der äußere der vier Punkte immer in w.
float4 turn(float4 four)
{
    if (c[3].x > 0) four = four.yxwz;
    if (c[3].y > 0) four = four.wzyx;
    return four;
}

float light(float3 color)
{
    return dot(color.yzx, float3(0.5, 0.25, 0.25));
}

// Merkt sich den Nachbarn, der der Kamera am nächsten ist. Bei Gleichstand gilt Skyrims Reihenfolge.
void nearest(inout float least, inout float2 best, float a, float2 wayA, float b, float2 wayB)
{
    least = min(min(least, a), b);
    if (least == b) best = wayB;
    if (least == a) best = wayA;
}

struct Result
{
    float4 color : SV_Target0;
    float4 state : SV_Target1;
};

Result main(float4 place : SV_Position, float2 uv : TEXCOORD0)
{
    float2 unit = c[3].xy, middle = inside(uv), upper = inside(uv + 0.5 * unit), lower = inside(uv - 0.5 * unit), around[8];
    [unroll] for (int a = 0; a < 8; a++) around[a] = inside(uv + WAY[a] * unit);

    // Die Bewegung des nächsten Punkts zählt, sonst fransen Kanten vor bewegtem Hintergrund aus.
    float4 g = turn(depths.GatherRed(s3, upper)), h = turn(depths.GatherRed(s3, lower));
    float least = g.w;
    float2 best = WAY[0];
    nearest(least, best, depths.SampleLevel(s3, around[1], 0), WAY[1], h.y, WAY[2]);
    nearest(least, best, h.x, WAY[4], g.x, WAY[3]);
    nearest(least, best, h.z, WAY[6], depths.SampleLevel(s3, around[5], 0), WAY[5]);
    nearest(least, best, g.y, 0, g.z, WAY[7]);
    float2 moved = motion.SampleLevel(s2, inside(best * unit + uv), 0), from = moved + uv;
    float3 past = old.SampleLevel(s1, min(max(from * f[43].zw, 0), float2(f[44].w, f[43].w)), 0).xyz;

    float4 here = float4(now.SampleLevel(s0, middle, 0), 0), s[8];
    here.w = light(here.xyz);
    [unroll] for (int b = 0; b < 8; b++)
    {
        s[b].xyz = now.SampleLevel(s0, around[b], 0);
        s[b].w = light(s[b].xyz);
    }

    // up ist der dunkelste unter den helleren Nachbarn, down der hellste unter den dunkleren.
    float4 up = here.w >= past.x && here.w < 1.001 ? here : 1.001, down = here.w < past.x && here.w > -0.001 ? here : -0.001;
    float alike = 0;
    [unroll] for (int i = 0; i < 8; i++)
    {
        float4 v = s[ORDER[i]];
        bool dark = v.w < past.x;
        up = !dark && v.w < up.w ? v : up;
        down = dark && down.w < v.w ? v : down;
        alike += ceil(0.2 - abs(here.w - v.w));
    }

    float differ = saturate(saturate(4 - alike) * 0.25 + past.y * 0.95), level = past.x;
    float4 low = down, high = up;
    if (differ < 0.9025)
    {
        low = down.w < 0 ? up : down;
        high = up.w > 1 ? low : up;
        level = min(high.w, max(past.x, low.w));
    }
    float range = high.w - low.w, share = range > 0.01 ? (level - low.w) / range : 0.5;
    float3 color = share * (high.xyz - low.xyz) + low.xyz;
    float3 soft = here.xyz * c[2].x + (s[7].xyz * c[2].y + (s[5].xyz * c[2].w + s[6].xyz * c[2].z));

    // Was vorher außerhalb des Bildes lag, hat keine Vergangenheit.
    float2 kind = hint.SampleLevel(s4, middle, 0);
    float trust = past.z;
    if (any(from >= 1) || min(from.x, from.y) <= 0 || c[5].w < kind.y)
    {
        color = soft = here.xyz;
        level = here.w;
        trust = 0;
    }

    float speed = saturate(sqrt(dot(moved, moved)) / (c[0].x * 128));
    float2 calm = max(1 - abs(speed - trust) * float2(20, 100), 0);
    float step = level - here.w;
    float3 base = calm.x * (here.xyz - soft) + soft;
    float hold = differ * calm.y, keep = min(calm.x, speed * (c[4].x - c[4].y) + c[4].y);
    keep = hold * (0.99 - keep) + keep;
    color = saturate(keep * (color - base) + base);
    color = saturate((color - soft) * c[4].z + color);
    color = saturate(c[4].w * (soft - color) + color);
    float tone = abs(step * keep) < 0.01 ? here.w : keep * step + here.w;

    // Flächen, auf denen ringsum nichts geglättet werden soll.
    [branch] if (c[5].w >= kind.x && plain.SampleLevel(s5, middle, 0).z > 0)
    {
        float4 m = turn(plain.GatherBlue(s5, upper)), n = turn(plain.GatherBlue(s5, lower));
        if (all(m.xz > 0) && all(n.xyz > 0) && plain.SampleLevel(s5, around[1], 0).z > 0 && plain.SampleLevel(s5, around[5], 0).z > 0)
        {
            color = base;
            tone = light(base);
        }
    }

    Result result;
    result.color = float4(color, 1);
    result.state = float4(saturate((1 - kind.y) * tone), hold, speed, 1);
    return result;
}
