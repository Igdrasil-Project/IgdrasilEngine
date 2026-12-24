package org.igdrasil.rune;

import com.intellij.ide.plugins.PluginManagerCore;
import com.intellij.openapi.extensions.PluginId;
import java.nio.file.Path;

public final class RunePluginPaths {
    private RunePluginPaths() {}
    public static Path root() { return PluginManagerCore.getPlugin(PluginId.getId("org.igdrasil.rune")).getPluginPath(); }
}
