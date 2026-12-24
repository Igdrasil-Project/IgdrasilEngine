using SynLex.SemanticAnalysis;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.Core.Lexer;

namespace IgdrasilEngine.RuneTooling.Core.LanguageServices;

public sealed record RuneOffsetEdit(string Path, int Offset, int Length, string Text);
public sealed record RuneHighlight(int Offset, int Length, string Type);

public static class RuneEditing
{
    // Only contracts have a reference model sufficiently complete for this operation.
    // The host must supply all project roots and reject stale snapshots before applying edits.
    public static IReadOnlyList<RuneOffsetEdit> RenameContract(SymbolIndex index, string path,
        int offset, string name, Func<string, string> read, bool completeProject)
    {
        if (!completeProject) throw new InvalidOperationException("A complete project index is required.");
        var symbol = index.Find(path, offset) ?? throw new ArgumentException("No unambiguous symbol.");
        if (symbol.Id.Kind != "Contract") throw new ArgumentException("Only contract rename is supported.");
        if (string.IsNullOrEmpty(name) || !(char.IsAsciiLetter(name[0]) || name[0] == '_') ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) throw new ArgumentException("Invalid contract name.");
        if (name == symbol.Name) return [];
        if (index.Symbols.Any(s => s.Id != symbol.Id && s.Id.Kind == "Contract" && s.Name == name))
            throw new ArgumentException("Contract name already exists in the project.");
        var edits = new List<RuneOffsetEdit>();
        foreach (var group in index.References(symbol.Id).Select(r => r.Location).Append(symbol.Declaration).Distinct().GroupBy(l => l.Document))
        {
            var text = read(group.Key);
            foreach (var location in group.OrderByDescending(l => l.Offset))
            {
                if (location.Offset < 0 || location.Length < 0 || location.Offset > text.Length - location.Length ||
                    text.Substring(location.Offset, location.Length) != "\"" + symbol.Name + "\"")
                    throw new InvalidOperationException("Stale or unsupported reference span.");
                edits.Add(new(group.Key, location.Offset + 1, location.Length - 2, name));
            }
        }
        return edits;
    }

    public static IReadOnlyList<RuneHighlight> Highlights(RuneSourceText source, SymbolIndex index)
    {
        var result = new List<RuneHighlight>();
        foreach (var token in RuneLexer.Tokenize(source).Tokens ?? [])
        {
            if (token.Length <= 0 || token.Content.Contains('\n') || token.Content.Contains('\r')) continue;
            var symbol = index.Find(source.Document, token.Offset);
            var type = symbol?.Id.Kind switch
            {
                "Module" or "Shader" => "namespace", "Contract" => "type", "Property" or "InstanceProperty" => "property",
                "Pass" => "function", "Binding" => "variable", _ => null
            };
            if (type != null) result.Add(new(token.Offset, token.Length, type));
        }
        return result;
    }

    // Conservative quick fixes: only insert missing punctuation, never invent names or values.
    public static IReadOnlyList<RuneOffsetEdit> MissingPunctuation(RuneSourceText source, RuneParseResult parsed) =>
        parsed.Recovery.Missing.Where(m => m.Literal is "}" or ")" or "]" && m.Offset >= 0 && m.Offset <= source.Text.Length)
            .Select(m => new RuneOffsetEdit(source.Document, m.Offset, 0, m.Literal!)).Distinct().ToArray();
}
