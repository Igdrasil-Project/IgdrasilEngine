using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Argument completion for the shared attachment contract, including incomplete declarations.</summary>
internal static class RuneAttachmentEditorFeatures
{
    internal static IReadOnlyList<RuneCompletionItem>? Complete(RuneEditorSnapshot syntax, RunePosition position,
        string before)
    {
        var words = Regex.Matches(before, "\"[^\"]*\"?|[^\\s]+").Select(match => match.Value).ToArray();
        if (words.Length == 0) return null;
        var argument = words.Length - (before.Length > 0 && char.IsWhiteSpace(before[^1]) ? 1 : 2);
        if (argument < 0) return null;

        RuneCompletionItem[] Items(IEnumerable<string> names, string detail) => names.Distinct().Select(name =>
            new RuneCompletionItem(name, detail, RuneLanguageFacts.Describe(words[0]))).ToArray();

        if (words[0] == "ColorAttachment")
            return argument switch
            {
                0 => Items(Enumerable.Range(0, 8).Select(index => index.ToString()), "attachment location"),
                1 => Items(Enum.GetNames<ForgeAttachmentLoadOperation>(), "load operation"),
                2 => Items(Enum.GetNames<ForgeAttachmentStoreOperation>(), "store operation"),
                3 => Items(["UInt"], "optional exact uint clear marker; otherwise float R G B A"),
                _ => []
            };
        if (words[0] == "ColorNames") return []; // User-defined names, not a fixed semantic enum.
        if (words[0] != "InputTexture") return null;
        var symbols = RuneSymbolProvider.Flatten(RuneSymbolProvider.GetSymbols(syntax)).ToArray();

        IEnumerable<string> Properties(string type) => symbols.Where(symbol => symbol.Category == "Property" &&
                                                                               Regex.IsMatch(
                                                                                   syntax.Source.Line(symbol
                                                                                       .SelectionRange.Start.Line),
                                                                                   @"^\s*(?:" + type + @")\s+",
                                                                                   RegexOptions.IgnoreCase))
            .Select(symbol => symbol.Name);

        if (argument == 0)
            return Items(Properties("Texture2D|UIntTexture2D|Texture2DUInt|Sampler2D|Texture"), "texture property");
        if (argument == 1)
            return symbols.Where(symbol => symbol.Category == "RenderTarget").Select(symbol =>
                new RuneCompletionItem(symbol.Name, "render target", RuneLanguageFacts.Describe("InputTexture"), 18,
                    words.Length > 2 && words[2].StartsWith('"') ? symbol.Name : $"\"{symbol.Name}\"")).ToArray();
        if (argument == 2)
        {
            var target = words[2].Trim('"');
            var names = RuneResourceOutline.Attachments(syntax.Source, syntax.Parsed)
                .Where(symbol => symbol.Target == target).Select(symbol => symbol.Name);
            var count =
                syntax.Definition?.RenderTargets.FirstOrDefault(item => item.Name == target)?.ColorFormats.Count ?? 0;
            return Items(names.Concat(Enumerable.Range(0, count).Select(number => number.ToString())),
                "attachment name or location");
        }

        // Optional BoolProperty and Sampler Filter AddressU AddressV are positional clauses.
        for (var slot = 4; slot < words.Length; slot++)
        {
            var relative = argument + 1 - slot;
            if (words[slot] == "Optional" && relative == 1) return Items(Properties("Bool"), "availability property");
            if (words[slot] != "Sampler") continue;
            switch (relative)
            {
                case 1:
                    return Items(Enum.GetNames<ForgeSamplerFilter>(), "sampler filter; integer inputs require Nearest");
                case 2 or 3:
                    return Items(Enum.GetNames<ForgeSamplerAddressMode>(),
                        relative == 2 ? "sampler address U" : "sampler address V");
            }
        }

        return Items(new[] { "Optional", "Sampler" }.Where(clause => !words.Skip(4).Contains(clause)), "input clause");
    }
}
