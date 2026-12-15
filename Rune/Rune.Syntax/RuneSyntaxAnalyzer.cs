using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Recovery adapter around the authoritative runtime parser. No second Rune declaration grammar.</summary>
public static class RuneSyntaxAnalyzer
{
    public static RuneSyntaxResult Analyze(RuneSourceText source)
    {
        var lexical=RuneLexer.Scan(source); var diagnostics=lexical.Diagnostics.ToList();
        if (source.Document.EndsWith(".runemodule", StringComparison.OrdinalIgnoreCase))
        {
            RuneModuleSource? module = null;
            if (diagnostics.Count == 0)
            {
                try { module = RuneShaderDefinition.ParseModuleSource(source.Text, source.Document); }
                catch (FormatException error)
                {
                    diagnostics.Add(new("RUNE1100", RuneDiagnosticSeverity.Error, error.Message, source.Document, source.LineRange(0)));
                }
            }
            return new(source, lexical, null, diagnostics.AsReadOnly()) { Module = module };
        }
        if(diagnostics.Count>0)
        {
            RuneShaderDefinition? partial=null;
            if(diagnostics.All(item=>item.Code is "RUNE1001" or "RUNE1005"))
            {
                var repaired=source.Text+(diagnostics.Any(item=>item.Code=="RUNE1001")?"\n\"\"\"\n":"\n")+
                    string.Concat(Enumerable.Repeat("}\n",diagnostics.Count(item=>item.Code=="RUNE1005")));
                try {partial=RuneShaderDefinition.ParseWithSourceLocations(repaired,source.Document);}
                catch(Exception error) when(error is FormatException or ArgumentException or IOException or UnauthorizedAccessException) { }
            }
            return new(source,lexical,partial,diagnostics.AsReadOnly());
        }
        var lines=source.Text.Replace("\r\n","\n",StringComparison.Ordinal).Split('\n');
        RuneShaderDefinition? definition=null;
        for(var attempt=0;attempt<64;attempt++)
        {
            try { definition=RuneShaderDefinition.ParseWithSourceLocations(string.Join('\n',lines),source.Document); break; }
            catch(RuneSyntaxException error)
            {
                var line=Math.Clamp(error.Line,0,source.LineCount-1);
                var column=Math.Clamp(error.Column,0,source.Line(line).Length);
                var range=error.Length>0 ? new RuneRange(new(line,column),new(line,Math.Min(source.Line(line).Length,column+error.Length))) : source.LineRange(line);
                diagnostics.Add(new("RUNE1100",RuneDiagnosticSeverity.Error,error.Message,source.Document,range));
                // Retry the same parser with one invalid declaration masked. Preserve line numbering.
                // Structural errors cannot safely be recovered by deleting declaration lines.
                if(string.IsNullOrWhiteSpace(lines[line]) || lines[line].Trim() is "{" or "}" || error.Message.StartsWith("Expected",StringComparison.Ordinal) || error.Message.Contains("at least one pass",StringComparison.Ordinal)) break;
                lines[line]="";
            }
            catch(Exception error) when(error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            { diagnostics.Add(new("RUNE1101",RuneDiagnosticSeverity.Error,error.Message,source.Document,source.LineRange(0))); break; }
        }
        return new(source,lexical,definition,diagnostics.AsReadOnly());
    }
}
