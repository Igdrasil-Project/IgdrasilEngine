using IgdrasilEngine.Engine.Bifrost.Scroll;

namespace IgdrasilEngine.Editor.Tools;

internal sealed class ScrollAssetImporter : IAssetImporter
{
    public bool CanImport(AssetImportContext context) => context.AssetType.Equals("scroll", StringComparison.OrdinalIgnoreCase);
    public AssetImportResult Import(AssetImportContext context) => new(new ScrollAsset(File.ReadAllText(context.SourcePath), context.SourcePath), context.CurrentName, "scroll");
}
