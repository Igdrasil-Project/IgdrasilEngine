namespace IgdrasilEngine.Editor.Build;

internal sealed record SteamworksSdk(string IncludeDirectory, string RuntimeLibrary)
{
    internal static void ValidateBundle(uint? appId, uint? depotId, bool encrypted)
    {
        if (appId is null && depotId is null) return;
        if (!encrypted || appId is not > 0 || depotId is not > 0)
            throw new InvalidOperationException("Steam requires encryption and nonzero AppID and DepotID.");
    }

    internal static SteamworksSdk Resolve(uint appId, bool linux)
    {
        if (appId == 0) throw new ArgumentOutOfRangeException(nameof(appId), "Steam AppID must be nonzero.");
        var root = Environment.GetEnvironmentVariable("STEAMWORKS_SDK");
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
            throw new InvalidOperationException("Set STEAMWORKS_SDK to the absolute SDK directory containing public and redistributable_bin.");

        var include = Path.Combine(root, "public");
        var bin = Path.Combine(root, "redistributable_bin", linux ? "linux64" : "win64");
        var runtime = Path.Combine(bin, linux ? "libsteam_api.so" : "steam_api64.dll");
        Require(Path.Combine(include, "steam", "steam_api.h"));
        if (!linux) Require(Path.Combine(bin, "steam_api64.lib"));
        Require(runtime);
        return new SteamworksSdk(include, runtime);
    }

    private static void Require(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"Missing Steamworks SDK file: {path}", path);
    }
}
