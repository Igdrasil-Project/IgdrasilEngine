package org.igdrasil.rune;

import com.intellij.openapi.project.Project;
import com.intellij.openapi.vfs.VirtualFile;
import com.intellij.platform.lsp.api.LspServerSupportProvider;

public final class RuneLspSupportProvider implements LspServerSupportProvider {
    @Override public void fileOpened(Project project, VirtualFile file, LspServerStarter starter) {
        if (("rune".equalsIgnoreCase(file.getExtension()) || "scroll".equalsIgnoreCase(file.getExtension()))) starter.ensureServerStarted(new RuneServerDescriptor(project));
    }
}

