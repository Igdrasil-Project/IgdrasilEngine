using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Compiler;

/// <summary>Optional expensive backend analysis, independent of graphics initialization.</summary>
public interface IRuneCompilerBackend
{
    Task<IReadOnlyList<RuneDiagnostic>> AnalyzeAsync(RuneSyntaxResult syntax, CancellationToken cancellationToken);
}
