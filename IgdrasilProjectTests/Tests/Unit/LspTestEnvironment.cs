using System.Runtime.InteropServices;
namespace IgdrasilProjectTests.Tests.Unit;

internal static class LspTestEnvironment
{
    internal static string Configuration => new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
    internal static string? Compiler()
    {
        try { return LspSlangTestLocator.PathToCompiler.Value; }
        catch (FileNotFoundException) when (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC"))) { return null; }
    }
}

internal static class LspSlangTestLocator
{
    internal static readonly Lazy<string> PathToCompiler = new(Find);

    private static string Find()
    {
        var explicitPath = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var path = Path.GetFullPath(explicitPath.Trim().Trim('"'));
            if (File.Exists(path)) return path;
            throw new FileNotFoundException("Invalid IGDRASIL_TEST_SLANGC: " + path);
        }

        var executable = OperatingSystem.IsWindows() ? "slangc.exe" : "slangc";
        var candidates = new List<string>();
        void Add(string? directory)
        {
            if (!string.IsNullOrWhiteSpace(directory))
                candidates.Add(Path.Combine(directory.Trim().Trim('"'), executable));
        }
        var xdg = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        var defaultCache = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Igdrasil", "Rune", "toolchains")
            : Path.Combine(!string.IsNullOrWhiteSpace(xdg) && Path.IsPathFullyQualified(xdg) ? xdg : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache"), "igdrasil", "rune", "toolchains");
        var rid = RuntimeInformation.RuntimeIdentifier;
        foreach (var cache in new[] { Environment.GetEnvironmentVariable("RUNE_TOOLCHAIN_CACHE"), defaultCache })
        {
            if (string.IsNullOrWhiteSpace(cache) || !Directory.Exists(cache)) continue;
            try
            {
                foreach (var root in Directory.EnumerateDirectories(cache, "slang-*").OrderByDescending(p => p, StringComparer.Ordinal))
                    if (Path.GetFileName(root).Contains("-" + rid + "-", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(root, ".complete.json")))
                        Add(Path.Combine(root, "bin"));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        var sdk = Environment.GetEnvironmentVariable("VULKAN_SDK");
        if (!string.IsNullOrWhiteSpace(sdk))
        {
            Add(Path.Combine(sdk, "Bin"));
            Add(Path.Combine(sdk, "bin"));
        }
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) Add(dir);
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            Add(Path.Combine(dir.FullName, "tools", "slang", "bin"));
            Add(Path.Combine(dir.FullName, "tools", "slang", rid, "bin"));
        }
        foreach (var candidate in candidates.Distinct())
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        throw new FileNotFoundException("slangc not found. Checked Rune caches, VULKAN_SDK, PATH and local tools/slang/bin. Set IGDRASIL_TEST_SLANGC explicitly. Candidates: " + string.Join(Environment.NewLine, candidates));
    }
}
