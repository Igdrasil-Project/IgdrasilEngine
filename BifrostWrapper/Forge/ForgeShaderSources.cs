namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Built-in Rune sources for explicit compilation by a Forge application.</summary>
public static class ForgeShaderSources
{
    /// <summary>Textured unlit material with the normal Forge model, view and projection transforms.</summary>
    public static string Unlit { get; } = MakeUnlit("Forge Unlit",
        "mul(projection, mul(view, mul(model, float4(input.position, 1))))", "");

    /// <summary>Clip-space textured unlit material for UI. Use with premultiplied alpha and depth disabled.</summary>
    public static string ScreenSpaceUnlit { get; } = MakeUnlit("Forge Screen Space Unlit",
        "mul(model, float4(input.position, 1))", "output.position.y = -output.position.y;");

    private static string MakeUnlit(string name, string transform, string clipAdjustment) => $$""""
        Shader "{{name}}"
        {
            Pass "Color"
            {
                Vertex = """
                    struct Input {
                        [[vk::location(0)]] float3 position : POSITION;
                        [[vk::location(1)]] float2 uv : TEXCOORD0;
                        [[vk::location(2)]] float3 normal : NORMAL;
                    };
                    struct Output {
                        float4 position : SV_Position;
                        [[vk::location(0)]] float4 color : COLOR0;
                        [[vk::location(1)]] float2 uv : TEXCOORD0;
                    };
                    [[vk::binding(0, 0)]] cbuffer FrameData {
                        column_major float4x4 model;
                        column_major float4x4 view;
                        column_major float4x4 projection;
                        float4 tint;
                        float4 uvTransform;
                    };
                    Output main(Input input) {
                        Output output;
                        output.position = {{transform}};
                        {{clipAdjustment}}
                        output.color = tint;
                        output.uv = input.uv * uvTransform.xy + uvTransform.zw;
                        return output;
                    }
                """
                Fragment = """
                    [[vk::binding(1, 0)]] Sampler2D tex;
                    float4 main([[vk::location(0)]] float4 color : COLOR0,
                        [[vk::location(1)]] float2 uv : TEXCOORD0) : SV_Target {
                        return tex.Sample(uv) * color;
                    }
                """
            }
        }
        """";
}
