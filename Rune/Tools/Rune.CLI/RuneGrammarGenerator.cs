using System.Text.Json;
using System.Text.RegularExpressions;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Generates the single TextMate grammar consumed by VS Code and Rider from shared vocabulary/runtime enums.</summary>
public static class RuneGrammarGenerator
{
    public static void Write(string directory)
    {
        Directory.CreateDirectory(directory);

        var grammar = new
        {
            name = "Rune", scopeName = "source.rune", fileTypes = new[] { "rune", "runemodule", "runebase" }, patterns =
                new[]
                {
                    new { name = "comment.line.double-slash.rune", begin = "//", end = "$" },
                    new { name = "comment.block.rune", begin = "/\\*", end = "\\*/" },
                    new
                    {
                        name = "meta.stage.rune", contentName = "meta.embedded.block.slang",
                        begin = "\\b(Vertex|Fragment|Geometry|Compute|Source)\\s*(=)\\s*(\"\"\")\\s*(?://.*)?$",
                        end = "^\\s*(\"\"\")\\s*(?://.*)?$",
                        beginCaptures = new Dictionary<string, object>
                        {
                            ["1"] = new { name = "storage.type.stage.rune" },
                            ["2"] = new { name = "keyword.operator.assignment.rune" },
                            ["3"] = new { name = "punctuation.definition.embedded.begin.rune" }
                        },
                        endCaptures = new Dictionary<string, object>
                            { ["1"] = new { name = "punctuation.definition.embedded.end.rune" } },
                        patterns = new object[]
                        {
                            Match(@"\bRune[A-Za-z0-9_]*\b", "support.function.rune"), new { include = "source.slang" }
                        }
                    },
                    new
                    {
                        match =
                            "\\b(Shader|Module|RenderTarget|Pass|Import|Extends|Requires|Implements|Dispatch)\\s+(\"[^\"]*\")",
                        captures = new Dictionary<string, object>
                        {
                            ["1"] = new { name = "keyword.declaration.rune" },
                            ["2"] = new { name = "entity.name.type.rune" }
                        }
                    },
                    new
                    {
                        match = "\\b(InputTexture)\\s+([A-Za-z_]\\w*)\\s+(\"[^\"]*\")\\s+([A-Za-z_]\\w*|[0-9]+)",
                        captures = new Dictionary<string, object>
                        {
                            ["1"] = new { name = "keyword.control.resource.rune" },
                            ["2"] = new { name = "variable.other.property.rune" },
                            ["3"] = new { name = "variable.other.resource.rune" },
                            ["4"] = new { name = "variable.other.attachment.rune" }
                        }
                    },
                    new
                    {
                        match = "(\\[)\\s*([A-Za-z_][A-Za-z0-9_]*)",
                        captures = new Dictionary<string, object>
                        {
                            ["1"] = new { name = "punctuation.definition.attribute.rune" },
                            ["2"] = new { name = "entity.other.attribute-name.rune" }
                        }
                    },
                    new
                    {
                        match = "\\b(Target|InputColor|InputDepth|InputIds|After)\\s+(\"[^\"]*\")",
                        captures = new Dictionary<string, object>
                        {
                            ["1"] = new { name = "keyword.control.resource.rune" },
                            ["2"] = new { name = "variable.other.resource.rune" }
                        }
                    },
                    new
                    {
                        name = "string.quoted.double.rune", begin = "\"", end = "\"",
                        patterns = new[] { new { name = "constant.character.escape.rune", match = "\\\\." } }
                    },
                    Match("(?i)" + Words(RuneLanguageFacts.PropertyTypes), "storage.type.rune"),
                    Match(Words(RuneLanguageFacts.Keywords), "keyword.control.rune"),
                    Match(
                        "(?i)" + Words(RuneLanguageFacts.Values.Values.SelectMany(value => value)
                            .Concat(["true", "false"])), "constant.language.rune"),
                    Match(@"(?<!\w)[+-]?(?:0[xX][0-9a-fA-F]+|(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?)[fFuU]?\b",
                        "constant.numeric.rune"),
                    Match(@"[{}\[\](),]", "punctuation.section.rune"), Match(@"(?:->|=)", "keyword.operator.rune")
                }
        };
        var configuration = new
        {
            comments = new { lineComment = "//", blockComment = new[] { "/*", "*/" } },
            brackets = new[] { new[] { "{", "}" }, new[] { "[", "]" }, new[] { "(", ")" } },
            autoClosingPairs = new object[]
                { new { open = "{", close = "}" }, new { open = "[", close = "]" }, new { open = "(", close = ")" } },
            surroundingPairs = new[] { new[] { "{", "}" }, new[] { "[", "]" }, new[] { "(", ")" } },
            indentationRules = new { increaseIndentPattern = "^.*\\{[^}]*$", decreaseIndentPattern = "^\\s*\\}" },
            folding = new
            {
                markers = new
                {
                    start = "^\\s*(?://\\s*#?region\\b|(?:Vertex|Fragment|Geometry|Compute|Source)\\s*=\\s*\"\"\")",
                    end = "^\\s*(?://\\s*#?endregion\\b|\"\"\")"
                }
            },
            onEnterRules = new object[]
            {
                new
                {
                    beforeText = "^\\s*(Vertex|Fragment|Geometry|Compute|Source)\\s*=\\s*\"\"\"\\s*$",
                    action = new { indent = "indent" }
                }
            }
        };
        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(Path.Combine(directory, "rune.tmLanguage.json"),
            JsonSerializer.Serialize(grammar, options) + "\n");
        File.WriteAllText(Path.Combine(directory, "language-configuration.json"),
            JsonSerializer.Serialize(configuration, options) + "\n");
        File.WriteAllText(Path.Combine(directory, "language-facts.json"),
            JsonSerializer.Serialize(
                new { RuneLanguageFacts.Keywords, RuneLanguageFacts.PropertyTypes, RuneLanguageFacts.Values },
                options) + "\n");
        return;

        static string Words(IEnumerable<string> words) => $@"\b(?:{string.Join("|",
            words.Distinct().OrderByDescending(word => word.Length)
                .Select(Regex.Escape))})\b";

        object Match(string expression, string name) => new { name, match = expression };
    }
}
