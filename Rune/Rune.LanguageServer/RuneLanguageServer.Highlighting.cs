using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Lexer;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

public sealed partial class RuneLanguageServer
{
    private async Task<object> CoreSemanticTokens(RuneSourceText source, RuneEditorSnapshot syntax,
        RuneServerOptions options, CancellationToken cancellation)
    {
        var spans = new List<(int Line, int Column, int Length, int Type)>();
        var analysis = CoreAnalysis(source);
        foreach (var token in RuneLexer.Tokenize(source).Tokens ?? [])
        {
            cancellation.ThrowIfCancellationRequested();
            if (token.Length <= 0 || token.Content.Contains('\n') || token.Content.Contains('\r')) continue;
            var kind = (RuneLexer.Kind)token.Type;
            if (kind is RuneLexer.Kind.EmbeddedSource or RuneLexer.Kind.UnclosedSource or RuneLexer.Kind.Comment or RuneLexer.Kind.UnclosedComment or RuneLexer.Kind.Whitespace) continue;
            var symbol = analysis?.Symbols.Find(analysis.Document.Path, token.Offset);
            var type = symbol?.Id.Kind switch
            {
                "Module" or "Shader" => "namespace", "Contract" => "type",
                "Property" or "InstanceProperty" => "property", "Pass" => "function",
                "Binding" => "variable", _ => kind == RuneLexer.Kind.String ? "string" : null
            };
            if (type is null) continue;
            var position = source.Position(token.Offset);
            spans.Add((position.Line, position.Character, token.Length, Array.IndexOf(SlangSemanticTokens.Types, type)));
        }
        if (options.SlangLanguageServices)
        {
            try
            {
                var native = JsonSerializer.SerializeToElement(await _slang.SemanticTokens(syntax, options, cancellation));
                var data = native.GetProperty("data").EnumerateArray().Select(v => v.GetInt32()).ToArray();
                int line = 0, column = 0;
                for (int i = 0; i + 4 < data.Length; i += 5)
                {
                    line += data[i]; column = data[i] == 0 ? column + data[i+1] : data[i+1];
                    spans.Add((line, column, data[i+2], data[i+3]));
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Console.Error.WriteLine("Rune embedded highlighting: " + e.Message);
            }
        }
        cancellation.ThrowIfCancellationRequested();
        var encoded = new List<int>();
        int previousLine = 0, previousColumn = 0, previousEnd = -1;
        foreach (var s in spans.Distinct().OrderBy(s => s.Line).ThenBy(s => s.Column).ThenByDescending(s => s.Length))
        {
            if (s.Line < 0 || s.Line >= source.LineCount || s.Column < 0 || s.Length <= 0 ||
                s.Length > source.Line(s.Line).Length - s.Column || s.Type < 0 || s.Type >= SlangSemanticTokens.Types.Length ||
                (s.Line == previousLine && s.Column < previousEnd)) continue;
            encoded.AddRange(new[] { s.Line - previousLine, s.Line == previousLine ? s.Column - previousColumn : s.Column, s.Length, s.Type, 0 });
            previousLine = s.Line; previousColumn = s.Column; previousEnd = s.Column + s.Length;
        }
        return new { data = encoded };
    }
}
