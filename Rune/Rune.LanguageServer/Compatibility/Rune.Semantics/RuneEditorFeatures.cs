using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using System.Text.RegularExpressions;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Shared context-sensitive completion, hover and outline for all LSP clients.</summary>
public static class RuneEditorFeatures
{
    public static IReadOnlyList<RuneCompletionItem> Complete(RuneEditorSnapshot syntax, RunePosition position)
    {
        var offset = syntax.Source.Offset(position);
        if (syntax.Lexical.Tokens.Any(token =>
                token.Kind == RuneTokenKind.EmbeddedSource && offset >= token.Offset &&
                offset <= token.Offset + token.Length))
            return RuneBuiltInProvider.Get(syntax, position).Concat(SlangSyntaxFacts.Complete())
                .DistinctBy(item => item.Label).ToArray();
        if (RuneAttributeEditorFeatures.Complete(syntax, position) is { } attributeItems) return attributeItems;
        var line = syntax.Source.Line(position.Line);
        var before = line[..Math.Clamp(position.Character, 0, line.Length)];
        var attachments = RuneAttachmentEditorFeatures.Complete(syntax, position, before);
        if (attachments is not null) return attachments;
        var match = Regex.Match(before, @"^\s*(\w+)\s+(.*)$");
        var symbols = RuneSymbolProvider.Flatten(RuneSymbolProvider.GetSymbols(syntax)).ToArray();
        var context = symbols.LastOrDefault(symbol => RuneBuiltInProvider.Contains(symbol.Range, position));
        if (match.Success)
        {
            var keyword = match.Groups[1].Value;
            if (keyword is "Target" or "InputColor" or "InputDepth" or "InputIds" or "After")
            {
                var names = symbols.Where(symbol => symbol.Category == (keyword == "After" ? "Pass" : "RenderTarget"))
                    .Select(symbol => symbol.Name);
                if (keyword == "Target") names = names.Append("Window");
                return names.Distinct().Select(name => new RuneCompletionItem(name, "resource reference",
                    RuneLanguageFacts.Describe(keyword), 18,
                    name == "Window" ? name : match.Groups[2].Value.Contains('"') ? name : $"\"{name}\"")).ToArray();
            }

            if ((keyword != "Pass" || context?.Category is "Stencil" or "Front" or "Back") &&
                RuneLanguageFacts.Values.TryGetValue(keyword, out var values)) return Items(values, keyword);
        }

        if (context?.Category == "Property")
            context = symbols.LastOrDefault(symbol =>
                (symbol.Category is "Properties" or "InstanceProperties") &&
                RuneBuiltInProvider.Contains(symbol.Range, position));
        return Items(context?.Category switch
        {
            "Shader" => RuneLanguageFacts.ShaderMembers,
            "Module" => ["Import", "Properties", "InstanceProperties", "Bindings", "Source"],
            "Properties" or "InstanceProperties" => RuneLanguageFacts.PropertyTypes,
            "Bindings" => RuneLanguageFacts.BindingKinds, "RenderTarget" => RuneLanguageFacts.TargetMembers,
            "Pass" => RuneLanguageFacts.PassMembers,
            "Stencil" or "Front" or "Back" => RuneLanguageFacts.StencilMembers, _ => ["Shader", "Module"]
        }, "Rune");
    }

    private static RuneCompletionItem[] Items(IEnumerable<string> names, string detail) => names.Distinct()
        .Select(name => new RuneCompletionItem(name, detail, RuneLanguageFacts.Describe(name))).ToArray();

    /// <summary>Returns attribute signatures from the shared registry without shader compilation.</summary>
    public static object? SignatureHelp(RuneEditorSnapshot syntax, RunePosition position) =>
        RuneAttributeEditorFeatures.SignatureHelp(syntax, position);

    public static string? Hover(RuneEditorSnapshot syntax, RunePosition position)
    {
        var text = syntax.Source.Line(position.Line);
        var character = Math.Clamp(position.Character, 0, text.Length);
        var start = character;
        var end = character;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) end++;
        var name = text[start..end];
        if (name.Length == 0) return null;
        if (text[..start].TrimEnd().EndsWith('[') && RuneAttributeEditorFeatures.Hover(name) is { } attributeHover)
            return attributeHover;
        var attachment = RuneResourceOutline.AttachmentAt(syntax.Source, syntax.Parsed, position);
        if (attachment is not null)
        {
            var owner = syntax.Definition?.RenderTargets.FirstOrDefault(item => item.Name == attachment.Target);
            var location = owner is null ? -1 : Array.IndexOf(owner.ColorNames, attachment.Name);
            return $"Attachment {attachment.Target}.{attachment.Name}" +
                   (location >= 0 ? $" — SV_Target{location}, {owner!.ColorFormats[location]}" : "") +
                   "\n\nTarget-local named color attachment. Missing geometry outputs contain typed zero; resource availability does not imply per-pixel validity.";
        }

        var builtIn = RuneBuiltInProvider.Get(syntax, position).FirstOrDefault(item => item.Label == name);
        if (builtIn is not null) return builtIn.Detail + "\n\n" + builtIn.Documentation;
        var instanceProperty = syntax.Module?.InstanceProperties.FirstOrDefault(item => item.Name == name);
        if (instanceProperty is not null)
            return
                $"{instanceProperty.Type} {instanceProperty.Name} = {instanceProperty.DefaultValue}\n\n{instanceProperty.Metadata.Tooltip}\n\nModule instance property.";
        var property =
            (syntax.Definition?.Properties ?? syntax.Module?.Properties)?.FirstOrDefault(item => item.Name == name);
        if (property is not null)
            return $"{property.Type} {property.Name} = {property.DefaultValue}\n\n" + property.Metadata.Tooltip +
                   "\n\n" + string.Join(" ", property.Attributes.Select(item => item.ToString())) +
                   "\n\nMaterial property.";
        var target = syntax.Definition?.RenderTargets.FirstOrDefault(item => item.Name == name);
        if (target is not null)
            return
                $"RenderTarget {target.Name}: {string.Join(", ", target.ColorFormats)}, {target.DepthFormat}, Samples {target.Samples}.\n\n{(target.External ? "Borrowed external resource; supplied at runtime." : "Effect/pipeline-local owned resource.")}";
        if (RuneLanguageFacts.Keywords.Contains(name)) return RuneLanguageFacts.Describe(name);
        var enumeration =
            RuneLanguageFacts.Values.FirstOrDefault(item =>
                item.Value.Contains(name, StringComparer.OrdinalIgnoreCase));
        if (enumeration.Key is not null) return name + "\n\n" + RuneLanguageFacts.Describe(enumeration.Key);
        return RuneLanguageFacts.PropertyTypes.Contains(name, StringComparer.OrdinalIgnoreCase)
            ? $"Rune material property type {name}."
            : null;
    }
}
