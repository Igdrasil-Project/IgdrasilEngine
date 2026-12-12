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
  console.log('VSCODE_ACTUAL_EXTENSION_HOST_OK: association, completion, hover, symbols, definition, references, applied rename, applied formatting, mapped diagnostics, editing recovery');
  await vscode.commands.executeCommand('workbench.action.closeAllEditors');
};
