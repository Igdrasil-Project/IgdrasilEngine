package org.igdrasil.rune;

import com.intellij.openapi.application.ApplicationManager;
import com.intellij.openapi.application.ReadAction;
import com.intellij.openapi.application.ex.ApplicationEx;
import com.intellij.openapi.command.WriteCommandAction;
import com.intellij.openapi.editor.ex.EditorEx;
import com.intellij.openapi.fileEditor.FileEditorManager;
import com.intellij.openapi.fileEditor.OpenFileDescriptor;
import com.intellij.openapi.fileEditor.FileDocumentManager;
import com.intellij.openapi.project.Project;
import com.intellij.openapi.startup.StartupActivity;
import com.intellij.openapi.vfs.LocalFileSystem;
import com.intellij.platform.lsp.api.*;
import com.intellij.codeInsight.daemon.impl.DaemonCodeAnalyzerEx;
import org.eclipse.lsp4j.*;
import org.jetbrains.plugins.textmate.TextMateService;
import org.jetbrains.plugins.textmate.language.syntax.lexer.TextMateElementType;
import java.nio.file.*;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicReference;

/** Isolated IDE integration test plugin; not included in the distributable Rune plugin. */
public final class RuneIntegrationActivity implements StartupActivity.DumbAware {
    @Override public void runActivity(Project project) {
        String report=System.getProperty("rune.integration.report");
        if(report==null)return;
        new Thread(()->{
            try {
                var settings=RuneSettings.getInstance().getState();
                settings.toolchainCachePath=System.getProperty("rune.integration.cache","");
                settings.slangCompilerPath=System.getProperty("rune.integration.slang","slangc");settings.diagnosticDebounce=20;
                var file=LocalFileSystem.getInstance().refreshAndFindFileByNioFile(Path.of(project.getBasePath(),"rider-test.rune"));
                if(file==null)throw new AssertionError("Missing Rider test file");
                AtomicReference<EditorEx> sourceEditor=new AtomicReference<>();
                ApplicationManager.getApplication().invokeAndWait(()->sourceEditor.set((EditorEx)FileEditorManager.getInstance(project).openTextEditor(new OpenFileDescriptor(project,file),true)));
                if(sourceEditor.get()==null)throw new AssertionError("Rider did not open the fixture editor");
                TextMateService.getInstance().ensureInitialized();
                var descriptor=TextMateService.getInstance().getLanguageDescriptorByExtension("rune");
                if(descriptor==null||!"source.rune".contentEquals(descriptor.getRootScopeName()))throw new AssertionError("Rune TextMate association missing");
                var manager=LspServerManager.getInstance(project);
                long deadline=System.currentTimeMillis()+45000;
                LspServer running=null;
                while(System.currentTimeMillis()<deadline) {
                    running=manager.getServersForProvider(RuneLspSupportProvider.class).stream().filter(server->server.getState()==LspServerState.Running).findFirst().orElse(null);
                    if(running!=null)break;Thread.sleep(100);
                }
                if(running==null)throw new AssertionError("Rider did not start shared Rune LSP");
                final LspServer server=running;
                var document=ReadAction.compute(()->FileDocumentManager.getInstance().getDocument(file));
                String text=ReadAction.compute(document::getText);
                var identifier=server.getDocumentIdentifier(file);
                int matrix=text.indexOf("RuneProjection");
                Hover hover=null;
                while(System.currentTimeMillis()<deadline) {
                    hover=server.sendRequestSync(10000,remote->remote.getTextDocumentService().hover(new HoverParams(identifier,position(text,matrix+2))));
                    if(hover!=null&&hover.getContents()!=null)break;Thread.sleep(100);
                }
                if(hover==null||hover.getContents()==null||!hover.getContents().toString().contains("float4x4"))throw new AssertionError("Rider hover response missing");
                int comparison=text.indexOf("DepthCompare")+"DepthCompare ".length();
                var completion=server.sendRequestSync(10000,remote->remote.getTextDocumentService().completion(new CompletionParams(identifier,position(text,comparison))));
                var items=completion.isLeft()?completion.getLeft():completion.getRight().getItems();
                if(items.stream().noneMatch(item->"Less".equals(item.getLabel())))throw new AssertionError("Rider completion missing");
                var symbols=server.sendRequestSync(10000,remote->remote.getTextDocumentService().documentSymbol(new DocumentSymbolParams(identifier)));
                if(symbols.isEmpty())throw new AssertionError("Rider document symbols missing");
                AtomicReference<String> scope=new AtomicReference<>("");
                ApplicationManager.getApplication().invokeAndWait(()->{
                    var editor=sourceEditor.get();
                    var token=editor.getHighlighter().createIterator(matrix).getTokenType();
                    scope.set(token instanceof TextMateElementType tm?tm.getScope().toString():token.toString());
                });
                if(!scope.get().contains("slang"))throw new AssertionError("Embedded shader highlighting missing: "+scope.get());
                AtomicReference<String> typeScope=new AtomicReference<>("");
                while(System.currentTimeMillis()<deadline) {
                    ApplicationManager.getApplication().invokeAndWait(()->{
                        var editor=sourceEditor.get();
                        var token=editor.getHighlighter().createIterator(text.indexOf("float4 main")+2).getTokenType();
                        typeScope.set(token instanceof TextMateElementType tm?tm.getScope().toString():token.toString());
                    });
                    if(typeScope.get().contains("storage.type")||typeScope.get().contains("support.type"))break;
                    Thread.sleep(50);
                }
                if(!typeScope.get().contains("storage.type")&&!typeScope.get().contains("support.type"))throw new AssertionError("Slang types are not highlighted: "+typeScope.get());
                AtomicBoolean diagnostic=new AtomicBoolean();
                while(System.currentTimeMillis()<deadline&&!diagnostic.get()) {
                    ReadAction.run(()->DaemonCodeAnalyzerEx.processHighlights(document,project,null,0,document.getTextLength(),info->{
                        if(info.getDescription()!=null&&info.getDescription().contains("undefined identifier"))diagnostic.set(true);return true;
                    }));
                    Thread.sleep(100);
                }
                if(!diagnostic.get())throw new AssertionError("Mapped Slang diagnostic did not reach Rider editor");
                AtomicBoolean unusedHint=new AtomicBoolean();
                while(System.currentTimeMillis()<deadline&&!unusedHint.get()) {
                    ReadAction.run(()->DaemonCodeAnalyzerEx.processHighlights(document,project,null,0,document.getTextLength(),info->{
                        if(info.getDescription()!=null&&info.getDescription().contains("'unused'")&&info.getDescription().contains("never referenced"))unusedHint.set(true);return true;
                    }));
                    Thread.sleep(100);
                }
                if(!unusedHint.get())throw new AssertionError("Unused local analysis did not reach Rider editor");
                var embeddedCompletion=server.sendRequestSync(10000,remote->remote.getTextDocumentService().completion(new CompletionParams(identifier,position(text,text.indexOf("twice(uv.x)")))));
                var embeddedItems=embeddedCompletion.isLeft()?embeddedCompletion.getLeft():embeddedCompletion.getRight().getItems();
                if(embeddedItems.stream().noneMatch(item->item.getLabel().startsWith("twice")))throw new AssertionError("Slang function completion missing");
                if(embeddedItems.stream().noneMatch(item->item.getLabel().equals("vk::binding")))throw new AssertionError("Vulkan attribute snippet missing");
                var signature=server.sendRequestSync(10000,remote->remote.getTextDocumentService().signatureHelp(new SignatureHelpParams(identifier,position(text,text.indexOf("twice(uv.x)")+6))));
                if(signature==null||signature.getSignatures().isEmpty())throw new AssertionError("Slang signature help missing");
                var gainPosition=position(text,text.lastIndexOf("Gain")+1);
                var definition=server.sendRequestSync(10000,remote->remote.getTextDocumentService().definition(new DefinitionParams(identifier,gainPosition)));
                if(definition==null||!definition.isLeft()||definition.getLeft().size()!=1)throw new AssertionError("Rider definition missing");
                var references=server.sendRequestSync(10000,remote->remote.getTextDocumentService().references(new ReferenceParams(identifier,gainPosition,new ReferenceContext(true))));
                if(references.size()!=2)throw new AssertionError("Rider references missing");
                var prepare=server.sendRequestSync(10000,remote->remote.getTextDocumentService().prepareRename(new PrepareRenameParams(identifier,gainPosition)));
                if(prepare==null)throw new AssertionError("Rider prepareRename missing");
                var rename=server.sendRequestSync(10000,remote->remote.getTextDocumentService().rename(new RenameParams(identifier,gainPosition,"Exposure")));
                var renameEdits=rename.getDocumentChanges().get(0).getLeft().getEdits();
                if(renameEdits.size()!=2)throw new AssertionError("Rider rename incomplete");
                ApplicationManager.getApplication().invokeAndWait(()->WriteCommandAction.runWriteCommandAction(project,()->{
                    renameEdits.stream().sorted((a,b)->Integer.compare(offset(text,b.getRange().getStart()),offset(text,a.getRange().getStart())))
                        .forEach(edit->document.replaceString(offset(text,edit.getRange().getStart()),offset(text,edit.getRange().getEnd()),edit.getNewText()));
                }));
                if(!ReadAction.compute(document::getText).contains("* Exposure"))throw new AssertionError("Rename not applied to Rider document");
                java.util.List<? extends TextEdit> formatting=null;
                while(System.currentTimeMillis()<deadline) {
                    formatting=server.sendRequestSync(10000,remote->remote.getTextDocumentService().formatting(new DocumentFormattingParams(identifier,new FormattingOptions(2,true))));
                    if(formatting!=null&&!formatting.isEmpty()&&formatting.get(0).getNewText().contains("Float Exposure"))break;
                    Thread.sleep(50);
                }
                if(formatting==null||formatting.isEmpty()||!formatting.get(0).getNewText().contains("  Properties"))throw new AssertionError("Rider formatting missing");
                String formatted=formatting.get(0).getNewText();
                ApplicationManager.getApplication().invokeAndWait(()->WriteCommandAction.runWriteCommandAction(project,()->document.setText(formatted)));
                if(!ReadAction.compute(document::getText).contains("  Properties"))throw new AssertionError("Formatting not applied to Rider document");
                var localPosition=position(formatted,formatted.lastIndexOf("local")+1);
                var localDefinition=server.sendRequestSync(10000,remote->remote.getTextDocumentService().definition(new DefinitionParams(identifier,localPosition)));
                if(localDefinition==null||!localDefinition.isLeft()||localDefinition.getLeft().size()!=1)throw new AssertionError("Embedded local definition missing");
                var localReferences=server.sendRequestSync(10000,remote->remote.getTextDocumentService().references(new ReferenceParams(identifier,localPosition,new ReferenceContext(true))));
                if(localReferences.size()!=2)throw new AssertionError("Slang shadowing was not respected: "+localReferences.size());
                var localRename=server.sendRequestSync(10000,remote->remote.getTextDocumentService().rename(new RenameParams(identifier,localPosition,"amount")));
                var localEdits=localRename.getDocumentChanges().get(0).getLeft().getEdits();
                if(localEdits.size()!=2)throw new AssertionError("Embedded local rename incomplete");
                ApplicationManager.getApplication().invokeAndWait(()->WriteCommandAction.runWriteCommandAction(project,()->{
                    localEdits.stream().sorted((a,b)->Integer.compare(offset(formatted,b.getRange().getStart()),offset(formatted,a.getRange().getStart())))
                        .forEach(edit->document.replaceString(offset(formatted,edit.getRange().getStart()),offset(formatted,edit.getRange().getEnd()),edit.getNewText()));
                }));
                String afterLocal=ReadAction.compute(document::getText);
                if(!afterLocal.contains("float amount = twice"))throw new AssertionError("Embedded rename not applied");
                var functionPosition=position(afterLocal,afterLocal.lastIndexOf("twice(")+1);
                var functionRename=server.sendRequestSync(10000,remote->remote.getTextDocumentService().rename(new RenameParams(identifier,functionPosition,"doubleValue")));
                var functionEdits=functionRename.getDocumentChanges().get(0).getLeft().getEdits();
                if(functionEdits.size()!=2)throw new AssertionError("Function rename incomplete");
                ApplicationManager.getApplication().invokeAndWait(()->WriteCommandAction.runWriteCommandAction(project,()->{
                    functionEdits.stream().sorted((a,b)->Integer.compare(offset(afterLocal,b.getRange().getStart()),offset(afterLocal,a.getRange().getStart())))
                        .forEach(edit->document.replaceString(offset(afterLocal,edit.getRange().getStart()),offset(afterLocal,edit.getRange().getEnd()),edit.getNewText()));
                }));
                if(!ReadAction.compute(document::getText).contains("float doubleValue(float value)\n"))throw new AssertionError("Slang function formatting/rename not applied");
                Files.writeString(Path.of(report),"RIDER_ACTUAL_IDE_OK: TextMate association, embedded Slang, LSP launch, completion, hover, symbols, editor diagnostics, definition, references, applied rename, applied formatting, embedded locals/functions, shadowing, static analysis\n"+scope.get());
            } catch(Throwable failure) {
                try {Files.writeString(Path.of(report),"FAIL "+failure.toString());}catch(Exception ignored){}
            } finally {
                ApplicationManager.getApplication().invokeLater(()->((ApplicationEx)ApplicationManager.getApplication()).exit(true,true));
            }
        },"Rune IDE integration test").start();
    }
    private static Position position(String text,int offset) {
        String before=text.substring(0,offset);int line=0;for(int i=0;i<before.length();i++)if(before.charAt(i)=='\n')line++;
        return new Position(line,offset-(before.lastIndexOf('\n')+1));
    }
    private static int offset(String text,Position position) {
        int start=0;for(int line=0;line<position.getLine();line++)start=text.indexOf('\n',start)+1;
        return start+position.getCharacter();
    }
}
