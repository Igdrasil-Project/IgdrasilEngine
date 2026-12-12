# Igdrasil Rune

Rune `.rune` syntax highlighting with embedded Slang, structured diagnostics,
context completion, hover, document symbols, formatting, definition, references
and rename. Includes the standalone shared
Rune Language Server. A game, Vulkan device and global engine installation are
not required.

Requires **.NET 8 Runtime or SDK**. Missing slangc/slangd (2026.23) and
clang-format (21.1.7) are downloaded automatically on Windows/Linux into a shared
per-user cache, with pinned SHA-256 verification. Internet is needed on first
use; the completed cache works offline. No administrator access or Python needed.
Explicit executable paths override discovery. Set `rune.autoDownloadTools` to
false for a manually managed toolchain, and `rune.toolchainCachePath` to override
the cache. Defaults: LOCALAPPDATA/Igdrasil/Rune/toolchains on Windows and
XDG_CACHE_HOME/igdrasil/rune/toolchains (or ~/.cache/...) on Linux.

Slang completion includes compiler-resolved symbols/members, function signature
help and hover documentation; offline snippets cover Vulkan attributes, shader
semantics and common types. Rune remains responsive while tools are prepared.

Settings: `rune.serverPath`, `rune.dotnetPath`, `rune.slangCompilerPath`,
`rune.slangDiagnostics`, `rune.diagnosticDebounce` (milliseconds),
`rune.compilationTimeout` (milliseconds), `rune.logLevel`, `rune.trace.server`.
Empty serverPath uses the bundled server. Run **Rune: Restart Language Server**
after changing its executable or .NET host.

Use the `rune-fragment` snippet for a balanced triple-quoted block. Quote
autoclosing is intentionally disabled; comments, brackets and embedded Slang
editing remain available.

Embedded completion covers generated Rune variables/functions and material
properties. Navigation and rename cover Rune properties/aliases/targets/passes,
and compiler-resolved inline Slang locals, parameters and functions, respecting
shadowing and overloads. Formatting includes shader bodies. `rune.staticAnalysis`
enables unused-local/parameter hints; compiler errors use `rune.slangDiagnostics`.
Entry points, preprocessing-dependent renames and functions with separate
prototypes are protected; existing-name capture is rejected conservatively.
External/generated files and C# string callers are not rewritten. Disable
`rune.slangLanguageServices` to use only Rune envelope operations.
Source errors map back to original Rune
lines and UTF-16 columns.

Official Slang TextMate grammar attribution and licenses accompany this package
in THIRD-PARTY-NOTICES.md, SLANG-GRAMMAR-LICENSE.txt and APACHE-2.0.txt.
