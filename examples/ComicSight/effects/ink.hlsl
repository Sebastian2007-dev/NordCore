// Wo der Abstand zur Kamera springt, endet ein Gegenstand. Dort kommt eine Linie hin.
float4 effect(float2 uv)
{
    float here = depth(uv);
    float2 x = float2(pixel.x, 0);
    float2 y = float2(0, pixel.y);
    // Auf einer schrägen Fläche ändert sich der Abstand gleichmäßig und hebt sich hier auf.
    float jump = abs(depth(uv + x) + depth(uv - x) - 2 * here) + abs(depth(uv + y) + depth(uv - y) - 2 * here);
    float edge_line = smoothstep(0.02, 0.06, jump / here);
    // In der Ferne liegt alles so dicht, dass nur noch Linien übrig wären.
    edge_line *= 1 - smoothstep(4000, 12000, here);
    return color(uv) * (1 - edge_line * ink);
}
