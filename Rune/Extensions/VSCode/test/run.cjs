const path = require('node:path');
const fs = require('node:fs');
const { runTests } = require('@vscode/test-electron');
const root = path.resolve(__dirname, '../../../../');
const workspace = path.join(root, 'artifacts/rune-vscode-test/workspace');
fs.mkdirSync(workspace, { recursive: true });
runTests({
  vscodeExecutablePath: process.env.RUNE_VSCODE_EXECUTABLE || path.join(process.env.LOCALAPPDATA || '', 'Programs/Microsoft VS Code/Code.exe'),
  extensionDevelopmentPath: path.resolve(__dirname, '..'),
  extensionTestsPath: path.join(__dirname, 'suite.cjs'),
  launchArgs: [workspace, '--user-data-dir', path.join(root, 'artifacts/rune-vscode-test/user-data'), '--extensions-dir', path.join(root, 'artifacts/rune-vscode-test/extensions'), '--disable-gpu', '--skip-welcome', '--skip-release-notes', '--disable-workspace-trust']
}).catch(error => { console.error(error); process.exitCode = 1; });
