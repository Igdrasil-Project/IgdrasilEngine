using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>A document-local Rune declaration and its resolved source occurrences.</summary>
public sealed class RuneNamedSymbol(string name, string category, RuneRange declaration)
{
    /// <summary>Declared spelling, without string delimiters.</summary>
    public string Name { get; } = name;
    /// <summary>Property, Alias, Attachment, RenderTarget, Pass or Shader.</summary>
    public string Category { get; } = category;
    /// <summary>Owning render target for an attachment; null for document-scoped symbols.</summary>
    public string? Owner { get; internal set; }
    /// <summary>Editable name range.</summary>
    public RuneRange Declaration { get; } = declaration;
    /// <summary>References, excluding the declaration.</summary>
    public List<RuneRange> References { get; } = [];
    /// <summary>Why a complete safe rename cannot be produced, if applicable.</summary>
    public string? RenameBlocker { get; internal set; }
}
