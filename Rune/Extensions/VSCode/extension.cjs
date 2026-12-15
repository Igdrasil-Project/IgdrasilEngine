const vscode = require('vscode');
const path = require('path');
const { LanguageClient } = require('vscode-languageclient/node');
let client;
async function start(context) {
  const config = vscode.workspace.getConfiguration('rune');
  const server = config.get('serverPath') || path.join(context.extensionPath, 'server', 'Rune.LanguageServer.dll');
  const command = server.toLowerCase().endsWith('.dll') ? config.get('dotnetPath', 'dotnet') : server;
  const args = server.toLowerCase().endsWith('.dll') ? [server] : [];
  client = new LanguageClient('rune', 'Rune Language Server', { command, args }, {
    workspaceFolder: vscode.workspace.workspaceFolders?.[0],
    documentSelector: [{ language: 'rune', scheme: 'file' }, { language: 'rune', scheme: 'untitled' }, { language: 'scroll', scheme: 'file' }, { language: 'scroll', scheme: 'untitled' }],
    synchronize: { configurationSection: 'rune', fileEvents: vscode.workspace.createFileSystemWatcher('**/*.{rune,runemodule,runebase,shader,scroll,png,jpg,jpeg,bmp,hdr,tga}') },
    initializationOptions: {
      autoDownloadTools: config.get('autoDownloadTools'), toolchainCachePath: config.get('toolchainCachePath'),
      slangCompilerPath: config.get('slangCompilerPath'), slangDiagnostics: config.get('slangDiagnostics'),
      slangLanguageServerPath: config.get('slangLanguageServerPath'), clangFormatPath: config.get('clangFormatPath'),
      slangLanguageServices: config.get('slangLanguageServices'), staticAnalysis: config.get('staticAnalysis'),
      diagnosticDebounce: config.get('diagnosticDebounce'), compilationTimeout: config.get('compilationTimeout'), logLevel: config.get('logLevel')
    }
  });
  context.subscriptions.push(client);
  await client.start();
}
exports.activate = async context => {
  context.subscriptions.push(vscode.commands.registerCommand('rune.restartLanguageServer', async () => {
    if (client) await client.stop();
    await start(context);
  }));
  await start(context);
};
exports.deactivate = async () => { if (client) await client.stop(); };


