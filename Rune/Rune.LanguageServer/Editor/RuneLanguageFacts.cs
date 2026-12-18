using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Shared editor vocabulary. Both IDE grammars are generated from these facts and runtime enums.</summary>
public static class RuneLanguageFacts
{
    public static readonly string[] Stages = ["Vertex", "Fragment", "Geometry", "Compute"];

    public static readonly string[] ShaderMembers =
    [
        "Properties", "InstanceProperties", "Bindings", "RenderTarget", "Pass", "Import", "Requires", "Implements",
        "Dispatch", "Add", "Override", "Replace", "Remove", "Extend"
    ];

    public static readonly string[] PropertyTypes = Enum.GetNames<ShaderPropertyType>().Concat([
        "float2", "float3", "float4", "Color", "Sampler2D", "Texture", "Texture2DUInt", "float2x2", "float3x3",
        "float4x4", "Matrix"
    ]).ToArray();

    public static readonly string[] TargetMembers =
        ["ColorNames", "Size", "Scale", "ColorFormats", "DepthFormat", "Samples", "Storage", "External"];

    public static readonly string[] PassMembers =
    [
        "InputTexture", "ColorAttachment", "Scope", "After", "Target", "Order", "Draw", "InputColor", "InputDepth",
        "InputIds", "OutputColor", "Threads", "Dispatch", "ColorLoad", "DepthLoad", "StencilLoad", "ColorStore",
        "DepthStore", "StencilStore", "ClearDepth", "ClearStencil", "DepthTest", "DepthWrite", "DepthCompare",
        "DepthTexture", "ColorAttachments", "Samples", "DepthBounds", "DepthBoundsTest", "StencilTest", "Stencil",
        .. Stages
    ];

    public static readonly string[] StencilMembers =
        ["Front", "Back", "Ref", "ReadMask", "WriteMask", "Compare", "Fail", "Pass", "DepthFail"];

    public static readonly string[] BindingKinds = Enum.GetNames<ShaderBindingSourceKind>();

    public static IReadOnlyDictionary<string, string[]> Values { get; } =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Scope"] = Enum.GetNames<ShaderPassScope>(), ["Draw"] = Enum.GetNames<ShaderPassDrawMode>(),
            ["DepthCompare"] = Enum.GetNames<CompareOperation>(), ["Compare"] = Enum.GetNames<CompareOperation>(),
            ["Fail"] = Enum.GetNames<StencilOperation>(), ["Pass"] = Enum.GetNames<StencilOperation>(),
            ["DepthFail"] = Enum.GetNames<StencilOperation>(),
            ["ColorFormats"] = Enum.GetNames<ForgeRenderTargetColorFormat>(),
            ["DepthFormat"] = Enum.GetNames<ForgeRenderTargetDepthFormat>(),
            ["ColorLoad"] = Enum.GetNames<ForgeAttachmentLoadOperation>(),
            ["DepthLoad"] = Enum.GetNames<ForgeAttachmentLoadOperation>(),
            ["StencilLoad"] = Enum.GetNames<ForgeAttachmentLoadOperation>(),
            ["ColorStore"] = Enum.GetNames<ForgeAttachmentStoreOperation>(),
            ["DepthStore"] = Enum.GetNames<ForgeAttachmentStoreOperation>(),
            ["StencilStore"] = Enum.GetNames<ForgeAttachmentStoreOperation>(),
            ["DepthTest"] = ["On", "Off"], ["DepthWrite"] = ["On", "Off"], ["DepthTexture"] = ["On", "Off"],
            ["DepthBoundsTest"] = ["On", "Off"], ["StencilTest"] = ["On", "Off"], ["Storage"] = ["On", "Off"],
            ["External"] = ["On", "Off"],
            ["Samples"] = ["1", "2", "4", "8", "16", "32", "64"], ["Dispatch"] = ["Auto"], ["Size"] = ["Viewport"],
            ["Sampler"] = Enum.GetNames<ForgeSamplerFilter>().Concat(Enum.GetNames<ForgeSamplerAddressMode>()).ToArray()
        };

    public static IReadOnlyList<string> Keywords { get; } =
        new[]
            {
                "Shader", "Abstract", "Extends", "Module", "Source", "As", "With", "At", "Takes", "Returns", "Calls",
                "transpose", "Optional", "Sampler", "UInt"
            }.Concat(ShaderMembers).Append("InstanceProperties").Concat(TargetMembers).Concat(PassMembers)
            .Concat(StencilMembers).Concat(BindingKinds).Distinct().ToArray();

    public static IReadOnlyDictionary<string, string> Documentation { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ColorNames"] =
                "Complete ordered, unique target-local identifiers corresponding to ColorFormats and SV_Target locations.",
            ["Optional"] =
                "Followed by an existing Bool property. Missing InputTexture resources bind a typed zero texture and set this flag false; the flag describes resource availability, not per-pixel validity.",
            ["Sampler"] =
                "InputTexture sampler override: Filter AddressU AddressV. Shares the image without copying; integer textures require Nearest.",
            ["UInt"] =
                "ColorAttachment exact unsigned-integer clear marker before four uint components; preserves all 32 bits.",
            ["InputTexture"] =
                "Property \"Target\" Attachment [Optional BoolProperty] [Sampler Filter AddressU AddressV]. Routes an existing typed texture property per pass; missing optional inputs bind typed zero.",
            ["ColorAttachment"] =
                "Index Load Store [UInt] R G B A. Complete ordered per-color load/store/clear overrides, starting at location zero.",
            ["Shader"] =
                "Named Rune shader containing Properties, Bindings, RenderTarget declarations and Pass blocks.",
            ["Import"] = "Links a relative .runemodule file and its dependencies.",
            ["Extends"] = "Inherits a single .rune or .runebase definition.",
            ["Requires"] = "Declares a contract alias and Slang interface: Requires \"Alias\" As \"Interface\".",
            ["Implements"] =
                "Selects a Slang type for a contract. Dynamic implementations also declare At and an unsigned ID.",
            ["Properties"] =
                "Typed material defaults, shared by graphics and compute passes. Values can be changed by name from C#.",
            ["InstanceProperties"] =
                "Declares numeric properties and defaults for each instance of a Forge Rune module.",
            ["Bindings"] = "Aliases a Property or Engine source into an explicitly named shader identifier.",
            ["RenderTarget"] = "Named attachment declaration. External On borrows the target supplied by the caller.",
            ["Pass"] =
                "One graphics/compute stage invocation. After dependencies precede Order; separate camera effects execute in registration order.",
            ["Scope"] =
                "Automatic, GeometryBatch, Scene or Object execution scope. Object is unsuitable for camera post-effects.",
            ["Target"] =
                "Output target name, or Window. Camera effects can explicitly import Output; standalone Window addresses the acquired window.",
            ["InputColor"] =
                "Sampled color target and optional zero-based attachment index, exposed as RuneColor/RuneSampleColor.",
            ["InputDepth"] =
                "Sampled original depth target, exposed as RuneDepth/RuneSampleDepth. Camera effects use Scene.",
            ["InputIds"] = "Integer object/material ID pair attachment, exposed as RuneIds and RuneLoadIds.",
            ["External"] =
                "Caller-owned input/output; validity and actual attachment compatibility are checked when bound at runtime.",
            ["DepthTest"] = "Enables depth comparison. A depth attachment is required.",
            ["DepthWrite"] =
                "Writes fragment depth. Fullscreen depth writes can be intentional and are legal with a depth attachment.",
            ["DepthCompare"] = "Depth comparison operation used when DepthTest is enabled.",
            ["After"] =
                "Explicit predecessor pass, or invocation/pass in a composed schedule. Dependencies override numeric Order.",
            ["Order"] = "Ascending local pass priority, subordinate to After dependencies.",
            ["Draw"] = "Scene callback, generated Fullscreen triangle, or Compute dispatch.",
            ["Storage"] = "Allows compute storage writes to linear, single-sample color attachments.",
            ["Threads"] = "Compute local size X Y Z; must agree with any explicit numthreads attribute.",
            ["Dispatch"] =
                "In a compute pass, selects Auto or three group counts. At shader scope, builds the dynamic dispatcher for a contract.",
            ["ColorStore"] = "Store preserves color for later readers; DontCare makes contents undefined.",
            ["Stencil"] = "Stencil state, optionally separated into Front and Back face blocks."
        };

    public static string Describe(string keyword) => Documentation.TryGetValue(keyword, out var text) ? text :
        Values.TryGetValue(keyword, out var values) ? $"{keyword}: {string.Join(", ", values)}." :
        $"Rune {keyword} declaration. See the shared Rune language guide.";
}
