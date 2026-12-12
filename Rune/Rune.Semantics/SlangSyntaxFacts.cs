namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Offline syntax hints complement compiler-resolved completion while tools are being prepared.</summary>
public static class SlangSyntaxFacts
{
    /// <summary>Common Slang/Vulkan syntax and balanced snippets. Semantic availability comes from slangd.</summary>
    public static IReadOnlyList<RuneCompletionItem> Complete()
    {
        var result = new List<RuneCompletionItem>();
        foreach (var type in new[] { "void", "bool", "int", "uint", "half", "float", "double", "float2", "float3", "float4", "uint2", "uint3", "uint4", "float3x3", "float4x4", "Texture2D", "RWTexture2D", "SamplerState", "StructuredBuffer", "RWStructuredBuffer" })
            result.Add(new(type, "Slang type", "Slang scalar, vector, matrix or shader resource type.", 25));
        foreach (var keyword in new[] { "struct", "return", "if", "else", "for", "while", "switch", "case", "break", "continue", "static", "const", "in", "out", "inout", "discard" })
            result.Add(new(keyword, "Slang keyword", "Slang shader language syntax.", 14));
        foreach (var semantic in new[] { "SV_Position", "SV_Target", "SV_VertexID", "SV_InstanceID", "SV_DispatchThreadID", "SV_GroupThreadID", "SV_GroupID", "SV_GroupIndex", "TEXCOORD0", "NORMAL", "POSITION" })
            result.Add(new(semantic, "Shader semantic", "Shader stage input/output semantic. Availability depends on the stage.", 20));
        result.Add(new("vk::binding", "Vulkan descriptor binding", "Explicit Vulkan descriptor binding: binding index, descriptor set. Check the reserved Forge bindings before adding custom resources.", 15, "[[vk::binding(${1:binding}, ${2:set})]]", 2));
        result.Add(new("vk::location", "Vulkan interface location", "Explicit Vulkan stage input/output location.", 15, "[[vk::location(${1:0})]]", 2));
        result.Add(new("numthreads", "Compute thread group", "Compute threads per group. In Rune, set Pass Threads and keep an explicit numthreads attribute consistent with it.", 15, "[numthreads(${1:8}, ${2:8}, ${3:1})]", 2));
        result.Add(new("shader", "Entry point stage attribute", "Explicit Slang entry point stage attribute.", 15, "[shader(\"${1:fragment}\")]", 2));
        result.Add(new("function", "Slang function skeleton", "Typed helper function with parameters and a balanced body.", 15, "${1:float4} ${2:Evaluate}(${3:float2 uv})\n{\n    $0\n}", 2));
        return result;
    }
}
