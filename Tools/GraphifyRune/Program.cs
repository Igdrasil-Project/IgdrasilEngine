using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using SynLex.SyntacticAnalysis;

// Use the same parser and outline provider as Rune.LanguageServer.
var documents = new List<object>();
foreach (var path in JsonSerializer.Deserialize<string[]>(Console.In.ReadToEnd())!)
{
    var source = new RuneSourceText(path, File.ReadAllText(path));
    var parsed = RuneParser.Parse(source);
    var directives = new List<object>();
    void Visit(AbstractSyntaxTree node)
    {
        var kind = (RuneSyntaxKind)node.Token.Type;
        if (kind is RuneSyntaxKind.Import or RuneSyntaxKind.Extends or RuneSyntaxKind.Requires
            or RuneSyntaxKind.Implements or RuneSyntaxKind.Dispatch or RuneSyntaxKind.Stage)
        {
            var tokens = node.Branches.Select(b => b.Token.Content).ToArray();
            var last = node.Branches.Last().Token;
            directives.Add(new { kind = kind.ToString(), tokens, line = source.Position(node.Token.Offset).Line + 1,
                valueLine = source.Position(last.Offset).Line + 1 });
        }
        foreach (var child in node.Branches) Visit(child);
    }
    Visit(parsed.Ast);
    documents.Add(new { path, directives, outline = RuneAstOutline.Build(source, parsed),
        diagnostics = parsed.Diagnostics });
}
Console.Write(JsonSerializer.Serialize(documents));
