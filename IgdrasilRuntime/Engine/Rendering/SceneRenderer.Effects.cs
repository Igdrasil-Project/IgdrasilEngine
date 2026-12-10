using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Rendering;

public sealed partial class SceneRenderer
{
    private SceneRenderTargets? _sceneTargets;
    private bool _disposed;
    /// <summary>Logical pipeline/pass recording notifications, including once-per-camera effects.</summary>
    public event Action<string>? PassExecuted;
    /// <summary>Actual scene dimensions for the last camera effect chain, or zero before one has rendered.</summary>
    public (uint Width,uint Height) SceneSize => _sceneTargets is null ? (0,0) : (_sceneTargets.Scene.Options.Width,_sceneTargets.Scene.Options.Height);

    private static void ValidateEffects(IReadOnlyList<ForgeRenderPipeline> effects)
    {
        foreach (var effect in effects)
        {
            if (effect.Plan.Passes.Any(pass => (pass.Execution?.Draw ?? ShaderPassDrawMode.Scene) == ShaderPassDrawMode.Scene || pass.Execution?.Scope == ShaderPassScope.Object) ||
                effect.Plan.Passes[^1].Execution is not { Draw: ShaderPassDrawMode.Fullscreen, Target: "Window" })
                throw new InvalidOperationException("Camera effects require fullscreen/compute passes and a terminal fullscreen Window destination, with no Object scope.");
            if (effect.Plan.RenderTargets.Any(target => target.External && target.Name is not ("Scene" or "Previous")))
                throw new InvalidOperationException("Camera effects import Scene and/or Previous; use ForgeRenderSchedule for custom resource names.");
            if (effect.Plan.Passes.Any(pass => pass.Execution?.After is { } after && after.Contains('/') && !effect.Plan.Passes.Any(item => item.Name == after)))
                throw new InvalidOperationException("Camera effects are ordered by registration. Cross-invocation After belongs in ForgeRenderSchedule.");
        }
    }
    private void PrepareTargets(ForgeContext context, uint width, uint height, float scale)
    {
        if (!float.IsFinite(scale) || scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        var w = checked((uint)Math.Max(1,Math.Floor(width*(double)scale)));
        var h = checked((uint)Math.Max(1,Math.Floor(height*(double)scale)));
        if (_sceneTargets is not null && ReferenceEquals(_sceneTargets.Scene.Context,context) &&
            _sceneTargets.Scene.Options.Width == w && _sceneTargets.Scene.Options.Height == h) return;
        var replacement = new SceneRenderTargets(context,w,h);
        var old = _sceneTargets; _sceneTargets = replacement; old?.Dispose();
    }
    private void ExecuteEffects(ForgeFrame frame, ForgeRenderPipeline[] effects, ForgeView view, ForgeRenderTarget? output)
    {
        var targets = _sceneTargets!; var previous = targets.Scene;
        for (var index = 0; index < effects.Length; index++)
        {
            var effect = effects[index];
            var bindings = effect.Plan.RenderTargets.Where(target => target.External).ToDictionary(target => target.Name,
                target => target.Name == "Scene" ? targets.Scene : previous,StringComparer.Ordinal);
            var destination = index == effects.Length-1 ? output : (index % 2 == 0 ? targets.First : targets.Second);
            var schedule = new ForgeRenderSchedule();
            schedule.Submit(new($"Effect{index:D4}",effect,[]) { Targets = bindings, WindowTarget = destination });
            schedule.PassExecuted += key => PassExecuted?.Invoke(key);
            schedule.Execute(frame,targets.Scene.Options.Width,targets.Scene.Options.Height,view);
            if (destination is not null) previous = destination;
        }
    }
    /// <summary>Returns an independently retained scene color view after drawing a camera with effects. Caller disposes it.</summary>
    public ForgeTexture GetSceneColorTexture() => (_sceneTargets ?? throw new InvalidOperationException("No post-processed camera has rendered.")).Scene.GetColorTexture();
    /// <summary>Returns an independently retained original scene depth view, preserved across the entire effect chain.</summary>
    public ForgeTexture GetSceneDepthTexture() => (_sceneTargets ?? throw new InvalidOperationException("No post-processed camera has rendered.")).Scene.GetDepthTexture();
    /// <summary>Releases renderer-owned scene images; registered effects and MeshRenderer resources remain caller-owned.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _sceneTargets?.Dispose(); _sceneTargets = null; _disposed = true;
    }
}
