using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Separates scene submission from pass execution using existing pipelines and native passes.</summary>
public sealed class ForgeRenderSchedule
{
    private readonly List<ForgeRenderSubmission> _submissions = [];
    private bool _executing;
    /// <summary>Optional direct-material geometry, recorded in the compatible first window geometry batch or its own clear/store pass.</summary>
    public Action<ForgeFrame>? Geometry { get; set; }
    /// <summary>Explicit destination for direct-material geometry; caller owns it.</summary>
    public ForgeRenderTarget? GeometryTarget { get; set; }
    /// <summary>Observed logical pass invocation after recording; useful for deterministic execution-count diagnostics.</summary>
    public event Action<string>? PassExecuted;
    /// <summary>Adds a pipeline and captured object callbacks; no rendering occurs until Execute.</summary>
    public void Submit(ForgeRenderSubmission submission)
    {
        ArgumentNullException.ThrowIfNull(submission);
        if (_executing) throw new InvalidOperationException("Cannot submit while recording this schedule.");
        if (_submissions.Any(item => item.Key == submission.Key || ReferenceEquals(item.Pipeline,submission.Pipeline)))
            throw new ArgumentException("Each invocation key and pipeline instance must be submitted only once.");
        _submissions.Add(submission with { Objects = submission.Objects.ToArray(),
            Targets = submission.Targets?.ToDictionary(item => item.Key,item => item.Value,StringComparer.Ordinal) });
    }
    /// <summary>Records a camera schedule. Compatible GeometryBatch passes share one attachment invocation; all declared operations are preserved.</summary>
    /// <param name="frame">Acquired frame outside an explicit pass.</param>
    /// <param name="width">Effective viewport width.</param>
    /// <param name="height">Effective viewport height.</param>
    /// <param name="view">Camera shared by these invocations.</param>
    public void Execute(ForgeFrame frame, uint width, uint height, ForgeView? view = null)
    {
        ArgumentNullException.ThrowIfNull(frame); frame.CheckUsable();
        if (_executing) throw new InvalidOperationException("Schedule execution cannot be recursive.");
        if (width == 0 || height == 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (GeometryTarget is not null) frame.CheckCompatible(GeometryTarget);
        var submissions = _submissions.ToDictionary(item => item.Key,StringComparer.Ordinal);
        foreach (var item in _submissions)
        {
            item.Pipeline.ValidateFrame(frame);
            if (item.Texture is not null) frame.CheckCompatible(item.Texture);
            if (item.WindowTarget is not null) frame.CheckCompatible(item.WindowTarget);
            if (item.Objects.Count == 0 && item.Pipeline.Plan.Passes.Any(pass => (pass.Execution?.Draw ?? ShaderPassDrawMode.Scene) == ShaderPassDrawMode.Scene))
                throw new InvalidOperationException($"Scene invocation '{item.Key}' requires objects.");
            item.Pipeline.Prepare(width,height,item.Targets);
            item.Pipeline.PrepareAttachmentFallbacks(frame);
        }
        var plan = new ForgeRenderSchedulePlan(_submissions.Select(item => KeyValuePair.Create(item.Key,item.Pipeline.Plan)),
            ForgeRenderResourceDependencies.Build(_submissions));
        var entered = new List<ForgeRenderPipeline>(); var previousId = frame.ObjectId; var started = false;
        _executing = true;
        try
        {
            foreach (var item in _submissions) { item.Pipeline.EnterExecution(); entered.Add(item.Pipeline); }
            var geometryPending = Geometry is not null;
            var hasWindowBatch = plan.Passes.Any(node => (node.Pass.Execution?.Target ?? "Window") == "Window" &&
                ReferenceEquals(submissions[node.Invocation].WindowTarget,GeometryTarget) &&
                (node.Pass.Execution?.Draw ?? ShaderPassDrawMode.Scene) == ShaderPassDrawMode.Scene &&
                (node.Pass.Execution?.Scope ?? ShaderPassScope.Automatic) is ShaderPassScope.Automatic or ShaderPassScope.GeometryBatch &&
                (node.Pass.Execution?.Order ?? 0) == 0 && (node.Pass.Execution?.ToPassOptions() ?? new ForgeRenderPassOptions()) == new ForgeRenderPassOptions());
            if (geometryPending && !hasWindowBatch)
            {
                started = true; frame.SetView(view ?? new ForgeView()); frame.BeginPass(GeometryTarget);
                frame.BeginGpuSection("Scene/Geometry"); Geometry!(frame); frame.EndGpuSection();
                frame.EndPass(); geometryPending = false;
            }
            for (var index = 0; index < plan.Passes.Count;)
            {
                var node = plan.Passes[index]; var submission = submissions[node.Invocation];
                var execution = node.Pass.Execution ?? new ShaderPassExecution();
                var batch = new List<ForgeScheduledPass> { node };
                bool IsGeometry(ForgeScheduledPass pass) => (pass.Pass.Execution?.Draw ?? ShaderPassDrawMode.Scene) == ShaderPassDrawMode.Scene &&
                    (pass.Pass.Execution?.Scope ?? ShaderPassScope.Automatic) is ShaderPassScope.Automatic or ShaderPassScope.GeometryBatch;
                var target = submission.Pipeline.ResolveTarget(execution.Target,submission.WindowTarget);
                if (IsGeometry(node))
                    while (index+batch.Count < plan.Passes.Count)
                    {
                        var next = plan.Passes[index+batch.Count]; var nextExecution = next.Pass.Execution ?? new ShaderPassExecution();
                        if (!IsGeometry(next) || !ReferenceEquals(target,submissions[next.Invocation].Pipeline.ResolveTarget(nextExecution.Target,submissions[next.Invocation].WindowTarget)) ||
                            execution.Order != nextExecution.Order || execution.ToPassOptions() != nextExecution.ToPassOptions() ||
                            batch.Any(previous => plan.DependsOn(next.Key,previous.Key))) break;
                        batch.Add(next);
                    }
                started = true;
                if (IsGeometry(node))
                {
                    frame.SetView(view ?? new ForgeView()); frame.BeginPass(target,execution.ToPassOptions());
                    if (geometryPending && ReferenceEquals(target,GeometryTarget) && execution.Order == 0 && execution.ToPassOptions() == new ForgeRenderPassOptions())
                    { frame.BeginGpuSection("Scene/Geometry"); Geometry!(frame); frame.EndGpuSection(); geometryPending = false; }
                    foreach (var item in batch) Record(item,false);
                    frame.EndPass();
                }
                else Record(node,true);
                index += batch.Count;
            }
        }
        catch { if (started && !frame.IsDisposed) frame.Cancel(); throw; }
        finally
        {
            _executing = false;
            foreach (var pipeline in entered) pipeline.LeaveExecution();
            if (!frame.IsDisposed) frame.SetObjectId(previousId);
        }

        void Record(ForgeScheduledPass node, bool managePass)
        {
            var submission = submissions[node.Invocation];
            void DrawAll(ForgePassContext pass) { foreach (var draw in submission.Objects) draw(pass); }
            if (node.Pass.Execution?.Scope == ShaderPassScope.Object)
                foreach (var draw in submission.Objects)
                {
                    submission.Pipeline.ExecutePass(frame,node.Pass,draw,submission.Texture,view,managePass,submission.WindowTarget,node.Key);
                    PassExecuted?.Invoke(node.Key);
                }
            else
            {
                submission.Pipeline.ExecutePass(frame,node.Pass,DrawAll,submission.Texture,view,managePass,submission.WindowTarget,node.Key);
                PassExecuted?.Invoke(node.Key);
            }
        }
    }
}
