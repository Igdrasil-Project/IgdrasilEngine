package org.igdrasil.rune;

import com.intellij.execution.configurations.GeneralCommandLine;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.platform.lsp.api.ProjectWideLspServerDescriptor;
import java.util.Map;
import java.util.Locale;

public final class RuneServerDescriptor extends ProjectWideLspServerDescriptor {
    private final com.intellij.platform.lsp.api.customization.LspSemanticTokensSupport semanticTokens = new RuneSemanticTokensSupport();
    public RuneServerDescriptor(Project project) { super(project, "Rune"); }
    @Override public com.intellij.platform.lsp.api.customization.LspSemanticTokensSupport getLspSemanticTokensSupport() { return semanticTokens; }
    static boolean supports(VirtualFile file) {
        var extension = file.getExtension();
        return "rune".equalsIgnoreCase(extension) || "runebase".equalsIgnoreCase(extension) ||
            "runemodule".equalsIgnoreCase(extension) || "scroll".equalsIgnoreCase(extension);
    }
    @Override public boolean isSupportedFile(VirtualFile file) { return supports(file); }
    @Override public String getLanguageId(VirtualFile file) { return "scroll".equalsIgnoreCase(file.getExtension()) ? "scroll" : "rune"; }
    @Override public GeneralCommandLine createCommandLine() {
        var state=RuneSettings.getInstance().getState();
        var server=state.serverPath.isBlank() ? RunePluginPaths.root().resolve("server/Rune.LanguageServer.dll").toString() : state.serverPath;
        var command=server.toLowerCase(Locale.ROOT).endsWith(".dll") ? new GeneralCommandLine(state.dotnetPath,server) : new GeneralCommandLine(server);
        return command.withWorkDirectory(getProject().getBasePath());
    }
    @Override public Object createInitializationOptions() {
        var state=RuneSettings.getInstance().getState();
        return Map.ofEntries(
            Map.entry("autoDownloadTools",state.autoDownloadTools),Map.entry("toolchainCachePath",state.toolchainCachePath),
            Map.entry("slangCompilerPath",state.slangCompilerPath),Map.entry("slangDiagnostics",state.slangDiagnostics),
            Map.entry("slangLanguageServerPath",state.slangLanguageServerPath),Map.entry("clangFormatPath",state.clangFormatPath),
            Map.entry("slangLanguageServices",state.slangLanguageServices),Map.entry("staticAnalysis",state.staticAnalysis),
            Map.entry("diagnosticDebounce",state.diagnosticDebounce),Map.entry("compilationTimeout",state.compilationTimeout),Map.entry("logLevel",state.logLevel));
    }
}

