package org.igdrasil.rune;

import org.jetbrains.plugins.textmate.api.TextMateBundleProvider;
import java.util.List;

public final class RuneTextMateProvider implements TextMateBundleProvider {
    @Override public List<PluginBundle> getBundles() { return List.of(new PluginBundle("Rune",RunePluginPaths.root().resolve("bundle"))); }
}
