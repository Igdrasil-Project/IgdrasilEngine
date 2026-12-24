namespace IgdrasilProjectTests.Tests.Unit;

internal static class RuneLanguageTestSource
{
    internal const string Basic = """"
        Shader "Tooling"
        {
            Properties
            {
                Float Gain = 1
            }
            Pass "First"
            {
                Draw Fullscreen
                DepthTest Off
                DepthWrite Off
                Fragment = """
                    float4 main(float2 uv : TEXCOORD0) : SV_Target
                    {
                        /*🚀*/ return MissingIdentifier;
                    }
                """
            }
        }
        """";
}
