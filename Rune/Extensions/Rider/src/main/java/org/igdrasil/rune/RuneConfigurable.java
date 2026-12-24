package org.igdrasil.rune;

import com.intellij.openapi.options.Configurable;
import com.intellij.openapi.options.ConfigurationException;
import com.intellij.openapi.project.ProjectManager;
import com.intellij.platform.lsp.api.LspServerManager;
import javax.swing.*;
import java.awt.GridLayout;

public final class RuneConfigurable implements Configurable {
    private final JTextField server=new JTextField(),dotnet=new JTextField(),slang=new JTextField(),debounce=new JTextField(),timeout=new JTextField();
    private final JCheckBox autoDownload=new JCheckBox("Download missing shader tools automatically");
    private final JTextField cache=new JTextField();
    private final JCheckBox diagnostics=new JCheckBox("Enable Slang diagnostics");
    private final JTextField slangd=new JTextField(),clangFormat=new JTextField();
    private final JCheckBox languageServices=new JCheckBox("Embedded Slang language services"),staticAnalysis=new JCheckBox("Unused local/parameter hints");
    private final JComboBox<String> log=new JComboBox<>(new String[]{"off","error","verbose"});
    @Override public String getDisplayName() { return "Rune"; }
    @Override public JComponent createComponent() {
        var panel=new JPanel(new GridLayout(0,2,8,8));
        panel.add(new JLabel("Server executable/DLL (empty = bundled)"));panel.add(server);
        panel.add(new JLabel(".NET host"));panel.add(dotnet);
        panel.add(autoDownload);panel.add(new JLabel());
        panel.add(new JLabel("Tool cache (empty = user cache)"));panel.add(cache);
        panel.add(new JLabel("Slang compiler"));panel.add(slang);
        panel.add(new JLabel("Slang language server (empty = discover)"));panel.add(slangd);
        panel.add(new JLabel("clang-format executable"));panel.add(clangFormat);
        panel.add(languageServices);panel.add(staticAnalysis);
        panel.add(new JLabel("Diagnostics debounce, ms"));panel.add(debounce);
        panel.add(new JLabel("Compilation timeout, ms"));panel.add(timeout);
        panel.add(new JLabel("Log verbosity"));panel.add(log);panel.add(diagnostics);panel.add(new JLabel());reset();return panel;
    }
    @Override public boolean isModified() {
        var s=RuneSettings.getInstance().getState();
        return autoDownload.isSelected()!=s.autoDownloadTools||!cache.getText().equals(s.toolchainCachePath)||!server.getText().equals(s.serverPath)||!dotnet.getText().equals(s.dotnetPath)||!slang.getText().equals(s.slangCompilerPath)||diagnostics.isSelected()!=s.slangDiagnostics||!debounce.getText().equals(Integer.toString(s.diagnosticDebounce))||!timeout.getText().equals(Integer.toString(s.compilationTimeout))||!log.getSelectedItem().equals(s.logLevel)||!slangd.getText().equals(s.slangLanguageServerPath)||!clangFormat.getText().equals(s.clangFormatPath)||languageServices.isSelected()!=s.slangLanguageServices||staticAnalysis.isSelected()!=s.staticAnalysis;
    }
    @Override public void apply() throws ConfigurationException {
        int delay,limit;
        try {delay=Integer.parseInt(debounce.getText());limit=Integer.parseInt(timeout.getText());}catch(NumberFormatException e){throw new ConfigurationException("Debounce and timeout must be integers.");}
        if(delay<0||delay>5000||limit<1||limit>600000)throw new ConfigurationException("Debounce: 0..5000 ms; timeout: 1..600000 ms.");
        var s=RuneSettings.getInstance().getState();s.serverPath=server.getText();s.dotnetPath=dotnet.getText();s.slangCompilerPath=slang.getText();s.slangDiagnostics=diagnostics.isSelected();s.diagnosticDebounce=delay;s.compilationTimeout=limit;s.logLevel=String.valueOf(log.getSelectedItem());
        s.autoDownloadTools=autoDownload.isSelected();s.toolchainCachePath=cache.getText();s.slangLanguageServerPath=slangd.getText();s.clangFormatPath=clangFormat.getText();s.slangLanguageServices=languageServices.isSelected();s.staticAnalysis=staticAnalysis.isSelected();
        for(var project:ProjectManager.getInstance().getOpenProjects())LspServerManager.getInstance(project).stopAndRestartIfNeeded(RuneLspSupportProvider.class);
    }
    @Override public void reset() {
        var s=RuneSettings.getInstance().getState();server.setText(s.serverPath);dotnet.setText(s.dotnetPath);slang.setText(s.slangCompilerPath);diagnostics.setSelected(s.slangDiagnostics);debounce.setText(Integer.toString(s.diagnosticDebounce));timeout.setText(Integer.toString(s.compilationTimeout));log.setSelectedItem(s.logLevel);
        autoDownload.setSelected(s.autoDownloadTools);cache.setText(s.toolchainCachePath);slangd.setText(s.slangLanguageServerPath);clangFormat.setText(s.clangFormatPath);languageServices.setSelected(s.slangLanguageServices);staticAnalysis.setSelected(s.staticAnalysis);
    }
}
