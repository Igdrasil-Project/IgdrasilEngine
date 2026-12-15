using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Original text/tokens and the common runtime model; recovered models are never compiled when errors remain.</summary>
public sealed record RuneSyntaxResult(RuneSourceText Source, RuneLexicalResult Lexical, RuneShaderDefinition? Definition, IReadOnlyList<RuneDiagnostic> Diagnostics)
{
    /// <summary>Parsed declarations for a standalone Rune module.</summary>
    public RuneModuleSource? Module { get; init; }
}
