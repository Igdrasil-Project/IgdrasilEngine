using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

public sealed partial class ForgeRenderPipeline
{
    private static long _nextSchedulingId;
    internal long SchedulingId { get; } = Interlocked.Increment(ref _nextSchedulingId);
    /// <summary>Stable instance key for deterministic scheduling, independent of entity submission order.</summary>
    public string SchedulingKey => SchedulingId.ToString("D20",System.Globalization.CultureInfo.InvariantCulture);
    internal void ValidateFrame(ForgeFrame frame)
    { Check(); if (!ReferenceEquals(frame.Context,_context)) throw new ArgumentException("Frame belongs to a different context."); }
    internal void Prepare(uint width, uint height, IReadOnlyDictionary<string,ForgeRenderTarget>? targets = null)
    { Check(); ApplyParameters(); Resize(width,height,targets); }
    internal ForgeRenderTarget? ResolveTarget(string name, ForgeRenderTarget? windowTarget = null) => name == "Window" ? windowTarget : _targets[name];
    internal void EnterExecution() { Check(); if (_executing) throw new InvalidOperationException("Pipeline is already executing."); _executing = true; }
    internal void LeaveExecution() => _executing = false;
    internal void ExecutePass(ForgeFrame frame, ShaderPassDefinition pass, Action<ForgePassContext>? drawScene,
        ForgeTexture? texture, ForgeView? view, bool managePass = true, ForgeRenderTarget? windowTarget = null, string? profileName = null)
    {
        frame.SetObjectId(0);
        var execution = pass.Execution ?? new ShaderPassExecution();
        frame.SetView(view ?? new ForgeView());
        if (execution.Draw == ShaderPassDrawMode.Compute)
        {
            var target = _targets[execution.Target];
            static uint Groups(uint size, uint threads) => checked((uint)(((ulong)size + threads - 1) / threads));
            BindAttachmentInputs(execution,_computePrograms[pass.Name!].Parameters);
            frame.Dispatch(_computePrograms[pass.Name!],target,
                execution.DispatchAuto ? Groups(target.Options.Width,execution.ThreadsX) : execution.GroupsX,
                execution.DispatchAuto ? Groups(target.Options.Height,execution.ThreadsY) : execution.GroupsY,
                execution.DispatchAuto ? 1u : execution.GroupsZ,execution.OutputColorIndex,
                execution.InputColor is null ? texture ?? _white! : _colors[(execution.InputColor,execution.InputColorIndex)],
                execution.InputDepth is null ? null : _depths[execution.InputDepth],
                execution.InputIds is null ? null : _colors[(execution.InputIds,execution.InputIdsIndex)]);
            frame.LabelGpuPass(profileName ?? pass.Name!);
            return;
        }
        var material = _materials[pass.Name!];
        BindAttachmentInputs(execution,material.Parameters);
        material.SetTexture(execution.InputColor is null ? texture ?? _white! : _colors[(execution.InputColor,execution.InputColorIndex)]);
        if (execution.InputDepth is not null) material.SetDepthTexture(_depths[execution.InputDepth]);
        if (execution.InputIds is not null) material.SetIdTexture(_colors[(execution.InputIds,execution.InputIdsIndex)]);
        if (managePass) frame.BeginPass(ResolveTarget(execution.Target,windowTarget),execution.ToPassOptions());
        frame.BeginGpuSection(profileName ?? pass.Name!);
        if (execution.Draw == ShaderPassDrawMode.Fullscreen) frame.Draw(_fullscreen!,material);
        else drawScene!(new ForgePassContext(pass.Name!,frame,material));
        frame.EndGpuSection();
        if (managePass) frame.EndPass();
    }
}
