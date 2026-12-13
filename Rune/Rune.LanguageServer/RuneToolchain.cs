using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>Per-user, pinned native tools. Installation is coordinated across IDE processes and committed atomically.</summary>
public sealed class RuneToolchain
{
    private static readonly HttpClient Network = CreateHttpClient();
    private readonly HttpClient _http;
    private readonly IReadOnlyList<RuneToolAsset> _assets;
    /// <summary>Uses the bundled manifest; injectable transport/catalogue allow offline archive tests.</summary>
    public RuneToolchain(HttpClient? http = null, IReadOnlyList<RuneToolAsset>? assets = null)
    {
        _http = http ?? Network;
        using var manifest = typeof(RuneToolchain).Assembly.GetManifestResourceStream("Rune.Toolchain.json")!;
        _assets = assets ?? JsonSerializer.Deserialize<RuneToolAsset[]>(manifest, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    }
    /// <summary>Cache shared by VS Code and Rider, without administrator privileges or PATH changes.</summary>
    public static string DefaultCachePath => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Igdrasil", "Rune", "toolchains")
        : Path.Combine(Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { } cache && Path.IsPathFullyQualified(cache) ? cache : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"), "igdrasil", "rune", "toolchains");
    /// <summary>The native architecture of the language server process.</summary>
    public static string RuntimeIdentifier => (OperatingSystem.IsWindows() ? "win-" : OperatingSystem.IsLinux() ? "linux-" : throw new PlatformNotSupportedException("Rune automatic tools support Windows and Linux.")) +
        (RuntimeInformation.ProcessArchitecture switch { Architecture.X64 => "x64", Architecture.Arm64 => "arm64", _ => throw new PlatformNotSupportedException("Rune automatic tools support x64 and arm64.") });

    /// <summary>Resolves overrides/PATH first, then downloads missing tools if permitted.</summary>
    public async Task<RuneToolPaths> PrepareAsync(RuneServerOptions options, IProgress<string>? progress, CancellationToken token)
    {
        if (!options.SlangDiagnostics && !options.SlangLanguageServices) return new(options.SlangCompilerPath, options.SlangLanguageServerPath, options.ClangFormatPath);
        var compiler = Find(options.SlangCompilerPath, "slangc");
        var server = options.SlangLanguageServices ? Find(options.SlangLanguageServerPath, "slangd", compiler) : options.SlangLanguageServerPath;
        var formatter = options.SlangLanguageServices ? Find(options.ClangFormatPath, "clang-format") : options.ClangFormatPath;
        if (compiler is null || options.SlangLanguageServices && server is null)
        {
            var root = await InstallAsync(Asset("slang"), options, progress, token);
            compiler ??= Path.Combine(root, Asset("slang").Executables[0]);
            if (options.SlangLanguageServices) server ??= Path.Combine(root, Asset("slang").Executables[1]);
        }
        if (options.SlangLanguageServices && formatter is null)
        {
            var asset = Asset("clang-format");
            formatter = Path.Combine(await InstallAsync(asset, options, progress, token), asset.Executables[0]);
        }
        return new(compiler!, server ?? options.SlangLanguageServerPath, formatter ?? options.ClangFormatPath);
    }

    /// <summary>Installs one verified archive. A completed cache works offline and concurrent callers share its lock.</summary>
    public async Task<string> InstallAsync(RuneToolAsset asset, RuneServerOptions options, IProgress<string>? progress, CancellationToken token)
    {
        var cache = Path.GetFullPath(string.IsNullOrWhiteSpace(options.ToolchainCachePath) ? DefaultCachePath : options.ToolchainCachePath);
        Directory.CreateDirectory(cache);
        var name = asset.Name + "-" + asset.Version + "-" + asset.RuntimeIdentifier + "-" + asset.Sha256[..12];
        var destination = OwnedPath(cache, name);
        await using var installationLock = await Lock(OwnedPath(cache, name + ".lock"), token);
        if (Complete(destination, asset)) return destination;
        if (!options.AutoDownloadTools) throw new FileNotFoundException("Rune tool cache is incomplete. Enable autoDownloadTools or provide native executable paths.");
        var staging = OwnedPath(cache, ".staging-" + Guid.NewGuid().ToString("N"));
        var archive = staging + ".zip";
        try
        {
            progress?.Report($"Downloading {asset.Name} {asset.Version} ({asset.RuntimeIdentifier})");
            if (!Uri.TryCreate(asset.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https") throw new InvalidDataException("Tool archives require HTTPS.");
            using (var response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token))
            {
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage?.RequestUri is { Scheme: not "https" }) throw new InvalidDataException("Tool download redirected outside HTTPS.");
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[65536]; long count = 0;
                while (await input.ReadAsync(buffer, token) is var length && length > 0)
                {
                    count += length;
                    if (count > 512L * 1024 * 1024) throw new InvalidDataException("Tool archive exceeds the download limit.");
                    hash.AppendData(buffer, 0, length);
                    await output.WriteAsync(buffer.AsMemory(0, length), token);
                }
                if (asset.Size > 0 && count != asset.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Tool archive SHA-256/size verification failed.");
            }
            progress?.Report($"Installing {asset.Name} {asset.Version}");
            Directory.CreateDirectory(staging);
            Extract(archive, staging, token);
            foreach (var executable in asset.Executables)
            {
                var path = OwnedPath(staging, executable);
                if (!File.Exists(path)) throw new InvalidDataException("Archive does not contain " + executable);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            await File.WriteAllTextAsync(Path.Combine(staging, ".complete.json"), JsonSerializer.Serialize(asset), token);
            token.ThrowIfCancellationRequested();
            if (Directory.Exists(destination))
            {
                var broken = OwnedPath(cache, ".incomplete-" + Guid.NewGuid().ToString("N"));
                Directory.Move(destination, broken);
                RemoveOwned(cache, broken);
            }
            Directory.Move(staging, destination);
            return destination;
        }
        finally { if (File.Exists(archive)) File.Delete(archive); RemoveOwned(cache, staging); }
    }

    private RuneToolAsset Asset(string name) => _assets.SingleOrDefault(asset => asset.Name == name && asset.RuntimeIdentifier == RuntimeIdentifier) ?? throw new PlatformNotSupportedException("No pinned " + name + " package for " + RuntimeIdentifier);
    private static bool Complete(string root, RuneToolAsset asset)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<RuneToolAsset>(File.ReadAllText(Path.Combine(root, ".complete.json")));
            return saved?.Sha256 == asset.Sha256 && asset.Executables.All(path => File.Exists(OwnedPath(root, path)));
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { return false; }
    }
    private static string? Find(string requested, string name, string? sibling = null)
    {
        var automatic = string.IsNullOrWhiteSpace(requested) || requested == name || requested == name + ".exe";
        var executable = automatic ? name + (OperatingSystem.IsWindows() ? ".exe" : "") : requested;
        if (automatic && sibling is not null && File.Exists(Path.Combine(Path.GetDirectoryName(sibling)!, executable))) return Path.Combine(Path.GetDirectoryName(sibling)!, executable);
        if (File.Exists(executable)) return Path.GetFullPath(executable);
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            foreach (var candidate in OperatingSystem.IsWindows() && !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? new[] { executable, executable + ".exe" } : new[] { executable })
                if (File.Exists(Path.Combine(directory, candidate))) return Path.GetFullPath(Path.Combine(directory, candidate));
        if (!automatic) throw new FileNotFoundException("Explicit Rune tool path was not found: " + requested);
        if (name == "slangc" && Environment.GetEnvironmentVariable("VULKAN_SDK") is { } sdk)
            foreach (var directory in new[] { "Bin", "bin" }) if (File.Exists(Path.Combine(sdk, directory, executable))) return Path.Combine(sdk, directory, executable);
        return null;
    }
    private static async Task<FileStream> Lock(string path, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { await Task.Delay(100, token); }
        }
    }
    private static void Extract(string archive, string root, CancellationToken token)
    {
        using var zip = ZipFile.OpenRead(archive);
        if (zip.Entries.Count > 20000) throw new InvalidDataException("Too many tool archive entries.");
        var links = new List<(string Path, string Target)>(); long total = 0;
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var path = OwnedPath(root, entry.FullName);
            total += entry.Length;
            if (total > 1024L * 1024 * 1024) throw new InvalidDataException("Tool archive exceeds the extraction limit.");
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if ((entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
            {
                using var reader = new StreamReader(entry.Open());
                var target = reader.ReadToEnd();
                if (Path.IsPathRooted(target) || target.Length > 1024) throw new InvalidDataException("Invalid tool symlink.");
                OwnedPath(root, Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, target))));
                links.Add((path, target));
            }
            else { using var input = entry.Open(); using var output = new FileStream(path, FileMode.CreateNew); input.CopyTo(output); }
        }
        foreach (var (path, target) in links)
        {
            if (OperatingSystem.IsWindows()) throw new InvalidDataException("Unexpected symlink in a Windows tool archive.");
            File.CreateSymbolicLink(path, target);
        }
    }
    private static string OwnedPath(string root, string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.Contains('\\')) throw new InvalidDataException("Invalid tool archive path.");
        var parent = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var path = Path.GetFullPath(Path.Combine(parent, relative));
        if (!path.StartsWith(parent, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new InvalidDataException("Tool path escapes its cache directory.");
        return path;
    }
    private static void RemoveOwned(string cache, string path)
    {
        var verified = OwnedPath(cache, Path.GetRelativePath(cache, path).Replace('\\', '/'));
        if (Directory.Exists(verified)) Directory.Delete(verified, true);
    }
    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("IgdrasilRune/0.8.0");
        return client;
    }
}

