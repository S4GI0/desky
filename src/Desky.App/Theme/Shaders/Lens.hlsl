// The edge of a thick piece of glass: what lies behind is bent more the closer it is to the rim, and colors gain a little saturation.
// Compiled to Lens.ps (ps_2_0, so it also runs on old graphics hardware). See docs/BUILDING.md.
sampler2D Input : register(s0);
float4 Shape : register(c0); // width, height, corner radius, depth of the bent edge, all in the same unit
float4 Look : register(c1);  // bend at the rim (same unit), saturation

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float2 middle = Shape.xy * 0.5;
    float2 p = uv * Shape.xy - middle;
    float2 q = abs(p) - middle + Shape.z;
    float2 corner = max(q, 0);
    float reach = length(corner) + 0.0001;
    float distance = min(max(q.x, q.y), 0) + reach - Shape.z;
    float rim = saturate(1 + distance / Shape.w);
    float2 straight = q.x > q.y ? float2(1, 0) : float2(0, 1);
    float2 outward = (reach > 0.01 ? corner / reach : straight) * sign(p);
    float2 bend = outward * (rim * rim * rim * Look.x) / Shape.xy;
    float4 color = tex2D(Input, uv - bend);
    // Glass separates colors slightly where it bends light the most.
    color.r = tex2D(Input, uv - bend * 1.18).r;
    float grey = dot(color.rgb, float3(0.299, 0.587, 0.114));
    color.rgb = clamp(lerp(grey.xxx, color.rgb, Look.y), 0, color.a);
    return color;
}
