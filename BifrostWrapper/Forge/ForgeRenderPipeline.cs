using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Owns materials/targets and queues an entire shader's pass schedule. Dispose on the creating rendering thread.</summary>
public sealed partial class ForgeRenderPipeline : IDisposable
{
    private readonly ForgeContext _context;
    private readonly Dictionary<string,ForgeMaterial> _materials = new(StringComparer.Ordinal);
    private readonly Dictionary<string,ForgeComputeProgram> _computePrograms = new(StringComparer.Ordinal);
    private HashSet<ForgeRenderTarget> _ownedTargets = [];
    private readonly Dictionary<string,uint> _volumeDepths = new(StringComparer.Ordinal);

    /// <summary>Configure a compute-only RGBA16F target before first execution. Use 3D image bindings in its writer and readers.</summary>
    public void SetVolumeDepth(string name, uint depth)
    {
        Check();
        if (_targets.Count != 0) throw new InvalidOperationException("Set volume depth before first execution.");
        if (depth < 2) throw new ArgumentOutOfRangeException(nameof(depth));
        if (!Plan.RenderTargets.Any(t => t.Name == name && !t.External) ||
            !Plan.Passes.Any(p => p.Execution?.Target == name && p.Execution.Draw == ShaderPassDrawMode.Compute) ||
            Plan.Passes.Any(p => p.Execution?.Target == name && p.Execution.Draw != ShaderPassDrawMode.Compute))
            throw new ArgumentException("Expected an internal target with compute-only writers.", nameof(name));
        _volumeDepths[name] = depth;
    }

    private Dictionary<string,ForgeRenderTarget> _targets = new(StringComparer.Ordinal);
    private Dictionary<(string,uint),ForgeTexture> _colors = [];
    private Dictionary<string,ForgeTexture> _depths = new(StringComparer.Ordinal);
    private ForgeMesh? _fullscreen;
    private ForgeTexture? _white;
    private uint _width, _height;
    private readonly Dictionary<string, (float X, float Y)> _targetScales = new(StringComparer.Ordinal);
    private bool _resolutionChanged;

    /// <summary>Changes the scale of an internal relative target for the next execution without rebuilding shaders.</summary>
    public void SetTargetScale(string name, float scaleX, float scaleY)
    {
        Check();
        if (_executing) throw new InvalidOperationException("Set target scales before execution.");
        var target = Plan.RenderTargets.SingleOrDefault(target => target.Name == name);
        if (target is null || target.External || target.Width != 0)
            throw new ArgumentException("Only internal, relative targets can be scaled.", nameof(name));
        target.GetOptions(1, 1, scaleX, scaleY);
        if (_targetScales.TryGetValue(name, out var old) && old == (scaleX, scaleY)) return;
        _targetScales[name] = (scaleX, scaleY);
        _resolutionChanged = true;
    }
    private long _appliedVersion;
    /// <summary>Shared defaults; changes apply to all passes at the next Execute.</summary>
    public ForgeParameters Parameters { get; }
    /// <summary>Returns a pass-specific parameter collection for overrides.</summary>
    public ForgeParameters GetParameters(string passName)
    { Check(); return _materials.TryGetValue(passName,out var material) ? material.Parameters : _computePrograms.TryGetValue(passName,out var program) ? program.Parameters : throw new KeyNotFoundException($"Unknown pass {passName}."); }
    /// <summary>Copies changed shared values to all passes. Call before setting pass overrides; Execute also calls this automatically.</summary>
    public void ApplyParameters()
    {
        Check();
        if (_executing) throw new InvalidOperationException("Cannot apply shared parameters during execution.");
        UploadInstances();
        if (_appliedVersion == Parameters.Version) return;
        foreach (var material in _materials.Values) material.Parameters.CopyFrom(Parameters);
        foreach (var program in _computePrograms.Values) program.Parameters.CopyFrom(Parameters);
        _appliedVersion = Parameters.Version;
    }
    private bool _executing, _disposed;
    /// <summary>Validated pass schedule and target declarations.</summary>
    public ForgeRenderPipelinePlan Plan { get; }

    internal ForgeRenderPipeline(ForgeContext context, IShaderDefinitionSource definition, ForgeMaterialCompiler compiler)
    {
        _context = context; context.CheckUsable();
        _instanceLayouts = definition.InstanceSchemas.ToDictionary(schema => schema.Module, schema => new ForgeRuneInstanceLayout(schema), StringComparer.Ordinal);
        _linkedImplementations = definition.LinkedImplementations.ToLookup(link => link.Name, StringComparer.Ordinal);
        Plan = new ForgeRenderPipelinePlan(definition);
        Parameters = new ForgeParameters(new ForgeParameterLayout(definition.Properties),() => { Check(); if (_executing) throw new InvalidOperationException("Set shared parameters before Execute; use pass parameters inside callbacks."); },texture => { texture.CheckUsable(); if (!ReferenceEquals(texture.Context,_context)) throw new ArgumentException("Texture belongs to another context."); },context.CheckThread);
        // Compile all stages before creating any GPU resources.
        var compiled = Plan.Passes.Where(pass => pass.Execution?.Draw != ShaderPassDrawMode.Compute).Select(pass => (Pass: pass, Material: compiler.Compile(definition,pass.Name))).ToArray();
        // The property schema and bindings belong to the definition, not to an individual pass.
        var computePasses = Plan.Passes.Where(pass => pass.Execution?.Draw == ShaderPassDrawMode.Compute).ToArray();
        if (computePasses.Length != 0) _ = Parameters.Layout.ToSlang(definition.Bindings);
        var compute = computePasses.Select(pass => (Pass: pass, Program: compiler.CompileComputeWithValidatedLayout(definition,pass.Name!))).ToArray();
        try
        {
            foreach (var item in compiled) _materials.Add(item.Pass.Name!,context.CreateMaterial(item.Material));
            var timing = Environment.GetEnvironmentVariable("SEP_FORGE_TIMINGS") == "1"
                ? System.Diagnostics.Stopwatch.StartNew() : null;
            foreach (var item in compute)
            {
                timing?.Restart();
                _computePrograms.Add(item.Pass.Name!,context.CreateComputeProgram(item.Program,Parameters.Layout));
                if (timing != null && timing.Elapsed.TotalMilliseconds >= 2)
                    Console.WriteLine($"[ForgeCompute] {item.Pass.Name} {timing.Elapsed.TotalMilliseconds:F3} ms");
            }
            _white = context.CreateTexture(1,1,[255,255,255,255],false);
            if (Plan.Passes.Any(pass => pass.Execution?.Draw == ShaderPassDrawMode.Fullscreen))
                _fullscreen = context.CreateMesh([
                    new ForgeVertex(new(-1,-1,0),new(0,0),new(0,0,1)),
                    new ForgeVertex(new(3,-1,0),new(2,0),new(0,0,1)),
                    new ForgeVertex(new(-1,3,0),new(0,2),new(0,0,1))], [0u,1u,2u]);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Queues all passes, binds inputs and draws fullscreen stages. The caller presents the frame afterwards.</summary>
    /// <param name="frame">An acquired frame from the same context, outside an explicit pass.</param>
    /// <param name="width">Positive viewport width used by relative targets.</param>
    /// <param name="height">Positive viewport height used by relative targets.</param>
    /// <param name="drawScene">Called for every Scene pass; only queue scene draws and material updates.</param>
    /// <param name="texture">Default color input for passes without InputColor; white when omitted.</param>
    /// <param name="view">Camera/clear color; default ForgeView when omitted.</param>
    /// <exception cref="InvalidOperationException">Execution is recursive or the required scene callback is absent.</exception>
    public void Execute(ForgeFrame frame, uint width, uint height, Action<ForgePassContext>? drawScene = null, ForgeTexture? texture = null, ForgeView? view = null)
        => ExecuteWithTargets(frame,width,height,null,drawScene,texture,view);

    /// <summary>Executes a standalone pipeline with explicit borrowed External On targets. The caller retains ownership.</summary>
    /// <param name="frame">Acquired frame.</param>
    /// <param name="width">Effective viewport width.</param>
    /// <param name="height">Effective viewport height.</param>
    /// <param name="targets">Imported bindings matching declarations exactly, or null when no imports exist.</param>
    /// <param name="drawScene">Object drawing callback.</param>
    /// <param name="texture">Optional default sampled color.</param>
    /// <param name="view">Camera.</param>
    public void ExecuteWithTargets(ForgeFrame frame, uint width, uint height, IReadOnlyDictionary<string,ForgeRenderTarget>? targets,
        Action<ForgePassContext>? drawScene = null, ForgeTexture? texture = null, ForgeView? view = null)
        => ExecuteSelectedWithTargets(frame,width,height,targets,null,drawScene,texture,view);

    /// <summary>Records selected passes in schedule order. The caller must preserve all resources
    /// that would have been produced by omitted passes, including after target recreation.</summary>
    public void ExecuteSelectedWithTargets(ForgeFrame frame, uint width, uint height, IReadOnlyDictionary<string,ForgeRenderTarget>? targets,
        Func<string,bool>? includePass, Action<ForgePassContext>? drawScene = null, ForgeTexture? texture = null, ForgeView? view = null)
    {
        Check(); ArgumentNullException.ThrowIfNull(frame); frame.CheckUsable();
        if (!ReferenceEquals(frame.Context,_context)) throw new ArgumentException("Frame belongs to a different Forge context.");
        if (_executing) throw new InvalidOperationException("Render pipeline execution cannot be recursive.");
        if (drawScene is null && Plan.Passes.Any(pass => (pass.Execution?.Draw ?? ShaderPassDrawMode.Scene) == ShaderPassDrawMode.Scene))
            throw new InvalidOperationException("A Scene pass requires a drawing callback.");
        if (texture is not null) { texture.CheckUsable(); if (!ReferenceEquals(texture.Context,_context)) throw new ArgumentException("Default texture belongs to a different context."); }
        if (Plan.Passes.Any(pass => pass.Execution?.After is { } after && after.Contains('/') && !Plan.Passes.Any(item => item.Name == after)))
            throw new InvalidOperationException("Cross-pipeline dependencies require ForgeRenderSchedule.");
        Prepare(width,height,targets);
        PrepareAttachmentFallbacks(frame);
        var started = false; var previousObjectId = frame.ObjectId; _executing = true;
        try
        {
            foreach (var pass in Plan.Passes)
            {
                if (includePass != null && !includePass(pass.Name!)) continue;
                started = true; ExecutePass(frame,pass,drawScene,texture,view);
            }
        }
        catch { if (started && !frame.IsDisposed) frame.Cancel(); throw; }
        finally { _executing = false; if (!frame.IsDisposed) frame.SetObjectId(previousObjectId); }
    }

    /// <summary>Returns a separately owned color/resolve texture for inspection or later manual passes.</summary>
    /// <param name="name">Declared target name, after the first Execute.</param>
    /// <param name="index">Color attachment index.</param>
    /// <returns>A caller-disposable texture; re-fetch after a viewport resize.</returns>
    public ForgeTexture GetColorTexture(string name, uint index = 0) { Check(); return _targets[name].GetColorTexture(index); }

    /// <summary>Retains an attachment by its target-local name or decimal output location. Re-fetch after resize.</summary>
    public ForgeTexture GetColorTexture(string target, string attachment) { Check(); return _targets[target].GetColorTexture(attachment); }

    /// <summary>Returns a separately owned depth/resolve texture.</summary>
    /// <param name="name">Declared target name, after the first Execute.</param>
    /// <returns>A caller-disposable texture; re-fetch after a viewport resize.</returns>
    public ForgeTexture GetDepthTexture(string name) { Check(); return _targets[name].GetDepthTexture(); }

    /// <summary>Waits for GPU work and reads one declared RGBA8 output after presenting.</summary>
    /// <param name="name">Declared target name.</param>
    /// <param name="index">Color attachment index.</param>
    /// <returns>Stored RGBA8 pixels.</returns>
    public byte[] ReadColorRgba8(string name, uint index = 0) { Check(); return _targets[name].ReadColorRgba8(index); }

    /// <summary>Synchronously reads a named RGBA8 attachment after presentation.</summary>
    public byte[] ReadColorRgba8(string target, string attachment) { Check(); return _targets[target].ReadColorRgba8(_targets[target].Options.GetColorIndex(attachment)); }

    /// <summary>Reads exact uint texels of a named integer attachment after presentation.</summary>
    public uint[] ReadColorUint32(string name, uint index = 0) { Check(); return _targets[name].ReadColorUint32(index); }

    /// <summary>Synchronously reads exact unsigned components of a named attachment.</summary>
    public uint[] ReadColorUint32(string target, string attachment) { Check(); return _targets[target].ReadColorUint32(_targets[target].Options.GetColorIndex(attachment)); }

    private void Resize(uint width, uint height, IReadOnlyDictionary<string,ForgeRenderTarget>? bindings)
    {
        if (width == 0 || height == 0) throw new ArgumentOutOfRangeException(nameof(width));
        var imports = Plan.RenderTargets.Where(target => target.External).ToArray();
        if ((bindings?.Count ?? 0) != imports.Length) throw new ArgumentException("External target bindings must match declarations exactly.");
        foreach (var declaration in imports)
        {
            if (bindings is null || !bindings.TryGetValue(declaration.Name,out var bound))
                throw new ArgumentException($"Missing external target '{declaration.Name}'.");
            bound.CheckUsable();
            if (!ReferenceEquals(bound.Context,_context)) throw new ArgumentException("External target belongs to another context.");
            var expected = declaration.GetOptions(width,height); var actual = bound.Options;
            if (expected.Width != actual.Width || expected.Height != actual.Height || expected.Samples != actual.Samples ||
                (expected.DepthFormat != ForgeRenderTargetDepthFormat.None && expected.DepthFormat != actual.DepthFormat) ||
                (expected.Storage && !actual.Storage) || !CompatibleColors(declaration,expected,actual))
                throw new ArgumentException($"External target '{declaration.Name}' has incompatible dimensions or attachments.");
        }
        if (!_resolutionChanged && _width == width && _height == height && imports.All(target => _targets.TryGetValue(target.Name,out var previous) && ReferenceEquals(previous,bindings![target.Name]))) return;
        var options = Plan.ResolveTargetOptions(width, height, _targetScales);
        var replacements = new Dictionary<string,ForgeRenderTarget>(StringComparer.Ordinal);
        var owned = new HashSet<ForgeRenderTarget>();
        var colors = new Dictionary<(string,uint),ForgeTexture>();
        var depths = new Dictionary<string,ForgeTexture>(StringComparer.Ordinal);
        try
        {
            foreach (var target in Plan.RenderTargets)
            {
                var resource = target.External ? bindings![target.Name] :
                    _volumeDepths.TryGetValue(target.Name, out var slices)
                        ? _context.CreateVolumeTarget(options[target.Name], slices)
                        : _context.CreateRenderTarget(options[target.Name]);
                replacements.Add(target.Name,resource); if (!target.External) owned.Add(resource);
            }
            foreach (var pass in Plan.Passes)
            {
                var execution = pass.Execution;
                if (execution?.InputColor is not null && !colors.ContainsKey((execution.InputColor,execution.InputColorIndex)))
                    colors.Add((execution.InputColor,execution.InputColorIndex),replacements[execution.InputColor].GetColorTexture(ImportedColorIndex(execution.InputColor,execution.InputColorIndex,replacements)));
                if (execution?.InputIds is not null && !colors.ContainsKey((execution.InputIds,execution.InputIdsIndex)))
                    colors.Add((execution.InputIds,execution.InputIdsIndex),replacements[execution.InputIds].GetColorTexture(ImportedColorIndex(execution.InputIds,execution.InputIdsIndex,replacements)));
                if (execution?.InputDepth is not null && !depths.ContainsKey(execution.InputDepth))
                    depths.Add(execution.InputDepth,replacements[execution.InputDepth].GetDepthTexture());
            }
        }
        catch
        {
            foreach (var texture in colors.Values) texture.Dispose(); foreach (var texture in depths.Values) texture.Dispose();
            foreach (var target in owned) target.Dispose(); throw;
        }
        ReleaseTargets(); _ownedTargets = owned; _targets = replacements; _colors = colors; _depths = depths; _width = width; _height = height; _resolutionChanged = false;
    }

    private bool CompatibleColors(ShaderRenderTargetDefinition declaration, ForgeRenderTargetOptions expected, ForgeRenderTargetOptions actual)
    {
        var formats = expected.GetColorFormats(); var bound = actual.GetColorFormats();
        if (Plan.Passes.Any(pass => pass.Execution?.Target == declaration.Name))
            return formats.SequenceEqual(bound) && (expected.ColorNames.Count == 0 || expected.ColorNames.SequenceEqual(actual.ColorNames));
        for (var index = 0; index < formats.Length; index++)
        {
            var name = expected.ColorNames.Count == 0 ? index.ToString(System.Globalization.CultureInfo.InvariantCulture) : expected.ColorNames[index];
            if (!ForgeAttachmentNames.TryResolve(actual.ColorNames,bound.Length,name,out var location)) throw new ArgumentException($"External target '{declaration.Name}' is missing required color attachment '{name}'. Configure the producer's ColorNames/ColorFormats.");
            if (formats[index] != bound[location]) throw new ArgumentException($"External attachment '{declaration.Name}/{name}' requires {formats[index]}, received {bound[location]}.");
        }
        return true;
    }

    private void Check() { _context.CheckUsable(); ObjectDisposedException.ThrowIf(_disposed,this); }
    private void ReleaseTargets()
    {
        foreach (var sampled in _attachmentViews.Values) sampled.Dispose(); _attachmentViews.Clear();
        foreach (var texture in _colors.Values) texture.Dispose(); _colors.Clear();
        foreach (var texture in _depths.Values) texture.Dispose(); _depths.Clear();
        foreach (var target in _ownedTargets) target.Dispose(); _ownedTargets.Clear(); _targets.Clear();
    }
    /// <summary>Releases owned handles; previously queued GPU frames retain their resource snapshots.</summary>
    public void Dispose()
    {
        if (_disposed) return; _context.CheckThread();
        if (_executing) throw new InvalidOperationException("Cannot dispose a pipeline during its execution.");
        foreach (var instance in _instances) instance.Invalidate();
        _instances.Clear();
        Parameters.Dispose(); ReleaseTargets(); foreach (var material in _materials.Values) material.Dispose(); _materials.Clear();
        foreach (var program in _computePrograms.Values) program.Dispose(); _computePrograms.Clear();
        _zero?.Dispose(); _zeroUintTexture?.Dispose(); _zeroUint?.Dispose();
        _fullscreen?.Dispose(); _white?.Dispose(); _disposed = true;
    }
}
