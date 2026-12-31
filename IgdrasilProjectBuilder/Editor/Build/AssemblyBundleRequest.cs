namespace IgdrasilEngine.Editor.Build;

public sealed class AssemblyBundleRequest
{
    internal byte[]? ReleaseKey { get; init; }
    /// <summary>Steam application required to open this encrypted bundle, or null for a standalone build.</summary>
    public uint? SteamAppId { get; init; }
    /// <summary>Required shared Steam depot for the encrypted bundle.</summary>
    public uint? SteamDepotId { get; init; }
    public required string InputDirectory { get; init; }
    public required string OutputFilePath { get; init; }
    public bool Encrypt { get; init; } = true;
    public string? Secret { get; init; }
    public string[] ExcludedAssemblyNames { get; init; } = ["IgdrasilCore"];
}
