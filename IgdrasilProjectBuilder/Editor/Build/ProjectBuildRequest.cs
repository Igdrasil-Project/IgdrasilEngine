using IgdrasilEngine.Engine.Authentication;

namespace IgdrasilEngine.Editor.Build;

public sealed class ProjectBuildRequest
{
    /// <summary>Optional Steam-backed release authorization. Defaults to disabled.</summary>
    public ServerAuthenticationOptions? ServerAuthentication { get; init; }
    /// <summary>Overrides the manifest Steam license check. Disabled by default.</summary>
    public bool? SteamDrm { get; init; }
    /// <summary>Steam application to require when SteamDrm is enabled.</summary>
    public uint? SteamAppId { get; init; }
    /// <summary>Required shared Steam depot for the encrypted bundle.</summary>
    public uint? SteamDepotId { get; init; }
    internal uint? BundleSteamAppId => SteamDrm == true ? SteamAppId : null;
    internal uint? BundleSteamDepotId => SteamDrm == true ? SteamDepotId : null;

    internal byte[]? ReleaseKey()
    {
        if (ServerAuthentication is not { RequiresKey: true } auth) return null;
        var master = Convert.FromBase64String(Environment.GetEnvironmentVariable("IGDRASIL_CONTENT_SECRET")
            ?? throw new InvalidOperationException("Set IGDRASIL_CONTENT_SECRET on the build host and authorization server."));
        try { return ReleaseContent.DeriveKey(master, BundleSteamAppId!.Value, BundleSteamDepotId!.Value, auth.Release, auth.Mode); }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(master); }
    }

    internal byte[]? AssetKey() => ReleaseKey() is { } release
        ? System.Security.Cryptography.HMACSHA256.HashData(release,
            AssemblyBundleWriter.CreateBundleKey(BundleSecret!, BundleSteamAppId, BundleSteamDepotId))
        : null;

    public required string TargetProjectPath { get; init; }
    public required string ProjectRoot { get; init; }
    public required string StagingDirectory { get; init; }
    public required string DistributionDirectory { get; init; }
    public string? BuildManifestPath { get; init; }

    public string Configuration { get; init; } = "Release";
    /// <summary>Optional targets overriding the manifest. Each target gets its own output directory.</summary>
    public string[]? Targets { get; init; }
    /// <summary>Runtime identifier for a single build. Null preserves the host build behavior.</summary>
    public string? RuntimeIdentifier { get; init; }
    /// <summary>Optional WSL distribution for Linux native compilation from Windows.</summary>
    public string? WslDistribution { get; init; }
    /// <summary>Includes a private .NET runtime. Null uses the manifest value, which defaults to false.</summary>
    public bool? SelfContained { get; init; }
    /// <summary>Includes a private PoCL CPU runtime and its dependencies. Defaults to false.</summary>
    public bool? BundlePocl { get; init; }
    /// <summary>Optional unpacked PoCL runtime root. Supports $(RuntimeIdentifier).</summary>
    public string? PoclDistributionDirectory { get; init; }
    /// <summary>Packages Slang and its complete distribution. Null enables it for Forge builds without shader precompilation.</summary>
    public bool? BundleSlangCompiler { get; init; }
    /// <summary>Compiles shader assets for Vulkan during packing. Null uses the manifest, defaulting to false.</summary>
    public bool? PrecompileShaders { get; init; }
    /// <summary>Optional project-relative unpacked Slang distribution, with bin/ and lib/. Supports $(RuntimeIdentifier).</summary>
    public string? SlangDistributionDirectory { get; init; }
    public bool PackAssets { get; init; }
    public bool BundleAssemblies { get; init; } = true;
    public bool BuildBootloader { get; init; } = true;
    public bool UseHostFxrBootloader { get; init; }
    public bool EncryptAssemblyBundle { get; init; } = true;
    public bool ObfuscateManagedBootstrap { get; init; }
    public string AssemblyBundleName { get; init; } = "assemblies.pack";
    public string BootloaderName { get; init; } = "IgdrasilBootloader";
    public string BootstrapAssemblyName { get; init; } = "IgdrasilManagedBootstrap";
    public string GameName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public int? WindowWidth { get; init; }
    public int? WindowHeight { get; init; }
    public string RootAssetBundleName { get; init; } = "root.bin";
    public string? AssetDirectory { get; init; }
    public AssetPackingRuleManifest[] AssetPackingRules { get; init; } = [];
    public string? ManagedBootstrapObfuscatorCommand { get; init; }
    public string? BundleSecret { get; init; }
    public string? NativeBootloaderProjectDirectory { get; init; }
    /// <summary>Builds and packages the Forge runtime; set false only for an explicit legacy project.</summary>
    public bool UseForgeRuntime { get; init; } = true;
    /// <summary>Optional project-relative Bifrost library path. Supports $(Configuration), $(RuntimeIdentifier) and $(NativeLibraryName). Windows DLL paths are ignored for Linux targets, which use automatic native output locations. GLFW is copied from the same directory. Missing libraries are built with Visual C++ on Windows or CMake on Linux/WSL.</summary>
    public string? BifrostNativeLibraryPath { get; init; }
    public string[] ExcludedAssemblyNames { get; init; } = ["IgdrasilCore"];
}
