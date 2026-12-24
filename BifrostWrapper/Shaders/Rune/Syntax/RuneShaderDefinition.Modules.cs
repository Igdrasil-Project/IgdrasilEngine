using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Lexer;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

public partial class RuneShaderDefinition
{
    [SerializableField] private List<string> _imports = [];
    [SerializableField] private List<RuneModuleSource> _modules = [];

    /// <summary>Module references written on this shader.</summary>
    public IReadOnlyList<string> Imports => _imports.AsReadOnly();

    /// <summary>Resolved module snapshots in dependency order.</summary>
    public IReadOnlyList<RuneModuleSource> Modules => _modules.AsReadOnly();

    private static bool TryParseImport(string line, out string reference)
    {
        var match = Regex.Match(line, "^Import\\s+\"(?<path>[^\"]+)\"$");
        reference = match.Groups["path"].Value;
        return match.Success;
    }

    private void LinkModules(List<(string Reference, int Line)> imports, string? document, string directory,
        Func<string, string> read)
    {
        if (imports.Count == 0) return;
        _imports = imports.Select(import => import.Reference).ToList();
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var completed = _modules.Select(module => module.Document).ToHashSet(comparer);
        var names = _modules.Select(module => module.Name).ToHashSet(StringComparer.Ordinal);
        var active = new List<string>();
        var properties = _properties.Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        var bindings = _bindings.Select(binding => binding.TargetName).ToHashSet(StringComparer.Ordinal);

        foreach (var import in imports)
        {
            try { Visit(import.Reference, directory); }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or FormatException)
            {
                throw new RuneSyntaxException(
                    $"Shader '{Name}' in '{document ?? "untitled:rune"}', import '{import.Reference}': {error.Message}",
                    import.Line, error);
            }
        }

        void Visit(string reference, string parent)
        {
            if (Path.IsPathRooted(reference) || !reference.EndsWith(".runemodule", StringComparison.OrdinalIgnoreCase))
                throw new FormatException($"Module import must be a relative .runemodule path: '{reference}'.");
            var path = Path.GetFullPath(reference, parent);
            if (completed.Contains(path)) return;
            if (active.Contains(path, comparer))
                throw new FormatException("Cyclic module import: " + string.Join(" -> ", active.Append(path)));

            active.Add(path);
            try
            {
                var (module, dependencies) = ParseModule(read(path), path);
                foreach (var dependency in dependencies)
                    Visit(dependency, Path.GetDirectoryName(path)!);
                if (!names.Add(module.Name))
                    throw new FormatException($"Duplicate module namespace '{module.Name}'.");
                foreach (var property in module.Properties)
                    if (!properties.Add(property.Name))
                        throw new FormatException($"Module '{module.Name}' redeclares property '{property.Name}'.");
                foreach (var binding in module.Bindings)
                    if (!bindings.Add(binding.TargetName))
                        throw new FormatException($"Module '{module.Name}' redeclares binding '{binding.TargetName}'.");
                _modules.Add(module);
                _properties.AddRange(module.Properties);
                _bindings.AddRange(module.Bindings);
                completed.Add(path);
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or FormatException)
            {
                throw new FormatException($"{path}: {error.Message}", error);
            }
            finally { active.RemoveAt(active.Count - 1); }
        }
    }

    /// <summary>Parses a standalone module document. Dependencies are resolved when a shader imports it.</summary>
    public static RuneModuleSource ParseModuleSource(string text, string document) => ParseModule(text, document).Module;

    private static (RuneModuleSource Module, List<string> Dependencies) ParseModule(string text, string path)
    {
        var document = new RuneSourceText(path, text);
        var tokens = RuneLexer.Scan(document);
        if (tokens.Diagnostics.FirstOrDefault() is { } problem)
            throw new FormatException($"Line {problem.Range.Start.Line + 1}: {problem.Message}");
        var lines = RuneLexer.MaskComments(document, tokens).Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var index = 0;
        var header = Regex.Match(ReadNextContentLine(lines, ref index),
            "^Module\\s+\"(?<name>[A-Za-z_][A-Za-z0-9_]*(?:/[A-Za-z_][A-Za-z0-9_]*)*)\"$");
        if (!header.Success)
            throw new FormatException("Expected Module \"Namespace/Name\".");
        if (header.Groups["name"].Value.Split('/')[0] == ContractsNamespace)
            throw new FormatException($"Namespace '{ContractsNamespace}' is reserved for linked contracts.");
        ExpectLine(ReadNextContentLine(lines, ref index), "{");

        var dependencies = new List<string>();
        var properties = new List<ShaderPropertyDefinition>();
        var instanceProperties = new List<ShaderPropertyDefinition>();
        var bindings = new List<ShaderBindingDefinition>();
        string? code = null;
        var firstLine = 0;

        try
        {
            for (;;)
            {
                var line = ReadNextContentLine(lines, ref index);
                if (line == "}") break;
                if (TryParseImport(line, out var reference)) { dependencies.Add(reference); continue; }
                switch (line)
                {
                    case "Properties": ParseProperties(lines, ref index, properties); break;
                    case "InstanceProperties": ParseProperties(lines, ref index, instanceProperties); break;
                    case "Bindings": ParseBindings(lines, ref index, bindings); break;
                    case "Source = \"\"\"" when code is null:
                        firstLine = index;
                        var start = index;
                        while (index < lines.Length && lines[index].Trim() != "\"\"\"") index++;
                        if (index >= lines.Length) throw new FormatException("Unclosed module source.");
                        code = string.Join('\n', lines[start..index++]);
                        break;
                    default: throw new FormatException($"Unexpected module declaration '{line}'.");
                }
            }
            if (TryReadNextContentLine(lines, ref index, out var trailing))
                throw new FormatException($"Unexpected content after Module: '{trailing}'.");
        }
        catch (FormatException error) { throw new FormatException($"Line {Math.Max(1, index)}: {error.Message}", error); }

        var name = header.Groups["name"].Value;
        Forge.ForgeRuneInstanceLayout.Validate(name, instanceProperties);
        return (new RuneModuleSource(name, path, code ?? "", firstLine, properties, bindings, instanceProperties), dependencies);
    }
}
