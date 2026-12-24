using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering;

/// <summary>An ECS system that records overlays after scene and application draws, just before presentation.</summary>
public interface IForgeOverlaySystem
{
    /// <summary>Records overlays within the active window pass on the owner thread. The frame and pass belong to the game loop.</summary>
    void RenderOverlay(ForgeFrame frame, int width, int height);
}
