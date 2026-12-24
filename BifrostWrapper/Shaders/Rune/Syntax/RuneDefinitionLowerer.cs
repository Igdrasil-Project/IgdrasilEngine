using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.Core.Lexer;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

/// <summary>Converts linked declarations into runtime primitives without reparsing a document.</summary>
public static class RuneDefinitionLowerer
{
    public static RuneShaderDefinition LowerProgram(RuneLinkedProgram program, Func<string, string>? readSource = null)
        => RuneShaderDefinition.FromLinked(program, readSource);

    public static ShaderPropertyDefinition LowerProperty(RuneLinkedComponent component)
        => RuneShaderDefinition.LowerLinkedProperty(component);

    public static ShaderBindingDefinition LowerBinding(RuneLinkedComponent component)
    {
        if (component.Kind != "Binding") throw new ArgumentException("Expected binding.", nameof(component));
        var tokens = component.Parts.Single().Syntax.Branches.Select(n => n.Token.Content).ToArray();
        var arrow = tokens.Length > 2 && tokens[2] == "->" ? 1 :
            tokens.Length > 3 && tokens[2] == "-" && tokens[3] == ">" ? 2 : 0;
        if (arrow == 0 || tokens.Length < 3 + arrow)
            throw new FormatException($"Invalid binding '{component.Name}'.");
        var flags = tokens.Skip(3 + arrow).ToArray();
        if (flags.Length > 1 || flags.Any(f => !f.Equals("transpose", StringComparison.OrdinalIgnoreCase)))
            throw new FormatException($"Invalid binding flags for '{component.Name}'.");
        return new ShaderBindingDefinition(Enum.Parse<ShaderBindingSourceKind>(tokens[0], true),
            tokens[1], tokens[2 + arrow], flags.Length != 0);
    }

    public static ShaderStageDefinition LowerStage(RuneLinkedStage stage, Func<string, string>? readSource = null)
        => RuneShaderDefinition.LowerLinkedStage(stage, readSource ?? File.ReadAllText);

    /// <summary>Returns the selected module source blocks in linker dependency order.</summary>
    public static IReadOnlyList<RuneLoweredModuleBlock> LowerModuleBlocks(RuneLinkedStage stage,
        Func<string, string>? readSource = null)
    {
        if (stage.IsGenerated) return [];
        var result = new List<RuneLoweredModuleBlock>();
        foreach (var module in stage.Modules)
            foreach (var source in module.Sources)
            {
                var body = ReadBody(source, readSource ?? File.ReadAllText);
                result.Add(new(module.Module.Name, body.Document, body.Code, body.FirstLine));
            }
        return result;
    }

    internal static RuneLoweredBody ReadBody(RuneLinkedPart part, Func<string, string> read)
    {
        var token = part.Syntax.Branches.ElementAt(2).Token;
        if (token.Type == (int)RuneLexer.Kind.String)
        {
            var path = Path.GetFullPath(token.Content[1..^1], Path.GetDirectoryName(part.Path)!);
            return new(path, read(path), 0, path);
        }
        if (token.Type != (int)RuneLexer.Kind.EmbeddedSource || !token.Content.StartsWith("\"\"\""))
            throw new FormatException($"Invalid source in '{part.Path}'.");
        var end = token.Content.LastIndexOf("\"\"\"", StringComparison.Ordinal);
        if (end < 3) throw new FormatException($"Unclosed source in '{part.Path}'.");
        // Preserve whitespace and the initial newline for accurate source mapping.
        return new(part.Path, token.Content[3..end], token.Position.Line - 1, null);
    }
}

public sealed record RuneLoweredModuleBlock(string Module, string Document, string Code, int FirstLine);
internal sealed record RuneLoweredBody(string Document, string Code, int FirstLine, string? ExternalPath);

public partial class RuneShaderDefinition
{
    internal static ShaderPropertyDefinition LowerLinkedProperty(RuneLinkedComponent component)
    {
        if (component.Kind is not ("Property" or "InstanceProperty"))
            throw new ArgumentException("Expected property.", nameof(component));
        var node = component.Parts.Single().Syntax;
        var tokens = node.Branches.Select(n => n.Token.Content).ToArray();
        var equals = Array.IndexOf(tokens, "=");
        if (equals is not (2 or 3) || equals + 1 >= tokens.Length)
            throw new FormatException($"Invalid property '{component.Name}'.");
        var attributes = new List<ShaderPropertyAttribute>();
        foreach (var attribute in component.Attributes)
        {
            var token = attribute.Syntax.Token;
            // Reuse the existing attribute literal decoder, not the document parser.
            var remainder = ParsePropertyAttributes(token.Content, token.Position.Line, token.Position.Column, attributes);
            if (!string.IsNullOrWhiteSpace(remainder)) throw new FormatException("Unexpected attribute content.");
        }
        var property = new ShaderPropertyDefinition(ShaderPropertyDefinition.ParseType(tokens[0]), tokens[1],
            string.Concat(tokens.Skip(equals + 1)), equals == 3 ? tokens[2][1..^1] : null, attributes);
        if (attributes.Count != 0) _ = property.CreateDefaultValue();
        return property;
    }

    internal static ShaderStageDefinition LowerLinkedStage(RuneLinkedStage stage, Func<string, string> read)
    {
        var type = ParseStageType(stage.Stage);
        if (stage.IsGenerated)
        {
            if (type != ShaderType.VertexShader) throw new FormatException("Unsupported generated stage.");
            return new ShaderStageDefinition(type, null, FullscreenVertex) { IsGenerated = true };
        }
        var body = RuneDefinitionLowerer.ReadBody(stage.Source ?? throw new FormatException("Missing stage source."), read);
        return new ShaderStageDefinition(type, ShaderSourceLanguage.Rune, "main", body.ExternalPath, body.Code)
        {
            SourceMap = new(body.Document, body.FirstLine, body.Code.Split('\n').Select(_ => 0).ToArray())
        };
    }
}
