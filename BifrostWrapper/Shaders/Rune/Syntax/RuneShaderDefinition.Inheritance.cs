using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

public partial class RuneShaderDefinition
{
    [SerializableField] private string? _authoredSource;
    private readonly List<string> _parentPaths = [];

    /// <summary>Canonical source paths of parent definitions and linked modules, for dependency tracking.</summary>
    public IEnumerable<string> DependencyPaths => _parentPaths.Concat(
        _modules.Where(module => module.Name != ContractsNamespace).Select(module => module.Document));

    /// <summary>Whether this definition can only be used as a base.</summary>
    [SerializableField] public bool IsAbstract { get; private set; }

    /// <summary>The relative parent reference written in Extends.</summary>
    [SerializableField] public string? Parent { get; private set; }

    private static StringComparer DefinitionPathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string? GetDefinitionPath(string? document)
    {
        if (document is null) return null;
        if (Path.IsPathFullyQualified(document)) return Path.GetFullPath(document);
        if (Uri.TryCreate(document, UriKind.Absolute, out _)) return RuneDocumentPath.FromFileUri(document);
        return Path.GetFullPath(document);
    }

    [GeneratedRegex("^Extends\\s+\"(?<path>[^\"]+)\"$")]
    private static partial Regex ParentRegex();

    [GeneratedRegex("^(?<verb>Add|Override|Replace|Remove|Extend)\\s+(?<kind>Property|Binding|RenderTarget|Pass)\\s+\"(?<name>[^\"]+)\"$")]
    private static partial Regex OperationRegex();

    private static bool TryParseInheritanceOperation(string line, Dictionary<(string Kind, string Name), string> operations)
    {
        var match = OperationRegex().Match(line);
        if (!match.Success) return false;
        var key = (match.Groups["kind"].Value, match.Groups["name"].Value);
        if (!operations.TryAdd(key, match.Groups["verb"].Value))
            throw new FormatException($"Multiple inheritance operations for {key.Item1} '{key.Item2}'.");
        return true;
    }

    private void LinkParent(string directory, int line, Func<string, string> read, List<string> inheritance,
        Dictionary<(string Kind, string Name), string> operations)
    {
        try
        {
            var reference = Parent!;
            if (Path.IsPathRooted(reference) ||
                !(reference.EndsWith(".rune", StringComparison.OrdinalIgnoreCase) || reference.EndsWith(".runebase", StringComparison.OrdinalIgnoreCase)))
                throw new FormatException("Extends requires a relative .rune or .runebase path.");
            var path = Path.GetFullPath(reference, directory);
            var parent = ParseDocument(read(path), path, read, inheritance);
            _parentPaths.Add(path);
            _parentPaths.AddRange(parent._parentPaths);
            _modules = parent._modules.Where(module => module.Name != ContractsNamespace).ToList();
            InheritContracts(parent);
            Merge(_properties, parent._properties.Where(property => parent._instanceSchemas.Count == 0 ||
                property.Name != Forge.ForgeRuneInstanceLayout.StorageProperty).ToList(), "Property", property => property.Name,
                (old, next) => old.Type == next.Type, CheckPropertyReplacement);
            Merge(_bindings, parent._bindings, "Binding", binding => binding.TargetName,
                (old, next) => old.SourceKind == next.SourceKind);
            Merge(_renderTargets, parent._renderTargets, "RenderTarget", target => target.Name,
                (old, next) => old.ColorFormats.SequenceEqual(next.ColorFormats) && old.DepthFormat == next.DepthFormat);
            Merge(_passes, parent._passes, "Pass", pass => pass.Name, CompatiblePass, extend: ExtendPass);
            if (operations.Count > 0)
            {
                var unused = operations.Keys.First();
                throw new FormatException($"Operation for {unused.Kind} '{unused.Name}' has no matching local declaration.");
            }
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or FormatException)
        {
            throw new RuneSyntaxException($"Shader '{Name}', parent '{Parent}': {error.Message}", line, error);
        }

        void Merge<T>(List<T> local, List<T> inherited, string kind, Func<T, string?> key,
            Func<T, T, bool> compatible, Action<T, T>? replace = null, Func<T, T, T>? extend = null)
        {
            var merged = inherited.ToList();
            var declared = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in local)
            {
                var name = key(item) ?? throw new FormatException($"Local {kind} declarations require names in a derived shader.");
                if (!declared.Add(name)) throw new FormatException($"Duplicate {kind} '{name}'.");
                var existing = merged.FindIndex(candidate => key(candidate) == name);
                operations.Remove((kind, name), out var verb);
                if (existing < 0 && verb is null or "Add")
                {
                    merged.Add(item);
                    continue;
                }

                if (existing < 0) throw new FormatException($"{verb} requires inherited {kind} '{name}'.");
                switch (verb)
                {
                    case "Override" when compatible(merged[existing], item):
                        merged[existing] = item;
                        break;
                    case "Replace":
                        replace?.Invoke(merged[existing], item);
                        merged[existing] = item;
                        break;
                    case "Extend" when extend is not null:
                        merged[existing] = extend(merged[existing], item);
                        break;
                    case "Remove":
                        throw new FormatException($"Remove {kind} '{name}' must have no local declaration.");
                    default:
                        throw new FormatException($"Incompatible {verb ?? "implicit replacement"} of {kind} '{name}'.");
                }
            }

            foreach (var operation in operations.Where(entry => entry.Key.Kind == kind && entry.Value == "Remove").ToArray())
            {
                if (merged.RemoveAll(item => key(item) == operation.Key.Name) != 1)
                    throw new FormatException($"Remove requires a unique inherited {kind} '{operation.Key.Name}'.");
                operations.Remove(operation.Key);
            }
            local.Clear();
            local.AddRange(merged);
        }
    }

    private static bool CompatiblePass(ShaderPassDefinition old, ShaderPassDefinition next) =>
        (old.Execution?.Draw ?? ShaderPassDrawMode.Scene) == (next.Execution?.Draw ?? ShaderPassDrawMode.Scene) &&
        old.Stages.Select(stage => stage.Type).Order().SequenceEqual(next.Stages.Select(stage => stage.Type).Order());

    private static ShaderPassDefinition ExtendPass(ShaderPassDefinition parent, ShaderPassDefinition addition)
    {
        if (addition.Execution is not null || addition.RenderState is not null || addition.Stages.Count == 0 ||
            parent.Stages.Select(stage => stage.Type).Concat(addition.Stages.Select(stage => stage.Type))
                .GroupBy(stage => stage).Any(group => group.Count() > 1))
            throw new FormatException($"Extend Pass '{parent.Name}' must add distinct stage types and preserve pass settings.");
        return new ShaderPassDefinition(parent.Name, parent.Stages.Concat(addition.Stages), parent.RenderState, parent.Execution);
    }

    private static void CheckPropertyReplacement(ShaderPropertyDefinition old, ShaderPropertyDefinition next)
    {
        static bool IsResource(ShaderPropertyType type) => type is ShaderPropertyType.Texture2D or ShaderPropertyType.UIntTexture2D or ShaderPropertyType.Texture3D or ShaderPropertyType.TextureCube or ShaderPropertyType.StorageBuffer;
        if (old.Type != next.Type && (IsResource(old.Type) || IsResource(next.Type)))
            throw new FormatException($"Replace Property '{old.Name}' cannot change its sampled resource layout.");
    }
}
