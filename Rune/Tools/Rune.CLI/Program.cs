using System.Text.Json;
using IgdrasilEngine.RuneTooling.Backends.Slang;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

if(args.Length<2) {Console.Error.WriteLine("Rune.CLI check <file> [--syntax-only] [--slang path] | generate-grammar <directory>");return 2;}
try
{
    if(args[0]=="generate-grammar") {RuneGrammarGenerator.Write(args[1]);return 0;}
    if (args[0] == "generate-graph") { RuneGraphGenerator.Generate(args); return 0; }
    if(args[0]!="check") return 2;
    var file=Path.GetFullPath(args[1]); var syntax=RuneEditorSnapshot.Create(new(new Uri(file).AbsoluteUri,File.ReadAllText(file)));
    var diagnostics=syntax.Diagnostics.ToList();
    if(!args.Contains("--syntax-only") && !diagnostics.Any(item=>item.Severity==RuneDiagnosticSeverity.Error))
    {
        var index=Array.IndexOf(args,"--slang"); var backend=new SlangAnalysisBackend(index>=0 && index+1<args.Length?args[index+1]:"slangc");
        diagnostics.AddRange(await backend.AnalyzeAsync(syntax,CancellationToken.None));
    }
    Console.WriteLine(JsonSerializer.Serialize(diagnostics,new JsonSerializerOptions {WriteIndented=true,PropertyNamingPolicy=JsonNamingPolicy.CamelCase}));
    return diagnostics.Any(item=>item.Severity==RuneDiagnosticSeverity.Error)?1:0;
}
catch(Exception error) {Console.Error.WriteLine(error.Message);return 1;}
