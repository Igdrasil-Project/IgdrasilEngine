using System.Text.Json;
using System.Text.Json.Nodes;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

namespace IgdrasilEngine.Editor.Build.Nodes;

internal sealed class BuildRuneLowerer : IRuneToSlangLowerer
{
    private readonly RuneSemanticToSlangLowerer _rune = new();
    private readonly Dictionary<string, RuneShaderDefines> _profiles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unused = new(StringComparer.Ordinal);

    internal BuildRuneLowerer(JsonObject parameters, string projectDirectory)
    {
        if (!parameters.TryGetPropertyValue("shaderDefines", out var settings)) return;
        if (settings is not JsonObject shaders)
            throw new FormatException("pack-assets.shaderDefines must map Rune shader names to profiles.");
        foreach (var (name, value) in shaders)
        {
            using Stream stream = value switch
            {
                JsonObject inline => new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(inline)),
                JsonValue path when path.TryGetValue<string>(out var file) =>
                    File.OpenRead(Path.GetFullPath(file, projectDirectory)),
                _ => throw new FormatException($"Expected an inline profile or JSON file for '{name}'.")
            };
            _profiles.Add(name, RuneShaderDefines.Read(stream));
            _unused.Add(name);
        }
    }

    public RuneToSlangLoweringResult Lower(ShaderCompilationRequest request)
    {
        var result = _rune.Lower(request);
        if (request.RuneDefinition?.Name is not { } name || !_profiles.TryGetValue(name, out var profile))
            return result;
        if (_unused.Remove(name))
        {
            foreach (var pass in profile.Passes.Keys)
                if (!request.RuneDefinition.Passes.Any(p => p.Name == pass))
                    throw new FormatException($"Unknown pass '{pass}' in shaderDefines for '{name}'.");
        }
        return profile.Apply(request, result);
    }

    internal void Validate()
    {
        if (_unused.Count != 0)
            throw new InvalidOperationException($"No build-time Rune compilation for shaderDefines: {string.Join(", ", _unused)}. Check shader names and ShaderCompilation settings.");
    }
}
