using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering;

internal sealed class SceneCompositionPresenter : IDisposable
{
    private readonly ForgeMaterial _material;
    private readonly ForgeMesh _triangle;
    internal ForgeContext Context { get; }
    internal SceneCompositionPresenter(ForgeContext context)
    {
        Context = context;
        static byte[] Read(string suffix)
        {
            var assembly = typeof(SceneCompositionPresenter).Assembly;
            using var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames().Single(name => name.EndsWith(suffix,StringComparison.Ordinal)))!;
            using var buffer = new MemoryStream(); stream.CopyTo(buffer); return buffer.ToArray();
        }
        _material = context.CreateMaterial(new(new("spirv",Read("composition.vert.spv")),new("spirv",Read("composition.frag.spv")))
            { Options = new() { DepthTest = false, DepthWrite = false } });
        try
        {
            _triangle = context.CreateMesh([
                new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)),
                new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
                new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))],[0u,1u,2u]);
        }
        catch { _material.Dispose(); throw; }
    }
    internal void Record(ForgeFrame frame, ForgeRenderTarget source, ForgeRenderTarget? output, ForgeView view)
    {
        using var color = source.GetColorTexture(); _material.SetTexture(color);
        frame.SetView(view); frame.BeginPass(output); frame.LabelGpuPass("Composition/Present");
        frame.Draw(_triangle,_material); frame.EndPass();
    }
    public void Dispose() { _triangle.Dispose(); _material.Dispose(); }
}
