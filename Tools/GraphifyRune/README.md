# Rune support for Graphify

Run this after building or updating a Graphify map and whenever shaders change.
Requires Git, .NET 8, this checkout's Rune.Core, and Graphify (tested with 0.9.133).

From the repository root in PowerShell, run

```powershell
$python = Get-Content graphify-out/.graphify_python
& $python Tools/GraphifyRune/graphify_rune.py
graphify def DepthWeight
graphify outline Rune/Tests/Assets/compute.rune
& $python -B Tools/GraphifyRune/test_graphify_rune.py
```

This postprocessor replaces its previous Rune nodes and edges in graph.json,
regenerates graph.html, updates the report header and writes rune.json diagnostics.
The base analysis and manifest remain separate. Stock Graphify does not invoke it automatically.
It scans tracked and unignored .rune, .runebase and .runemodule files.
Rune.Core supplies the language server outline, source locations and contract syntax.
Imports and inheritance resolve relative to their declaring file. Contract type references
require one matching declaration in reachable modules. Runtime-generated paths may stay unresolved.

Embedded Slang definition matching is lexical. It does not compile SPIR-V, resolve overloads
or infer a shader call graph. C# string references are inferred within each project.
Generated HTML groups shaders by directory to preserve the existing community labels.
When the previous HTML embeds vis-network, the adapter reuses it if its SHA-384
matches the new export. Otherwise the stock HTML may need internet access.

The Vulkan runtime uses `VulkanRuneShaderCompiler` to lower Rune stages through
`RuneSemanticToSlangLowerer` and compile Slang through `VulkanSlangShaderCompiler`.
The index records source definitions and does not claim that a particular backend ran.
