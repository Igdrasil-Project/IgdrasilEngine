using IgdrasilEngine.Engine.IO;

namespace IgdrasilEngine.Editor.Tools;

public sealed class AssetImportResult
{
    public AssetImportResult(object? asset, string name, string type)
    {
        Asset = asset;
        Name = name;
        Type = type;
    }

    public object? Asset { get; }
    public string Name { get; }
    public string Type { get; }
    public ShaderCompilationMode ShaderCompilation { get; init; }
}
