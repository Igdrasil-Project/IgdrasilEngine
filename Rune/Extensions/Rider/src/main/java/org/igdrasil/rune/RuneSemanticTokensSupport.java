package org.igdrasil.rune;

import com.intellij.platform.lsp.api.customization.LspSemanticTokensSupport;
import com.intellij.psi.PsiFile;

/** Enables the standard LSP token/color mapping for Rune's TextMate-backed files. */
public final class RuneSemanticTokensSupport extends LspSemanticTokensSupport {
    @Override public boolean shouldAskServerForSemanticTokens(PsiFile file) {
        return file.getVirtualFile() != null && "rune".equalsIgnoreCase(file.getVirtualFile().getExtension());
    }
}
