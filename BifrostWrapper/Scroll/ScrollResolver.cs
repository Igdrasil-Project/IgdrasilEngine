using System.Collections.ObjectModel;
using System.Globalization;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Operation-scoped dependency resolver using an existing asset source, not a second registry.</summary>
/// <param name="getAsset">Looks up a canonical project key in the caller's asset manager.</param>
/// <param name="validateTexture">Checks existence, numeric category and resource metadata without GPU initialization.</param>
/// <param name="instanceTypes">Explicit supported categories; Pipeline is the v1 default.</param>
public sealed class ScrollResolver(Func<string, object?> getAsset, Action<string, ShaderPropertyDefinition> validateTexture,
    IReadOnlySet<string>? instanceTypes = null)
{
    private readonly Dictionary<string, ResolvedScroll> _resolved = new(StringComparer.Ordinal);
    private readonly List<string> _chain = [];

    /// <summary>Recognizes the same case-insensitive defaults as Forge, including the empty white fallback.</summary>
    public static bool IsDefaultTextureReference(string reference) => reference.Length == 0 || Forge.ForgeParameters.IsDefaultTexture(reference);

    /// <summary>Resolves all ancestors and typed parameters, caching immutable results during this operation.</summary>
    public ResolvedScroll Resolve(string identity)
    {
        if (_resolved.TryGetValue(identity, out var cached)) return cached;
        if (_chain.Contains(identity, StringComparer.Ordinal) || _chain.Count >= 128)
            throw ScrollSerializer.Error("SCROLL2000", "Inheritance cycle or depth limit: " + string.Join(" -> ", _chain.Append(identity)), new(identity));
        if (getAsset(identity) is not ScrollAsset asset) throw ScrollSerializer.Error("SCROLL2001", $"Missing Scroll asset '{identity}' (chain: {string.Join(" -> ", _chain)}).", new(identity));
        _chain.Add(identity);
        try
        {
            var document = asset.Parse();
            ScrollLocation Field(string name) => document.SourceLocations.GetValueOrDefault(name) ?? new(asset.SourcePath);
            ResolvedScroll? parent = null;
            if (document.ParentReference is { } parentKey)
                try { parent = Resolve(parentKey); }
                catch (ScrollException error) { throw new ScrollException(error.Diagnostics.Append(new ScrollDiagnostic("SCROLL2002", $"While resolving parent '{parentKey}' of '{identity}'. Chain: {string.Join(" -> ", _chain)}", Field("parent"))).ToArray()); }
            var type = document.Type ?? parent!.InstanceType;
            var shaderKey = document.ShaderReference ?? parent!.ShaderReference;
            if (!(instanceTypes?.Contains(type) ?? type == "Pipeline")) throw ScrollSerializer.Error("SCROLL2003", $"Unknown Scroll instance type '{type}'. Supported by this resolver: {string.Join(", ", instanceTypes ?? new HashSet<string> { "Pipeline" })}.", Field("type"));
            if (parent is not null && (parent.InstanceType != type || parent.ShaderReference != shaderKey))
                throw ScrollSerializer.Error("SCROLL2004", $"Child '{identity}' must retain parent '{parent.AssetIdentity}' shader and type.", Field(document.Type != parent.InstanceType ? "type" : "shader"));
            if (getAsset(shaderKey) is not IShaderDefinitionSource shader)
                throw ScrollSerializer.Error("SCROLL2005", $"Scroll '{identity}' references missing Rune definition '{shaderKey}'.", Field("shader"));
            var parameters = new Dictionary<string, ScrollParameter>(StringComparer.Ordinal);
            var dependencies = new HashSet<string>(StringComparer.Ordinal) { shaderKey };
            if (parent is not null) { dependencies.Add(parent.AssetIdentity); dependencies.UnionWith(parent.Dependencies); }
            var diagnostics = new List<ScrollDiagnostic>();
            foreach (var property in shader.Properties)
            {
                try
                {
                    var runeDefault = property.CreateDefaultValue()!;
                    var effective = parent?.EffectiveParameters.GetValueOrDefault(property.Name);
                    parameters.Add(property.Name, effective is null ? new(property, runeDefault, runeDefault, null, Field("shader"), false) : effective with { IsLocalOverride = false });
                }
                catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
                { diagnostics.Add(new("SCROLL2006", $"Invalid Rune default '{shaderKey}/{property.Name}': {error.Message}", Field("shader"))); }
            }
            foreach (var (name, raw) in document.ParameterOverrides)
            {
                if (!parameters.TryGetValue(name, out var previous))
                {
                    var similar = shader.Properties.Where(p => p.Name.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(p.Name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name);
                    diagnostics.Add(new("SCROLL2007", $"Scroll '{identity}', shader '{shaderKey}': unknown property '{name}'. Declared properties: {string.Join(", ", similar.DefaultIfEmpty(string.Join(", ", shader.Properties.Select(p => p.Name))))}.", raw.NameLocation));
                    continue;
                }
                try { parameters[name] = previous with { Value = Decode(previous.Property, raw), SourceAsset = identity, Location = raw.Location, IsLocalOverride = true }; }
                catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
                { diagnostics.Add(new("SCROLL2008", $"Scroll '{identity}', shader '{shaderKey}', property '{name}': {error.Message}", raw.Location)); }
            }
            foreach (var parameter in parameters.Values)
            {
                try
                {
                    _ = parameter.Property.ValidateValue(parameter.Value);
                    if (parameter.Property.Type is not (ShaderPropertyType.Texture2D or ShaderPropertyType.UIntTexture2D)) continue;
                    var reference = (string)parameter.Value;
                    validateTexture(reference, parameter.Property);
                    if (!IsDefaultTextureReference(reference)) dependencies.Add(reference);
                }
                catch (Exception error) when (error is ArgumentException or InvalidOperationException or KeyNotFoundException or NotSupportedException)
                { diagnostics.Add(new("SCROLL2009", $"Scroll '{identity}', texture '{parameter.Property.Name}': {error.Message}", parameter.Location)); }
            }
            if (diagnostics.Count != 0) throw new ScrollException(diagnostics.AsReadOnly());
            return _resolved[identity] = new(identity, document, type, shaderKey, shader, new ReadOnlyDictionary<string, ScrollParameter>(parameters), Array.AsReadOnly(dependencies.Order(StringComparer.Ordinal).ToArray()));
        }
        finally { _chain.RemoveAt(_chain.Count - 1); }
    }

    /// <summary>Decodes through the actual Rune literal parser and validation metadata, with exact sequence dimensions.</summary>
    public static object Decode(ShaderPropertyDefinition property, ScrollValue raw)
    {
        var literal = raw.Scalar ?? "(" + string.Join(",", raw.Sequence!) + ")";
        if (property.Type is ShaderPropertyType.Vector2 or ShaderPropertyType.Vector3 or ShaderPropertyType.Vector4 or ShaderPropertyType.Matrix2x2 or ShaderPropertyType.Matrix3x3 or ShaderPropertyType.Matrix4x4)
        {
            var components = literal.Trim().Trim('(', ')').Split(',');
            if (literal != "Identity" && components.Any(string.IsNullOrWhiteSpace)) throw new FormatException("Missing vector/matrix component.");
        }
        if (raw.Sequence is not null && property.Type is not (ShaderPropertyType.Vector2 or ShaderPropertyType.Vector3 or ShaderPropertyType.Vector4 or ShaderPropertyType.Matrix2x2 or ShaderPropertyType.Matrix3x3 or ShaderPropertyType.Matrix4x4))
            throw new FormatException($"{property.Type} requires a scalar value.");
        if (property.Type is ShaderPropertyType.Int or ShaderPropertyType.UInt && (raw.IsQuoted || !double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) && property.Metadata.EnumOptions.Any(option => option.Label == literal))
            literal = property.Metadata.ResolveEnum(literal).ToString(CultureInfo.InvariantCulture);
        object value;
        if (property.Type is ShaderPropertyType.String or ShaderPropertyType.Texture2D or ShaderPropertyType.UIntTexture2D) value = literal;
        else value = new ShaderPropertyDefinition(property.Type, property.Name, literal).CreateDefaultValue()!;
        return property.ValidateValue(value)!;
    }
}
