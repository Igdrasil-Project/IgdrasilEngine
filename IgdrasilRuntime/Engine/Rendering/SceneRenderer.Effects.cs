using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Rendering;

public sealed partial class SceneRenderer
{
    private SceneRenderTargets? _sceneTargets;
    private SceneCompositionPresenter? _presenter;
    private ForgeTexture? _optionalZero;
    private ForgeRenderTarget? _optionalZeroUint;
    private ForgeTexture? _optionalZeroUintView;
    private readonly List<SceneCompositionStep> _compositionSteps = [];
    /// <summary>Ordered resource routes recorded by the most recent Draw, including disabled effects and final presentation. Resource paths identify ownership.</summary>
    public IReadOnlyList<SceneCompositionStep> CompositionDiagnostics => _compositionSteps.AsReadOnly();
    private bool _disposed;
    /// <summary>Logical pipeline/pass recording notifications, including once-per-camera effects.</summary>
    public event Action<string>? PassExecuted;
    /// <summary>Actual scene dimensions for the last camera effect chain, or zero before one has rendered.</summary>
    public (uint Width,uint Height) SceneSize => _sceneTargets is null ? (0,0) : (_sceneTargets.Scene.Options.Width,_sceneTargets.Scene.Options.Height);

    private static void ValidateEffects(IReadOnlyList<ScenePostEffect> effects)
    {
        var pipelines = new HashSet<ForgeRenderPipeline>();
        foreach (var registration in effects.Where(effect => effect.Enabled))
        {
            var effect = registration.Pipeline;
            if (!pipelines.Add(effect)) throw new InvalidOperationException("Independent effect instances require independent pipelines for their parameters and local targets.");
            if (effect.Plan.Passes[^1].Execution is { } final && (final.ColorAttachments.Length == 0 ? final.ColorStore : final.ColorAttachments[0].Store) != ForgeAttachmentStoreOperation.Store)
                throw new InvalidOperationException("A camera effect must Store its final composition color.");
            if (effect.Plan.Passes.Any(pass => (pass.Execution?.Draw ?? ShaderPassDrawMode.Scene) == ShaderPassDrawMode.Scene || pass.Execution?.Scope == ShaderPassScope.Object) ||
                effect.Plan.Passes[^1].Execution is not { Draw: ShaderPassDrawMode.Fullscreen, Target: "Window" or "Output" })
                throw new InvalidOperationException("Camera effects require fullscreen/compute passes and a terminal fullscreen Output (External On) or legacy Window destination, with no Object scope.");
            var imports = effect.Plan.RenderTargets.Where(target => target.External).Select(target => target.Name).ToHashSet(StringComparer.Ordinal);
            if (effect.Plan.Passes[^1].Execution!.Target == "Output" && !imports.Contains("Output"))
                throw new InvalidOperationException("The effect Output must be declared External On.");
            if (effect.Plan.Passes.Any(pass => pass.Execution is { } execution &&
                ((execution.Target == "Window" && !ReferenceEquals(pass,effect.Plan.Passes[^1])) ||
                (imports.Contains(execution.Target) && execution.Target != "Output") || execution.InputColor == "Output" || execution.InputDepth == "Output" || execution.InputIds == "Output" ||
                execution.InputDepth == "Previous" || execution.TextureInputs.Any(input => input.Target == "Output"))))
                throw new InvalidOperationException("Scene, Previous and custom inputs are read-only; sample original depth from Scene. Output cannot be sampled and Window must be terminal.");
            if (registration.Targets.Keys.Any(name => name is "Scene" or "Previous" or "Output") ||
                !registration.Targets.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(imports.Where(name => name is not ("Scene" or "Previous" or "Output"))))
                throw new InvalidOperationException("Custom external effect bindings must exactly match non-reserved imports.");
            if (registration.TextureInputs.Values.Any(input => input.Target == "Output" || (input.Target is not ("Scene" or "Previous") && !imports.Contains(input.Target))))
                throw new InvalidOperationException("Effect texture properties must reference declared read-only imports.");
            if (effect.Plan.Passes.Any(pass => pass.Execution?.After is { } after && after.Contains('/') && !effect.Plan.Passes.Any(item => item.Name == after)))
                throw new InvalidOperationException("Camera effects are ordered by registration. Cross-invocation After belongs in ForgeRenderSchedule.");
        }
    }
    private void PrepareTargets(ForgeContext context, uint width, uint height, float scale, ForgeRenderTargetColorFormat colorFormat, IReadOnlyList<SceneColorAttachment> attachments, ForgeRenderTargetDepthFormat depthFormat)
    {
        if (!float.IsFinite(scale) || scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        if (colorFormat is not (ForgeRenderTargetColorFormat.Rgba8 or ForgeRenderTargetColorFormat.Rgba16Float or ForgeRenderTargetColorFormat.Rgba32Float))
            throw new ArgumentOutOfRangeException(nameof(colorFormat),"Camera effects require a linear RGBA8/16F/32F scene format.");
        var w = checked((uint)Math.Max(1,Math.Floor(width*(double)scale)));
        var h = checked((uint)Math.Max(1,Math.Floor(height*(double)scale)));
        if (_sceneTargets is not null && ReferenceEquals(_sceneTargets.Scene.Context,context) &&
            _sceneTargets.Scene.Options.Width == w && _sceneTargets.Scene.Options.Height == h && _sceneTargets.Scene.Options.ColorFormat == colorFormat && _sceneTargets.Scene.Options.DepthFormat == depthFormat &&
            _sceneTargets.Scene.Options.ColorFormats!.SequenceEqual(new[] { colorFormat }.Concat(attachments.Select(attachment => attachment.Format))) &&
            _sceneTargets.Scene.Options.ColorNames.SequenceEqual(new[] { "Color" }.Concat(attachments.Select(attachment => attachment.Name)))) return;
        var replacement = new SceneRenderTargets(context,w,h,colorFormat,attachments,depthFormat);
        var old = _sceneTargets; _sceneTargets = replacement; old?.Dispose();
    }
    private void ExecuteEffects(ForgeFrame frame, ScenePostEffect[] effects, ForgeView view, ForgeRenderTarget? output)
    {
        var targets = _sceneTargets!; var previous = targets.Scene;
        for (var index = 0; index < effects.Length; index++)
        {
            var registration = effects[index];
            var key = $"Effect{index:D4}";
            if (!registration.Enabled) { _compositionSteps.Add(new(key,"",[],"none",false)); continue; }
            var effect = registration.Pipeline;
            var destination = ReferenceEquals(previous,targets.First) ? targets.Second : targets.First;
            var bindings = effect.Plan.RenderTargets.Where(target => target.External).ToDictionary(target => target.Name,
                target => target.Name switch { "Scene" => targets.Scene, "Previous" => previous, "Output" => destination, _ => registration.Targets[target.Name] },StringComparer.Ordinal);
            foreach (var (property,input) in registration.TextureInputs)
            {
                var inputTarget = input.Target switch { "Scene" => targets.Scene, "Previous" => previous, _ => bindings[input.Target] };
                if (ReferenceEquals(inputTarget,destination)) throw new InvalidOperationException("An effect texture property cannot sample its destination.");
                var reference = input.ColorName ?? input.ColorIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var exists = ForgeAttachmentNames.TryResolve(inputTarget.Options.ColorNames,inputTarget.Options.ColorFormats?.Count ?? 1,reference,out var location);
                if (!exists && input.AvailabilityProperty is null) throw new InvalidOperationException($"Required scene attachment '{input.Target}/{reference}' for property '{property}' is missing.");
                if (input.AvailabilityProperty is not null) effect.Parameters.SetBool(input.AvailabilityProperty,exists);
                if (exists) { using var texture = inputTarget.GetColorTexture(location); effect.Parameters.SetTexture(property,texture); }
                else
                {
                    _optionalZero ??= frame.Context!.CreateTexture(1,1,[0,0,0,0],false);
                    if (effect.Parameters.Layout.Properties.Single(item => item.Name == property).Type == ShaderPropertyType.UIntTexture2D)
                    {
                        _optionalZeroUint ??= frame.Context!.CreateRenderTarget(new(1,1) { ColorFormat = ForgeRenderTargetColorFormat.Rgba32Uint, DepthFormat = ForgeRenderTargetDepthFormat.None });
                        _optionalZeroUintView ??= _optionalZeroUint.GetColorTexture();
                        frame.BeginPass(_optionalZeroUint); frame.EndPass(); effect.Parameters.SetTexture(property,_optionalZeroUintView);
                    }
                    else effect.Parameters.SetTexture(property,_optionalZero);
                }
            }
            registration.PrepareInputs?.Invoke(frame, targets.Scene, view);
            var schedule = new ForgeRenderSchedule();
            schedule.Submit(new(key,effect,[]) { Targets = bindings, WindowTarget = destination });
            string Resource(string name) => name switch
            {
                "Window" or "Output" => ReferenceEquals(destination,targets.First) ? "SceneRenderer/Ping0" : "SceneRenderer/Ping1",
                "Scene" => "SceneRenderer/OriginalScene",
                "Previous" => ReferenceEquals(previous,targets.Scene) ? "SceneRenderer/OriginalScene" : ReferenceEquals(previous,targets.First) ? "SceneRenderer/Ping0" : "SceneRenderer/Ping1",
                _ => bindings.ContainsKey(name) ? $"Caller/{key}/{name}" : $"Pipeline:{effect.SchedulingKey}/{name}"
            };
            schedule.PassExecuted += passKey =>
            {
                var pass = effect.Plan.Passes.Single(item => key+"/"+item.Name == passKey);
                var execution = pass.Execution!;
                var inputs = new List<string>();
                if (execution.InputColor is { } color) inputs.Add($"Color={Resource(color)}[{execution.InputColorIndex}]");
                if (execution.InputDepth is { } depth) inputs.Add($"Depth={Resource(depth)}");
                if (execution.InputIds is { } ids) inputs.Add($"Ids={Resource(ids)}[{execution.InputIdsIndex}]");
                foreach (var (property,input) in registration.TextureInputs) inputs.Add($"{property}={Resource(input.Target)}[{input.ColorIndex}]");
                _compositionSteps.Add(new(key,pass.Name!,inputs.AsReadOnly(),Resource(execution.Target)));
                PassExecuted?.Invoke(passKey);
            };
            schedule.Execute(frame,targets.Scene.Options.Width,targets.Scene.Options.Height,view);
            previous = destination;
        }
        if (_presenter is null || !ReferenceEquals(_presenter.Context,frame.Context))
        { _presenter?.Dispose(); _presenter = new(frame.Context!); }
        _presenter.Record(frame,previous,output,view);
        var source = ReferenceEquals(previous,targets.Scene) ? "SceneRenderer/OriginalScene" : ReferenceEquals(previous,targets.First) ? "SceneRenderer/Ping0" : "SceneRenderer/Ping1";
        _compositionSteps.Add(new("Presentation","Present",[source],output is null ? "Window" : "Caller/Output"));
        PassExecuted?.Invoke("Composition/Present");
    }
    /// <summary>Returns an independently retained scene color view after drawing a camera with effects. Caller disposes it.</summary>
    /// <summary>Retains one original named geometry attachment across all post effects. Re-fetch after resize.</summary>
    public ForgeTexture GetSceneColorTexture(string name) => (_sceneTargets ?? throw new InvalidOperationException("No camera attachments have rendered.")).Scene.GetColorTexture(name);
    public ForgeTexture GetSceneColorTexture() => (_sceneTargets ?? throw new InvalidOperationException("No post-processed camera has rendered.")).Scene.GetColorTexture();
    /// <summary>Returns an independently retained original scene depth view, preserved across the entire effect chain.</summary>
    public ForgeTexture GetSceneDepthTexture() => (_sceneTargets ?? throw new InvalidOperationException("No post-processed camera has rendered.")).Scene.GetDepthTexture();
    /// <summary>Releases renderer-owned scene images; registered effects and MeshRenderer resources remain caller-owned.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _optionalZeroUintView?.Dispose(); _optionalZeroUintView = null; _optionalZeroUint?.Dispose(); _optionalZeroUint = null;
        _optionalZero?.Dispose(); _optionalZero = null;
        _presenter?.Dispose(); _presenter = null;
        _sceneTargets?.Dispose(); _sceneTargets = null; _disposed = true;
    }
}
