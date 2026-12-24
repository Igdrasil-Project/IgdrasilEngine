using System.Text.RegularExpressions;
using System.Text;
using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.Backends.Slang;

/// <summary>Maps Slang #line diagnostics to Rune UTF-16 ranges, keeping generated infrastructure distinguishable.</summary>
public static class SlangDiagnosticMapper
{
    public static IReadOnlyList<RuneDiagnostic> Map(string output,RuneSourceText source,RuneStageSourceMap? map,RuneDiagnosticSeverity fallbackSeverity=RuneDiagnosticSeverity.Error)
    {
        var result=new List<RuneDiagnostic>();
        // Slang 2026 emits Rust-style diagnostics; retain support for older file(line,column) output.
        output=Regex.Replace(output,@"(?m)^(?<severity>error|warning|note)\[(?<code>[^\]]+)\]:\s*(?<message>[^\r\n]*)\r?\n\s*-->\s*(?<file>.+):(?<line>\d+):(?<column>\d+)[^\r\n]*",
            match=>$"{match.Groups["file"].Value}({match.Groups["line"].Value},{match.Groups["column"].Value}): {match.Groups["severity"].Value} {match.Groups["code"].Value}: {match.Groups["message"].Value}");
        foreach(var line in output.Replace("\r\n","\n",StringComparison.Ordinal).Split('\n'))
        {
            var match=Regex.Match(line,@"^(?<file>.+?)\((?<line>\d+)(?:,\s*(?<column>\d+))?\)\s*:\s*(?<severity>error|warning|note)(?:\s+(?<code>[A-Za-z0-9]+))?\s*:\s*(?<message>.*)$");
            if(!match.Success) continue;
            var file=match.Groups["file"].Value;
            bool SameDocument(string a, string b)
            {
                if (string.Equals(a,b,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal)) return true;
                return Uri.TryCreate(a,UriKind.Absolute,out var left) && Uri.TryCreate(b,UriKind.Absolute,out var right) && left.Equals(right);
            }
            var original=SameDocument(file,source.Document) || map is not null && SameDocument(file,map.Document) &&
                (source.Document.StartsWith("untitled:",StringComparison.Ordinal) || SameDocument(map.Document,source.Document));
            var sourceLine=int.Parse(match.Groups["line"].Value)-1;
            var column=match.Groups["column"].Success ? int.Parse(match.Groups["column"].Value)-1 : 0;
            var generated=!original && (map is null || file.Contains("bifrost-shaders",StringComparison.OrdinalIgnoreCase));
            var document=original || generated ? source.Document : Uri.TryCreate(file,UriKind.Absolute,out var external) ? external.AbsoluteUri : Path.IsPathRooted(file) ? new Uri(file).AbsoluteUri : file;
            var located=original ? sourceLine : generated ? map?.FirstLine ?? 0 : sourceLine;
            var character=original ? Utf16Column(source.Line(located),column) : generated ? 0 : Math.Max(0,column);
            var end=character;
            if(original)
            {
                var text=source.Line(located);
                while(end<text.Length && (char.IsLetterOrDigit(text[end]) || text[end]=='_')) end++;
                if(end==character && end<text.Length) end++;
            }
            var severity=match.Groups["severity"].Value switch { "error"=>RuneDiagnosticSeverity.Error,"warning"=>RuneDiagnosticSeverity.Warning,_=>RuneDiagnosticSeverity.Information };
            result.Add(new("SLANG"+match.Groups["code"].Value,severity,match.Groups["message"].Value,document,new(new(located,character),new(located,original ? Math.Max(character,end) : character+1)))
                {IsGenerated=generated,Related=generated ? [new(source.Document,map?.Range ?? source.LineRange(0),"Diagnostic originated in generated Slang infrastructure.")] : []});
        }
        if(result.Count==0 && !string.IsNullOrWhiteSpace(output))
            result.Add(new("SLANG0000",fallbackSeverity,output.Trim(),source.Document,map?.Range ?? source.LineRange(0)) {IsGenerated=true});
        return result.AsReadOnly();
    }
    private static int Utf16Column(string line,int scalarColumn)
    {
        var result=0; var column=0;
        foreach(var rune in line.EnumerateRunes()) { if(column++>=scalarColumn) break; result+=rune.Utf16SequenceLength; }
        return result;
    }
}
