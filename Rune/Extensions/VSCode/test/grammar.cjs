const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { Registry, parseRawGrammar } = require('vscode-textmate');
const onig = require('vscode-oniguruma');
(async () => {
  const wasm = fs.readFileSync(require.resolve('vscode-oniguruma/release/onig.wasm'));
  await onig.loadWASM(wasm.buffer.slice(wasm.byteOffset, wasm.byteOffset + wasm.byteLength));
  const registry = new Registry({
    onigLib: Promise.resolve({ createOnigScanner: p => new onig.OnigScanner(p), createOnigString: s => new onig.OnigString(s) }),
    loadGrammar: async scope => {
      const file = path.join(__dirname, '../syntaxes', scope === 'source.rune' ? 'rune.tmLanguage.json' : scope === 'source.scroll' ? 'scroll.tmLanguage.json' : 'slang.tmLanguage.json');
      return parseRawGrammar(fs.readFileSync(file, 'utf8'), file);
    }
  });
  const grammar = await registry.loadGrammar('source.rune');
  let state;
  function scopes(line, offset) {
    const result = grammar.tokenizeLine(line, state); state = result.ruleStack;
    return result.tokens.find(token => offset >= token.startIndex && offset < token.endIndex)?.scopes || [];
  }
  scopes('Shader "Test"', 0); scopes('{', 0);
  assert(scopes('  Fragment = """', 2).some(scope => scope.includes('stage')));
  assert(scopes('    float4 main(float2 uv : TEXCOORD0) : SV_Target {', 6).some(scope => scope.includes('storage.type') || scope.includes('support.type')));
  assert(scopes('    return RuneSampleColor(uv); // Slang comment', 12).includes('support.function.rune'));
  scopes('    }', 4); scopes('  """', 3);
  assert(scopes('  DepthCompare Less', 3).includes('keyword.control.rune'));
  assert(scopes('  InputTexture Normals "Scene" Normal Optional HasNormals Sampler Nearest ClampToEdge ClampToEdge', 25).includes('variable.other.resource.rune'));
  assert(scopes('  InputTexture Normals "Scene" Normal', 32).includes('variable.other.attachment.rune'));
  assert(scopes('  Optional HasNormals', 3).includes('keyword.control.rune'));
  assert(scopes('  Sampler Nearest ClampToEdge ClampToEdge', 12).includes('constant.language.rune'));
  assert(scopes('  ColorNames Color Normal', 4).includes('keyword.control.rune'));
  assert(scopes('  [Range(0,1)]', 4).includes('entity.other.attribute-name.rune'));
  assert(scopes('  // DepthTest On', 5).includes('comment.line.double-slash.rune'));
  assert(scopes('  Texture2D Url = "https://example.test/texture"', 30).includes('string.quoted.double.rune'));
  const fixtures = path.resolve(__dirname, '../../../Tests/Assets');
  let count = 0;
  for (const file of fs.readdirSync(fixtures).filter(file => file.endsWith('.rune'))) {
    state = undefined;
    for (const line of fs.readFileSync(path.join(fixtures, file), 'utf8').split(/\r?\n/)) {
      const result = grammar.tokenizeLine(line, state); state = result.ruleStack;
      if (/\b(Vertex|Fragment|Geometry|Compute)\s*=\s*"""/.test(line)) {
        assert(result.tokens.some(token => token.scopes.includes('meta.stage.rune')), file + ' stage boundary');
        count++;
      }
    }
  }
  assert(count >= 6);
  const scroll = await registry.loadGrammar('source.scroll');
  function scrollScopes(line, offset) { return scroll.tokenizeLine(line).tokens.find(token => offset >= token.startIndex && offset < token.endIndex)?.scopes || []; }
  assert(scrollScopes('  Enabled: true', 12).includes('constant.language.boolean.yaml'));
  assert(scrollScopes('version: 1', 9).includes('constant.numeric.yaml'));
  assert(scrollScopes('shader: "Shaders/Test"', 12).includes('string.quoted.double.yaml'));
  assert(scrollScopes('# Scroll preset', 3).includes('comment.line.number-sign.yaml'));
  console.log('TEXTMATE_SCROLL_YAML_OK');
  console.log('TEXTMATE_RUNE_SLANG_BOUNDARIES_OK');
})().catch(error => { console.error(error); process.exitCode = 1; });
