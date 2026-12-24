using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering;

internal sealed class SceneRenderTargets : IDisposable
{
    internal ForgeRenderTarget Scene { get; }
    internal ForgeRenderTarget First { get; }
    internal ForgeRenderTarget Second { get; }
    internal SceneRenderTargets(ForgeContext context, uint width, uint height, ForgeRenderTargetColorFormat colorFormat = ForgeRenderTargetColorFormat.Rgba8, IReadOnlyList<SceneColorAttachment>? attachments = null, ForgeRenderTargetDepthFormat depthFormat = ForgeRenderTargetDepthFormat.Depth32FloatStencil8)
    {
        Scene = context.CreateRenderTarget(new(width,height) { ColorFormat = colorFormat, DepthFormat = depthFormat,
            ColorFormats = new[] { colorFormat }.Concat((attachments ?? []).Select(attachment => attachment.Format)).ToArray(),
            ColorNames = new[] { "Color" }.Concat((attachments ?? []).Select(attachment => attachment.Name)).ToArray() });
        try
        {
            First = context.CreateRenderTarget(new(width,height) { ColorFormat = colorFormat });
            try { Second = context.CreateRenderTarget(new(width,height) { ColorFormat = colorFormat }); }
            catch { First.Dispose(); throw; }
        }
        catch { Scene.Dispose(); throw; }
    }
    public void Dispose() { Scene.Dispose(); First.Dispose(); Second.Dispose(); }
}
