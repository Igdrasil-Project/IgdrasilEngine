using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;
using IgdrasilEngine.Engine.Bifrost.Forge.Interop;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>An acquired native frame. Use a using scope to cancel automatically if it is not presented.</summary>
public sealed class ForgeFrame : ForgeObject
{
    private FVector4 _clearColor = new ForgeView().ClearColor;
    private bool _hasExplicitWork;
    [ThreadStatic] private static bool _noRecordTimer;

    /// <summary>CPU time in native Record, excluding submission and presentation.
    /// Call on the render thread after Present and before the next frame. Older backends return zero.</summary>
    public static double LastRecordMilliseconds(out uint passCount)
    {
        if (!_noRecordTimer)
        {
            try { return ForgeNative.RecordMilliseconds(out passCount); }
            catch (EntryPointNotFoundException) { _noRecordTimer = true; }
        }
        passCount = 0;
        return 0;
    }
    private bool _windowColorStored;
    private bool _windowDepthStored;
    private ForgeRenderPassOptions? _windowPass;
    internal ForgeFrame(ulong handle, ForgeContext context, bool gpuProfilingEnabled = false) : base(handle, context)
    { IsGpuProfilingEnabled = gpuProfilingEnabled; }
    /// <summary>Whether this acquired frame records GPU timestamps.</summary>
    public bool IsGpuProfilingEnabled { get; }
    internal bool WasPresented { get; private set; }
    /// <summary>Maximum scene-light count; devices with a smaller storage-buffer limit reject oversized captures.</summary>
    public const int MaximumSceneLights = 65536;
    /// <summary>Copies one scene lighting snapshot for subsequent passes. Existing queued passes retain their previous capture.</summary>
    /// <param name="lights">64-byte RuneLightData entries in the same rendering world coordinates as model matrices.</param>
    /// <param name="ambientColor">Finite nonnegative linear RGB.</param>
    /// <param name="ambientIntensity">Finite nonnegative ambient multiplier.</param>
    /// <exception cref="ForgeException">An active pass, invalid light data or device storage limit prevents the update.</exception>
    public unsafe void SetLighting(ReadOnlySpan<ForgeLightData> lights, FVector3 ambientColor, float ambientIntensity)
    {
        CheckUsable();
        if (lights.Length > MaximumSceneLights) throw new ArgumentOutOfRangeException(nameof(lights));
        var ambient = new FVector4(ambientColor.X,ambientColor.Y,ambientColor.Z,ambientIntensity);
        fixed (ForgeLightData* data = lights)
            ForgeNative.Check(ForgeNative.SetSceneLighting(Handle,data,(uint)lights.Length,in ambient));
    }
    internal void BeginGpuSection(string label)
    { if (IsGpuProfilingEnabled) { CheckUsable(); ForgeNative.Check(ForgeNative.BeginGpuSection(Handle,label)); } }
    internal void EndGpuSection()
    { if (IsGpuProfilingEnabled) { CheckUsable(); ForgeNative.Check(ForgeNative.EndGpuSection(Handle)); } }
    /// <summary>Names the active graphics pass or most recent dispatch in GPU results; no-op when profiling is disabled.</summary>
    /// <param name="label">Nonempty UTF-8 pass label.</param>
    public void LabelGpuPass(string label)
    { CheckUsable(); ArgumentException.ThrowIfNullOrEmpty(label); if (IsGpuProfilingEnabled) ForgeNative.Check(ForgeNative.LabelGpuPass(Handle,label)); }
    /// <summary>Actual acquired swapchain image dimensions; never a requested logical window size.</summary>
    public (uint Width,uint Height) Size
    {
        get { CheckUsable(); ForgeNative.Check(ForgeNative.FrameSize(Handle,out var width,out var height)); return (width,height); }
    }
    /// <summary>Object ID captured by subsequent draws; zero denotes an unidentified draw. Material ID is assigned automatically.</summary>
    public uint ObjectId { get; private set; }
    /// <summary>Selects a stable entity or entity/mesh identity for subsequent draws.</summary>
    public void SetObjectIdentity(Guid entityGuid, int meshIndex = 0, ForgeObjectIdMode mode = ForgeObjectIdMode.Entity)
    { CheckUsable(); ObjectId = Context!.ObjectIds.GetOrCreate(entityGuid,meshIndex,mode); }
    /// <summary>Selects an existing ID from this context's registry, or zero to clear identity.</summary>
    public void SetObjectId(uint id)
    {
        CheckUsable();
        if (id != 0 && !Context!.ObjectIds.TryResolve(id,out _)) throw new ArgumentException("Unknown Object ID in this context.",nameof(id));
        ObjectId = id;
    }

    /// <summary>Begins an explicit pass; null targets the window. Passes cannot be nested.</summary>
    /// <param name="target">Offscreen target, or null for the acquired window image.</param>
    /// <param name="options">Load/store and clear settings, defaulting to Clear/Store.</param>
    public unsafe void BeginPass(ForgeRenderTarget? target = null, ForgeRenderPassOptions? options = null)
    {
        CheckUsable();
        if (target is not null) { target.CheckUsable(); CheckCompatible(target); }
        var native = ForgeNativePassOptions.From(options ?? new ForgeRenderPassOptions());
        var handle = target is null ? 0ul : unchecked((ulong)target.Handle.DangerousGetHandle().ToInt64());
        var colors = options?.ColorAttachments.Select(ForgeNativeColorAttachment.From).ToArray() ?? [];
        if (colors.Length == 0 && target is not null && target.Options.ColorNames.Count > 1)
        {
            var defaults = options ?? new ForgeRenderPassOptions();
            colors = target.Options.GetColorFormats().Select((_,index) => ForgeNativeColorAttachment.From(new ForgeColorAttachmentOptions
            { Load = defaults.ColorLoad, Store = defaults.ColorStore, ClearColor = index == 0 ? _clearColor : default })).ToArray();
        }
        if (colors.Length != 0 && colors.Length != (target?.Options.GetColorFormats().Length ?? 1)) throw new ArgumentException("ColorAttachments must specify every target color attachment.");
        int result;
        fixed (ForgeNativeColorAttachment* data = colors)
            result = colors.Length == 0 ? ForgeNative.BeginPass(Handle,handle,in native) : ForgeNative.BeginPassAttachments(Handle,handle,in native,data,(uint)colors.Length);
        GC.KeepAlive(target); ForgeNative.Check(result);
        _hasExplicitWork = true;
        _windowPass = target is null ? options ?? new ForgeRenderPassOptions() : null;
    }

    /// <summary>Ends the current explicit pass. End every pass before presenting.</summary>
    public void EndPass()
    {
        CheckUsable();
        ForgeNative.Check(ForgeNative.EndPass(Handle));
        if (_windowPass is not { } options) return;
        _windowColorStored = options.StoreColor(0) == ForgeAttachmentStoreOperation.Store;
        _windowDepthStored = options.DepthStore == ForgeAttachmentStoreOperation.Store;
        _windowPass = null;
    }

    /// <summary>Begins a window pass that loads stored color and depth, clearing attachments which have no contents yet.</summary>
    public void BeginWindowOverlayPass() => BeginPass(options: new ForgeRenderPassOptions
    {
        ColorLoad = _windowColorStored ? ForgeAttachmentLoadOperation.Load : ForgeAttachmentLoadOperation.Clear,
        DepthLoad = _windowDepthStored ? ForgeAttachmentLoadOperation.Load : ForgeAttachmentLoadOperation.Clear
    });

    private void RecordImplicitWindowDraw()
    {
        if (_hasExplicitWork) return;
        _windowColorStored = _windowDepthStored = true;
    }

    /// <summary>Queues compute outside an active graphics pass. Output becomes sampled color for later passes.</summary>
    /// <param name="program">Compute program from this context.</param>
    /// <param name="target">Single-sample target with Storage enabled.</param>
    /// <param name="groupsX">Positive group count X.</param>
    /// <param name="groupsY">Positive group count Y.</param>
    /// <param name="groupsZ">Positive group count Z.</param>
    /// <param name="colorIndex">Destination color attachment.</param>
    /// <param name="inputColor">Optional sampled color.</param>
    /// <param name="inputDepth">Optional sampled depth.</param>
    /// <param name="inputIds">Optional unsigned RG/RGBA texture read by RuneLoadIds.</param>
    /// <param name="work">Optional writable RuneWork buffer.</param>
    /// <param name="indirectOffset">Byte offset to three GPU group counts in work. Null uses direct counts.</param>
    public void Dispatch(ForgeComputeProgram program, ForgeRenderTarget target, uint groupsX, uint groupsY = 1, uint groupsZ = 1,
        uint colorIndex = 0, ForgeTexture? inputColor = null, ForgeTexture? inputDepth = null, ForgeTexture? inputIds = null) =>
        DispatchBound(program, target, groupsX, groupsY, groupsZ, colorIndex, inputColor, inputDepth, inputIds, null, null);

    public void Dispatch(ForgeComputeProgram program, ForgeRenderTarget target, ForgeComputeBuffer work,
        uint groupsX, uint groupsY = 1, uint groupsZ = 1, uint colorIndex = 0, ForgeTexture? inputColor = null,
        ForgeTexture? inputDepth = null, ForgeTexture? inputIds = null) =>
        DispatchBound(program, target, groupsX, groupsY, groupsZ, colorIndex, inputColor, inputDepth, inputIds, work, null);

    /// <summary>Read three group counts at the aligned byte offset in the bound RuneWork buffer.</summary>
    public void DispatchIndirect(ForgeComputeProgram program, ForgeRenderTarget target, ForgeComputeBuffer work,
        uint indirectOffset = 0, uint colorIndex = 0, ForgeTexture? inputColor = null, ForgeTexture? inputDepth = null,
        ForgeTexture? inputIds = null) =>
        DispatchBound(program, target, 1, 1, 1, colorIndex, inputColor, inputDepth, inputIds, work, indirectOffset);

    internal void DispatchBound(ForgeComputeProgram program, ForgeRenderTarget target, uint groupsX, uint groupsY, uint groupsZ,
        uint colorIndex, ForgeTexture? inputColor, ForgeTexture? inputDepth, ForgeTexture? inputIds,
        ForgeComputeBuffer? work, uint? indirectOffset)
    {
        CheckUsable(); ArgumentNullException.ThrowIfNull(program); ArgumentNullException.ThrowIfNull(target);
        CheckCompatible(program); CheckCompatible(target);
        if (groupsX == 0 || groupsY == 0 || groupsZ == 0) throw new ArgumentOutOfRangeException(nameof(groupsX));
        if (inputColor is not null) CheckCompatible(inputColor);
        if (inputDepth is not null) CheckCompatible(inputDepth);
        if (inputIds is not null)
        {
            CheckCompatible(inputIds);
            if (inputIds.ColorFormat is not (ForgeRenderTargetColorFormat.Rg32Uint or ForgeRenderTargetColorFormat.Rgba32Uint)) throw new ArgumentException("Input IDs require Rg32Uint/Rgba32Uint.");
        }
        if (program.RequiresIdTexture && inputIds is null) throw new InvalidOperationException("This compute pass requires inputIds.");
        var ids = inputIds is null ? 0ul : unchecked((ulong)inputIds.Handle.DangerousGetHandle().ToInt64());
        var color = inputColor is null ? 0ul : unchecked((ulong)inputColor.Handle.DangerousGetHandle().ToInt64());
        var depth = inputDepth is null ? 0ul : unchecked((ulong)inputDepth.Handle.DangerousGetHandle().ToInt64());
        program.FlushParameters();
        if (work != null) CheckCompatible(work);
        if (indirectOffset is uint offset && (work == null || offset % 4 != 0 || offset / 4 + 3 > work.WordCount))
            throw new ArgumentOutOfRangeException(nameof(indirectOffset));
        var status = work == null
            ? ForgeNative.DispatchWithIds(Handle,program.Handle,target.Handle,groupsX,groupsY,groupsZ,colorIndex,color,depth,ids)
            : ForgeNative.DispatchBuffer(Handle,program.Handle,target.Handle,groupsX,groupsY,groupsZ,colorIndex,color,depth,ids,
                work.Handle, (ulong?)indirectOffset ?? ulong.MaxValue);
        GC.KeepAlive(inputColor); GC.KeepAlive(inputDepth); GC.KeepAlive(inputIds); ForgeNative.Check(status); _hasExplicitWork = true;
    }

    /// <summary>Sets camera and clear settings for the active pass and subsequent passes, or the implicit window pass.</summary>
    public void SetView(ForgeView view)
    {
        CheckUsable(); ArgumentNullException.ThrowIfNull(view);
        var matrix = ForgeMatrixPacking.ToNative(view.View); var color = view.ClearColor;
        if (view.ShaderTime is { } time && (!float.IsFinite(time) || time < 0))
            throw new ArgumentOutOfRangeException(nameof(view), "Shader time must be finite and nonnegative.");
        ForgeNative.Check(ForgeNative.SetView(Handle, in matrix, view.VerticalFieldOfView, view.NearPlane, view.FarPlane, in color));
        if (view.ShaderTime is { } seconds) ForgeNative.Check(ForgeNative.SetShaderTime(Handle, seconds));
        _clearColor = color;
    }

    /// <summary>Queues a mesh with the identity model transform.</summary>
    public void Draw(ForgeMesh mesh, ForgeMaterial material) => Draw(mesh, material, FMatrix4x4.Identity);

    /// <summary>Queues a snapshot using an IgdrasilMath model matrix; native packing is handled internally.</summary>
    public void Draw(ForgeMesh mesh, ForgeMaterial material, FMatrix4x4 transform)
    {
        CheckUsable(); ArgumentNullException.ThrowIfNull(mesh); ArgumentNullException.ThrowIfNull(material);
        CheckCompatible(mesh); CheckCompatible(material);
        var native = ForgeMatrixPacking.ToNative(transform);
        material.PrepareDraw(this); ForgeNative.Check(ForgeNative.Draw(Handle, mesh.Handle, material.Handle, in native)); RecordImplicitWindowDraw();
    }

    /// <summary>Queues a snapshot with an atlas UV transform. Shaders may opt into the trailing Forge frame uniform.</summary>
    public void Draw(ForgeMesh mesh, ForgeMaterial material, FMatrix4x4 transform, ForgeUvTransform uvTransform)
    {
        CheckUsable(); ArgumentNullException.ThrowIfNull(mesh); ArgumentNullException.ThrowIfNull(material);
        CheckCompatible(mesh); CheckCompatible(material);
        var native = ForgeMatrixPacking.ToNative(transform);
        var uv = uvTransform.ToNative();
        material.PrepareDraw(this); ForgeNative.Check(ForgeNative.DrawWithUv(Handle, mesh.Handle, material.Handle, in native, in uv)); RecordImplicitWindowDraw();
    }
    /// <summary>Queues one indexed GPU-instanced draw. The material must have <see cref="ForgeMaterialOptions.Instanced"/> enabled.</summary>
    public void DrawInstanced(ForgeMesh mesh, ForgeMaterial material, ForgeInstanceBuffer instances)
    { CheckUsable(); ArgumentNullException.ThrowIfNull(mesh); ArgumentNullException.ThrowIfNull(material); ArgumentNullException.ThrowIfNull(instances); CheckCompatible(mesh); CheckCompatible(material); CheckCompatible(instances); material.PrepareDraw(this); ForgeNative.Check(ForgeNative.DrawInstanced(Handle, mesh.Handle, material.Handle, instances.Handle)); RecordImplicitWindowDraw(); }

    /// <summary>Draws persistent local instances under a shared camera-relative body transform.</summary>
    public void DrawInstanced(ForgeMesh mesh, ForgeMaterial material, ForgeInstanceBuffer instances, FMatrix4x4 transform)
    {
        CheckUsable(); ArgumentNullException.ThrowIfNull(mesh); ArgumentNullException.ThrowIfNull(material); ArgumentNullException.ThrowIfNull(instances);
        CheckCompatible(mesh); CheckCompatible(material); CheckCompatible(instances);
        var native = ForgeMatrixPacking.ToNative(transform);
        material.PrepareDraw(this); ForgeNative.Check(ForgeNative.DrawInstancedTransformed(Handle, mesh.Handle, material.Handle, instances.Handle, in native)); RecordImplicitWindowDraw();
    }

    /// <summary>Draws a nonempty prefix of a persistent instance buffer for density LOD.</summary>
    public void DrawInstanced(ForgeMesh mesh, ForgeMaterial material, ForgeInstanceBuffer instances, FMatrix4x4 transform, uint count)
    {
        CheckUsable(); ArgumentNullException.ThrowIfNull(mesh); ArgumentNullException.ThrowIfNull(material); ArgumentNullException.ThrowIfNull(instances);
        if (count == 0) throw new ArgumentOutOfRangeException(nameof(count));
        CheckCompatible(mesh); CheckCompatible(material); CheckCompatible(instances);
        var native = ForgeMatrixPacking.ToNative(transform);
        material.PrepareDraw(this); ForgeNative.Check(ForgeNative.DrawInstancedPrefix(Handle, mesh.Handle, material.Handle, instances.Handle, in native, count)); RecordImplicitWindowDraw();
    }

    /// <summary>Records, submits and presents the frame, then disposes its managed handle.</summary>
    public void Present()
    {
        CheckUsable();
        ForgeNative.Check(ForgeNative.Present(Handle));
        WasPresented = true;
        Dispose();
    }

    /// <summary>Discards the queued draws, returns the acquired image and disposes the frame.</summary>
    public void Cancel()
    {
        CheckUsable(); ForgeNative.Check(ForgeNative.Cancel(Handle)); Dispose();
    }
}
