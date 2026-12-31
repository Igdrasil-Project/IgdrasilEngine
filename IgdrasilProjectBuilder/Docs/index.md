---
title: Project builder
---

# Building for Windows and Linux

## Optional Steam license check

Steam is disabled by default. Keep the existing encrypted bundle settings and replace both example IDs with your own. Choose a [required depot](https://partner.steamgames.com/doc/store/application/depots) shared by all supported platforms, languages and packages. Optional DLC and language packs are unsuitable.

```json
{
  "steamDrm": true,
  "steamAppId": 1234567,
  "steamDepotId": 1234568
}
```

Set `STEAMWORKS_SDK` to the absolute path of the unpacked [Valve SDK](https://partner.steamgames.com/downloads/list) containing `public` and `redistributable_bin`. When building from Windows with WSL, use the Windows path. Override the manifest with `--steam-drm true --steam-app-id 1234567 --steam-depot-id 1234568` or `--steam-drm false`. Disabled builds ignore both IDs and require no SDK. Rebuild the launcher and bundle together when upgrading from AppID-only builds or changing the mode or either ID.

Steam builds require the native launcher, assembly bundling, encryption and a bundle secret. Ship the copied `steam_api64.dll` or `libsteam_api.so` beside the launcher. Launch through Steam. Keep development-only `steam_appid.txt` out of the depot. The launcher checks the running AppID and [subscription](https://partner.steamgames.com/doc/api/ISteamApps#BIsSubscribed) before opening the bundle. It shuts down its Steam session before starting the game. The game initializes its own session if needed.

The launcher finds the required ID in [GetInstalledDepots](https://partner.steamgames.com/doc/api/ISteamApps#GetInstalledDepots) regardless of mount order. It makes no network request and does not require an online login. Steam must still initialize locally and report the subscription and required depot. Test Steam Offline Mode with the installed release before shipping.

The Steam bundle key uses HMAC-SHA256 with the existing composite key and a nine-byte message. Encode AppID and DepotID as little-endian 32-bit integers followed by the subscription byte (1). Both IDs are public. This local check does not provide server-side [ticket verification](https://partner.steamgames.com/doc/features/auth).

## Optional server authentication

Omit `serverAuthentication` or use `{"mode":"Disabled"}` to preserve the local build and launch path. The other modes require Steam DRM, a native launcher and encrypted assemblies. This configuration is embedded at build time. Rebuild the bootstrap, assembly bundle and all asset bundles together.

```json
{
  "steamDrm": true,
  "steamAppId": 1234567,
  "steamDepotId": 1234568,
  "serverAuthentication": {
    "mode": "OfflineActivation",
    "endpoint": "https://auth.example.com/v1/authorize",
    "release": "game-1.0",
    "publicKey": "<Base64 ECDSA SubjectPublicKeyInfo>"
  }
}
```

| Mode | Launch without a Steam connection or during service outage | Extra content encryption |
|---|---|---|
| Disabled | Existing local checks | None |
| VerifyWhenOnline | Allowed, including first launch | None |
| OnlineRequired | Denied | AES-256-GCM |
| OfflineActivation | Requires a valid cached grant for this account, device and release | AES-256-GCM |

Enabled modes obtain a new Steam Web API ticket whenever Steam is online. The bootstrap posts it over HTTPS before loading game code. Offline fallback covers Steam Offline Mode, ticket timeouts, connection or DNS failure, and HTTP 502, 503 or 504. Invalid signatures, TLS failures and explicit denials block launch. HTTP 401 or 403 also clears the offline activation. VerifyWhenOnline is intentionally optional when disconnected.

The two key-based modes require the same random 32-byte Base64 `IGDRASIL_CONTENT_SECRET` on the build host and server. The server derives a release key using the AppID, DepotID, mode and release name. The existing native layer protects the assembly bundle. Inside it, AES-GCM protects compressed assemblies and the asset key derived from both the release key and local bundle key. Packed binary asset bundles are decrypted on read. Loose files and DLC are outside this mechanism.

OfflineActivation uses Windows DPAPI for the current user or Linux Secret Service via `/usr/bin/secret-tool` with an unlocked keyring. It does not save the Steam ticket. Offline revocation takes effect on the next explicit denial or expiration. Local storage and the device identifier are not hardware attestation.

See the [server library and sample host](../../IgdrasilAuth.Server/README.md) for signing keys, Steam credentials and integration.

## Target selection

Add targets to `igdrasil.build.json` beside the game project:

```json
{
  "targets": ["win-x64", "linux-x64"],
  "wslDistribution": "Debian"
}
```

Or use `igdrasil.build.yaml`:

```yaml
targets: [win-x64, linux-x64]
wslDistribution: Debian
```

Run the usual build command from the engine repository:

```powershell
dotnet run --project ProjectBuildingShell -- build --project path/to/Game.csproj --output artifacts/game --secret YOUR_BUNDLE_SECRET
```

Encrypted games must start through the native launcher. The builder derives the
AES key and IV from `--secret` and embeds them in the launcher. Rebuild the
launcher when changing the secret or bundle filename. The managed bootstrap
receives compressed data and ignores legacy JSON encryption settings.
Anyone with the launcher can potentially recover the key. Use a dedicated build secret.

Windows uses CNG and a shared memory mapping. Linux uses OpenSSL and an inherited
memory-backed descriptor created by `memfd_create`. Install `libssl-dev` on Debian or WSL when compiling
encrypted launchers and provide the matching libcrypto runtime on target machines.
Linux requires `memfd_create` support. The compressed data may be paged to swap.
Use `--disable-encryption` for direct managed launches without the bootloader.

Each target is built sequentially, with separate `staging/<target>` and
`dist/<target>` directories. Only those target directories are cleaned. A failure
stops the build with a nonzero exit code; completed distributions remain available.
Empty, duplicate and unsupported targets are rejected before any output is cleaned.
Without `targets`, the existing single host build and directory layout are preserved.

Override the manifest targets with `--targets linux-x64` or
`--targets win-x64,linux-x64`. `build-run` builds all configured targets and then
launches the one matching the current host. `run --distribution` expects a specific
target directory, for example `artifacts/game/dist/linux-x64`.

## Portable distributions

Set `selfContained` in either build manifest to include a private .NET runtime:

```json
{
  "targets": ["win-x64", "linux-x64"],
  "selfContained": true
}
```

The CLI option `--self-contained true` enables this mode and
`--self-contained false` disables it. An explicit CLI value overrides the manifest.
The default is false. Without an explicit target, portable mode selects the host
runtime identifier while retaining the single-build directory layout.

The builder publishes a self-contained bootstrap application under `dist/<target>/runtime`.
The launcher starts this apphost directly, without searching PATH or requiring
an installed .NET runtime. Keep the whole distribution together when sharing it;
copying just the launcher is insufficient. `build-run` and `run --distribution`
also support portable builds without a native bootloader.

Managed and native game dependencies are still packaged as usual. Portable Linux
builds include app-local ICU. Windows bootstrap builds include app-local ICU in
both deployment modes, so .NET does not depend on Wine's system ICU forwarder.
Framework-dependent launchers copy these external ICU DLLs next to the extracted
bootstrap instead of embedding their large data payload in C++ source.
Portable Windows builds copy the app-local x64
Visual C++ redistributable DLLs from Visual Studio Build Tools. Use Release native
binaries for distribution; the redistributable DLLs do not replace Debug CRT DLLs.
Graphics drivers, glibc and other Linux system/desktop libraries remain operating
system prerequisites. Build on a Linux distribution compatible with your players'
systems; self-contained .NET does not remove the native ABI requirements.

With portable mode disabled, the original framework-dependent bootstrap and
installed-.NET launch behavior are preserved.

## Native toolchains

Windows builds require Windows x64 and Visual Studio C++ Build Tools, together with
the Vulkan and GLFW SDKs already used by Bifrost. Native Windows compilation from
Linux is not supported.

Linux builds require an x64 Linux toolchain: CMake, a C++17 compiler, Make, Vulkan
development headers and GLFW 3.3 or later. On Debian/Ubuntu:

```sh
sudo apt-get update
sudo apt-get install build-essential cmake libvulkan-dev libglfw3-dev
```

On Windows, native Linux compilation runs through WSL. Install these packages in
the selected distribution. `wslDistribution` is optional; omitting it uses the WSL
default distribution. Bifrost requires Vulkan headers **1.4.357 or later**; distro
packages may contain older headers. Install a recent Vulkan SDK on Linux, or set
`VULKAN_SDK` on Windows: the WSL builder reuses its platform-independent `Include`
directory and links the Linux Vulkan loader. Managed projects are published by the host .NET SDK using
the target runtime identifier. With `selfContained: false`, a .NET 8 runtime must
be installed on the machine where the distribution runs, together with its system
dependencies (including ICU; for Debian 13, `sudo apt-get install libicu76`).

The Windows distribution contains an `.exe`, `Bifrost.dll` and `glfw3.dll`. The
Linux distribution contains an ELF launcher, `libBifrost.so` and `libglfw.so.3`.
The Linux launcher adds the distribution directory to the native library search
path and forwards arguments to the embedded managed bootstrap. Install appropriate
Vulkan drivers and the GLFW system dependencies on the target Linux machine.
When copying a Linux build through a filesystem or archive that loses executable
permissions, restore them on the launcher and the portable apphost:

```sh
chmod +x ./GameLauncher ./runtime/Game.Bootstrap ./runtime/createdump
```

Substitute the configured launcher and bootstrap names. Framework-dependent builds
do not have `runtime/`. Prefer a `tar.gz` archive created on Linux when distributing
Linux builds, so POSIX executable permissions survive extraction. A launcher that
can start but cannot execute its apphost now reports the exact affected path and
a quoted `chmod` command; it cannot repair its own missing executable bit.

## Game-specific native dependencies

Self-contained .NET is not an OpenCL implementation. Enable the separate PoCL
option to provide a private CPU OpenCL platform alongside the game:

```json
{
  "targets": ["win-x64", "linux-x64"],
  "selfContained": true,
  "precompileShaders": true,
  "bundlePocl": true
}
```

CLI overrides: `--bundle-pocl true|false` and
`--pocl-distribution <complete-unpacked-runtime>`. `bundlePocl` defaults to false
and is independent of .NET self-contained publishing and shader precompilation.
An offline override can use `poclDistributionDirectory` with
`$(RuntimeIdentifier)`, relative to the game project.

The builder packages PoCL 7.2 under `tools/pocl`, including its kernel bitcode,
headers, native dependencies, and a private Khronos OpenCL ICD loader. Windows
uses the official PoCL binary release and app-local Visual C++ runtime. Linux
uses the checked-in conda-forge dependency lock, including LLVM 19, Clang and LLD;
the packages have fixed URLs and SHA-256 hashes. The pinned micromamba helper is
used only on the build machine. The game does not require conda or micromamba.
The cache lives under `artifacts/.tool-cache/pocl/7.2`.

Preparing Windows packages requires Visual C++ Build Tools, CMake (including the
Visual Studio bundled CMake), and 7-Zip. Linux preparation requires CMake and a C
compiler on Linux or in the configured WSL distribution. Downloads and preparation
happen during the first enabled build; complete caches are reusable offline.
PoCL increases distribution size substantially because it includes a compiler.

IgdrasilCompute discovers the packaged runtime from the launcher directory. The
private loader adds PoCL to the system OpenCL implementations, preserving GPU
driver discovery without installing an ICD or modifying the registry. The
Windows loader also discovers the adjacent `pocl.dll` directly, including under
Wine or when ICD environment variables are ignored for elevated processes.
The Windows loader uses the private name `IgdrasilOpenCL.dll` so Wine does not
replace it with its built-in OpenCL bridge. No Wine DLL override is required.
The default `ComputeContext()` tries GPU contexts on all platforms before trying CPU contexts.
Thus a working GPU retains priority, while an installation without a usable GPU
OpenCL platform can compile and run kernels on the packaged CPU implementation.
An explicitly selected physical device or GPU-only request retains its explicit
selection behavior.

Launch the game using its generated launcher: the Linux launcher sets the private
native library search path before .NET starts. When an archive loses POSIX
execution permissions, restore them on `tools/pocl/bin/*` as well as the launcher
and .NET apphost. Keep the complete `tools/pocl` directory when moving the game.
The package includes application libraries, while the base operating system and
graphics drivers must remain compatible with the native build environment.

## Slang compiler packaging

Forge builds automatically package Slang under `dist/<target>/tools/slang`.
The complete release layout is retained, including `bin`, `lib`, standard modules,
headers and release documentation/notices. Windows builds also package the Visual
C++ runtime for the compiler. `VulkanSlangShaderCompiler()` locates this packaged
copy automatically, including when the bootstrap lives under `runtime/`; a
developer-installed compiler or a player PATH entry is unnecessary. Explicit
compiler paths supplied by application code are still honored.

The default package is the pinned official [Slang v2026.23 release](https://github.com/shader-slang/slang/releases/tag/v2026.23).
The builder downloads Windows x64 or Linux x64/glibc 2.27, verifies the pinned
SHA-256, and caches the extracted package under
`artifacts/.tool-cache/slang/2026.23/<target>`. Linux .so aliases are materialized
as regular files, so Windows extraction does not require symlink privileges.
The compiler executable gets Linux execution permissions before deployment.
An unmodified valid cache can be reused without internet access.

For an offline or custom compiler release, provide an unpacked distribution root
containing `bin/slangc.exe` or `bin/slangc` and all its libraries/modules:

```json
{
  "bundleSlangCompiler": true,
  "slangDistributionDirectory": "toolchains/slang/$(RuntimeIdentifier)"
}
```

Paths are relative to the game project. CLI overrides are
`--bundle-slang-compiler true|false` and `--slang-distribution <directory>`.
Asset precompilation does not cover dynamically created materials, so Slang is also
included when `precompileShaders: true`. Set `bundleSlangCompiler: false` only when
the application never compiles shaders at runtime.
Non-Forge builds only package it when explicitly
enabled. After archiving on Windows, restore `+x` on
`tools/slang/bin/slangc` too if the archive lost POSIX permissions.

## Precompiled Vulkan shader assets

Enable compilation while packing assets in the game manifest:

```json
{
  "targets": ["win-x64", "linux-x64"],
  "selfContained": true,
  "precompileShaders": true
}
```

The CLI override is `--precompile-shaders true|false`. Asset packing must be
enabled. The builder uses the host Slang distribution from the same verified
cache (or `slangDistributionDirectory`), so cross-building Linux on Windows does
not execute a Linux compiler. All passes and stages of Rune `.shader` assets
are compiled to Vulkan SPIR-V. Inline stage bodies must use Rune/Slang syntax;
legacy OpenGL GLSL shader bodies are not converted automatically. Relative stage
file references are resolved from the shader definition. Includes and imports
search the stage file's directory and the definition's directory.

The asset bundle stores a `SpirVShaderDefinition` with the original pass names,
properties and bindings, plus bytecode instead of stage source text. Load it as
`SpirVShaderDefinition` or Bifrost's `IShaderDefinitionSource`, then pass it to
`VulkanShaderCompilerLibraryFactory.CreateForgeCompiler().Compile(...)` as usual.
The default Vulkan library consumes its compiled stages without starting Slang.
Forge's existing fixed resource-layout limitations still apply.

Only indexed shader assets are precompiled. Shaders generated by game code still
need an external compiler; retain it with `bundleSlangCompiler: true` if needed.
This option is independent of `selfContained` and of the legacy OpenGL
`CompileShaders` asset-pipeline option.

### Per-shader compilation

Put a YAML file alongside the shader, such as `planet.rune.yml` for `planet.rune`.

```yaml
ShaderCompilation: Startup
```

- `Default` follows `precompileShaders` at build time. Source assets are eligible for startup warmup.
- `Build` packs SPIR-V for this asset even when the project default is off.
- `Startup` packs source and lets `IgdrasilUniversalLoader.PrecompileShaders`
  replace the asset in memory with a compiled definition during loading.
- `OnDemand` packs source and skips startup warmup. The material compiles
  when a caller first asks for it.

Set `bundleSlangCompiler: true` for distributions that use `Startup` or
`OnDemand` and need to ship the compiler. Package referenced stage source using
the Rune shader definition. Source that relies on external Slang includes or
modules needs those dependencies to be available at runtime.

Forge stores self-contained, non-debug SPIR-V stages in a shared per-user cache
after a successful Slang compilation. If that location is unwritable, Forge
can use the application-local cache. Packaging, startup warmup and first use
can reuse the same artifact when the Slang installation, stage source and target
options match. A shader that resolves source includes or imports is compiled
each time so changes to those dependencies take effect.

## Prebuilt native libraries

Omit `bifrostNativeLibraryPath` to use automatic native output locations and build
missing libraries. A custom path supports `$(Configuration)`,
`$(RuntimeIdentifier)` and `$(NativeLibraryName)`:

```json
{
  "bifrostNativeLibraryPath": "native/$(RuntimeIdentifier)/$(Configuration)/$(NativeLibraryName)"
}
```

Paths are relative to the game project. Supply `glfw3.dll` beside `Bifrost.dll`, or
`libglfw.so.3` beside `libBifrost.so`. Existing Windows-only paths ending in `.dll`
continue to apply to Windows builds. Linux targets automatically use
`Bifrost/bin/linux-x64/<configuration>/libBifrost.so` instead and build missing
libraries with CMake (through WSL on Windows), without requiring a config change.

API callers can use `ProjectBuildPipeline.CreateBuildRequests` to inspect resolved
targets without touching output. `BuildAsync` returns `TargetResults` for a configured
target list; each child result includes its runtime identifier and artifact paths.

## Windows native build verification

Engine-owned Windows Bifrost builds are verified by a content stamp next to the DLL.
The stamp covers native sources, project/configuration, Vulkan/GLFW headers and
the DLL contents. A missing or changed stamp triggers a full native rebuild, even
when source timestamps were preserved by copying an older/newer checkout. Verified
unchanged builds are reused. Explicit prebuilt libraries outside the source tree
still work without a native compiler. The first source build after this update
can take longer because it rebuilds every object. No AppData cache is used.

This build-provenance fix was AI-assisted and is covered by BifrostBuildStampTests.

## Per-node parameters

Each entry in `nodeGraph` may contain a `parameters` object in JSON or YAML.
The builder gives each node an independent copy via `BuildNode.Parameters`.
Only the receiving node interprets its keys. Use the existing node dependencies.

```json
{
  "precompileShaders": true,
  "nodeGraph": [
    {
      "id": "pack-assets",
      "parameters": {
        "shaderDefines": {
          "Effects/Fog": {
            "all": { "QUALITY": 1 },
            "compute": { "QUALITY": 2 },
            "passes": { "Integrate": { "QUALITY": 3 } }
          },
          "Effects/Clouds": "Build/Clouds.json"
        }
      }
    }
  ]
}
```

Merge the example entry into the existing graph to keep the other build steps.
The keys are exact Rune shader names. A file path is relative to the project file
and the file contains one profile. Integer Slang macros are applied after linking
in this order — `all`, then `vertex`, `fragment` or `compute`, then the named pass.
Unknown passes and unused shader names fail precompilation. For runtime source
compilation, read the same profile with `RuneShaderDefines.Read` and call
`Apply` on the lowering result. The builder does not deploy profile files.
