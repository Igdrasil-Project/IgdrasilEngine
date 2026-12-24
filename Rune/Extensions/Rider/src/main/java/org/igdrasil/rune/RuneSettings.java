package org.igdrasil.rune;

import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.components.PersistentStateComponent;
import com.intellij.openapi.components.State;
import com.intellij.openapi.components.Storage;

@State(name="RuneLanguageSettings", storages=@Storage("rune.xml"))
public final class RuneSettings implements PersistentStateComponent<RuneSettingsState> {
    private RuneSettingsState state = new RuneSettingsState();
    public static RuneSettings getInstance() { return ApplicationManager.getApplication().getService(RuneSettings.class); }
    @Override public RuneSettingsState getState() { return state; }
    @Override public void loadState(RuneSettingsState state) { this.state = state; }
}
