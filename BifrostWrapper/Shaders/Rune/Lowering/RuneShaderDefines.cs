using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

/// <summary>Integer Slang defines applied after Rune linking, before the compiler cache key is computed.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class RuneShaderDefines
{
    /// <summary>Defines shared by all stages.</summary>
    public Dictionary<string, int> All { get; init; } = [];
    /// <summary>Vertex-only defines.</summary>
    public Dictionary<string, int> Vertex { get; init; } = [];
    /// <summary>Fragment-only defines.</summary>
    public Dictionary<string, int> Fragment { get; init; } = [];
    /// <summary>Compute-only defines.</summary>
    public Dictionary<string, int> Compute { get; init; } = [];
    /// <summary>Overrides keyed by exact pass name.</summary>
    public Dictionary<string, Dictionary<string, int>> Passes { get; init; } = [];

    /// <summary>Reads a shader profile shared by the runtime and project builder.</summary>
    public static RuneShaderDefines Read(Stream stream)
    {
        var profile = JsonSerializer.Deserialize<RuneShaderDefines>(stream,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new JsonException("Missing Rune defines.");
        if (profile.Passes == null) throw new JsonException("Missing pass definitions.");
        foreach (var group in profile.Passes.Values.Append(profile.All).Append(profile.Vertex)
                     .Append(profile.Fragment).Append(profile.Compute))
        {
            if (group == null) throw new JsonException("Expected a mapping of macro names to integers.");
            foreach (var name in group.Keys)
                if (!Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z"))
                    throw new JsonException($"Invalid Rune macro name '{name}'.");
        }
        return profile;
    }

    /// <summary>Applies common, stage and pass defines in order of increasing precedence.</summary>
    public RuneToSlangLoweringResult Apply(ShaderCompilationRequest request, RuneToSlangLoweringResult result)
    {
        var stage = result.Stage;
        var values = new SortedDictionary<string, int>(All, StringComparer.Ordinal);
        var specific = stage.Type switch
        {
            ShaderType.VertexShader => Vertex,
            ShaderType.FragmentShader => Fragment,
            ShaderType.ComputeShader => Compute,
            _ => null
        };
        if (specific != null)
            foreach (var pair in specific) values[pair.Key] = pair.Value;
        if (request.PassName != null && Passes.TryGetValue(request.PassName, out var pass))
            foreach (var pair in pass) values[pair.Key] = pair.Value;
        if (values.Count == 0) return result;
        var source = new StringBuilder();
        foreach (var pair in values)
            source.Append("#define ").Append(pair.Key).Append(' ').Append(pair.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        source.Append("#line 1\n").Append(stage.Code);
        return new(new ShaderStageDefinition(stage.Type, stage.Language, stage.EntryPoint,
            stage.SourcePath, source.ToString()) { SourceMap = stage.SourceMap, IsGenerated = stage.IsGenerated }, result.Warnings);
    }
}
