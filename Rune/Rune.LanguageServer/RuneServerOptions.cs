using System.Text.Json;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Per-server compiler and diagnostic policy; configurable through initializationOptions/settings.</summary>
public sealed record RuneServerOptions
{
    public string SlangCompilerPath { get; init; }=Environment.GetEnvironmentVariable("RUNE_SLANGC") ?? "slangc";
    public bool SlangDiagnostics { get; init; }=Environment.GetEnvironmentVariable("RUNE_SLANG_DIAGNOSTICS")!="false";
    public int DiagnosticDebounce { get; init; }=300;
    public int CompilationTimeout { get; init; }=10000;
    public string LogLevel { get; init; }="error";
    /// <summary>Optional slangd executable; empty discovers it beside slangc or on PATH.</summary>
    public string SlangLanguageServerPath { get; init; }=Environment.GetEnvironmentVariable("RUNE_SLANGD") ?? "";
    /// <summary>clang-format executable used by slangd.</summary>
    public string ClangFormatPath { get; init; }=Environment.GetEnvironmentVariable("RUNE_CLANG_FORMAT") ?? "clang-format";
    /// <summary>Enables compiler-resolved operations inside embedded stages.</summary>
    public bool SlangLanguageServices { get; init; }=true;
    /// <summary>Enables unused-local/parameter hints in addition to compiler diagnostics.</summary>
    public bool StaticAnalysis { get; init; }=true;
    /// <summary>Downloads pinned native tools when no override, SDK or PATH installation exists.</summary>
    public bool AutoDownloadTools { get; init; }=true;
    /// <summary>Optional shared tool cache override; empty uses the per-user platform cache.</summary>
    public string ToolchainCachePath { get; init; }=Environment.GetEnvironmentVariable("RUNE_TOOLCHAIN_CACHE") ?? "";
    public static RuneServerOptions Read(JsonElement element,RuneServerOptions current)
    {
        if(element.ValueKind!=JsonValueKind.Object) return current;
        string Text(string name,string fallback)=>element.TryGetProperty(name,out var value) && value.ValueKind==JsonValueKind.String ? value.GetString()! : fallback;
        int Number(string name,int fallback,int minimum,int maximum)=>element.TryGetProperty(name,out var value) && value.TryGetInt32(out var number) ? Math.Clamp(number,minimum,maximum) : fallback;
        bool Boolean(string name,bool fallback)=>element.TryGetProperty(name,out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;
        return current with
        {
            SlangCompilerPath=Text("slangCompilerPath",current.SlangCompilerPath),LogLevel=Text("logLevel",current.LogLevel),
            SlangLanguageServerPath=Text("slangLanguageServerPath",current.SlangLanguageServerPath),ClangFormatPath=Text("clangFormatPath",current.ClangFormatPath),
            SlangLanguageServices=Boolean("slangLanguageServices",current.SlangLanguageServices),StaticAnalysis=Boolean("staticAnalysis",current.StaticAnalysis),
            AutoDownloadTools=Boolean("autoDownloadTools",current.AutoDownloadTools),ToolchainCachePath=Text("toolchainCachePath",current.ToolchainCachePath),
            SlangDiagnostics=element.TryGetProperty("slangDiagnostics",out var enabled) && enabled.ValueKind is JsonValueKind.True or JsonValueKind.False ? enabled.GetBoolean() : current.SlangDiagnostics,
            DiagnosticDebounce=Number("diagnosticDebounce",current.DiagnosticDebounce,0,5000),CompilationTimeout=Number("compilationTimeout",current.CompilationTimeout,1,600000)
        };
    }
}
