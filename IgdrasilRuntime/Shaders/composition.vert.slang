struct Output { float4 position : SV_Position; float2 uv : TEXCOORD0; };
Output main(float3 position : POSITION, float2 uv : TEXCOORD0)
{
    Output result; result.position = float4(position,1); result.uv = uv; return result;
}
