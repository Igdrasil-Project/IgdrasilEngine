using System.Diagnostics;
using System.Text;
using IgdrasilEngine.Engine.Utils;
using Random = IgdrasilEngine.Engine.Utils.Random;

namespace IgdrasilEngine.Editor.Build;

public sealed class ProjectLauncherBuilder
{
    private const string EmbeddedPayloadHeaderFileName = "generated_bootstrap_payload.h";

    public async Task<string> BuildAsync(
        LauncherBuildRequest request,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (request.UseHostFxrBootloader)
            throw new NotSupportedException("The hostfxr/nethost native bootloader mode is not implemented yet.");

        Directory.CreateDirectory(request.OutputDirectory);

        var linux = BuildTarget.IsLinux(request.RuntimeIdentifier);
        SteamworksSdk.ValidateBundle(request.SteamAppId, request.SteamDepotId, !string.IsNullOrWhiteSpace(request.BundleSecret));
        if (request.SteamAppId is { } appId)
        {
            if (!HasEmbeddedBootstrapPayload(request))
                throw new InvalidOperationException("Steam requires an encrypted bundle and a complete bootstrap payload.");
            var sdk = SteamworksSdk.Resolve(appId, linux);
            File.Copy(sdk.RuntimeLibrary, Path.Combine(request.OutputDirectory, Path.GetFileName(sdk.RuntimeLibrary)), true);
        }

        if (linux) return await BuildLinuxAsync(request, progress, cancellationToken);

        var msbuildPath = FindMsBuildPath();
        if (msbuildPath is null)
            throw new InvalidOperationException("MSBuild for C++ was not found. Install Visual Studio C++ build tools or add MSBuild.exe to PATH.");

        var vcEnvironmentScriptPath = FindVcEnvironmentScriptPath(msbuildPath);
        if (vcEnvironmentScriptPath is null)
            throw new InvalidOperationException("VC++ environment initialization script was not found. Install Visual Studio C++ build tools so the native bootloader can initialize the toolchain.");

        var commandScriptPath = Path.Combine(request.OutputDirectory, "build-bootloader.cmd");
        var payloadHeaderPath = Path.Combine(request.ProjectDirectory, "src", EmbeddedPayloadHeaderFileName);
        await File.WriteAllTextAsync(
            commandScriptPath,
            BuildMsBuildScript(vcEnvironmentScriptPath, msbuildPath, request),
            Encoding.ASCII,
            cancellationToken);

        try
        {
            if (HasEmbeddedBootstrapPayload(request))
            {
                await File.WriteAllTextAsync(
                    payloadHeaderPath,
                    await BuildEmbeddedPayloadHeaderAsync(request, cancellationToken),
                    Encoding.ASCII,
                    cancellationToken);
            }
            else if (File.Exists(payloadHeaderPath))
            {
                File.Delete(payloadHeaderPath);
            }

            await ProcessRunner.RunAsync(
                "cmd.exe",
                [
                    "/d",
                    "/c",
                    commandScriptPath
                ],
                request.ProjectDirectory,
                progress,
                cancellationToken);
        }
        finally
        {
            if (File.Exists(commandScriptPath))
                File.Delete(commandScriptPath);

            if (File.Exists(payloadHeaderPath))
                File.Delete(payloadHeaderPath);
        }

        return RenameBootloaderArtifacts(request);
    }

    private static async Task<string> BuildLinuxAsync(LauncherBuildRequest request,
        IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (!HasEmbeddedBootstrapPayload(request))
            throw new InvalidOperationException("Linux bootloader requires a complete managed bootstrap payload.");
        var workDirectory = Directory.CreateTempSubdirectory("igdrasil-launcher-").FullName;
        try
        {
            return await CompileLinuxAsync(request, workDirectory, progress, cancellationToken);
        }
        finally
        {
            Directory.Delete(workDirectory, recursive: true);
        }
    }

    private static async Task<string> CompileLinuxAsync(LauncherBuildRequest request, string workDirectory,
        IProgress<string>? progress, CancellationToken cancellationToken)
    {
        File.Copy(Path.Combine(request.ProjectDirectory, "src", "bundle.h"), Path.Combine(workDirectory, "bundle.h"));
        if (request.BundleSecret is not null)
            File.Copy(Path.Combine(request.ProjectDirectory, "src", "composite_key.h"), Path.Combine(workDirectory, "composite_key.h"));
        var sourcePath = Path.Combine(workDirectory, "main_linux.cpp");
        File.Copy(Path.Combine(request.ProjectDirectory, "src", "main_linux.cpp"), sourcePath, overwrite: true);
        var header = await BuildEmbeddedPayloadHeaderAsync(request, cancellationToken);
        header = header.Replace("wchar_t", "char", StringComparison.Ordinal).Replace("L\"", "\"", StringComparison.Ordinal);
        await File.WriteAllTextAsync(Path.Combine(workDirectory, EmbeddedPayloadHeaderFileName), header,
            new UTF8Encoding(false), cancellationToken);
        var outputPath = Path.Combine(request.OutputDirectory, request.BootloaderName);
        var source = await LinuxNativeToolchain.PathAsync(sourcePath, request.WslDistribution, cancellationToken);
        var output = await LinuxNativeToolchain.PathAsync(outputPath, request.WslDistribution, cancellationToken);
        List<string> arguments = ["-std=c++17", "-O2", source, "-o", output];
        if (request.BundleSecret != null) arguments.Add("-lcrypto");
        if (request.SteamAppId is { } appId)
        {
            var sdk = SteamworksSdk.Resolve(appId, true);
            File.Copy(Path.Combine(request.ProjectDirectory, "src", "steam_bundle.h"), Path.Combine(workDirectory, "steam_bundle.h"));
            var include = await LinuxNativeToolchain.PathAsync(sdk.IncludeDirectory, request.WslDistribution, cancellationToken);
            var lib = await LinuxNativeToolchain.PathAsync(request.OutputDirectory, request.WslDistribution, cancellationToken);
            arguments.AddRange(["-I", include, "-L", lib, "-lsteam_api", "-Wl,-rpath,$ORIGIN"]);
        }
        await LinuxNativeToolchain.RunAsync("g++", arguments.ToArray(),
            request.ProjectDirectory, request.WslDistribution, progress, cancellationToken);
        if (!File.Exists(outputPath))
            throw new FileNotFoundException("Linux bootloader compilation produced no executable.", outputPath);
        // DrvFS mounts may not persist the executable bit, so set it in Linux explicitly.
        await LinuxNativeToolchain.RunAsync("chmod", ["+x", output], request.ProjectDirectory,
            request.WslDistribution, progress, cancellationToken);
        return outputPath;
    }

    private static string BuildMsBuildScript(string vcEnvironmentScriptPath, string msbuildPath, LauncherBuildRequest request)
    {
        var outDir = EnsureTrailingSlash(Path.GetFullPath(request.OutputDirectory));
        return string.Join(Environment.NewLine, new[]
        {
            "@echo off",
            BuildVcEnvironmentCall(vcEnvironmentScriptPath),
            "if errorlevel 1 exit /b %errorlevel%",
            string.Join(" ", new[]
            {
                QuoteForCmd(msbuildPath),
                QuoteForCmd(request.ProjectFilePath),
                "/restore",
                $"/p:Configuration={request.Configuration}",
                "/p:Platform=x64",
                request.SteamAppId.HasValue ? "/p:IgdrasilSteam=true" : "/p:IgdrasilSteam=false",
                $"/p:OutDir={FormatMsBuildPropertyValue(outDir)}",
                $"/p:TargetName={FormatMsBuildPropertyValue(request.BootloaderName)}"
            }),
            "exit /b %errorlevel%"
        });
    }

    private static string RenameBootloaderArtifacts(LauncherBuildRequest request)
    {
        const string sourceBootloaderName = "IgdrasilBootloader";
        var sourceExePath = Path.Combine(request.OutputDirectory, $"{sourceBootloaderName}.exe");
        var destinationExePath = Path.Combine(request.OutputDirectory, $"{request.BootloaderName}.exe");
        RenameIfExists(sourceExePath, destinationExePath);

        RenameIfExists(
            Path.Combine(request.OutputDirectory, $"{sourceBootloaderName}.pdb"),
            Path.Combine(request.OutputDirectory, $"{request.BootloaderName}.pdb"));

        return destinationExePath;
    }

    internal static string? FindMsBuildPath()
    {
        var candidates = new List<string>();
        var pathMsBuild = FindExecutableInPath("MSBuild.exe");
        if (pathMsBuild is not null)
            candidates.Add(pathMsBuild);

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var vswherePath = Path.Combine(programFilesX86, "Microsoft Visual Studio", "Installer", "vswhere.exe");

        if (File.Exists(vswherePath))
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = vswherePath,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            process.StartInfo.ArgumentList.Add("-latest");
            // Standalone Build Tools installations are excluded by vswhere unless all products are requested.
            process.StartInfo.ArgumentList.Add("-products");
            process.StartInfo.ArgumentList.Add("*");
            process.StartInfo.ArgumentList.Add("-requires");
            process.StartInfo.ArgumentList.Add("Microsoft.Component.MSBuild");
            process.StartInfo.ArgumentList.Add("-find");
            process.StartInfo.ArgumentList.Add(@"MSBuild\**\Bin\MSBuild.exe");

            process.Start();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();

            candidates.AddRange(output
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(path => path.Trim()));
        }

        candidates.AddRange(
        [
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "BuildTools", "MSBuild", "Current", "Bin", "MSBuild.exe"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Community", "MSBuild", "Current", "Bin", "MSBuild.exe"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Professional", "MSBuild", "Current", "Bin", "MSBuild.exe"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Enterprise", "MSBuild", "Current", "Bin", "MSBuild.exe"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "BuildTools", "MSBuild", "Current", "Bin", "MSBuild.exe"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Community", "MSBuild", "Current", "Bin", "MSBuild.exe"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Professional", "MSBuild", "Current", "Bin", "MSBuild.exe"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Enterprise", "MSBuild", "Current", "Bin", "MSBuild.exe")
        ]);
        return candidates.FirstOrDefault(File.Exists);
    }

    internal static string? FindVcEnvironmentScriptPath(string msbuildPath)
    {
        try
        {
            var msbuildDirectory = new DirectoryInfo(Path.GetDirectoryName(msbuildPath)!);
            // MSBuild may live in Bin or Bin/amd64. Locate VC scripts by walking ancestors instead of a fixed depth.
            for (var installationRoot = msbuildDirectory; installationRoot is not null; installationRoot = installationRoot.Parent)
            {
                var vcVarsCandidate = Path.Combine(installationRoot.FullName, "VC", "Auxiliary", "Build", "vcvars64.bat");
                if (File.Exists(vcVarsCandidate))
                    return vcVarsCandidate;

                var candidate = Path.Combine(installationRoot.FullName, "Common7", "Tools", "VsDevCmd.bat");
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        catch
        {
            // Fall through to known locations.
        }

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var candidates = new[]
        {
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "BuildTools", "VC", "Auxiliary", "Build", "vcvars64.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Community", "VC", "Auxiliary", "Build", "vcvars64.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Professional", "VC", "Auxiliary", "Build", "vcvars64.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Enterprise", "VC", "Auxiliary", "Build", "vcvars64.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "BuildTools", "VC", "Auxiliary", "Build", "vcvars64.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Community", "VC", "Auxiliary", "Build", "vcvars64.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Professional", "VC", "Auxiliary", "Build", "vcvars64.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Enterprise", "VC", "Auxiliary", "Build", "vcvars64.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "BuildTools", "Common7", "Tools", "VsDevCmd.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Community", "Common7", "Tools", "VsDevCmd.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Professional", "Common7", "Tools", "VsDevCmd.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2019", "Enterprise", "Common7", "Tools", "VsDevCmd.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "BuildTools", "Common7", "Tools", "VsDevCmd.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Community", "Common7", "Tools", "VsDevCmd.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Professional", "Common7", "Tools", "VsDevCmd.bat"),
            Path.Combine(programFilesX86, "Microsoft Visual Studio", "2022", "Enterprise", "Common7", "Tools", "VsDevCmd.bat")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindExecutableInPath(string fileName)
    {
        var pathValue = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
            return null;

        foreach (var segment in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(segment, fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // Ignore malformed PATH entries and continue probing.
            }
        }

        return null;
    }

    internal static string BuildVcEnvironmentCall(string vcEnvironmentScriptPath)
    {
        var fileName = Path.GetFileName(vcEnvironmentScriptPath);
        if (fileName.Equals("vcvars64.bat", StringComparison.OrdinalIgnoreCase))
            return $"call {QuoteForCmd(vcEnvironmentScriptPath)}";

        return $"call {QuoteForCmd(vcEnvironmentScriptPath)} -arch=x64";
    }

    internal static string FormatMsBuildPropertyValue(string value)
    {
        if (value.Contains(' '))
        {
            var escaped = value.EndsWith("\\", StringComparison.Ordinal)
                ? value + "\\"
                : value;
            return QuoteForCmd(escaped);
        }

        return value;
    }

    internal static string QuoteForCmd(string value) => $"\"{value}\"";

    private static void RenameIfExists(string sourcePath, string destinationPath)
    {
        if (!File.Exists(sourcePath))
            return;

        if (string.Equals(sourcePath, destinationPath, StringComparison.OrdinalIgnoreCase))
            return;

        if (File.Exists(destinationPath))
            File.Delete(destinationPath);

        File.Move(sourcePath, destinationPath);
    }

    internal static string EnsureTrailingSlash(string path)
    {
        if (path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar))
            return path;

        return path + Path.DirectorySeparatorChar;
    }

    private static bool HasEmbeddedBootstrapPayload(LauncherBuildRequest request) =>
        request.SelfContained || (File.Exists(request.BootstrapDllPath)
        && File.Exists(request.BootstrapDepsJsonPath)
        && File.Exists(request.BootstrapRuntimeConfigPath));

    private enum CompositeKeyNodeType
    {
        Xor,
        LShift,
        RShift,
        LMove,
        RMove,
        Concat
    }

    private sealed class CompositeKeyNode
    {
        public CompositeKeyNodeType Type;
        public CompositeKeyNode? Right;
        public CompositeKeyNode? Left;
        public byte[] Value;
        public int Shift;
        public int Id;

        public CompositeKeyNode(byte[] value, int id)
        {
            Value = value;
            Id = id;
        }
    }

    private static CompositeKeyNode BuildKeyTree(byte[] key, int depth = 4, int id = 1)
    {
        var node = new CompositeKeyNode(key, id);
        if (depth == 0) return node;

        // A single byte can only be XORed or rotated bitwise.
        var lastType = key.Length == 1 ? CompositeKeyNodeType.RShift : CompositeKeyNodeType.Concat;
        // A chain of rotations alone could cancel out and leave the original key in a leaf.
        node.Type = id == 1
            ? CompositeKeyNodeType.Xor
            : (CompositeKeyNodeType)Random.Shared.NextInt((int)lastType + 1);
        node.Shift = node.Type switch
        {
            CompositeKeyNodeType.LShift or CompositeKeyNodeType.RShift => Random.Shared.NextInt(1, 8),
            CompositeKeyNodeType.Xor => 0,
            _ => Random.Shared.NextInt(1, key.Length)
        };
        switch (node.Type)
        {
            case CompositeKeyNodeType.Xor:
            {
                var left = new byte[key.Length];
                var right = new byte[key.Length];
                for (var i = 0; i < key.Length; i++)
                {
                    right[i] = Random.Shared.NextByte();
                    left[i] = (byte)(key[i] ^ right[i]);
                }
                node.Right = BuildKeyTree(right, depth - 1, id * 2 + 1);
                node.Left = BuildKeyTree(left, depth - 1, id * 2);
                break;
            }
            case CompositeKeyNodeType.LMove:
            {
                var left = new byte[key.Length];
                for (var i = 0; i < key.Length; i++)
                    left[i] = key[(i - node.Shift + key.Length) % key.Length];
                node.Left = BuildKeyTree(left, depth - 1, id * 2);
                break;
            }
            case CompositeKeyNodeType.RMove:
            {
                var left = new byte[key.Length];
                for (var i = 0; i < key.Length; i++)
                    left[i] = key[(i + node.Shift) % key.Length];
                node.Left = BuildKeyTree(left, depth - 1, id * 2);
                break;
            }
            case CompositeKeyNodeType.LShift:
            {
                var left = new byte[key.Length];
                var cycle = node.Shift % 8;
                for (var i = 0; i < key.Length; i++)
                    left[i] = (byte)((key[i] >> cycle) | (key[i] << (8 - cycle)));
                node.Left = BuildKeyTree(left, depth - 1, id * 2);
                break;
            }
            case CompositeKeyNodeType.RShift:
            {
                var left = new byte[key.Length];
                var cycle = node.Shift % 8;
                for (var i = 0; i < key.Length; i++)
                    left[i] = (byte)((key[i] << cycle) | (key[i] >> (8 - cycle)));
                node.Left = BuildKeyTree(left, depth - 1, id * 2);
                break;
            }
            case CompositeKeyNodeType.Concat:
            {
                var left = new byte[node.Shift];
                var right = new byte[key.Length - left.Length];
                for (var i = 0; i < left.Length; i++) left[i] = key[i];
                for (var i = 0; i < right.Length; i++) right[i] = key[left.Length + i];
                node.Right = BuildKeyTree(right, depth - 1, id * 2 + 1);
                node.Left = BuildKeyTree(left, depth - 1, id * 2);
                break;
            }
            default:
                throw new ArgumentOutOfRangeException();
        }
        return node;
    }

    private static string ConstructKeyGenerationCode(CompositeKeyNode node)
    {
        switch (node.Left)
        {
            case null when node.Right is null:
                return $$"""
                         static const volatile unsigned char leaf{{node.Id}}[] = { {{FormatByteArray(node.Value)}} };
                         const auto k{{node.Id}} = ReadKeyLeaf(leaf{{node.Id}});
                         """;
            case null:
                throw new InvalidOperationException();
            default:
                switch (node.Type)
                {
                    case CompositeKeyNodeType.Concat:
                    case CompositeKeyNodeType.Xor:
                        return node.Right is null ? throw new InvalidOperationException() : $"""
                             {ConstructKeyGenerationCode(node.Left)}
                             {ConstructKeyGenerationCode(node.Right)}
                             const auto k{node.Id} = {node.Type}(k{node.Left.Id}, k{node.Right.Id});
                             """;

                    case CompositeKeyNodeType.LMove:
                    case CompositeKeyNodeType.RMove:
                    case CompositeKeyNodeType.LShift:
                    case CompositeKeyNodeType.RShift:
                        return $"""
                                {ConstructKeyGenerationCode(node.Left)}
                                const auto k{node.Id} = {node.Type}(k{node.Left.Id}, {node.Shift});
                                """;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
        }
    }

    private static string BuildCompositeKey(byte[] key, string funcName)
    {
        var root = BuildKeyTree(key);

        return $$"""
                inline KeyBytes<{{key.Length}}> {{funcName}}() noexcept
                {
                    {{ConstructKeyGenerationCode(root)}}
                    return k{{root.Id}};
                }
                """;
    }

    private static string HideCompositeKey(byte[] key)
    {
        const int count = 16;
        var keyIndex = Random.Shared.NextInt(count);
        var sb = new StringBuilder();
        var randomBytes = new byte[key.Length];
        var builders = new string[count];
        for (var i = 0; i < count; i++)
        {
            builders[i] = $"KeyBuilder{i}";
            if (i != keyIndex)
            {
                for (var j = 0; j < randomBytes.Length; j++)
                    randomBytes[j] = Random.Shared.NextByte();
            }
            sb.AppendLine(BuildCompositeKey(i == keyIndex ? key : randomBytes, builders[i]));
        }

        // Keep all builders referenced without running the unused trees.
        sb.AppendLine($$"""
            inline KeyBytes<{{key.Length}}> BuildBundleKey() noexcept
            {
                using Builder = KeyBytes<{{key.Length}}> (*)() noexcept;
                static const volatile Builder builders[] = { {{string.Join(", ", builders)}} };
                return builders[{{keyIndex}}]();
            }
            """);
        return sb.ToString();
    }

    private static string BundleHeader(LauncherBuildRequest request)
    {
        SteamworksSdk.ValidateBundle(request.SteamAppId, request.SteamDepotId, !string.IsNullOrWhiteSpace(request.BundleSecret));
        if (request.BundleSecret is not { } secret) return string.Empty;
        var path = Encoding.UTF8.GetBytes(request.BundleFileName);
        var key = EncryptionHelper.AesCreateKey(secret);

        return $$"""
            #define IGDRASIL_ENCRYPTED_BUNDLE 1
            {{(request.SteamAppId is { } id ? $"#define IGDRASIL_STEAM_APP_ID {id}u" : "")}}
            {{(request.SteamDepotId is { } depot ? $"#define IGDRASIL_STEAM_DEPOT_ID {depot}u" : "")}}
            #include "composite_key.h"

            namespace bootloader_payload
            {
                inline constexpr unsigned char bundlePath[] = { {{FormatByteArray(path)}}, 0 };
                {{HideCompositeKey(key)}}
                inline constexpr unsigned char bundleIV[] = { {{FormatByteArray(EncryptionHelper.AesCreateIV(secret))}} };
            }
            """;
    }

    internal static async Task<string> BuildEmbeddedPayloadHeaderAsync(
        LauncherBuildRequest request,
        CancellationToken cancellationToken)
    {
        if (request.SelfContained)
        {
            var executable = "runtime/" + request.EntryAssemblyName + (BuildTarget.IsLinux(request.RuntimeIdentifier) ? "" : ".exe");
            return $$"""
                #pragma once
                #define IGDRASIL_SELF_CONTAINED 1
                {{BundleHeader(request)}}
                namespace bootloader_payload
                {
                    inline constexpr wchar_t kBootstrapExecutablePath[] = L"{{EscapeWideLiteral(executable)}}";
                    inline constexpr wchar_t kLaunchBaseDirectoryEnv[] = L"IGDRASIL_LAUNCH_BASE_DIRECTORY";
                }
                """;
        }
        var dllBytes = await File.ReadAllBytesAsync(request.BootstrapDllPath!, cancellationToken);
        var depsBytes = await File.ReadAllBytesAsync(request.BootstrapDepsJsonPath!, cancellationToken);
        var runtimeConfigBytes = await File.ReadAllBytesAsync(request.BootstrapRuntimeConfigPath!, cancellationToken);
        var supportFiles = await LoadBootstrapSupportFilesAsync(request, cancellationToken);
        var externalFiles = request.BootstrapSupportFilePaths?
            .Where(path => File.Exists(path) && IsAppLocalIcuLibrary(path))
            .Select(path => $"L\"{EscapeWideLiteral(Path.GetFileName(path))}\"")
            .Distinct().ToArray() ?? [];

        return $$"""
                 #pragma once

                 #include <cstddef>
                 {{BundleHeader(request)}}

                 namespace bootloader_payload
                 {
                     inline constexpr wchar_t kBootstrapAssemblyName[] = L"{{EscapeWideLiteral(request.EntryAssemblyName)}}";
                     inline constexpr wchar_t kLaunchBaseDirectoryEnv[] = L"IGDRASIL_LAUNCH_BASE_DIRECTORY";

                     inline constexpr unsigned char kBootstrapDllBytes[] = { {{FormatByteArray(dllBytes)}} };
                     inline constexpr std::size_t kBootstrapDllSize = sizeof(kBootstrapDllBytes);

                     inline constexpr unsigned char kBootstrapDepsBytes[] = { {{FormatByteArray(depsBytes)}} };
                     inline constexpr std::size_t kBootstrapDepsSize = sizeof(kBootstrapDepsBytes);

                     inline constexpr unsigned char kBootstrapRuntimeConfigBytes[] = { {{FormatByteArray(runtimeConfigBytes)}} };
                     inline constexpr std::size_t kBootstrapRuntimeConfigSize = sizeof(kBootstrapRuntimeConfigBytes);

                     struct EmbeddedFile
                     {
                         const wchar_t* name;
                         const unsigned char* bytes;
                         std::size_t size;
                     };
                 {{FormatEmbeddedSupportArrays(supportFiles)}}

                     inline constexpr EmbeddedFile kSupportFiles[] =
                     {
                 {{FormatEmbeddedSupportTable(supportFiles)}}
                     };

                     inline constexpr std::size_t kSupportFileCount = sizeof(kSupportFiles) / sizeof(kSupportFiles[0]);
                     inline constexpr const wchar_t* kExternalSupportFileNames[] = { {{(externalFiles.Length == 0 ? "nullptr" : string.Join(", ", externalFiles))}} };
                 }
                 """;
    }

    private static async Task<IReadOnlyList<EmbeddedSupportFile>> LoadBootstrapSupportFilesAsync(
        LauncherBuildRequest request,
        CancellationToken cancellationToken)
    {
        if (request.BootstrapSupportFilePaths is null || request.BootstrapSupportFilePaths.Count == 0)
            return [];

        var files = new List<EmbeddedSupportFile>(request.BootstrapSupportFilePaths.Count);
        foreach (var path in request.BootstrapSupportFilePaths
                     .Where(File.Exists)
                     .Where(path => !IsAppLocalIcuLibrary(path))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
        {
            files.Add(new EmbeddedSupportFile(
                Path.GetFileName(path),
                await File.ReadAllBytesAsync(path, cancellationToken)));
        }

        return files;
    }

    private static string FormatByteArray(byte[] bytes) =>
        string.Join(", ", bytes.Select(value => $"0x{value:X2}"));

    private static bool IsAppLocalIcuLibrary(string path) =>
        Path.GetFileName(path).StartsWith("icu", StringComparison.OrdinalIgnoreCase)
        && path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    private static string EscapeWideLiteral(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static string FormatEmbeddedSupportArrays(IReadOnlyList<EmbeddedSupportFile> files)
    {
        if (files.Count == 0)
            return string.Empty;

        var builder = new StringBuilder();
        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index];
            builder.AppendLine();
            builder.Append("                     inline constexpr unsigned char kSupportFileBytes");
            builder.Append(index);
            builder.Append("[] = { ");
            builder.Append(FormatByteArray(file.Bytes));
            builder.AppendLine(" };");
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatEmbeddedSupportTable(IReadOnlyList<EmbeddedSupportFile> files)
    {
        if (files.Count == 0)
            return "                         { nullptr, nullptr, 0 }";

        var lines = files
            .Select((file, index) =>
                $"                         {{ L\"{EscapeWideLiteral(file.FileName)}\", kSupportFileBytes{index}, sizeof(kSupportFileBytes{index}) }}");
        return string.Join("," + Environment.NewLine, lines);
    }

    private sealed record EmbeddedSupportFile(string FileName, byte[] Bytes);
}
