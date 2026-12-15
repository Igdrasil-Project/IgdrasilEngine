using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Outline from common lexer boundaries, not a second declaration/validation parser.</summary>
public static class RuneSymbolProvider
{
    public static IReadOnlyList<RuneDocumentSymbol> GetSymbols(RuneSyntaxResult syntax)
    {
        var source=syntax.Source; var tokens=syntax.Lexical.Tokens.Where(token=>token.Kind!=RuneTokenKind.Comment).ToArray();
        var roots=new List<RuneDocumentSymbol>(); var stack=new Stack<RuneDocumentSymbol?>(); RuneDocumentSymbol? pending=null;
        RuneDocumentSymbol? Parent() => stack.FirstOrDefault(item=>item is not null);
        void Add(RuneDocumentSymbol item) { var parent=Parent(); if(parent is null) roots.Add(item); else parent.Children.Add(item); }
        for(var index=0;index<tokens.Length;index++)
        {
            var token=tokens[index];
            if(token.Text=="{") { stack.Push(pending); pending=null; continue; }
            if(token.Text=="}") { if(stack.TryPop(out var closed) && closed is not null) closed.Range=new(closed.Range.Start,source.Position(token.Offset+1)); continue; }
            if(token.Kind!=RuneTokenKind.Identifier) continue;
            if((token.Text is "Shader" or "Module" or "Pass" or "RenderTarget" or "Properties" or "InstanceProperties" or "Bindings" or "Stencil" or "Front" or "Back") &&
                (index+1>=tokens.Length || tokens[index+1].Kind==RuneTokenKind.String || tokens[index+1].Text=="{"))
            {
                var name=index+1<tokens.Length && tokens[index+1].Kind==RuneTokenKind.String ? tokens[++index] : token;
                var selection=new RuneRange(source.Position(name.Offset),source.Position(name.Offset+name.Length));
                pending=new(name.Text.Trim('"'),token.Text,token.Text switch { "Shader"=>5,"Module"=>2,"Pass"=>6,"RenderTarget"=>19,_=>3 },new(source.Position(token.Offset),source.Position(source.Text.Length)),selection);
                Add(pending); continue;
            }
            if((Parent()?.Category is "Properties" or "InstanceProperties") && index+1<tokens.Length && tokens[index+1].Kind==RuneTokenKind.Identifier)
            {
                var name=tokens[++index]; var selection=new RuneRange(source.Position(name.Offset),source.Position(name.Offset+name.Length));
                Add(new(name.Text,"Property",7,source.LineRange(selection.Start.Line),selection));
                while(index+1<tokens.Length && source.Position(tokens[index+1].Offset).Line==selection.Start.Line) index++;
            }
            else if((RuneLanguageFacts.Stages.Contains(token.Text) || token.Text=="Source" && Parent()?.Category=="Module") && index+2<tokens.Length && tokens[index+1].Text=="=" && tokens[index+2].Kind==RuneTokenKind.StageDelimiter)
            {
                var end=index+4<tokens.Length && tokens[index+4].Kind==RuneTokenKind.StageDelimiter ? tokens[index+4].Offset+3 : source.Text.Length;
                Add(new(token.Text,"Stage",12,new(source.Position(token.Offset),source.Position(end)),new(source.Position(token.Offset),source.Position(token.Offset+token.Length))));
            }
        }
        return roots.AsReadOnly();
    }
    public static IEnumerable<RuneDocumentSymbol> Flatten(IEnumerable<RuneDocumentSymbol> symbols)
    { foreach(var symbol in symbols) { yield return symbol; foreach(var child in Flatten(symbol.Children)) yield return child; } }
}
