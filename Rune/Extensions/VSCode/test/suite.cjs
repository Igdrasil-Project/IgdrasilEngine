const vscode = require('vscode');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
async function until(predicate, description) {
  const deadline = Date.now() + 20000;
  while (Date.now() < deadline) { const result = await predicate(); if (result) return result; await new Promise(resolve => setTimeout(resolve, 50)); }
  throw new Error('Timed out: ' + description);
}
exports.run = async () => {
  const config = vscode.workspace.getConfiguration('rune');
  const auto = Boolean(process.env.RUNE_TEST_TOOL_CACHE);
  const tool = process.env.RUNE_TEST_SLANGC || (auto ? 'slangc' : '');
  await config.update('autoDownloadTools', auto, vscode.ConfigurationTarget.Workspace);
  await config.update('toolchainCachePath', process.env.RUNE_TEST_TOOL_CACHE || '', vscode.ConfigurationTarget.Workspace);
  await config.update('slangCompilerPath', tool || 'slangc', vscode.ConfigurationTarget.Workspace);
  await config.update('slangDiagnostics', Boolean(tool), vscode.ConfigurationTarget.Workspace);
  await config.update('slangLanguageServices', Boolean(tool), vscode.ConfigurationTarget.Workspace);
  await config.update('clangFormatPath', process.env.RUNE_TEST_CLANG_FORMAT || 'clang-format', vscode.ConfigurationTarget.Workspace);
  await config.update('staticAnalysis', true, vscode.ConfigurationTarget.Workspace);
  await config.update('diagnosticDebounce', 30, vscode.ConfigurationTarget.Workspace);
  const source = ['Shader "EditorTest"', '{', '  Properties', '  {', '    Float Gain = 1', '  }', '  Pass "Apply"', '  {', '    Draw Fullscreen', '    DepthTest Off', '    DepthWrite Off', '    DepthCompare Less', '    Fragment = """', '      float4 main(float2 uv : TEXCOORD0) : SV_Target', '      {', '        return mul(RuneProjection,float4(uv,0,1))*Gain;', '      }', '    """', '  }', '}'].join('\n');
  const file = path.join(vscode.workspace.workspaceFolders[0].uri.fsPath, 'ide-test.rune');
  fs.writeFileSync(file, source);
  const document = await vscode.workspace.openTextDocument(file);
  assert.equal(document.languageId, 'rune');
  const editor = await vscode.window.showTextDocument(document);
  const extension = vscode.extensions.getExtension('igdrasil.igdrasil-rune');
  assert(extension); await extension.activate();
  const completion = await until(async () => {
    const value = await vscode.commands.executeCommand('vscode.executeCompletionItemProvider', document.uri, new vscode.Position(11, 17));
    return value?.items?.some(item => (typeof item.label === 'string' ? item.label : item.label.label) === 'Less') ? value : null;
  }, 'context-aware DepthCompare completion');
  assert(!completion.items.some(item => item.label === 'Shader'));
  const hover = await until(async () => {
    const value = await vscode.commands.executeCommand('vscode.executeHoverProvider', document.uri, new vscode.Position(15, 23));
    return value?.some(item => item.contents.some(content => String(content.value || content).includes('float4x4'))) ? value : null;
  }, 'RuneProjection hover');
  assert(hover.length);
  const symbols = await vscode.commands.executeCommand('vscode.executeDocumentSymbolProvider', document.uri);
  assert.equal(symbols[0].name, 'EditorTest');
  assert(symbols[0].children.some(symbol => symbol.name === 'Apply'));
  const gainPosition = document.positionAt(document.getText().lastIndexOf('Gain') + 1);
  const definitions = await vscode.commands.executeCommand('vscode.executeDefinitionProvider', document.uri, gainPosition);
  assert.equal(definitions.length, 1);
  assert.equal(definitions[0].range.start.line, 4);
  const references = await vscode.commands.executeCommand('vscode.executeReferenceProvider', document.uri, gainPosition);
  assert(references.some(item => item.range.start.line === 15));
  const rename = await vscode.commands.executeCommand('vscode.executeDocumentRenameProvider', document.uri, gainPosition, 'Exposure');
  assert.equal(rename.get(document.uri).length, 2);
  assert(await vscode.workspace.applyEdit(rename));
  assert(document.getText().includes('Float Exposure = 1'));
  assert(document.getText().includes('*Exposure;'));
  await editor.edit(builder => builder.replace(new vscode.Range(new vscode.Position(0,0), document.positionAt(document.getText().length)), source));
  const formatting = await vscode.commands.executeCommand('vscode.executeFormatDocumentProvider', document.uri, { tabSize: 4, insertSpaces: true });
  assert(formatting.length > 0);
  const formatEdit = new vscode.WorkspaceEdit(); formatEdit.set(document.uri, formatting);
  assert(await vscode.workspace.applyEdit(formatEdit));
  assert(document.getText().includes('    Properties'));
  assert(document.getText().includes('mul(RuneProjection, float4(uv, 0, 1)) * Gain;') || (!tool && document.getText().includes('mul(RuneProjection,float4(uv,0,1))*Gain;')));
  await editor.edit(builder => builder.replace(new vscode.Range(new vscode.Position(0,0), document.positionAt(document.getText().length)), source));
  if (tool) {
    const offset = document.getText().indexOf('mul(RuneProjection,float4(uv,0,1))*Gain');
    const range = new vscode.Range(document.positionAt(offset), document.positionAt(offset + 'mul(RuneProjection,float4(uv,0,1))*Gain'.length));
    await editor.edit(builder => builder.replace(range, 'MissingIdentifier'));
    const diagnostics = await until(() => vscode.languages.getDiagnostics(document.uri).find(item => item.severity === vscode.DiagnosticSeverity.Error && String(item.code).startsWith('SLANG')), 'mapped Slang diagnostics');
    assert.equal(diagnostics.range.start.line, 15);
    assert.equal(diagnostics.range.start.character, 15);
    await editor.edit(builder => builder.replace(new vscode.Range(new vscode.Position(0,0), document.positionAt(document.getText().length)), source));
    await until(() => !vscode.languages.getDiagnostics(document.uri).some(item => item.severity === vscode.DiagnosticSeverity.Error), 'diagnostic removal after correction');
    const embeddedSource = source.replace('      float4 main(', '      float twice(float value){return value*2;}\n      float4 main(')
      .replace('return mul(RuneProjection,float4(uv,0,1))*Gain;', 'float local=twice(uv.x); float unused=1; {float local=2; local++;} return float4(local,0,0,1);');
    const embeddedFile = path.join(path.dirname(file), 'embedded-ide-test.rune'); fs.writeFileSync(embeddedFile, embeddedSource);
    const embedded = await vscode.workspace.openTextDocument(embeddedFile);
    const embeddedEditor = await vscode.window.showTextDocument(embedded);
    const suggestions = await until(async () => {
      const response = await vscode.commands.executeCommand('vscode.executeCompletionItemProvider', embedded.uri, embedded.positionAt(embedded.getText().indexOf('twice(uv.x)')), undefined, 5);
      return response?.items?.some(item => String(typeof item.label === 'string' ? item.label : item.label.label).startsWith('twice')) ? response : null;
    }, 'native Slang completion');
    assert(suggestions.items.some(item => (typeof item.label === 'string' ? item.label : item.label.label) === 'vk::binding'));
    const signature = await vscode.commands.executeCommand('vscode.executeSignatureHelpProvider', embedded.uri, embedded.positionAt(embedded.getText().indexOf('twice(uv.x)') + 'twice('.length));
    assert(signature.signatures.some(item => item.label.includes('value')));
    const localPosition = embedded.positionAt(embedded.getText().lastIndexOf('local,0') + 1);
    const localDefinition = await vscode.commands.executeCommand('vscode.executeDefinitionProvider', embedded.uri, localPosition);
    assert.equal(localDefinition.length, 1);
    assert.equal(embedded.getText(localDefinition[0].range), 'local');
    const localReferences = await vscode.commands.executeCommand('vscode.executeReferenceProvider', embedded.uri, localPosition);
    assert.equal(localReferences.length, 2);
    const localRename = await vscode.commands.executeCommand('vscode.executeDocumentRenameProvider', embedded.uri, localPosition, 'amount');
    assert.equal(localRename.get(embedded.uri).length, 2); assert(await vscode.workspace.applyEdit(localRename));
    assert(embedded.getText().includes('float amount=twice(uv.x)'));
    assert(embedded.getText().includes('{float local=2; local++;}'));
    const functionRename = await vscode.commands.executeCommand('vscode.executeDocumentRenameProvider', embedded.uri, embedded.positionAt(embedded.getText().lastIndexOf('twice(') + 1), 'doubleValue');
    assert.equal(functionRename.get(embedded.uri).length, 2); assert(await vscode.workspace.applyEdit(functionRename));
    await until(() => vscode.languages.getDiagnostics(embedded.uri).some(item => String(item.code) === 'SLANG3001' && item.message.includes("'unused'")), 'unused local static analysis');
    const embeddedFormatting = await vscode.commands.executeCommand('vscode.executeFormatDocumentProvider', embedded.uri, { tabSize: 4, insertSpaces: true });
    const embeddedEdit = new vscode.WorkspaceEdit(); embeddedEdit.set(embedded.uri, embeddedFormatting);
    assert(await vscode.workspace.applyEdit(embeddedEdit));
    assert(/float doubleValue\(float value\)\s*\n\s*\{/.test(embedded.getText()));
    assert(embedded.getText().includes('float amount = doubleValue(uv.x);'));
    console.log('VSCODE_EMBEDDED_SLANG_OK: compiler-resolved locals/functions, shadowing, applied rename, Slang formatting, static analysis');
  }
  const attachmentFile = path.join(vscode.workspace.workspaceFolders[0].uri.fsPath, 'attachments.rune');
  fs.copyFileSync(path.resolve(__dirname, '../../../Tests/Assets/attachments.rune'), attachmentFile);
  const attachmentDoc = await vscode.workspace.openTextDocument(attachmentFile);
  await vscode.window.showTextDocument(attachmentDoc);
  const attachmentText = attachmentDoc.getText();
  const attributeItems = await until(async () => {
    const response = await vscode.commands.executeCommand('vscode.executeCompletionItemProvider', attachmentDoc.uri, attachmentDoc.positionAt(attachmentText.indexOf('[Range') + 1));
    return response?.items?.some(item => item.label === 'Range') ? response : null;
  }, 'property-type aware attribute completion');
  assert(!attributeItems.items.some(item => item.label === 'SRGB'));
  const attributeSignature = await vscode.commands.executeCommand('vscode.executeSignatureHelpProvider', attachmentDoc.uri, attachmentDoc.positionAt(attachmentText.indexOf('[Range(0,') + '[Range(0,'.length));
  assert(attributeSignature.signatures.some(item => item.label === 'Range(min, max)'));
  const enumItems = await vscode.commands.executeCommand('vscode.executeCompletionItemProvider', attachmentDoc.uri, attachmentDoc.positionAt(attachmentText.indexOf('Int Mode = ') + 'Int Mode = '.length));
  assert(enumItems.items.some(item => item.label === '4' && item.detail === 'Transparent'));
  const enumSignature = await vscode.commands.executeCommand('vscode.executeSignatureHelpProvider', attachmentDoc.uri, attachmentDoc.positionAt(attachmentText.indexOf('[Enum(') + '[Enum('.length));
  assert.equal(enumSignature.signatures.length, 3);
  assert(enumSignature.signatures.some(item => item.label === 'Enum("Label" = value, ...)'));
  const semanticTokens = await until(async () => {
    const value = await vscode.commands.executeCommand('vscode.provideDocumentSemanticTokens', attachmentDoc.uri);
    return value?.data?.length ? value : null;
  }, 'mapped embedded Slang semantic tokens');
  assert(semanticTokens.data.length > 0);
  const attachmentOffset = attachmentText.indexOf('"Scene" Normal Optional') + '"Scene" '.length;
  await until(async () => {
    const response = await vscode.commands.executeCommand('vscode.executeCompletionItemProvider', attachmentDoc.uri, attachmentDoc.positionAt(attachmentOffset));
    return response?.items?.some(item => item.label === 'Normal');
  }, 'target-local attachment completion');
  const attachmentPosition = attachmentDoc.positionAt(attachmentOffset + 2);
  const attachmentDefinition = await vscode.commands.executeCommand('vscode.executeDefinitionProvider', attachmentDoc.uri, attachmentPosition);
  assert.equal(attachmentDefinition.length, 1);
  assert.equal(attachmentDoc.getText(attachmentDefinition[0].range), 'Normal');
  const attachmentReferences = await vscode.commands.executeCommand('vscode.executeReferenceProvider', attachmentDoc.uri, attachmentPosition);
  assert.equal(attachmentReferences.length, 2);
  const attachmentHover = await vscode.commands.executeCommand('vscode.executeHoverProvider', attachmentDoc.uri, attachmentPosition);
  assert(attachmentHover.some(item => item.contents.some(content => String(content.value || content).includes('SV_Target1'))));
  const attachmentRename = await vscode.commands.executeCommand('vscode.executeDocumentRenameProvider', attachmentDoc.uri, attachmentPosition, 'WorldNormal');
  assert.equal(attachmentRename.get(attachmentDoc.uri).length, 2);
  assert(await vscode.workspace.applyEdit(attachmentRename));
  assert(attachmentDoc.getText().includes('ColorNames Color WorldNormal'));
  assert(attachmentDoc.getText().includes('ColorNames Color Normal'));
  assert(attachmentDoc.getText().includes('"Scene" WorldNormal Optional'));
  console.log('VSCODE_ATTACHMENT_CONTRACT_OK: completion, hover, definition, references, scoped applied rename, ATTRIBUTE_CONTRACT, SLANG_SEMANTIC_TOKENS');
  const scrollFile = path.join(vscode.workspace.workspaceFolders[0].uri.fsPath, 'preset-config.scroll');
  const scrollText = 'version: 1\nname: EditorScroll\ntype: Pipeline\nshader: attachments\nparameters:\n  Mode: Transparent\n  Gloss: 0.5\n';
  fs.writeFileSync(scrollFile, scrollText);
  const scrollDoc = await vscode.workspace.openTextDocument(scrollFile);
  assert.equal(scrollDoc.languageId, 'scroll');
  const scrollEditor = await vscode.window.showTextDocument(scrollDoc);
  await until(async () => {
    const value = await vscode.commands.executeCommand('vscode.executeCompletionItemProvider', scrollDoc.uri, new vscode.Position(5, 8));
    return value?.items?.some(item => item.label === 'Transparent' && String(item.detail).includes('4'));
  }, 'Scroll Enum completion from Rune properties');
  const scrollDefinition = await vscode.commands.executeCommand('vscode.executeDefinitionProvider', scrollDoc.uri, new vscode.Position(5, 3));
  assert.equal(scrollDefinition.length, 1);
  assert(scrollDefinition[0].uri.fsPath.endsWith('attachments.rune'));
  const scrollHover = await vscode.commands.executeCommand('vscode.executeHoverProvider', scrollDoc.uri, new vscode.Position(5, 3));
  assert(scrollHover.some(item => item.contents.some(content => String(content.value || content).includes('Transparent'))));
  await scrollEditor.edit(edit => edit.replace(new vscode.Range(6, 9, 6, 12), '2'));
  await until(() => vscode.languages.getDiagnostics(scrollDoc.uri).some(item => item.code === 'SCROLL2008' && item.range.start.line === 6), 'Scroll mapped constraint diagnostic');
  const demoAssets = path.join(vscode.workspace.workspaceFolders[0].uri.fsPath, 'NestedScrollDemo', 'Assets');
  fs.cpSync(path.resolve(__dirname, '../../../../RenderWorkbench/ScrollDemo/Assets'), demoAssets, { recursive: true });
  const demoRune = await vscode.workspace.openTextDocument(path.join(demoAssets, 'Shaders', 'Diagnostic.rune'));
  const demoScroll = await vscode.workspace.openTextDocument(path.join(demoAssets, 'Materials', 'PackedMaterial.scroll'));
  await vscode.window.showTextDocument(demoRune);
  async function checkAssetHover(document, position, expected) {
    let hover;
    try {
      await until(async () => {
        hover = await vscode.commands.executeCommand('vscode.executeHoverProvider', document.uri, position);
        return hover?.some(item => item.contents.some(part => String(part.value || part).includes(expected)));
      }, expected);
    } catch (error) {
      console.error(document.uri.toString(), document.languageId, JSON.stringify(hover));
      throw error;
    }
  }
  await checkAssetHover(demoRune, new vscode.Position(0, 9), 'shader: "Shaders/Diagnostic"');
  await vscode.window.showTextDocument(demoScroll);
  await checkAssetHover(demoScroll, new vscode.Position(1, 8), 'parent: "Materials/PackedMaterial"');
  const parentDefinition = await vscode.commands.executeCommand('vscode.executeDefinitionProvider', demoScroll.uri, new vscode.Position(2, 14));
  assert(parentDefinition.some(item => item.uri.fsPath === path.join(demoAssets, 'Materials', 'Default.scroll')));
  assert.equal(vscode.languages.getDiagnostics(demoScroll.uri).length, 0);
  console.log('VSCODE_NESTED_SCROLL_DEMO_OK');
  console.log('VSCODE_SCROLL_OK: association, Rune-driven Enum completion, definition, hover, unsaved diagnostics');
  const timingFile = path.join(path.dirname(file), 'frame-time-ide-test.rune');
  const timingSource = source.replace('return mul(RuneProjection,float4(uv,0,1))*Gain;',
    'return float4(RuneTime, RuneDeltaTime, float(RuneFrameIndex), 1);');
  fs.writeFileSync(timingFile, timingSource);
  const timingDocument = await vscode.workspace.openTextDocument(timingFile);
  await vscode.window.showTextDocument(timingDocument);
  const clockPosition = timingDocument.positionAt(timingSource.indexOf('RuneTime') + 2);
  await until(async () => {
    const value = await vscode.commands.executeCommand('vscode.executeHoverProvider', timingDocument.uri, clockPosition);
    return value?.some(item => item.contents.some(content => String(content.value || content).includes('RuneTime')));
  }, 'Rune frame time hover');
  const completionPosition = timingDocument.positionAt(timingSource.indexOf('RuneFrameIndex'));
  await until(async () => {
    const value = await vscode.commands.executeCommand('vscode.executeCompletionItemProvider', timingDocument.uri, completionPosition);
    return value?.items?.some(item => (typeof item.label === 'string' ? item.label : item.label.label) === 'RuneFrameIndex');
  }, 'Rune frame index completion');
  console.log('VSCODE_RUNE_FRAME_TIME_OK');
  console.log('VSCODE_ACTUAL_EXTENSION_HOST_OK: association, completion, hover, symbols, definition, references, applied rename, applied formatting, mapped diagnostics, editing recovery');
  await vscode.commands.executeCommand('workbench.action.closeAllEditors');
};



