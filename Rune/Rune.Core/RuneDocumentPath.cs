namespace IgdrasilEngine.RuneTooling.Core;

/// <summary>Converts LSP file URIs into fully qualified filesystem paths.</summary>
public static class RuneDocumentPath
{
    /// <summary>Returns the local path of a file URI, including Windows URIs with percent-encoded drive colons.</summary>
    public static string? FromFileUri(string? document)
    {
        if (!Uri.TryCreate(document, UriKind.Absolute, out var uri) || !uri.IsFile) return null;
        var path = uri.LocalPath;
        if (OperatingSystem.IsWindows() && path.Length >= 4 &&
            path[0] is '/' or '\\' && char.IsAsciiLetter(path[1]) && path[2] == ':' && path[3] is '/' or '\\')
            path = path[1..];
        return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : null;
    }
}
