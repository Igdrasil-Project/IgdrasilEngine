using IgdrasilEngine.Engine.Attributes;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering;

/// <summary>One opt-in scene geometry output after Color (location zero). Names are camera-local; channel contents are developer-defined.</summary>
public sealed record SceneColorAttachment
{
    /// <summary>Unique target-local identifier.</summary>
    [SerializableField] public string Name { get; init; } = "";
    /// <summary>Attachment format; None is invalid.</summary>
    [SerializableField] public ForgeRenderTargetColorFormat Format { get; init; } = ForgeRenderTargetColorFormat.Rgba8;
}
