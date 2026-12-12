using System.Text.RegularExpressions;

namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Shared lexical boundary scanner. Declaration grammar remains in the existing RuneShaderDefinition parser.</summary>
public static class RuneLexer
{
    private static readonly Regex NumericLiteral = new(@"\G(?:0[xX][0-9A-Fa-f]+(?:\.[0-9A-Fa-f]*)?(?:[pP][+-]?[0-9]+)?|0[bB][01]+|(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?)(?:[uUlLhH]|[fF](?:16|32|64)?)*", RegexOptions.CultureInvariant);
    public static RuneLexicalResult Scan(RuneSourceText source)
    {
        var text=source.Text; var tokens=new List<RuneToken>(); var diagnostics=new List<RuneDiagnostic>(); var braces=new Stack<int>();
        var index=0;
        void Add(RuneTokenKind kind,int start,int end) => tokens.Add(new(kind,start,end-start,text[start..end]));
        void Error(string code,string message,int start,int end) => diagnostics.Add(new(code,RuneDiagnosticSeverity.Error,message,source.Document,new(source.Position(start),source.Position(end))));
        while (index < text.Length)
        {
            var start=index; var character=text[index];
            if (char.IsWhiteSpace(character)) { index++; continue; }
            if (text.AsSpan(index).StartsWith("\"\"\""))
            {
                Add(RuneTokenKind.StageDelimiter,index,index+3); index+=3;
                var headerEnd=text.IndexOf('\n',index); if(headerEnd<0) headerEnd=text.Length;
                var headerTail=text[index..headerEnd]; var headerComment=headerTail.IndexOf("//",StringComparison.Ordinal);
                if(headerComment>=0 && string.IsNullOrWhiteSpace(headerTail[..headerComment])) Add(RuneTokenKind.Comment,index+headerComment,headerEnd);
                var match=Regex.Match(text[index..],"(?m)^[ \\t]*\"\"\"[ \\t]*(?://[^\\r\\n]*)?\\r?$");
                if (!match.Success)
                { Add(RuneTokenKind.EmbeddedSource,index,text.Length); Error("RUNE1001","Missing closing triple quote for shader source.",start,start+3); index=text.Length; continue; }
                var closing=index+match.Index;
                Add(RuneTokenKind.EmbeddedSource,index,closing);
                var quote=closing+match.Value.IndexOf('"'); Add(RuneTokenKind.StageDelimiter,quote,quote+3);
                var comment=match.Value.IndexOf("//",StringComparison.Ordinal); if(comment>=0) Add(RuneTokenKind.Comment,closing+comment,closing+match.Length);
                index=closing+match.Length; continue;
            }
            if (character=='/' && index+1<text.Length && text[index+1]=='/')
            { while(index<text.Length && text[index]!='\n') index++; Add(RuneTokenKind.Comment,start,index); continue; }
            if (character=='/' && index+1<text.Length && text[index+1]=='*')
            {
                var end=text.IndexOf("*/",index+2,StringComparison.Ordinal);
                index=end<0?text.Length:end+2; Add(RuneTokenKind.Comment,start,index);
                if (end<0) Error("RUNE1002","Missing closing block comment.",start,Math.Min(start+2,text.Length)); continue;
            }
            if (character=='"')
            {
                index++; var closed=false;
                while(index<text.Length && text[index]!='\n')
                { if(text[index]=='\\' && index+1<text.Length) { index+=2; continue; } if(text[index++]=='"') {closed=true;break;} }
                Add(RuneTokenKind.String,start,index); if(!closed) Error("RUNE1003","Missing closing string quote.",start,index); continue;
            }
            if (char.IsLetter(character) || character=='_')
            { while(index<text.Length && (char.IsLetterOrDigit(text[index]) || text[index]=='_')) index++; Add(RuneTokenKind.Identifier,start,index); continue; }
            if (char.IsDigit(character) || character=='.' && index+1<text.Length && char.IsDigit(text[index+1]))
            { index+=Math.Max(1,NumericLiteral.Match(text,index).Length); Add(RuneTokenKind.Number,start,index); continue; }
            index++; Add(RuneTokenKind.Symbol,start,index);
            if(character=='{') braces.Push(start);
            else if(character=='}')
            { if(braces.Count>0) braces.Pop(); else Error("RUNE1004","Unexpected closing brace.",start,index); }
        }
        foreach (var opening in braces)
            diagnostics.Add(new("RUNE1005",RuneDiagnosticSeverity.Error,"Missing closing brace.",source.Document,new(source.Position(text.Length),source.Position(text.Length)))
                {Related=[new(source.Document,new(source.Position(opening),source.Position(opening+1)),"Block starts here.")]});
        return new(tokens.AsReadOnly(),diagnostics.AsReadOnly());
    }
    /// <summary>Masks only Rune comments, preserving line lengths and leaving embedded shader source untouched.</summary>
    public static string MaskComments(RuneSourceText source, RuneLexicalResult result)
    {
        var characters=source.Text.ToCharArray();
        foreach(var token in result.Tokens.Where(token=>token.Kind==RuneTokenKind.Comment))
            for(var index=token.Offset;index<token.Offset+token.Length;index++) if(characters[index] is not ('\r' or '\n')) characters[index]=' ';
        return new string(characters);
    }
}
