// Steht vor jedem Bildeffekt einer Mod. Erklärt ist es in docs/skmod.md.
Texture2D nc_picture : register(t0);
Texture2D<float> nc_depth : register(t1);
SamplerState nc_smooth : register(s0);
SamplerState nc_exact : register(s1);

cbuffer nc_frame : register(b0)
{
    float2 size;
    float2 pixel;
    float time;
    float nc_near;
    float nc_far;
};

float4 color(float2 uv)
{
    return nc_picture.SampleLevel(nc_smooth, uv, 0);
}

float depth(float2 uv)
{
    return nc_near * nc_far / (nc_far - nc_depth.SampleLevel(nc_exact, uv, 0) * (nc_far - nc_near));
}
