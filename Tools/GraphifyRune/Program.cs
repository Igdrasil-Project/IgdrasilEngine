using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using SynLex.SyntacticAnalysis;

if (args is ["--slang", var executable])
{
    await SlangIndex.Run(executable);
    return;
}

// Use the same parser and outline provider as Rune.LanguageServer.
var documents = new List<object>();
foreach (var path in JsonSerializer.Deserialize<string[]>(Console.In.ReadToEnd())!)
{
    var source = new RuneSourceText(path, File.ReadAllText(path));
    var parsed = RuneParser.Parse(source);
    var directives = new List<object>();
    void Visit(AbstractSyntaxTree node, string? passName = null, string? stage = null)
    {
        var kind = (RuneSyntaxKind)node.Token.Type;
        if (kind == RuneSyntaxKind.Pass)
        {
            var name = node.Branches.Skip(1).FirstOrDefault()?.Token.Content;
            passName = name?.StartsWith('"') == true ? name.Trim('"') : null;
        }
        if (kind == RuneSyntaxKind.StageBlock) stage = node.Branches.First().Token.Content;
        if (kind is RuneSyntaxKind.Import or RuneSyntaxKind.Extends or RuneSyntaxKind.Requires
            or RuneSyntaxKind.Implements or RuneSyntaxKind.Dispatch or RuneSyntaxKind.Stage)
        {
            var tokens = node.Branches.Select(b => b.Token.Content).ToArray();
            var last = node.Branches.Last().Token;
            directives.Add(new { kind = kind.ToString(), tokens, passName, stage, line = source.Position(node.Token.Offset).Line + 1,
                valueLine = source.Position(last.Offset).Line + 1 });
        }
        foreach (var child in node.Branches) Visit(child, passName, stage);
    }
    Visit(parsed.Ast);
    documents.Add(new { path, directives, outline = RuneAstOutline.Build(source, parsed),
        diagnostics = parsed.Diagnostics });
}
Console.Write(JsonSerializer.Serialize(documents));
