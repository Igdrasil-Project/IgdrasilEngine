namespace IgdrasilEngine.Engine.Bifrost.Forge;

internal static class ForgeSceneShaderDeclarations
{
    internal const string Source = """
        struct RuneLightData
        {
            float4 positionRange;
            float4 directionType;
            float4 colorIntensity;
            float4 parameters;
        };
        static const uint RuneLightDirectional = 0;
        static const uint RuneLightPoint = 1;
        static const uint RuneLightSpot = 2;
        [[vk::binding(0, 1)]] StructuredBuffer<RuneLightData> RuneLights;
        [[vk::binding(1, 1)]] cbuffer RuneSceneParameters
        {
            float4 _RuneInverseViewColumns[4];
            float4 _RuneSceneCameraPosition;
            float4 _RuneSceneAmbient;
            uint4 _RuneSceneLightCount;
        };
        static uint RuneLightCount = _RuneSceneLightCount.x;
        static float3 RuneCameraPosition = _RuneSceneCameraPosition.xyz;
        static float3 RuneAmbientColor = _RuneSceneAmbient.xyz;
        static float RuneAmbientIntensity = _RuneSceneAmbient.w;
        static float4x4 RuneInverseView = transpose(float4x4(_RuneInverseViewColumns[0],_RuneInverseViewColumns[1],_RuneInverseViewColumns[2],_RuneInverseViewColumns[3]));
        """;
}
