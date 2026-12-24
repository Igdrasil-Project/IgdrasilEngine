# Embedded Slang grammar

slang.tmLanguage.json is an unmodified snapshot of the official shader-slang
VS Code extension grammar, downloaded 2026-12-11:

https://github.com/shader-slang/slang-vscode-extension/blob/main/syntaxes/slang.tmLanguage.json

SHA-256: 4D8B73C97D4A2BBCDB5418AF4C5C015FDD83A375913418E597E35748B4795A4A

Upstream license: Apache-2.0 WITH LLVM-exception. The upstream notice and LLVM
exceptions are in SLANG-GRAMMAR-LICENSE.txt; the complete Apache 2.0 license is
in APACHE-2.0.txt. Both accompany the Rune VSIX and Rider/TextMate distributions.

No Slang language server implementation or upstream extension runtime is copied.
Rune diagnostics and completion use the shared Igdrasil language toolchain.

## Automatically downloaded native tools (0.4.0)

The language server optionally downloads pinned upstream Slang 2026.23 release
archives and clang-format 21.1.7 native wheels. Native code is not embedded in
the IDE package. The complete archives, including their upstream license and
third-party notices, are retained in the user tool cache. No Python runtime is
used. URLs, sizes and SHA-256 digests are recorded in the language server's
embedded toolchain.json resource.

Slang: https://github.com/shader-slang/slang/releases/tag/v2026.23
clang-format: https://pypi.org/project/clang-format/21.1.7/

## Scroll YAML

The shared server redistributes YamlDotNet 17.1.0, Copyright (c) Antoine Aubry and contributors, under MIT. See YAMLDOTNET-LICENSE.txt. The engine already uses this exact dependency; Scroll uses the node model without arbitrary object deserialization.

