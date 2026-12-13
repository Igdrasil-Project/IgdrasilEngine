using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Bifrost.Scroll;

/// <summary>Existing asset-bundle serializable Scroll source; no external YAML file is required after packaging.</summary>
[Serializable]
public sealed class ScrollAsset
{
    [SerializableField] private string _source = "";
    [SerializableField] private string _sourcePath = "";
    private ScrollAsset() { }
    /// <summary>Creates a configuration definition, validating its local syntax without resolving assets.</summary>
    public ScrollAsset(string source, string sourcePath)
    { _source = source; _sourcePath = sourcePath; _ = Parse(); }
    /// <summary>Authored YAML retained for diagnostics and local-override serialization.</summary>
    public string Source => _source;
    /// <summary>Original source path, independent of canonical project identity.</summary>
    public string SourcePath => _sourcePath;
    /// <summary>Parses with current version dispatch and no rendering initialization.</summary>
    public ScrollDocument Parse() => ScrollSerializer.Parse(_source, _sourcePath);
}
