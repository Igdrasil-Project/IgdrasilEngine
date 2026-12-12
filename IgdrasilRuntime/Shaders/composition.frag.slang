[[vk::binding(1,0)]] Sampler2D Color;
float4 main(float2 uv : TEXCOORD0) : SV_Target { return Color.SampleLevel(uv,0); }
