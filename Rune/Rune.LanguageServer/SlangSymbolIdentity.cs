using IgdrasilEngine.RuneTooling.Core;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Compiler-resolved declaration identity, independent of identifier spelling.</summary>
internal sealed record SlangSymbolIdentity(string Uri, RuneRange Range)
{
    internal static string Normalize(string uri)
    {
        if (!System.Uri.TryCreate(uri, UriKind.Absolute, out var value) || !value.IsFile) return uri;
        var path = value.LocalPath;
        // slangd percent-encodes the drive colon. Uri consequently treats it as a Unix-style /C:/ path.
        if (OperatingSystem.IsWindows() && path.Length >= 4 && path[0] is '/' or '\\' && char.IsLetter(path[1]) && path[2] == ':') path = path[1..];
        path = Path.GetFullPath(path);
        return OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
    }
}
