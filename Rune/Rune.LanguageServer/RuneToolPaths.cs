namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Resolved native executables shared by both IDE clients.</summary>
public sealed record RuneToolPaths(string SlangCompilerPath, string SlangLanguageServerPath, string ClangFormatPath);
