package org.igdrasil.rune;

public final class RuneSettingsState {
    public String serverPath = "";
    public String dotnetPath = "dotnet";
    public String slangCompilerPath = "slangc";
    public boolean autoDownloadTools = true;
    public String toolchainCachePath = "";
    public boolean slangDiagnostics = true;
    public String slangLanguageServerPath = "";
    public String clangFormatPath = "clang-format";
    public boolean slangLanguageServices = true;
    public boolean staticAnalysis = true;
    public int diagnosticDebounce = 300;
    public int compilationTimeout = 10000;
    public String logLevel = "error";
}
