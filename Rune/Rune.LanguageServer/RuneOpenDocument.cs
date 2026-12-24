using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

internal sealed class RuneOpenDocument(RuneSourceText source,int version)
{
    internal RuneSourceText Source { get; }=source;
    internal int Version { get; }=version;
    internal CancellationTokenSource Cancellation { get; }=new();
    internal RuneEditorSnapshot? Syntax;
    internal IReadOnlyList<RuneDiagnostic> LatestDiagnostics=[];
    internal HashSet<string> ExternalDiagnostics { get; }=new(StringComparer.Ordinal);
}
