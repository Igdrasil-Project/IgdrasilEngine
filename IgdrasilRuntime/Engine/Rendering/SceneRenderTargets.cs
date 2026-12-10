using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering;

internal sealed class SceneRenderTargets : IDisposable
{
    internal ForgeRenderTarget Scene { get; }
    internal ForgeRenderTarget First { get; }
    internal ForgeRenderTarget Second { get; }
    internal SceneRenderTargets(ForgeContext context, uint width, uint height)
    {
        Scene = context.CreateRenderTarget(new(width,height));
        try
        {
            First = context.CreateRenderTarget(new(width,height));
            try { Second = context.CreateRenderTarget(new(width,height)); }
            catch { First.Dispose(); throw; }
        }
        catch { Scene.Dispose(); throw; }
    }
    public void Dispose() { Scene.Dispose(); First.Dispose(); Second.Dispose(); }
}
