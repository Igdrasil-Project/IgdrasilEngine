using System.Text.RegularExpressions;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Resolves Rune names within one shader. Slang locals and arbitrary strings are never globally replaced.</summary>
public sealed class RuneNavigationIndex
{
    private readonly RuneSyntaxResult _syntax;
    private readonly List<RuneNamedSymbol> _symbols = [];
    private readonly List<RuneToken> _shaderTokens = [];

    /// <summary>Declarations recovered by the shared outline and runtime syntax analysis.</summary>
    public IReadOnlyList<RuneNamedSymbol> Symbols => _symbols;

    /// <summary>Builds a source index without compiling or initializing graphics.</summary>
    public RuneNavigationIndex(RuneSyntaxResult syntax)
    {
        _syntax = syntax;
        var source = syntax.Source;
        var outline = RuneSymbolProvider.Flatten(RuneSymbolProvider.GetSymbols(syntax)).ToArray();
        foreach (var declaration in outline.Where(item => item.Category is "Shader" or "Property" or "RenderTarget" or "Pass"))
        {
            var start = source.Offset(declaration.SelectionRange.Start);
            var end = source.Offset(declaration.SelectionRange.End);
            if (start < end && source.Text[start] == '"') { start++; end--; }
            else if (declaration.Category is "Pass" or "Shader") continue; // Unnamed declaration.
            _symbols.Add(new(source.Text[start..end], declaration.Category, Range(start, end)));
        }

        var tokens = syntax.Lexical.Tokens.Where(token => token.Kind is not (RuneTokenKind.Comment or RuneTokenKind.EmbeddedSource)).ToArray();
        foreach (var line in tokens.GroupBy(token => source.Position(token.Offset).Line))
        {
            var items = line.ToArray();
            if (items.Length == 0 || items[0].Text != "ColorNames") continue;
            var target = outline.LastOrDefault(item => item.Category == "RenderTarget" && RuneBuiltInProvider.Contains(item.Range, source.Position(items[0].Offset)));
            if (target is null) continue;
            foreach (var name in items.Skip(1).Where(item => item.Kind == RuneTokenKind.Identifier))
                _symbols.Add(new(name.Text, "Attachment", TokenRange(name)) { Owner = target.Name });
        }
        foreach (var line in tokens.GroupBy(token => source.Position(token.Offset).Line))
        {
            var items = line.ToArray();
            if (items.Length == 0) continue;
            var context = outline.LastOrDefault(item => RuneBuiltInProvider.Contains(item.Range, source.Position(items[0].Offset)));
            if (context?.Category == "Bindings" && items.Length >= 5 && items[2].Text == "-" && items[3].Text == ">")
            {
                var property = items[0].Text.Equals("Property", StringComparison.OrdinalIgnoreCase) ? Unique(items[1].Text, "Property") : null;
                property?.References.Add(TokenRange(items[1]));
                if (property?.Name == items[4].Text) property.References.Add(TokenRange(items[4]));
                else _symbols.Add(new(items[4].Text, "Alias", TokenRange(items[4])));
            }
            if (context?.Category != "Pass" || items.Length < 2) continue;
            if (items[0].Text == "InputTexture")
            {
                Unique(items[1].Text, "Property")?.References.Add(TokenRange(items[1]));
                if (items.Length > 2) Unique(items[2].Text.Trim('"'), "RenderTarget")?.References.Add(TokenRange(items[2]));
                if (items.Length > 3)
                {
                    var targetName = items[2].Text.Trim('"');
                    var attachments = _symbols.Where(item => item.Category == "Attachment" && item.Owner == targetName && item.Name == items[3].Text).ToArray();
                    if (attachments.Length == 1) attachments[0].References.Add(TokenRange(items[3]));
                }
                for (var index = 4; index + 1 < items.Length; index++)
                    if (items[index].Text == "Optional") Unique(items[index + 1].Text, "Property")?.References.Add(TokenRange(items[index + 1]));
                continue;
            }
            var category = items[0].Text switch
            {
                "Target" or "InputColor" or "InputDepth" or "InputIds" => "RenderTarget",
                "After" => "Pass",
                _ => null
            };
            if (category is null) continue;
            foreach (var reference in items.Skip(1).Where(item => item.Kind is RuneTokenKind.String or RuneTokenKind.Identifier))
            {
                if (reference.Text == "Window" && reference.Kind == RuneTokenKind.Identifier) continue;
                Unique(reference.Text.Trim('"'), category)?.References.Add(TokenRange(reference));
            }
        }

        foreach (var stage in syntax.Lexical.Tokens.Where(token => token.Kind == RuneTokenKind.EmbeddedSource))
        {
            // Shared lexical scanner is reused only for token boundaries here, not as a Slang parser.
            var lexical = RuneLexer.Scan(new(source.Document, stage.Text));
            var embedded = lexical.Tokens;
            var shaderTokens = embedded.Where(token => token.Kind is not (RuneTokenKind.Comment or RuneTokenKind.String))
                .Select(token => token with { Offset = token.Offset + stage.Offset }).ToArray();
            _shaderTokens.AddRange(shaderTokens);
            foreach (var symbol in _symbols.Where(item => item.Category is "Property" or "Alias"))
            {
                var occurrences = shaderTokens.Select((token, index) => (token, index)).Where(item => item.token.Kind == RuneTokenKind.Identifier && item.token.Text == symbol.Name).ToArray();
                var opaque = lexical.Diagnostics.Count > 0 || shaderTokens.Any(token => token.Text is "#" or "import" or "include" || token.Text.Contains('\\'));
                var shadowed = occurrences.Any(item => IsDeclaration(shaderTokens, item.index));
                if (opaque || shadowed)
                {
                    symbol.RenameBlocker = "Embedded Slang contains preprocessing/imports or a potentially shadowing declaration. Rename requires full Slang semantic resolution.";
                    continue;
                }
                foreach (var (token, index) in occurrences)
                    if (index == 0 || shaderTokens[index - 1].Text != ".") symbol.References.Add(TokenRange(token));
            }
        }
        if (syntax.Definition?.Passes.SelectMany(pass => pass.Stages).Any(stage => stage.SourcePath is not null && stage.Code is null) == true)
            foreach (var symbol in _symbols.Where(item => item.Category is "Property" or "Alias"))
                symbol.RenameBlocker = "File-backed stages are not rewritten. Inline the stage or rename its Slang references separately.";
        foreach (var group in _symbols.GroupBy(item => (Category: item.Category == "Alias" ? "Property" : item.Category, item.Name, item.Owner)).Where(group => group.Count() > 1))
            foreach (var symbol in group) symbol.RenameBlocker = "Duplicate declarations make this symbol ambiguous.";
    }

    /// <summary>Finds the declaration owning a name occurrence at the caret.</summary>
    public RuneNamedSymbol? At(RunePosition position) => _symbols.FirstOrDefault(symbol =>
        Contains(symbol.Declaration, position) || symbol.References.Any(range => Contains(range, position))) ??
        _symbols.FirstOrDefault(symbol => symbol.Declaration.End == position || symbol.References.Any(range => range.End == position));

    /// <summary>Returns the occurrence under the caret for prepareRename.</summary>
    public RuneRange? Occurrence(RuneNamedSymbol symbol, RunePosition position)
    {
        foreach (var range in new[] { symbol.Declaration }.Concat(symbol.References))
            if (Contains(range, position) || range.End == position) return range;
        return null;
    }

    /// <summary>Validates completeness, spelling and capture safety before producing source edits.</summary>
    public IReadOnlyList<RuneTextEdit> Rename(RuneNamedSymbol symbol, string newName)
    {
        if (_syntax.Diagnostics.Any(item => item.Severity == RuneDiagnosticSeverity.Error)) throw new ArgumentException("Fix Rune syntax errors before renaming.");
        if (symbol.RenameBlocker is not null) throw new ArgumentException(symbol.RenameBlocker);
        if (newName == symbol.Name) return [];
        var identifier = symbol.Category is "Property" or "Alias";
        if (symbol.Category == "Attachment" && !Regex.IsMatch(newName, @"^[A-Za-z_][A-Za-z0-9_]*$"))
            throw new ArgumentException("An attachment name must be an ASCII identifier.");
        if (identifier ? !Regex.IsMatch(newName, @"^[A-Za-z_][A-Za-z0-9_]*$") || newName.StartsWith("Rune", StringComparison.Ordinal) || newName.StartsWith("_Rune", StringComparison.Ordinal) || newName == "main" || RuneLanguageFacts.Keywords.Contains(newName) || IsReserved(newName)
            : string.IsNullOrWhiteSpace(newName) || newName.Any(character => char.IsControl(character) || character is '"' or '\\'))
            throw new ArgumentException("The new name is not a valid, non-reserved Rune symbol name.");
        if (_symbols.Any(other => !ReferenceEquals(other, symbol) && other.Name == newName &&
            (identifier ? other.Category is "Property" or "Alias" : other.Category == symbol.Category && other.Owner == symbol.Owner)))
            throw new ArgumentException("The new name conflicts with an existing declaration.");
        if (identifier && _shaderTokens.Any(token => token.Kind == RuneTokenKind.Identifier && token.Text == newName))
            throw new ArgumentException("The new name already occurs in embedded Slang and may capture another symbol.");
        return new[] { symbol.Declaration }.Concat(symbol.References).Distinct().Select(range => new RuneTextEdit(range, newName)).ToArray();
    }

    private RuneNamedSymbol? Unique(string name, string category)
    {
        var matches = _symbols.Where(item => item.Name == name && item.Category == category).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
    private RuneRange Range(int start, int end) => new(_syntax.Source.Position(start), _syntax.Source.Position(end));
    private RuneRange TokenRange(RuneToken token) => token.Kind == RuneTokenKind.String ? Range(token.Offset + 1, token.Offset + token.Length - 1) : Range(token.Offset, token.Offset + token.Length);
    private static bool Contains(RuneRange range, RunePosition position) =>
        (position.Line > range.Start.Line || position.Line == range.Start.Line && position.Character >= range.Start.Character) &&
        (position.Line < range.End.Line || position.Line == range.End.Line && position.Character < range.End.Character);
    private static bool IsDeclaration(RuneToken[] tokens, int index)
    {
        if (index == 0) return false;
        var previous = tokens[index - 1];
        if (previous.Text is "]" or ">") return true;
        if (previous.Kind == RuneTokenKind.Identifier && previous.Text is not ("return" or "case" or "throw" or "else")) return true;
        // A comma can introduce another declarator; refusing is safer than renaming a local.
        return previous.Text == "," && index + 1 < tokens.Length && tokens[index + 1].Text is "=" or ";" or "[";
    }
    private static bool IsReserved(string name) =>
        Regex.IsMatch(name, @"^(?:void|bool|u?int|half|float|double)(?:[1-4](?:x[1-4])?)?$") ||
        new[] { "return", "for", "while", "if", "else", "switch", "case", "default", "break", "continue", "struct", "class", "interface", "namespace", "typedef", "using", "import", "const", "static", "uniform", "in", "out", "inout", "true", "false", "this", "sizeof" }.Contains(name);
}
