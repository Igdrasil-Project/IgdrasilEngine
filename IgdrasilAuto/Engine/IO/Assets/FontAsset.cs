using IgdrasilEngine.Engine.Bifrost.Primitives;
using IgdrasilLogging.Engine.Logging;
using IgdrasilEngine.Engine.Attributes;
using SharpFont;

namespace IgdrasilEngine.Engine.IO.Assets;

public struct FontAsset
{
    [SerializableField] public LoadTarget Target { get; private set; }
    [SerializableField] public byte[] Data { get; private set; }
    [SerializableField] public float Size { get; private set; }

    /// <summary>Rasterizes the packed font using the source size and render mode selected during import.</summary>
    public Font CreateFont(string family, ILogger? logger = null) => new(logger, family, Data, Size, Target);

    public FontAsset(byte[] data, LoadTarget target, float size)
    {
        Data = data;
        Target = target;
        Size = size;
    }
}