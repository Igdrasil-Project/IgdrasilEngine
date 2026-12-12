Shader "Mapped/Unlit"
{
    Properties
    {
        Vector4 Tint "Main Tint" = (1, 0.5, 0.25, 1)
        Texture2D MainTex = "white"
    }
    Bindings
    {
        Property Tint -> color
        Property MainTex -> tex
        Engine Projection -> projection
    }
    Pass "Forward"
    {
        Draw Scene
        Vertex = """
        struct Output { float4 position : SV_Position; float2 uv : TEXCOORD0; };
        [[vk::binding(0,0)]] cbuffer FrameData
        {
            column_major float4x4 model;
            column_major float4x4 view;
        };
        Output main(float3 position : POSITION, float2 uv : TEXCOORD0)
        {
            Output result;
            result.position = mul(projection, mul(view, mul(model, float4(position,1))));
            result.uv = uv;
            return result;
        }
        """
        Fragment = """
        float4 main(float2 uv : TEXCOORD0) : SV_Target { return tex.Sample(uv) * color; }
        """
    }
}
