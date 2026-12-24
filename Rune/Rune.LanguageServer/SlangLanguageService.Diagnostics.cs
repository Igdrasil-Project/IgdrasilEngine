using System.Text.Json;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

internal sealed partial class SlangLanguageService
{
    private static IEnumerable<RuneDiagnostic> MapDiagnostics(SlangProjection projection,JsonElement notification)
    {
        foreach(var item in notification.GetProperty("diagnostics").EnumerateArray())
        {
            var mapped=projection.ToOriginal(ReadRange(item.GetProperty("range")));
            var severity=item.TryGetProperty("severity",out var level)?(RuneDiagnosticSeverity)Math.Clamp(level.GetInt32(),1,4):RuneDiagnosticSeverity.Error;
            var message=item.GetProperty("message").GetString() ?? "Slang semantic diagnostic.";
            var code=item.TryGetProperty("code",out var nativeCode)?"SLANGD"+nativeCode.ToString():"SLANGD";
            yield return new(code,severity,message,projection.Syntax.Source.Document,mapped ?? projection.Syntax.Source.LineRange(projection.Syntax.Source.Position(projection.Body.Offset).Line)) {IsGenerated=mapped is null};
        }
    }

    internal async Task<object> SemanticTokens(RuneEditorSnapshot syntax,RuneServerOptions options,CancellationToken token)
    {
        return await Run<object>(options,token,async deadline=>
        {
            if(!_client!.Capabilities.TryGetProperty("semanticTokensProvider",out var provider))
                throw new NotSupportedException("This slangd does not advertise semantic highlighting.");
            var nativeTypes=provider.GetProperty("legend").GetProperty("tokenTypes").EnumerateArray().Select(item=>item.GetString()!).ToArray();
            var mapped=new List<(int Line,int Column,int Length,int Type)>();
            foreach(var body in syntax.Lexical.Tokens.Where(item=>item.Kind==RuneTokenKind.EmbeddedSource))
            {
                var projection=await Open(syntax,body,options,deadline);
                var response=await _client.Request("textDocument/semanticTokens/full",new {textDocument=new {uri=projection.Source.Document}},deadline);
                if(response.ValueKind!=JsonValueKind.Object || !response.TryGetProperty("data",out var data)) continue;
                var values=data.EnumerateArray().Select(item=>item.GetInt32()).ToArray();
                var line=0; var column=0;
                for(var index=0;index+4<values.Length;index+=5)
                {
                    line+=values[index]; column=values[index]==0?column+values[index+1]:values[index+1];
                    var type=values[index+3];
                    if(type<0 || type>=nativeTypes.Length) continue;
                    var translated=Array.IndexOf(SlangSemanticTokens.Types,nativeTypes[type]);
                    var range=projection.ToOriginal(new(new(line,column),new(line,column+values[index+2])));
                    if(translated<0 || range is null || range.Value.Start.Line!=range.Value.End.Line) continue;
                    mapped.Add((range.Value.Start.Line,range.Value.Start.Character,values[index+2],translated));
                }
            }
            var encoded=new List<int>(); var previousLine=0; var previousColumn=0; var previousEnd=-1;
            foreach(var item in mapped.Distinct().OrderBy(item=>item.Line).ThenBy(item=>item.Column).ThenByDescending(item=>item.Length))
            {
                // slangd can report overlapping macro/variable classifications; LSP clients require non-overlapping spans.
                if(item.Line==previousLine && item.Column<previousEnd) continue;
                encoded.Add(item.Line-previousLine); encoded.Add(item.Line==previousLine?item.Column-previousColumn:item.Column); encoded.Add(item.Length); encoded.Add(item.Type); encoded.Add(0);
                previousLine=item.Line; previousColumn=item.Column; previousEnd=item.Column+item.Length;
            }
            return new {data=encoded};
        });
    }
}
