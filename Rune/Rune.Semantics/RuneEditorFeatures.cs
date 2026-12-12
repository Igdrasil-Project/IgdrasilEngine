using System.Text.RegularExpressions;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Shared context-sensitive completion, hover and outline for all LSP clients.</summary>
public static class RuneEditorFeatures
{
    public static IReadOnlyList<RuneCompletionItem> Complete(RuneSyntaxResult syntax,RunePosition position)
    {
        var offset=syntax.Source.Offset(position);
        if(syntax.Lexical.Tokens.Any(token=>token.Kind==RuneTokenKind.EmbeddedSource && offset>=token.Offset && offset<=token.Offset+token.Length)) return RuneBuiltInProvider.Get(syntax,position).Concat(SlangSyntaxFacts.Complete()).DistinctBy(item=>item.Label).ToArray();
        var line=syntax.Source.Line(position.Line); var before=line[..Math.Clamp(position.Character,0,line.Length)];
        var match=Regex.Match(before,@"^\s*(\w+)\s+(.*)$");
        var symbols=RuneSymbolProvider.Flatten(RuneSymbolProvider.GetSymbols(syntax)).ToArray();
        var context=symbols.Where(symbol=>RuneBuiltInProvider.Contains(symbol.Range,position)).LastOrDefault();
        if(match.Success)
        {
            var keyword=match.Groups[1].Value;
            if(keyword is "Target" or "InputColor" or "InputDepth" or "InputIds" or "After")
            {
                var names=symbols.Where(symbol=>symbol.Category==(keyword=="After"?"Pass":"RenderTarget")).Select(symbol=>symbol.Name);
                if(keyword=="Target") names=names.Append("Window");
                return names.Distinct().Select(name=>new RuneCompletionItem(name,"resource reference",RuneLanguageFacts.Describe(keyword),18,
                    name=="Window"?name:match.Groups[2].Value.Contains('"')?name:$"\"{name}\"")).ToArray();
            }
            if((keyword!="Pass" || context?.Category is "Stencil" or "Front" or "Back") && RuneLanguageFacts.Values.TryGetValue(keyword,out var values)) return Items(values,keyword);
        }
        if(context?.Category=="Property") context=symbols.LastOrDefault(symbol=>symbol.Category=="Properties" && RuneBuiltInProvider.Contains(symbol.Range,position));
        return Items(context?.Category switch
        { "Shader"=>RuneLanguageFacts.ShaderMembers,"Properties"=>RuneLanguageFacts.PropertyTypes,"Bindings"=>RuneLanguageFacts.BindingKinds,"RenderTarget"=>RuneLanguageFacts.TargetMembers,"Pass"=>RuneLanguageFacts.PassMembers,"Stencil" or "Front" or "Back"=>RuneLanguageFacts.StencilMembers,_=>["Shader"] },"Rune");
    }
    private static RuneCompletionItem[] Items(IEnumerable<string> names,string detail) => names.Distinct().Select(name=>new RuneCompletionItem(name,detail,RuneLanguageFacts.Describe(name))).ToArray();
    public static string? Hover(RuneSyntaxResult syntax,RunePosition position)
    {
        var text=syntax.Source.Line(position.Line); var character=Math.Clamp(position.Character,0,text.Length); var start=character; var end=character;
        while(start>0 && (char.IsLetterOrDigit(text[start-1]) || text[start-1]=='_')) start--;
        while(end<text.Length && (char.IsLetterOrDigit(text[end]) || text[end]=='_')) end++;
        var name=text[start..end]; if(name.Length==0) return null;
        var builtIn=RuneBuiltInProvider.Get(syntax,position).FirstOrDefault(item=>item.Label==name);
        if(builtIn is not null) return builtIn.Detail+"\n\n"+builtIn.Documentation;
        var property=syntax.Definition?.Properties.FirstOrDefault(item=>item.Name==name);
        if(property is not null) return $"{property.Type} {property.Name} = {property.DefaultValue}\n\nMaterial property.";
        var target=syntax.Definition?.RenderTargets.FirstOrDefault(item=>item.Name==name);
        if(target is not null) return $"RenderTarget {target.Name}: {string.Join(", ",target.ColorFormats)}, {target.DepthFormat}, Samples {target.Samples}.\n\n{(target.External?"Borrowed external resource; supplied at runtime.":"Effect/pipeline-local owned resource.")}";
        if(RuneLanguageFacts.Keywords.Contains(name)) return RuneLanguageFacts.Describe(name);
        var enumeration=RuneLanguageFacts.Values.FirstOrDefault(item=>item.Value.Contains(name,StringComparer.OrdinalIgnoreCase));
        if(enumeration.Key is not null) return name+"\n\n"+RuneLanguageFacts.Describe(enumeration.Key);
        return RuneLanguageFacts.PropertyTypes.Contains(name,StringComparer.OrdinalIgnoreCase) ? $"Rune material property type {name}." : null;
    }
}
