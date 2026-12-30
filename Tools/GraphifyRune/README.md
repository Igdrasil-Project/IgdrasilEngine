# Rune support for Graphify

Run this after building or updating a Graphify map and whenever shaders change.
Requires Git, .NET 8, this checkout's Rune.Core, slangd on PATH, and Graphify (tested with 0.9.133).

From the repository root in PowerShell, run

```powershell
$python = Get-Content graphify-out/.graphify_python
& $python Tools/GraphifyRune/graphify_rune.py
graphify def DepthWeight
graphify outline Rune/Tests/Assets/compute.rune
& $python -B -m unittest discover -s Tools/GraphifyRune -p "test_*.py"
```

This postprocessor replaces its previous Rune nodes and edges in graph.json,
regenerates graph.html, updates the report header and writes rune.json diagnostics.
The base analysis and manifest remain separate. Stock Graphify does not invoke it automatically.
It scans tracked and unignored .rune, .runebase and .runemodule files.
Rune.Core supplies the language server outline, source locations and contract syntax.
Imports and inheritance resolve relative to their declaring file. Contract type references
require one matching declaration in reachable modules. Runtime-generated paths may stay unresolved.

Embedded stages and standalone .slang files use the Rune language server client.
The scanner finds candidate sites. Only a matching slangd definition at a known
UTF-16 position creates a compiler-backed edge. Each occurrence keeps its source
line, shader_variant and evidence. Interface method links from signature matching
and C# asset references are inferred. Built-ins, generated preambles, external
includes and unindexed symbols may be absent from the projection. Counts cover
attempted queries only. No SPIR-V is generated.

## Profiles and cache

Use --slangd PATH to choose a compiler or --syntax-only to explicitly skip resolution.
Pass --defines profile.json repeatedly for multiple variants. The normal refresh and
post-commit hook read GRAPHIFY_RUNE_DEFINES (OS path separator), falling back
to graphify-out/shaderDefines.json, then the default variant without overrides.
A profile can be a RuneShaderDefines object or a shaderDefines mapping keyed by
shader name with inline profiles or paths relative to that JSON file.

```json
{"shaderDefines":{"MixedComputePipeline":{"all":{"QUALITY":1},"compute":{"QUALITY":2},"passes":{"Generate":{"QUALITY":3}}}}}
```

All, stage and exact pass name override in that order. Imported modules inherit
the requesting stage's defines. The cache in graphify-out/cache/slangd stores
compiler positions keyed by the projected source (including imports and flags),
query positions, compiler identity and bridge sources. A hit is rebound to the
current graph IDs. Removing that cache triggers fresh compiler requests.

Generated HTML groups shaders by directory to preserve the existing community labels.
When the previous HTML embeds vis-network, the adapter reuses it if its SHA-384
matches the new export. Otherwise the stock HTML may need internet access.

The Vulkan runtime uses `VulkanRuneShaderCompiler` to lower Rune stages through
`RuneSemanticToSlangLowerer` and compile Slang through `VulkanSlangShaderCompiler`.
The index records source definitions and does not claim that a particular backend ran.
