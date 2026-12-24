using System;
using System.Collections.Generic;
using System.Linq;
using SynLex.SyntacticAnalysis;

namespace SynLex.LanguageServices;

public sealed record HoverInfo(int Offset, int Length, string Markdown);
public sealed record CompletionItem(string Label, string InsertText, string? Documentation = null);
public sealed record SymbolLocation(string Document, int Offset, int Length);

/// <summary>Position queries independent of LSP and language-specific grammar.</summary>
public static class SyntaxQueries
{
    public static AbstractSyntaxTree? FindNode(AbstractSyntaxTree root, int offset)
        => PathAt(root, offset).LastOrDefault();

    public static IReadOnlyList<AbstractSyntaxTree> PathAt(AbstractSyntaxTree root, int offset)
    {
        var path = new List<AbstractSyntaxTree>();
        if (offset < root.Token.Offset) return path;
        offset = Math.Min(offset, root.Token.EndOffset);
        var current = root;
        while (true)
        {
            path.Add(current);
            var child = current.Branches.FirstOrDefault(n => n.Token.Offset <= offset && offset < n.Token.EndOffset);
            if (child is null && offset == current.Token.EndOffset)
                child = current.Branches.LastOrDefault(n => n.Token.EndOffset == offset);
            if (child is null) break;
            current = child;
        }
        return path;
    }
}
