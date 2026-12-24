namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>A pinned native tool archive and its required executables, relative to the extracted root.</summary>
public sealed record RuneToolAsset(string Name, string Version, string RuntimeIdentifier, string Url, string Sha256, long Size, string[] Executables);
