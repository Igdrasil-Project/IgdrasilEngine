using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Compiler-resolved declaration identity, independent of identifier spelling.</summary>
internal sealed record SlangSymbolIdentity(string Uri, RuneRange Range)
{
    internal static string Normalize(string uri)
    {
        if (RuneDocumentPath.FromFileUri(uri) is not { } path) return uri;
        return OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
    }
}
