using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Render.UI.Rendering;

namespace IgdrasilEngine.Engine.Render.UI.Forge;

/// <summary>Renders the UI document on the same entity as a Forge overlay.</summary>
public sealed class ForgeUiRenderComponent : Component
{
    /// <summary>Explicitly bound renderer. Its owner is responsible for disposal on the Forge owner thread.</summary>
    public ForgeUiRenderer? Renderer { get; set; }

    /// <summary>Custom layout commands. Null uses the default document layout.</summary>
    public IReadOnlyList<IUiRenderCommand>? Commands { get; set; }

    /// <summary>Logical viewport width. Zero uses the window client width.</summary>
    public int LogicalWidth { get; set; }

    /// <summary>Logical viewport height. Zero uses the window client height.</summary>
    public int LogicalHeight { get; set; }

    /// <summary>Logical dimensions used by the most recently rendered UI layout.</summary>
    public (int Width, int Height) DrawnLogicalSize { get; internal set; }

    /// <summary>Smaller values draw first within the owning overlay system.</summary>
    public int Layer { get; set; }

    /// <summary>Whether to round the default layout to logical pixels.</summary>
    public bool PixelSnap { get; set; } = true;

    /// <summary>Whether to render this document.</summary>
    public bool IsVisible { get; set; } = true;
}
