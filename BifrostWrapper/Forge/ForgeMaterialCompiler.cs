using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Compiles graphics and compute passes for Forge's fixed resource layouts.</summary>
/// <param name="library">Compiler registry providing the source language implementations.</param>
/// <param name="target">Backend artifact target compatible with the Forge context.</param>
public sealed class ForgeMaterialCompiler(IShaderCompilerLibrary library, ShaderCompilationTarget target)
{
    private readonly IShaderCompilerLibrary _library = library ?? throw new ArgumentNullException(nameof(library));
    private readonly ShaderCompilationTarget _target = target ?? throw new ArgumentNullException(nameof(target));

    /// <summary>Compiles the selected pass without creating GPU resources. Warnings are delivered with stage context.</summary>
    /// <param name="definition">Shader description with explicitly declared Forge resource bindings.</param>
    /// <param name="passName">Exact pass name, required when the description contains multiple passes.</param>
    /// <param name="warning">Optional compiler diagnostic receiver.</param>
    /// <returns>Compiled stages ready for material creation.</returns>
    /// <exception cref="ArgumentException">The pass selection or stage combination is invalid.</exception>
    /// <exception cref="NotSupportedException">The definition requires a custom layout or unsupported entry point.</exception>
    /// <exception cref="ShaderCompilationException">A stage could not be compiled.</exception>
    public ForgeMaterialDescription Compile(IShaderDefinitionSource definition, string? passName = null, Action<string>? warning = null)
    {
        EnsureConcrete(definition);
        _ = new ForgeParameterLayout(definition.Properties).ToSlang(definition.Bindings);
        var passes = definition.Passes.Where(p => passName is null || p.Name == passName).ToArray();
        if (passes.Length != 1)
            throw new ArgumentException($"Shader '{definition.Name}' must select exactly one pass; found {passes.Length}. Specify an exact pass name.", nameof(passName));
        var pass = passes[0];
        if (pass.Stages.Count != 2 || pass.Stages.Count(s => s.Type == ShaderType.VertexShader) != 1 ||
            pass.Stages.Count(s => s.Type == ShaderType.FragmentShader) != 1)
            throw new ArgumentException("Forge requires exactly one vertex stage and one fragment stage.", nameof(definition));
        if (pass.Stages.Any(s => s.EntryPoint != "main"))
            throw new NotSupportedException("The current Forge bridge requires entry point 'main'.");

        var description = ForgeMaterialDescription.FromArtifacts(CompileStage(definition,pass,ShaderType.VertexShader,warning), CompileStage(definition,pass,ShaderType.FragmentShader,warning));
        if (pass.RenderState is not null) description = description with { Options = ForgeMaterialOptions.FromRenderState(pass.RenderState) };
        if (pass.Execution?.InputDepth is not null) description = description with { Options = (description.Options ?? new ForgeMaterialOptions()) with { UsesDepthTexture = true } };
        return description with { Properties = definition.Properties.ToArray(), RequiresIdTexture = pass.Execution?.InputIds is not null };
    }

    /// <summary>Compiles exactly one compute pass, preserving the target's storage format and Rune bindings.</summary>
    /// <param name="definition">Editable or precompiled shader definition.</param>
    /// <param name="passName">Exact compute pass name.</param>
    /// <param name="warning">Optional diagnostic receiver.</param>
    /// <returns>Compute code and required output format.</returns>
    public ForgeComputeDescription CompileCompute(IShaderDefinitionSource definition, string passName, Action<string>? warning = null)
    {
        EnsureConcrete(definition);
        _ = new ForgeParameterLayout(definition.Properties).ToSlang(definition.Bindings);
        var matches = definition.Passes.Where(item => item.Name == passName).ToArray();
        if (matches.Length != 1) throw new ArgumentException($"Expected one compute pass named '{passName}', found {matches.Length}.",nameof(passName));
        var pass = matches[0];
        if (pass.Stages.Count != 1 || pass.Stages[0].Type != ShaderType.ComputeShader || pass.Stages[0].EntryPoint != "main")
            throw new ArgumentException("A compute pass requires exactly one Compute stage with entry point main.");
        var execution = pass.Execution ?? throw new ArgumentException("Compute passes require a target declaration.");
        if (execution.Draw != ShaderPassDrawMode.Compute) throw new ArgumentException("Compute passes require Draw Compute.");
        var targets = definition.RenderTargets.Where(item => item.Name == execution.Target).ToArray();
        if (targets.Length != 1) throw new ArgumentException($"Unknown or ambiguous compute target '{execution.Target}'.");
        var target = targets[0];
        target.GetOptions(1,1);
        if (!target.Storage || execution.OutputColorIndex >= target.ColorFormats.Count) throw new ArgumentException("Compute output requires a valid storage attachment.");
        var artifact = CompileStage(definition,pass,ShaderType.ComputeShader,warning);
        if (artifact.Format != ShaderArtifactFormat.SpirV || artifact.EntryPoint != "main") throw new NotSupportedException("Forge compute requires SPIR-V/main.");
        return new ForgeComputeDescription(new ForgeShaderCode("spirv",artifact.Data),target.ColorFormats[(int)execution.OutputColorIndex]) { Properties = definition.Properties.ToArray(), RequiresIdTexture = pass.Execution?.InputIds is not null };
    }

    /// <summary>Compiles every graphics and compute stage into a serializable Forge SPIR-V definition.</summary>
    /// <param name="definition">Source or already compiled shader definition.</param>
    /// <param name="sourceDirectory">Optional base directory for source includes.</param>
    /// <param name="warning">Optional compiler diagnostic receiver.</param>
    /// <param name="cancellationToken">Stops compilation between shader stages.</param>
    public SpirVShaderDefinition Precompile(IShaderDefinitionSource definition, string? sourceDirectory = null,
        Action<string>? warning = null, CancellationToken cancellationToken = default)
    {
        EnsureConcrete(definition);
        cancellationToken.ThrowIfCancellationRequested();
        if (definition is SpirVShaderDefinition ready) return ready;
        _ = new ForgeParameterLayout(definition.Properties).ToSlang(definition.Bindings);
        var passes = new List<ShaderPassDefinition>(definition.Passes.Count);
        foreach (var pass in definition.Passes)
        {
            var stages = new List<ShaderStageDefinition>(pass.Stages.Count);
            foreach (var stage in pass.Stages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stage.Language == ShaderSourceLanguage.SpirV)
                {
                    stages.Add(stage);
                    continue;
                }

                var artifact = CompileStage(definition, pass, stage.Type, warning, sourceDirectory);
                if (artifact.Format != ShaderArtifactFormat.SpirV)
                    throw new NotSupportedException("Forge shader precompilation requires SPIR-V output.");
                stages.Add(ShaderStageDefinition.FromSpirV(stage.Type, artifact.Data, artifact.EntryPoint));
            }
            passes.Add(new ShaderPassDefinition(pass.Name, stages, pass.RenderState, pass.Execution));
        }

        return new SpirVShaderDefinition(definition.Name, definition.Properties, definition.Bindings, passes, definition.RenderTargets)
            .CopyInstanceMetadata(definition);
    }

    internal static void EnsureConcrete(IShaderDefinitionSource definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (definition is RuneShaderDefinition { IsAbstract: true })
            throw new ArgumentException($"Abstract Rune shader '{definition.Name}' cannot be executed.", nameof(definition));
    }

    private CompiledShaderArtifact CompileStage(IShaderDefinitionSource definition, ShaderPassDefinition pass, ShaderType type,
        Action<string>? warning, string? sourceDirectory = null)
    {
        var stage = pass.Stages.Single(s => s.Type == type);
        var label = $"{definition.Name ?? "Shader"}/{pass.Name ?? "Pass"}/{type}";
        var includeDirectories = new List<string>(2);
        // Editable assets store a snapshot of external stages with the shader definition.
        if (!string.IsNullOrWhiteSpace(stage.SourcePath))
        {
            var path = Path.GetFullPath(stage.SourcePath);
            if (File.Exists(path))
            {
                includeDirectories.Add(Path.GetDirectoryName(path)!);
                stage = new ShaderStageDefinition(stage.Type, stage.Language, stage.EntryPoint, path, File.ReadAllText(path));
            }
            else if (stage.Code != null)
                stage = new ShaderStageDefinition(stage.Type, stage.Language, stage.EntryPoint, null, stage.Code);
            else
                throw new ShaderCompilationException($"Shader '{label}' is missing stage source '{path}'.");
        }
        if (sourceDirectory != null && !includeDirectories.Contains(sourceDirectory))
            includeDirectories.Add(sourceDirectory);
        if (stage.Language == ShaderSourceLanguage.Rune)
        {
            var sourceMap = stage.SourceMap;
            var isGenerated = stage.IsGenerated;
            stage = new ShaderStageDefinition(stage.Type, stage.Language, stage.EntryPoint, null, stage.Code) { SourceMap = sourceMap, IsGenerated = isGenerated };
            var rune = new RuneShaderDefinition(definition.Name,definition.Properties,definition.Bindings,[new ShaderPassDefinition(pass.Name, [stage], pass.RenderState,pass.Execution)],definition.RenderTargets);
            stage = new ShaderStageDefinition(stage.Type, stage.Language, stage.EntryPoint, null,
                rune.ToEditable(definition.Name ?? "ForgeMaterial")) { SourceMap = sourceMap, IsGenerated = isGenerated };
        }
        try
        {
            var result = _library.Compile(new ShaderCompilationRequest(_target, stage, label) { UseForgeParameters = true, IncludeDirectories = includeDirectories,
                RuneModules = definition is RuneShaderDefinition runeDefinition ? runeDefinition.Modules : [] });
            foreach (var message in result.Warnings) warning?.Invoke($"{label}: {message}");
            var artifacts = result.Artifacts.Where(a => a.Stage == type).ToArray();
            if (artifacts.Length != 1)
                throw new ShaderCompilationException($"Expected one {type} artifact, received {artifacts.Length}.");
            return artifacts[0];
        }
        catch (ShaderCompilationException error)
        {
            throw new ShaderCompilationException($"Forge material compilation failed for '{label}': {error.Message}", error);
        }
    }

}
