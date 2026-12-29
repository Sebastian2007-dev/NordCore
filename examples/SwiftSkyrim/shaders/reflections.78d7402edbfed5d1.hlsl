// Spiegelungen auf Wasser und nassen Flächen. Ergebnis wie bei Skyrim, nur steht früher fest, wo es nichts zu spiegeln gibt.
Texture2D<float4> normals : register(t0);
Texture2D<float4> picture : register(t1);
Texture2D<float> depths : register(t2);
Texture2D<float4> before : register(t3);
SamplerState s0 : register(s0);
SamplerState s1 : register(s1);
SamplerState s2 : register(s2);
SamplerState s3 : register(s3);
cbuffer Own : register(b2) { float4 c[2]; }
cbuffer Frame : register(b12) { float4 f[45]; }

static const float STEPS = 16;

float4 main(float4 place : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 most = float2(f[44].z, f[43].y);
    float2 at = min(max(uv * f[43].xy, 0), most);

    // Die meisten Bildpunkte spiegeln nicht und sind hier schon fertig.
    float4 n = normals.SampleLevel(s0, at, 0);
    float water = n.z >= 0.00001 ? 1 : 0;
    float strength = max(n.w, water);
    if (strength < 0.00001) return 0;

    float depth = depths.SampleLevel(s2, at, 0);
    float2 e = n.xy * 4 - 2;
    float l = dot(e, e);
    float3 normal = float3(e * sqrt(1 - 0.25 * l), -(1 - 0.5 * l));
    normal *= rsqrt(dot(normal, normal));
    normal = water * (c[1].xyz - normal) + normal;

    float4 q = float4(uv.x * 2 - 1, uv.y * -2 + 1, depth, 1);
    float4 world = float4(dot(f[36], q), dot(f[37], q), dot(f[38], q), dot(f[39], q));
    world /= world.w;
    float3 view = -world.xyz * rsqrt(dot(world.xyz, world.xyz));
    float3 mirrored = -view - 2 * dot(-view, normal) * normal;

    // Strahlen zum Betrachter hin, nach unten oder nach vorn treffen nie etwas. Skyrim verfolgt sie trotzdem.
    if (dot(view, mirrored) > 0 || mirrored.z < 0) return 0;
    q = world + float4(mirrored, 0);
    float3 way = float3(dot(f[4], q), dot(f[5], q), dot(f[6], q)) / dot(f[7], q);
    way = way * float3(0.5, -0.5, 1) + float3(0.5, 0.5, 0) - float3(uv, depth);
    if (way.y > 0 || way.z < 0) return 0;

    float3 end = way * (rcp(sqrt(dot(way.xy, way.xy))) * c[0].x) + float3(uv, depth);
    end.xy = min(most, max(end.xy * f[43].xy, 0));
    float3 start = float3(at, depth), ray = end - start, last = start, now = start;

    // Grob suchen, zwischen welchen zwei Schritten der Strahl hinter etwas verschwindet.
    float i = 1;
    [loop] while (i < STEPS)
    {
        last = now;
        now = i / STEPS * ray + start;
        if (depths.SampleLevel(s2, now.xy, 0) < now.z) break;
        i += 1;
    }
    if (i >= STEPS) return 0;

    // Dazwischen genauer.
    float3 part = now - last, hit = last;
    bool found = false;
    [loop] for (float k = 0; k < STEPS; k += 1)
    {
        hit = part * (k / STEPS) + last;
        float there = depths.SampleLevel(s2, hit.xy, 0);
        if (there < hit.z && hit.z < there + c[0].y)
        {
            found = true;
            break;
        }
    }
    if (!found) return 0;

    float2 to = hit.xy * f[44].xy;
    float2 old = min(max(to * f[43].zw, 0), float2(f[44].w, f[43].w));
    float3 color = c[0].z * before.SampleLevel(s3, old, 0).xyz + picture.SampleLevel(s1, min(most, max(to * f[43].xy, 0)), 0).xyz;

    // Zum Rand und mit der Entfernung wird die Spiegelung schwächer.
    float2 moved = to - uv, middle = to - 0.5;
    float edge = min(2 * sqrt(dot(middle, middle)), 1);
    return float4(color, (1 - edge * edge) * ((1 - sqrt(dot(moved, moved)) * c[0].w) * strength));
}
