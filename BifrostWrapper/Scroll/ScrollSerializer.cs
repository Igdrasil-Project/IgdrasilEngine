using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Scroll v1 YAML reader/writer. Uses YAML nodes, never arbitrary object deserialization.</summary>
public static class ScrollSerializer
{
    /// <summary>Reads one v1 document, preserving source ranges and rejecting unknown schema fields.</summary>
    public static ScrollDocument Parse(string source, string document = "")
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length > 1024 * 1024) throw Error("SCROLL1000", "Scroll documents are limited to 1 MiB.", new(document));
        try
        {
            var yaml = new YamlStream();
            yaml.Load(new StringReader(source));
            if (yaml.Documents.Count != 1 || yaml.Documents[0].RootNode is not YamlMappingNode root)
                throw Error("SCROLL1001", "Expected a single YAML mapping document.", new(document));
            CheckCollection(root, document);
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            var locations = new Dictionary<string, ScrollLocation>(StringComparer.Ordinal);
            var values = new Dictionary<string, ScrollValue>(StringComparer.Ordinal);
            foreach (var (key, node) in root.Children)
            {
                var name = Scalar(key);
                if (name is not ("version" or "name" or "type" or "shader" or "parent" or "parameters"))
                    throw Error("SCROLL1002", $"Unknown root field '{name}'. Expected version, name, type, shader, parent or parameters.", At(key, document));
                locations.Add(name, At(node, document));
                if (name != "parameters") { fields.Add(name, Scalar(node)); continue; }
                if (node is not YamlMappingNode parameters) throw Error("SCROLL1003", "parameters must be a mapping (use {} for no overrides).", At(node, document));
                CheckCollection(parameters, document);
                foreach (var (property, value) in parameters.Children)
                {
                    var propertyName = Scalar(property);
                    if (value is YamlSequenceNode sequence)
                    {
                        CheckCollection(sequence, document);
                        values.Add(propertyName, new(null, Array.AsReadOnly(sequence.Select(Scalar).ToArray()), At(value, document), At(property, document)));
                    }
                    else values.Add(propertyName, new(Scalar(value), null, At(value, document), At(property, document), value is YamlScalarNode { Style: ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted }));
                }
            }
            void Required(string name)
            { if (!fields.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value)) throw Error("SCROLL1004", $"Required field '{name}' is missing or empty.", new(document)); }
            Required("version"); Required("name");
            if (!int.TryParse(fields["version"], NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version != 1)
                throw Error("SCROLL1005", $"Unsupported Scroll version '{fields["version"]}'; only version 1 is supported.", locations["version"]);
            if (!fields.ContainsKey("parent")) { Required("type"); Required("shader"); }
            foreach (var optional in new[] {"parent", "shader", "type"})
                if (fields.TryGetValue(optional, out var value) && string.IsNullOrWhiteSpace(value))
                    throw Error("SCROLL1004", $"Field '{optional}' cannot be empty.", locations[optional]);
            return new(version, fields["name"], fields.GetValueOrDefault("type"), fields.GetValueOrDefault("shader"), fields.GetValueOrDefault("parent"),
                new System.Collections.ObjectModel.ReadOnlyDictionary<string, ScrollValue>(values),
                new System.Collections.ObjectModel.ReadOnlyDictionary<string, ScrollLocation>(locations));
        }
        catch (YamlException error) { throw Error("SCROLL1000", error.Message, new(document, (int)error.Start.Line - 1, (int)error.Start.Column - 1)); }
        catch (ScrollException error) when (error.Diagnostics.Any(d => d.Location.Document.Length == 0))
        { throw new ScrollException(error.Diagnostics.Select(d => d with { Location = d.Location with { Document = document } }).ToArray()); }
    }

    /// <summary>Writes deterministic local overrides. Rune tuple scalars are canonical; comments/formatting are not retained.</summary>
    public static string Write(ScrollDocument document)
    {
        var root = new YamlMappingNode { {"version", document.Version.ToString(CultureInfo.InvariantCulture)}, {"name", document.Name} };
        if (document.Type is { } type) root.Add("type", type);
        if (document.ShaderReference is { } shader) root.Add("shader", shader);
        if (document.ParentReference is { } parent) root.Add("parent", parent);
        var parameters = new YamlMappingNode();
        foreach (var (name, value) in document.ParameterOverrides.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            // Flat sequences are valid only for Rune vectors/matrices. Preserve scalar strings verbatim:
            // a String property containing "(1,2)" must never become a YAML collection.
            YamlNode node = new YamlScalarNode(value.Sequence is { } sequence ? "(" + string.Join(", ", sequence) + ")" : value.Scalar);
            if (value.IsQuoted && node is YamlScalarNode scalar) scalar.Style = ScalarStyle.DoubleQuoted;
            parameters.Add(name, node);
        }
        root.Add("parameters", parameters);
        var writer = new StringWriter(CultureInfo.InvariantCulture);
        new YamlStream(new YamlDocument(root)).Save(writer, false);
        return writer.ToString();
    }

    private static void CheckCollection(YamlNode node, string document)
    {
        if (!node.Tag.IsEmpty || !node.Anchor.IsEmpty) throw Error("SCROLL1006", "YAML tags and anchors are not supported.", At(node, document));
    }
    private static string Scalar(YamlNode node)
    {
        if (!node.Tag.IsEmpty || !node.Anchor.IsEmpty || node is not YamlScalarNode scalar || scalar.Value is null ||
            (scalar.Style == YamlDotNet.Core.ScalarStyle.Plain && scalar.Value is "null" or "Null" or "NULL" or "~" or ""))
            throw Error("SCROLL1006", "Expected a scalar value; null, tags, anchors and nested objects are not supported.", At(node, ""));
        return scalar.Value;
    }
    internal static ScrollLocation At(YamlNode node, string document) => new(document, Math.Max(0, (int)node.Start.Line - 1), Math.Max(0, (int)node.Start.Column - 1), Math.Max(1, (int)(node.End.Index - node.Start.Index)));
    internal static ScrollException Error(string code, string message, ScrollLocation location) => new([new(code, message, location)]);
}
