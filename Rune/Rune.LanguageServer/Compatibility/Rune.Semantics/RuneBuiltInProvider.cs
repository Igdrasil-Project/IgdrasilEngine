using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Semantics;

/// <summary>Derives built-ins from the actual lowerer's generated prefix for the current pass/stage.</summary>
public static class RuneBuiltInProvider
{
    public static IReadOnlyList<RuneCompletionItem> Get(RuneEditorSnapshot syntax, RunePosition position)
    {
        var symbols = RuneSymbolProvider.Flatten(RuneSymbolProvider.GetSymbols(syntax)).ToArray();
        var passSymbol = symbols.LastOrDefault(symbol => symbol.Category == "Pass" && Contains(symbol.Range, position));
        var stageSymbol =
            symbols.LastOrDefault(symbol => symbol.Category == "Stage" && Contains(symbol.Range, position));
        var pass = syntax.Definition?.Passes.FirstOrDefault(item => item.Name == passSymbol?.Name) ??
                   (passSymbol?.Name == "Pass"
                       ? syntax.Definition?.Passes.FirstOrDefault(item => item.Name is null)
                       : null);
        if (pass is null || stageSymbol is null)
            return syntax.Module?.Properties.Select(PropertyCompletion).ToArray() ?? [];
        var type = stageSymbol.Name switch
        {
            "Vertex" => ShaderType.VertexShader, "Compute" => ShaderType.ComputeShader,
            "Geometry" => ShaderType.GeometryShader, _ => ShaderType.FragmentShader
        };
        try
        {
            var definition = syntax.Definition!;
            var stage = pass.Stages.FirstOrDefault(item => item.Type == type && !item.IsGenerated);
            if (stage is null) return [];
            var request = new ShaderCompilationRequest(new("Vulkan", ShaderArtifactFormat.SpirV), stage)
                { UseForgeParameters = true, PassName = pass.Name, RuneDefinition = definition };
            var lowered = new RuneSemanticToSlangLowerer().Lower(request);
            var prefix = lowered.Stage.Code!.Split("#line", StringSplitOptions.None)[0];
            var result = new Dictionary<string, RuneCompletionItem>(StringComparer.Ordinal);
            foreach (Match match in Regex.Matches(prefix,
                         @"\b(?<type>(?:float|uint|int|bool)(?:[234](?:x[234])?)?|Sampler2D(?:<[^>]+>)?|(?:RW)?Texture2D<[^>]+>|StructuredBuffer<[^>]+>|Rune\w+|void|struct)\s+(?<name>Rune\w+)\s*(?:(?<call>\([^()\r\n]*\))|[=;{])"))
            {
                var name = match.Groups["name"].Value;
                var typeName = match.Groups["type"].Value;
                var call = match.Groups["call"];
                var declaration = typeName + " " + name + call.Value;
                var documentation = name switch
                {
                    "RuneProjection" =>
                        "Projection of the active view for this pass's actual render-target dimensions.",
                    "RuneInverseProjection" =>
                        "Inverse projection used to reconstruct view-space positions from sampled depth.",
                    "RuneView" => "World-to-view matrix of the active Forge view.",
                    "RuneInverseView" => "View-to-world matrix, including camera world transform.",
                    "RuneCameraPosition" => "World-space camera position derived from the active view.",
                    "RuneLightCount" => "Number of valid elements in the scene RuneLights buffer.",
                    "RuneTime" =>
                        "Monotonic rendering time in seconds since this Forge window acquired its first frame.",
                    "RuneDeltaTime" =>
                        "Seconds between the current and previous frame acquisitions. Zero on the first frame.",
                    "RuneFrameIndex" =>
                        "Zero-based index of acquired frames for this Forge window. All passes in a frame share it.",
                    "RuneAmbientColor" => "Linear RGB ambient scene color.",
                    "RuneAmbientIntensity" => "Scalar ambient scene intensity.",
                    "RuneViewportSize" => "Effective pipeline viewport dimensions in pixels.",
                    "RuneRenderTargetSize" => "Actual output dimensions of the current render pass in pixels.",
                    "RuneTexelSize" => "Inverse actual output dimensions of the current render pass.",
                    "RuneSampleColor" =>
                        "Samples the pass InputColor (Previous for an explicitly compositional camera effect).",
                    "RuneSampleDepth" => "Samples the pass InputDepth. Camera effects retain original Scene depth.",
                    "RuneLights" => "Scene light buffer; only elements below RuneLightCount are valid.",
                    "RuneVolumeRay" =>
                        "Camera origin and normalized ray direction in Forge rendering world coordinates.",
                    "RuneVolumeInterval" =>
                        "EntryDistance and ExitDistance in rendering world units, plus VolumeID and DescriptorIndex.",
                    "RuneVolumeDescriptor" =>
                        "Geometry transform and inverse, shape, half-extents, and application-defined medium indices.",
                    "RuneVolumeIntervalCapacity" =>
                        "Maximum retained intervals per pixel. Use RuneVolumeOverflowed to detect additional intervals.",
                    "RuneGetVolumeRay" => "Reconstructs the camera ray at an integer pixel in the opaque target.",
                    "RuneGetOpaqueDistance" =>
                        "Distance along the ray to opaque depth, or positive infinity for clear depth.",
                    "RuneGetVolumeIntervalCount" => "Number of retained intervals at this opaque-target pixel.",
                    "RuneGetVolumeInterval" =>
                        "Reads a retained interval by index. A zero VolumeID marks an empty record.",
                    "RuneGetVolumeDescriptorCount" =>
                        "Number of enabled volume descriptors in this pass, including offscreen bounds.",
                    "RuneGetVolumeDescriptor" =>
                        "Reads a geometry descriptor by index independently of the current pixel's retained intervals.",
                    "RuneVolumeOverflowed" =>
                        "True when at least one further visible interval exceeded the per-pixel capacity.",
                    "RuneStore" => "Writes a texel to the current compute output attachment.",
                    "RuneOutput" =>
                        "Typed storage texture selected by this compute pass's target and OutputColor index.",
                    _ => "Generated by the shared Rune-to-Slang lowerer for this pass and stage."
                };
                result[name] = new(name, declaration, documentation, call.Success ? 3 : typeName == "struct" ? 22 : 6);
            }

            foreach (var property in definition.Properties) result[property.Name] = PropertyCompletion(property);
            foreach (var binding in definition.Bindings)
            {
                var property = definition.Properties.FirstOrDefault(item => item.Name == binding.SourceName);
                if (property is not null)
                    result[binding.TargetName] = new(binding.TargetName, $"{property.Type} {binding.TargetName}",
                        $"Alias of material property {property.Name}.", 10);
            }

            return result.Values.ToArray();
        }
        catch (Exception error) when (error is ArgumentException or FormatException or ShaderCompilationException
                                          or NotSupportedException)
        {
            return [];
        }
    }

    private static RuneCompletionItem PropertyCompletion(ShaderPropertyDefinition property)
    {
        var tooltip = property.Metadata.Tooltip;
        var documentation = $"Material property. Default: {property.DefaultValue}.";
        if (!string.IsNullOrWhiteSpace(tooltip)) documentation += "\n\n" + tooltip;
        return new(property.Name, $"{property.Type} {property.Name}", documentation, 10);
    }

    internal static bool Contains(RuneRange range, RunePosition position) =>
        (position.Line > range.Start.Line ||
         position.Line == range.Start.Line && position.Character >= range.Start.Character) &&
        (position.Line < range.End.Line ||
         position.Line == range.End.Line && position.Character <= range.End.Character);
}
