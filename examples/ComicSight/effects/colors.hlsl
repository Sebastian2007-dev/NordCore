// Aus feinen Verläufen werden wenige Farbstufen, dazu etwas wärmeres Licht.
float4 effect(float2 uv)
{
    float3 here = color(uv).rgb;
    float light = max(max(here.r, here.g), here.b) + 0.001;
    // Wurzel und Quadrat geben dunklen Stellen mehr Stufen, sonst wäre nachts alles schwarz.
    float stepped = pow((floor(sqrt(light) * steps) + 0.5) / steps, 2);
    here *= stepped / light;
    return float4(here * float3(1 + warmth, 1, 1 - warmth), 1);
}
