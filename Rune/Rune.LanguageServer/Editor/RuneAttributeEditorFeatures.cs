using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Lexer;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Attribute assistance derived from the runtime registry, including incomplete declarations.</summary>
internal static class RuneAttributeEditorFeatures
{
    private static Match Context(RuneEditorSnapshot syntax, RunePosition position)
    {
        var line = syntax.Source.Line(position.Line);
        return Regex.Match(line[..Math.Clamp(position.Character, 0, line.Length)],
            @"\[\s*(?<name>[A-Za-z_][A-Za-z0-9_]*)?(?:\s*\((?<arguments>[^\]]*))?$");
    }

    internal static IReadOnlyList<RuneCompletionItem>? Complete(RuneEditorSnapshot syntax, RunePosition position)
    {
        var line = syntax.Source.Line(position.Line);
        var prefix = line[..Math.Clamp(position.Character, 0, line.Length)];
        var assignment = Regex.Match(prefix, @"(?:^|\])\s*(?:Int|UInt)\s+(?<name>\w+)\s*=\s*[^\s]*$",
            RegexOptions.IgnoreCase);
        if (assignment.Success &&
            (syntax.Definition?.Properties ?? syntax.Module?.Properties.Concat(syntax.Module.InstanceProperties))
            ?.FirstOrDefault(item => item.Name == assignment.Groups["name"].Value) is
            { } definition && definition.Metadata.EnumValues.Count > 0)
            return definition.Metadata.EnumValues.Select(value => new RuneCompletionItem(
                value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                definition.Metadata.EnumOptions.FirstOrDefault(item => item.Value == value)?.Label ?? "Enum value",
                "Declared numeric Enum value; shader bindings remain numeric.", 12)).ToArray();
        var context = Context(syntax, position);
        if (!context.Success) return null;
        var symbols = RuneSymbolProvider.Flatten(RuneSymbolProvider.GetSymbols(syntax)).ToArray();
        var block = symbols.LastOrDefault(item =>
            (item.Category is "Properties" or "InstanceProperties") &&
            RuneBuiltInProvider.Contains(item.Range, position));
        if (block is null) return null;
        ShaderPropertyType? type = null;
        var property = symbols.FirstOrDefault(item =>
            item.Category == "Property" && item.SelectionRange.Start.Line >= position.Line &&
            RuneBuiltInProvider.Contains(block.Range, item.SelectionRange.Start));
        if (property is not null)
        {
            var offset = syntax.Source.Offset(property.SelectionRange.Start);
            var token = syntax.Lexical.Tokens.LastOrDefault(item =>
                item.Offset < offset && item.Kind == RuneTokenKind.Identifier);
            if (token is not null)
                try
                {
                    type = ShaderPropertyDefinition.ParseType(token.Text);
                }
                catch (FormatException)
                {
                }
        }

        if (context.Groups["arguments"].Success)
        {
            var descriptor = ShaderPropertyAttributeRegistry.Find(context.Groups["name"].Value);
            var argumentTokens = RuneLexer.Scan(new(syntax.Source.Document, context.Groups["arguments"].Value)).Tokens
                .Where(item => item.Kind != RuneTokenKind.Comment).ToArray();
            var separator = Array.FindLastIndex(argumentTokens,
                item => item.Kind == RuneTokenKind.Symbol && item.Text == ",");
            var member = argumentTokens.Skip(separator + 1).ToArray();
            var values = descriptor?.ArgumentKind switch
            {
                "number" => new[] { "0", "1" }, "string" => new[] { "\"\"" },
                "enum" when member.Any(item => item.Kind == RuneTokenKind.Symbol && item.Text == "=") => new[]
                    { "0", "1" },
                "enum" when (type is null or ShaderPropertyType.Int or ShaderPropertyType.UInt) && member.Length == 1 &&
                            member[0].Kind == RuneTokenKind.String => new[] { "=" },
                "enum" when type is null or ShaderPropertyType.Int or ShaderPropertyType.UInt => new[]
                    { "0", "1", "\"Label\"" },
                "enum" => new[] { "0", "1" }, _ => Array.Empty<string>()
            };
            return values.Select(value =>
                new RuneCompletionItem(value, descriptor!.Signature, descriptor.Documentation, 12)).ToArray();
        }

        return ShaderPropertyAttributeRegistry.Attributes.Where(item => type is null || item.Supports(type.Value))
            .Select(item => new RuneCompletionItem(item.Name, item.Signature, item.Documentation, 14)).ToArray();
    }

    internal static object? SignatureHelp(RuneEditorSnapshot syntax, RunePosition position)
    {
        var context = Context(syntax, position);
        var descriptor = context.Success ? ShaderPropertyAttributeRegistry.Find(context.Groups["name"].Value) : null;
        if (descriptor is null || !context.Groups["arguments"].Success) return null;
        var arguments = context.Groups["arguments"].Value;
        var commas = Regex.Matches(arguments, "\"(?:[^\"\\\\]|\\\\.)*\"|(?<comma>,)")
            .Count(match => match.Groups["comma"].Success);
        if (descriptor.Name == "Enum")
        {
            var signatures = new[] { "Enum(value, ...)", "Enum(\"Label\", ...)", "Enum(\"Label\" = value, ...)" };
            var literals = Regex.Matches(arguments, "\"(?:[^\"\\\\]|\\\\.)*\"|[+-]?[0-9]+(?:\\.[0-9]*)?");
            var strings = literals.Count(item => item.Value.StartsWith('"'));
            var explicitValue = RuneLexer.Scan(new(syntax.Source.Document, arguments)).Tokens
                .Any(item => item.Kind == RuneTokenKind.Symbol && item.Text == "=");
            return new
            {
                signatures = signatures.Select(label => new
                {
                    label, documentation = new { kind = "markdown", value = descriptor.Documentation },
                    parameters = label[(label.IndexOf('(') + 1)..^1].Split(", ")
                        .Select(parameter => new { label = parameter }).ToArray()
                }).ToArray(),
                activeSignature = explicitValue ? 2 : strings == 0 ? 0 : strings == literals.Count ? 1 : 2,
                activeParameter = Math.Min(commas, 1)
            };
        }

        var labels = descriptor.Signature.Contains('(')
            ? descriptor.Signature[(descriptor.Signature.IndexOf('(') + 1)..^1].Split(", ")
            : [];
        return new
        {
            signatures = new[]
            {
                new
                {
                    label = descriptor.Signature,
                    documentation = new { kind = "markdown", value = descriptor.Documentation },
                    parameters = labels.Select(label => new { label }).ToArray()
                }
            },
            activeSignature = 0, activeParameter = Math.Min(commas, Math.Max(0, labels.Length - 1))
        };
    }

    internal static string? Hover(string name) => ShaderPropertyAttributeRegistry.Find(name) is { } descriptor
        ? descriptor.Signature + "\n\n" + descriptor.Category + ". " + descriptor.Documentation
        : null;
}
