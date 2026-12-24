using System.Text;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;

/// <summary>
/// Lowers full Rune shader definitions into Slang stage source with generated declarations for properties and bindings.
/// </summary>
public sealed class RuneSemanticToSlangLowerer : IRuneToSlangLowerer
{
    private readonly IRuneToSlangLowerer _fallbackLowerer;

    /// <summary>
    /// Initializes a new semantic Rune lowerer.
    /// </summary>
    /// <param name="fallbackLowerer">The fallback lowerer used when the input is not a full Rune shader definition.</param>
    public RuneSemanticToSlangLowerer(IRuneToSlangLowerer? fallbackLowerer = null)
    {
        _fallbackLowerer = fallbackLowerer ?? new RunePassthroughToSlangLowerer();
    }

    /// <inheritdoc />
    public RuneToSlangLoweringResult Lower(ShaderCompilationRequest request) => LowerCore(request, false);

    /// <summary>Produces an editor-only Slang projection, including incomplete abstract shaders.</summary>
    public RuneToSlangLoweringResult LowerForEditor(ShaderCompilationRequest request) => LowerCore(request, true);

    private RuneToSlangLoweringResult LowerCore(ShaderCompilationRequest request, bool editorPreview)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Language != ShaderSourceLanguage.Rune)
        {
            throw new ShaderCompilationException(
                $"Rune lowerer expected '{ShaderSourceLanguage.Rune}', but got '{request.Language}'.");
        }

        if (request.RuneDefinition is null && string.IsNullOrWhiteSpace(request.SourceCode))
            return _fallbackLowerer.Lower(request);

        var definition = request.RuneDefinition;
        if (definition is null && (!TryParseDefinition(request, out definition) || definition == null))
            return _fallbackLowerer.Lower(request);

        if (definition.IsAbstract && !editorPreview)
            throw new ShaderCompilationException($"Abstract Rune shader '{definition.Name}' cannot be compiled on its own.");

        var pass = SelectPass(definition, request);
        var stage = request.RuneDefinition is not null ? request.Stage : pass.Stages.FirstOrDefault(item => item.Type == request.Stage.Type);
        if (stage == null)
        {
            throw new ShaderCompilationException(
                $"Rune shader '{definition.Name ?? request.GetSourceIdentifier()}' does not contain stage '{request.Stage.Type}'.");
        }

        var compute = stage.Type == ShaderType.ComputeShader && pass.Execution?.Draw == ShaderPassDrawMode.Compute;
        var code = stage.Code ?? string.Empty;
        string? computeFormat = null;
        string? computeElementType = null;
        if (compute)
        {
            var execution = pass.Execution!;
            var target = definition.RenderTargets.Single(item => item.Name == execution.Target);
            computeFormat = target.ColorFormats[checked((int)execution.OutputColorIndex)] switch
            {
                ForgeRenderTargetColorFormat.Rgba8 => "rgba8",
                ForgeRenderTargetColorFormat.Rgba16Float => "rgba16f",
                ForgeRenderTargetColorFormat.Rgba32Float => "rgba32f",
                ForgeRenderTargetColorFormat.R32Uint => "r32ui", ForgeRenderTargetColorFormat.Rg32Uint => "rg32ui", ForgeRenderTargetColorFormat.Rgba32Uint => "rgba32ui",
                _ => throw new ShaderCompilationException("Compute output requires a linear storage format.")
            };
            computeElementType = target.ColorFormats[(int)execution.OutputColorIndex] switch { ForgeRenderTargetColorFormat.R32Uint => "uint", ForgeRenderTargetColorFormat.Rg32Uint => "uint2", ForgeRenderTargetColorFormat.Rgba32Uint => "uint4", _ => "float4" };
            var threads = Regex.Match(code,@"\[\s*numthreads\s*\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)\s*\]");
            if (threads.Success)
            {
                if (uint.Parse(threads.Groups[1].Value) != execution.ThreadsX || uint.Parse(threads.Groups[2].Value) != execution.ThreadsY || uint.Parse(threads.Groups[3].Value) != execution.ThreadsZ)
                    throw new ShaderCompilationException("numthreads must match the Rune Threads declaration.");
            }
            else
            {
                if (Regex.IsMatch(code,@"\bnumthreads\s*\(")) throw new ShaderCompilationException("Rune numthreads requires literal sizes matching Threads.");
                var main = new Regex(@"\bvoid\s+main\s*\(");
                if (!main.IsMatch(code)) throw new ShaderCompilationException("Rune Compute requires void main(...).");
                code = main.Replace(code,$"[numthreads({execution.ThreadsX}, {execution.ThreadsY}, {execution.ThreadsZ})] void main(",1);
            }
        }
        var modules = request.RuneModules.Count == 0 ? definition.GetModulesForStage(pass.Name, stage.Type) : request.RuneModules;
        if (editorPreview && definition.IsAbstract && !stage.IsGenerated)
            modules = definition.GetEditorContractModules(modules);
        // Schema tags belong to the entire linked program, not the selected stage.
        var instanceSchemas = (definition.InstanceSchemas.Count != 0
            ? definition.InstanceSchemas : RuneShaderDefinition.GetInstanceSchemas(modules))
            .ToDictionary(schema => schema.Module, StringComparer.Ordinal);
        if (!request.UseForgeParameters && instanceSchemas.Count != 0)
            throw new ShaderCompilationException("Rune InstanceProperties require the Forge parameter layout.");

        var stageMapping = !request.Stage.IsGenerated ? (request.Stage.SourceMap ?? stage.SourceMap) : null;
        if (stageMapping is { } mappingBeforeRewrite)
            code = mappingBeforeRewrite.RestoreIndentation(code);

        // Semantic Forge-property lowering: rewrite direct reads (property elements, components and
        // instance fields) into buffer reads before emitting declarations. Unsupported references stay
        // on the existing static materialisation path by keeping their declarations in the preamble.
        ForgeParameterLayout? parameterLayout = null;
        RuneForgePropertyRewriter? propertyRewriter = null;
        string? rewrittenRaySource = null;
        string? rewrittenDepthSource = null;
        string? rewrittenIntervalSource = null;
        var usesVolumes = false;
        var includeVolumeDepth = false;
        var instanceLayouts = new Dictionary<string, ForgeRuneInstanceLayout>(StringComparer.Ordinal);
        foreach (var schema in instanceSchemas.Values)
            instanceLayouts[schema.Module] = new ForgeRuneInstanceLayout(schema);
        if (request.UseForgeParameters)
        {
            parameterLayout = new ForgeParameterLayout(definition.Properties);
            propertyRewriter = new RuneForgePropertyRewriter(parameterLayout, definition.Bindings);
            Dictionary<string, ForgeRuneInstanceLayout> InstanceMap(ForgeRuneInstanceLayout? unqualified)
            {
                var map = new Dictionary<string, ForgeRuneInstanceLayout>(StringComparer.Ordinal);
                foreach (var layout in instanceLayouts.Values)
                    map[layout.Schema.Module.Replace("/", "::", StringComparison.Ordinal) + "::"] = layout;
                if (unqualified is not null) map[string.Empty] = unqualified;
                return map;
            }
            if (!string.IsNullOrEmpty(code) && instanceLayouts.Count != 0)
            {
                var instanceMap = InstanceMap(null);
                code = new RuneInstancePropertyRewriter(instanceMap).Rewrite(code);
            }
            if (!string.IsNullOrEmpty(code))
                code = propertyRewriter.Rewrite(code);
            var rewrittenModules = new List<RuneModuleSource>(modules.Count);
            foreach (var module in modules)
            {
                var moduleCode = module.Code;
                if (!string.IsNullOrEmpty(moduleCode))
                {
                    if (instanceLayouts.Count != 0)
                    {
                        ForgeRuneInstanceLayout? currentLayout = null;
                        if (instanceSchemas.TryGetValue(module.Name, out var moduleSchema))
                            instanceLayouts.TryGetValue(moduleSchema.Module, out currentLayout);
                        moduleCode = new RuneInstancePropertyRewriter(InstanceMap(currentLayout)).Rewrite(moduleCode);
                    }
                    moduleCode = propertyRewriter.Rewrite(moduleCode);
                }
                rewrittenModules.Add(new RuneModuleSource(module.Name, module.Document, moduleCode, module.FirstLine,
                    module.Properties.ToList(), module.Bindings.ToList(), module.InstanceProperties.ToList()));
            }
            modules = rewrittenModules;
            usesVolumes = ForgeVolumeShaderDeclarations.UsesIntervals(definition);
            if (usesVolumes) ForgeVolumeShaderDeclarations.Validate(definition);
            includeVolumeDepth = stage.Type != ShaderType.VertexShader &&
                definition.Properties.Any(property => property.Name == ForgeVolumeShaderDeclarations.DepthEncodingProperty) &&
                (pass.RenderState?.UsesDepthTexture == true || pass.Execution?.InputDepth is not null);
            if (includeVolumeDepth)
            {
                rewrittenRaySource = propertyRewriter.Rewrite(ForgeVolumeShaderDeclarations.RaySource);
                rewrittenDepthSource = propertyRewriter.Rewrite(ForgeVolumeShaderDeclarations.DepthSource);
                if (usesVolumes) rewrittenIntervalSource = propertyRewriter.Rewrite(ForgeVolumeShaderDeclarations.IntervalSource);
            }
        }

        var sourceBuilder = new StringBuilder();
        var warnings = new List<string>();

        sourceBuilder.AppendLine("// Generated from Rune shader definition.");
        sourceBuilder.AppendLine("// Semantic lowering stage: Rune -> Slang preamble injection.");
        sourceBuilder.AppendLine();

        if ((pass.RenderState?.UsesDepthTexture == true || pass.Execution?.InputDepth is not null) && (stage.Type == ShaderType.FragmentShader || compute || request.UseForgeParameters))
        {
            sourceBuilder.AppendLine("[[vk::binding(2, 0)]] Sampler2D RuneDepth;");
            sourceBuilder.AppendLine("float RuneSampleDepth(float2 uv) { return RuneDepth.SampleLevel(uv, 0).r; }");
            sourceBuilder.AppendLine("uint2 RuneDepthSize() { uint w,h; RuneDepth.GetDimensions(w,h); return uint2(w,h); }");
            sourceBuilder.AppendLine("float2 RuneDepthTexelSize() { return 1.0 / float2(RuneDepthSize()); }");
        }
        if ((pass.Execution is not null && stage.Type == ShaderType.FragmentShader) || compute || request.UseForgeParameters)
        {
            sourceBuilder.AppendLine("[[vk::binding(1, 0)]] Sampler2D RuneColor;");
            sourceBuilder.AppendLine("float4 RuneSampleColor(float2 uv) { return RuneColor.SampleLevel(uv, 0); }");
            sourceBuilder.AppendLine("uint2 RuneColorSize() { uint w,h; RuneColor.GetDimensions(w,h); return uint2(w,h); }");
            sourceBuilder.AppendLine("float2 RuneColorTexelSize() { return 1.0 / float2(RuneColorSize()); }");
        }

        if (request.UseForgeParameters && !compute)
        {
            sourceBuilder.AppendLine("[[vk::binding(12, 0)]] cbuffer RuneDrawIdentity { float4 _RuneIdentityPadding[14]; uint4 _RuneDrawIds; };");
            sourceBuilder.AppendLine("uint RuneObjectId() { return _RuneDrawIds.x; }");
            sourceBuilder.AppendLine("uint RuneObjectId(uint instanceObjectId) { return instanceObjectId != 0 ? instanceObjectId : _RuneDrawIds.x; }");
            sourceBuilder.AppendLine("uint RuneMaterialId() { return _RuneDrawIds.y; }");
        }
        if (pass.Execution?.InputIds is not null)
        {
            sourceBuilder.AppendLine("[[vk::binding(13, 0)]] [vk::image_format(\"unknown\")] Sampler2D<uint4> RuneIds;");
            sourceBuilder.AppendLine("uint2 RuneLoadIds(uint2 pixel) { return RuneIds.Load(int3(pixel, 0)).xy; }");
            sourceBuilder.AppendLine("uint2 RuneIdsSize() { uint w,h; RuneIds.GetDimensions(w,h); return uint2(w,h); }");
            sourceBuilder.AppendLine("float2 RuneIdsTexelSize() { return 1.0 / float2(RuneIdsSize()); }");
        }
        if (request.UseForgeParameters)
        {
            sourceBuilder.AppendLine(ForgeSceneShaderDeclarations.Source);
            sourceBuilder.AppendLine("[[vk::binding(14, 0)]] cbuffer RuneCameraParameters { float4 _RuneCameraPadding[15]; float4 _RuneCameraColumns[8]; float4 _RuneViewportDimensions; float4 _RuneOutputDimensions; };");
            sourceBuilder.AppendLine("static float4x4 RuneView = transpose(float4x4(_RuneCameraPadding[4], _RuneCameraPadding[5], _RuneCameraPadding[6], _RuneCameraPadding[7]));");
            sourceBuilder.AppendLine("static float2 RuneViewportSize = _RuneViewportDimensions.xy;");
            sourceBuilder.AppendLine("static float2 RuneInverseViewportSize = _RuneViewportDimensions.zw;");
            sourceBuilder.AppendLine("static float2 RuneRenderTargetSize = _RuneOutputDimensions.xy;");
            sourceBuilder.AppendLine("static float2 RuneTexelSize = _RuneOutputDimensions.zw;");
            sourceBuilder.AppendLine("uint2 RuneTextureSize(Sampler2D t) { uint w,h; t.GetDimensions(w,h); return uint2(w,h); }");
            sourceBuilder.AppendLine("uint2 RuneTextureSize(Sampler2D<uint4> t) { uint w,h; t.GetDimensions(w,h); return uint2(w,h); }");
            sourceBuilder.AppendLine("float2 RuneTextureTexelSize(Sampler2D t) { return 1.0 / float2(RuneTextureSize(t)); }");
            sourceBuilder.AppendLine("float2 RuneTextureTexelSize(Sampler2D<uint4> t) { return 1.0 / float2(RuneTextureSize(t)); }");
            sourceBuilder.AppendLine("static float4x4 RuneProjection = transpose(float4x4(_RuneCameraColumns[0], _RuneCameraColumns[1], _RuneCameraColumns[2], _RuneCameraColumns[3]));");
            sourceBuilder.AppendLine("static float4x4 RuneInverseProjection = transpose(float4x4(_RuneCameraColumns[4], _RuneCameraColumns[5], _RuneCameraColumns[6], _RuneCameraColumns[7]));");
            var materializedProperties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in parameterLayout!.Properties)
                if (parameterLayout.TryGetNumericProperty(property.Name, out var numeric) && propertyRewriter!.RequiresMaterialization(numeric.Name))
                    materializedProperties.Add(property.Name);
            sourceBuilder.Append(parameterLayout.ToSlang(definition.Bindings, materializedProperties));
            if (includeVolumeDepth)
            {
                sourceBuilder.AppendLine(rewrittenRaySource);
                sourceBuilder.AppendLine(rewrittenDepthSource);
                if (usesVolumes) sourceBuilder.AppendLine(rewrittenIntervalSource);
            }
        }
        else
        {
            AppendPropertyBindings(sourceBuilder, definition, stage, warnings);
            AppendEngineBindings(sourceBuilder, definition, stage, warnings);
        }

        if (sourceBuilder.Length > 0 && sourceBuilder[^1] != '\n')
            sourceBuilder.AppendLine();

        if (compute)
        {
            sourceBuilder.AppendLine("[[vk::binding(16, 0)]] RWStructuredBuffer<uint> RuneWork;");
            sourceBuilder.AppendLine($"[[vk::binding(0, 0)]] [vk::image_format(\"{computeFormat}\")] RWTexture2D<{computeElementType}> RuneOutput;");
            sourceBuilder.AppendLine("uint2 RuneOutputSize() { uint w,h; RuneOutput.GetDimensions(w,h); return uint2(w,h); }");
            sourceBuilder.AppendLine($"void RuneStore(uint2 p, {computeElementType} value) {{ if (all(p < RuneOutputSize())) RuneOutput[p] = value; }}");
        }
        foreach (var module in modules)
        {
            // Generated fullscreen vertex code does not call user module functions.
            if (stage.IsGenerated && stage.Type == ShaderType.VertexShader && pass.Execution?.Draw == ShaderPassDrawMode.Fullscreen) continue;
            var hasSchema = instanceSchemas.TryGetValue(module.Name, out var schema);
            if (!hasSchema && string.IsNullOrWhiteSpace(module.Code)) continue;
            var namespaces = module.Name.Split('/');
            foreach (var name in namespaces) sourceBuilder.Append("namespace ").Append(name).AppendLine(" {");
            if (hasSchema)
            {
                if (!instanceLayouts.TryGetValue(schema!.Module, out var instanceLayout))
                    instanceLayout = new ForgeRuneInstanceLayout(schema);
                instanceLayout.WriteSlang(sourceBuilder);
            }
            sourceBuilder.Append("#line ").Append(module.FirstLine + 1).Append(" \"")
                .Append(module.Document.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)).AppendLine("\"");
            sourceBuilder.AppendLine(module.Code);
            foreach (var name in namespaces) sourceBuilder.AppendLine("}");
        }

        var prefixLines = sourceBuilder.ToString().Count(character => character=='\n');
        if (stageMapping is { } mapping)
        {
            // Restore stripped indentation so compiler columns are original Rune columns.
            sourceBuilder.AppendLine($"#line {mapping.FirstLine+1} \"{mapping.Document.Replace("\\","\\\\",StringComparison.Ordinal).Replace("\"","\\\"",StringComparison.Ordinal)}\"");
        }
        else if (modules.Count > 0) sourceBuilder.AppendLine("#line 1 \"generated-rune\"");
        sourceBuilder.AppendLine(code);

        var loweredStage = new ShaderStageDefinition(
            stage.Type,
            ShaderSourceLanguage.Slang,
            request.EntryPoint,
            sourcePath: null,
            code: sourceBuilder.ToString()) { SourceMap = !request.Stage.IsGenerated && (request.Stage.SourceMap ?? stage.SourceMap) is { } originalMap ? originalMap with { GeneratedPrefixLines = prefixLines } : null, IsGenerated = request.Stage.IsGenerated };

        return new RuneToSlangLoweringResult(loweredStage, warnings);
    }

    private static bool TryParseDefinition(ShaderCompilationRequest request, out RuneShaderDefinition? definition)
    {
        try
        {
            definition = RuneShaderDefinition.Parse(request.SourceCode!, request.SourcePath);
            return true;
        }
        catch (FormatException error)
        {
            if (Regex.IsMatch(request.SourceCode!, @"(?m)^\s*(?:Abstract\s+)?Shader[ \t]+"""))
                throw new ShaderCompilationException($"Rune definition '{request.GetSourceIdentifier()}': {error.Message}", error);
            definition = null;
            return false;
        }
    }

    private static ShaderPassDefinition SelectPass(RuneShaderDefinition definition, ShaderCompilationRequest request)
    {
        if (request.PassName is not null)
            return definition.Passes.SingleOrDefault(pass => pass.Name == request.PassName) ?? throw new ShaderCompilationException($"Unknown Rune pass '{request.PassName}'.");
        if (!string.IsNullOrWhiteSpace(request.DebugName))
        {
            var passByName = definition.Passes.FirstOrDefault(pass =>
                request.DebugName.Contains(pass.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase));
            if (passByName != null)
                return passByName;
        }

        return definition.Passes[0];
    }

    private static void AppendPropertyBindings(
        StringBuilder builder,
        RuneShaderDefinition definition,
        ShaderStageDefinition stage,
        ICollection<string> warnings)
    {
        var propertyBindings = definition.Bindings
            .Where(binding => binding.SourceKind == ShaderBindingSourceKind.Property)
            .ToArray();

        if (propertyBindings.Length == 0)
            return;

        var scalarBindings = new List<(ShaderPropertyDefinition Property, ShaderBindingDefinition Binding)>();
        var textureBindings = new List<(ShaderPropertyDefinition Property, ShaderBindingDefinition Binding)>();

        foreach (var binding in propertyBindings)
        {
            var property = definition.Properties.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, binding.SourceName, StringComparison.Ordinal));
            if (property == null)
            {
                warnings.Add($"Property binding '{binding.SourceName} -> {binding.TargetName}' has no matching property definition.");
                continue;
            }

            if (HasExistingDeclaration(stage.Code, binding.TargetName))
            {
                warnings.Add($"Skipped generated declaration for '{binding.TargetName}' because the stage already declares a symbol with that name.");
                continue;
            }

            if (property.Type == ShaderPropertyType.Texture2D)
                textureBindings.Add((property, binding));
            else
                scalarBindings.Add((property, binding));
        }

        if (scalarBindings.Count > 0)
        {
            builder.AppendLine("cbuffer RuneMaterialParameters");
            builder.AppendLine("{");
            foreach (var (property, binding) in scalarBindings)
                builder.Append("    ").Append(MapPropertyType(property.Type)).Append(' ').Append(binding.TargetName).AppendLine(";");
            builder.AppendLine("}");
            builder.AppendLine();
        }

        foreach (var (_, binding) in textureBindings)
        {
            builder.Append("Texture2D ").Append(binding.TargetName).AppendLine(";");
            builder.Append("SamplerState ").Append(binding.TargetName).AppendLine("Sampler;");
        }

        if (textureBindings.Count > 0)
            builder.AppendLine();
    }

    private static void AppendEngineBindings(
        StringBuilder builder,
        RuneShaderDefinition definition,
        ShaderStageDefinition stage,
        ICollection<string> warnings)
    {
        var engineBindings = definition.Bindings
            .Where(binding => binding.SourceKind == ShaderBindingSourceKind.Engine)
            .ToArray();

        if (engineBindings.Length == 0)
            return;

        var declaredAny = false;
        builder.AppendLine("cbuffer RuneEngineParameters");
        builder.AppendLine("{");
        foreach (var binding in engineBindings)
        {
            if (HasExistingDeclaration(stage.Code, binding.TargetName))
            {
                warnings.Add($"Skipped generated engine declaration for '{binding.TargetName}' because the stage already declares a symbol with that name.");
                continue;
            }

            if (!TryMapEngineBinding(binding.SourceName, out var slangType))
            {
                warnings.Add($"Engine binding '{binding.SourceName}' is not mapped yet and was omitted from generated Slang declarations.");
                continue;
            }

            builder.Append("    ").Append(slangType).Append(' ').Append(binding.TargetName).AppendLine(";");
            declaredAny = true;
        }
        builder.AppendLine("}");
        builder.AppendLine();

        if (!declaredAny)
        {
            builder.AppendLine("// Rune engine bindings were present, but none could be lowered into typed Slang declarations yet.");
            builder.AppendLine();
        }
    }

    private static string MapPropertyType(ShaderPropertyType type) => type switch
    {
        ShaderPropertyType.Float => "float",
        ShaderPropertyType.Double => "double",
        ShaderPropertyType.Int => "int",
        ShaderPropertyType.UInt => "uint",
        ShaderPropertyType.Bool => "bool",
        ShaderPropertyType.Vector2 => "float2",
        ShaderPropertyType.Vector3 => "float3",
        ShaderPropertyType.Vector4 => "float4",
        ShaderPropertyType.String => "int",
        _ => throw new ShaderCompilationException($"Property type '{type}' cannot be mapped into a Slang parameter.")
    };

    private static bool TryMapEngineBinding(string sourceName, out string slangType)
    {
        switch (sourceName.Trim().ToLowerInvariant())
        {
            case "objecttoworld":
            case "worldtoobject":
            case "worldtoview":
            case "viewtoworld":
            case "viewtoscreen":
            case "screentoview":
                slangType = "float4x4";
                return true;
            case "screensize":
                slangType = "int2";
                return true;
            default:
                slangType = string.Empty;
                return false;
        }
    }

    private static bool HasExistingDeclaration(string? code, string identifier)
    {
        if (string.IsNullOrWhiteSpace(code))
            return false;

        var pattern = $@"(^|\n)\s*[\w<>\[\]]+\s+{Regex.Escape(identifier)}(\s*[:;=,\)])";
        return Regex.IsMatch(code, pattern, RegexOptions.Multiline | RegexOptions.CultureInvariant);
    }
}
