using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

public partial class RuneShaderDefinition
{
    private const string FullscreenVertex = """
        struct RuneFullscreenOutput { float4 position : SV_Position; float2 uv : TEXCOORD0; };
        RuneFullscreenOutput main(float3 p : POSITION, float2 uv : TEXCOORD0)
        {
            RuneFullscreenOutput result; result.position = float4(p.xy, 0, 1); result.uv = uv; return result;
        }
        """;

    private static ShaderRenderTargetDefinition ParseTarget(string[] lines, ref int index, string header)
    {
        var name = UnwrapQuotedString(header["RenderTarget".Length..].Trim());
        ExpectLine(ReadNextContentLine(lines,ref index),"{");
        ForgeRenderTargetColorFormat[] colors = [ForgeRenderTargetColorFormat.Rgba8];
        var depth = ForgeRenderTargetDepthFormat.Depth32FloatStencil8;
        uint samples = 1, width = 0, height = 0; float scale = 1;
        float? scaleY = null;
        string? relativeTo = null;
        var storage = false; var external = false; string[] colorNames = [];
        while (true)
        {
            var line = ReadNextContentLine(lines,ref index); if (line == "}") break;
            var tokens = StateTokens(line);
            switch (tokens[0])
            {
                case "ColorFormats":
                    colors = tokens.Length == 2 && tokens[1] == "None" ? [] : tokens.Skip(1).Select(StateEnum<ForgeRenderTargetColorFormat>).ToArray();
                    if (tokens.Length < 2) throw new FormatException("ColorFormats requires formats or None.");
                    break;
                case "ColorNames": colorNames = tokens.Skip(1).ToArray(); break;
                case "DepthFormat" when tokens.Length == 2: depth = StateEnum<ForgeRenderTargetDepthFormat>(tokens[1]); break;
                case "Samples" when tokens.Length == 2: samples = uint.Parse(tokens[1],CultureInfo.InvariantCulture); break;
                case "Storage" when tokens.Length == 2: storage = StateBool(tokens[1]); break;
                case "External" when tokens.Length == 2: external = StateBool(tokens[1]); break;
                case "Scale" when tokens.Length is 2 or 3:
                    scale = float.Parse(tokens[1], CultureInfo.InvariantCulture);
                    scaleY = tokens.Length == 3 ? float.Parse(tokens[2], CultureInfo.InvariantCulture) : null;
                    break;
                case "RelativeTo" when tokens.Length >= 2:
                    relativeTo = UnwrapQuotedString(line["RelativeTo".Length..].Trim().TrimStart('=').Trim());
                    break;
                case "Size" when tokens.Length == 2 && tokens[1] == "Viewport": width = height = 0; break;
                case "Size" when tokens.Length == 3:
                    width = uint.Parse(tokens[1],CultureInfo.InvariantCulture); height = uint.Parse(tokens[2],CultureInfo.InvariantCulture);
                    if (width == 0 || height == 0) throw new FormatException("Fixed target dimensions must be positive.");
                    break;
                default: throw new FormatException($"Invalid RenderTarget declaration `{line}`.");
            }
        }
        var target = new ShaderRenderTargetDefinition(name,colors,depth,samples,width,height,scale,storage) { External = external, ColorNames = colorNames, ScaleY = scaleY, RelativeTo = relativeTo };
        target.GetOptions(1,1); return target;
    }

    private static bool TryParseExecution(string line, ShaderPassExecution current, out ShaderPassExecution result)
    {
        var tokens = StateTokens(line); result = current;
        if (tokens.Length == 0) return false;
        var value = line[tokens[0].Length..].Trim().TrimStart('=').Trim();
        result = tokens[0] switch
        {
            "Target" => current with { Target = value == "Window" ? "Window" : UnwrapQuotedString(value) },
            "Order" => current with { Order = int.Parse(value,CultureInfo.InvariantCulture) },
            "Scope" => current with { Scope = StateEnum<ShaderPassScope>(value) },
            "After" => current with { After = UnwrapQuotedString(value) },
            "Draw" => current with { Draw = StateEnum<ShaderPassDrawMode>(value) },
            "OutputColor" => current with { OutputColorIndex = uint.Parse(value,CultureInfo.InvariantCulture) },
            "InputDepth" => current with { InputDepth = UnwrapQuotedString(value) },
            "ColorLoad" => current with { ColorLoad = StateEnum<ForgeAttachmentLoadOperation>(value) },
            "DepthLoad" => current with { DepthLoad = StateEnum<ForgeAttachmentLoadOperation>(value) },
            "StencilLoad" => current with { StencilLoad = StateEnum<ForgeAttachmentLoadOperation>(value) },
            "ColorStore" => current with { ColorStore = StateEnum<ForgeAttachmentStoreOperation>(value) },
            "DepthStore" => current with { DepthStore = StateEnum<ForgeAttachmentStoreOperation>(value) },
            "StencilStore" => current with { StencilStore = StateEnum<ForgeAttachmentStoreOperation>(value) },
            "ClearDepth" => current with { ClearDepth = float.Parse(value,CultureInfo.InvariantCulture) },
            "ClearStencil" => current with { ClearStencil = uint.Parse(value,CultureInfo.InvariantCulture) },
            _ => current
        };
        if (tokens[0] == "Threads" && tokens.Length == 4)
        {
            result = current with { ThreadsX = uint.Parse(tokens[1],CultureInfo.InvariantCulture), ThreadsY = uint.Parse(tokens[2],CultureInfo.InvariantCulture), ThreadsZ = uint.Parse(tokens[3],CultureInfo.InvariantCulture) }; return true;
        }
        if (tokens[0] == "Dispatch")
        {
            if (value == "Auto") result = current with { DispatchAuto = true };
            else if (tokens.Length == 4) result = current with { DispatchAuto = false, GroupsX = uint.Parse(tokens[1],CultureInfo.InvariantCulture), GroupsY = uint.Parse(tokens[2],CultureInfo.InvariantCulture), GroupsZ = uint.Parse(tokens[3],CultureInfo.InvariantCulture) };
            else throw new FormatException("Dispatch requires Auto or three group counts.");
            return true;
        }
        if (tokens[0] == "ColorAttachment")
        {
            var integer = tokens.Length == 9 && tokens[4] == "UInt";
            if ((!integer && tokens.Length != 8) || uint.Parse(tokens[1],CultureInfo.InvariantCulture) != current.ColorAttachments.Length) throw new FormatException("ColorAttachment entries must cover ordered locations from zero: index Load Store [UInt] R G B A.");
            var color = new ForgeColorAttachmentOptions { Load = StateEnum<ForgeAttachmentLoadOperation>(tokens[2]), Store = StateEnum<ForgeAttachmentStoreOperation>(tokens[3]) };
            if (integer) color = color with { ClearUintX = uint.Parse(tokens[5],CultureInfo.InvariantCulture), ClearUintY = uint.Parse(tokens[6],CultureInfo.InvariantCulture), ClearUintZ = uint.Parse(tokens[7],CultureInfo.InvariantCulture), ClearUintW = uint.Parse(tokens[8],CultureInfo.InvariantCulture) };
            else color = color with { ClearColor = new(float.Parse(tokens[4],CultureInfo.InvariantCulture),float.Parse(tokens[5],CultureInfo.InvariantCulture),float.Parse(tokens[6],CultureInfo.InvariantCulture),float.Parse(tokens[7],CultureInfo.InvariantCulture)) };
            result = current with { ColorAttachments = [..current.ColorAttachments,color] }; return true;
        }
        if (tokens[0] == "InputTexture")
        {
            var match = Regex.Match(value,"^([A-Za-z_][A-Za-z_0-9]*)\\s+\"([^\"]+)\"\\s+([A-Za-z_0-9]+)(?:\\s+Optional\\s+([A-Za-z_][A-Za-z_0-9]*))?(?:\\s+Sampler\\s+([A-Za-z]+)\\s+([A-Za-z]+)\\s+([A-Za-z]+))?$");
            if (!match.Success) throw new FormatException("InputTexture requires Property \"Target\" Attachment [Optional BoolProperty].");
            result = current with { TextureInputs = [..current.TextureInputs,new ShaderAttachmentInput { Property = match.Groups[1].Value, Target = match.Groups[2].Value, Attachment = match.Groups[3].Value, Availability = match.Groups[4].Success ? match.Groups[4].Value : null, Sampler = match.Groups[5].Success ? new ForgeSamplerOptions { Filter = StateEnum<ForgeSamplerFilter>(match.Groups[5].Value), AddressU = StateEnum<ForgeSamplerAddressMode>(match.Groups[6].Value), AddressV = StateEnum<ForgeSamplerAddressMode>(match.Groups[7].Value) } : null }] };
            return true;
        }
        if (tokens[0] is "InputColor" or "InputIds")
        {
            var match = Regex.Match(value,"^\"([^\"]+)\"(?:\\s+(\\d+))?$");
            if (!match.Success) throw new FormatException("InputColor requires a quoted target and optional attachment index.");
            var attachment = match.Groups[2].Success ? uint.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture) : 0;
            result = tokens[0] == "InputIds" ? current with { InputIds = match.Groups[1].Value, InputIdsIndex = attachment } : current with { InputColor = match.Groups[1].Value, InputColorIndex = attachment };
            return true;
        }
        return !ReferenceEquals(result,current);
    }

    private static void WriteTarget(StringBuilder builder, ShaderRenderTargetDefinition target)
    {
        builder.AppendLine($"    RenderTarget \"{target.Name}\"\n    {{");
        if (target.ColorNames.Length > 0) builder.AppendLine($"        ColorNames {string.Join(" ",target.ColorNames)}");
        if (target.External) builder.AppendLine("        External On");
        builder.AppendLine(target.Width == 0 ? "        Size Viewport" : $"        Size {target.Width} {target.Height}");
        builder.AppendLine(target.ScaleY is { } y
            ? FormattableString.Invariant($"        Scale {target.Scale:R} {y:R}")
            : FormattableString.Invariant($"        Scale {target.Scale:R}"));
        if (target.RelativeTo is { } reference) builder.AppendLine($"        RelativeTo \"{reference}\"");
        builder.AppendLine($"        ColorFormats {(target.ColorFormats.Count == 0 ? "None" : string.Join(" ",target.ColorFormats))}");
        builder.AppendLine($"        DepthFormat {target.DepthFormat}\n        Samples {target.Samples}\n        Storage {(target.Storage ? "On" : "Off")}\n    }}");
    }

    private static void WriteExecution(StringBuilder builder, ShaderPassExecution execution)
    {
        for (var index = 0; index < execution.ColorAttachments.Length; index++)
        {
            var c = execution.ColorAttachments[index];
            // Emit both clear representations by selecting the destination format at runtime; UInt is needed only for nonzero integer clears.
            var integer = c.ClearUintX != 0 || c.ClearUintY != 0 || c.ClearUintZ != 0 || c.ClearUintW != 0;
            builder.AppendLine(integer ? $"        ColorAttachment {index} {c.Load} {c.Store} UInt {c.ClearUintX} {c.ClearUintY} {c.ClearUintZ} {c.ClearUintW}" : FormattableString.Invariant($"        ColorAttachment {index} {c.Load} {c.Store} {c.ClearColor.X:R} {c.ClearColor.Y:R} {c.ClearColor.Z:R} {c.ClearColor.W:R}"));
        }
        foreach (var input in execution.TextureInputs)
            builder.AppendLine($"        InputTexture {input.Property} \"{input.Target}\" {input.Attachment}{(input.Availability is null ? "" : " Optional " + input.Availability)}{(input.Sampler is null ? "" : $" Sampler {input.Sampler.Filter} {input.Sampler.AddressU} {input.Sampler.AddressV}")}");
        if (execution.Scope != ShaderPassScope.Automatic) builder.AppendLine($"        Scope {execution.Scope}");
        if (execution.After is not null) builder.AppendLine($"        After \"{execution.After}\"");
        builder.AppendLine($"        Target \"{execution.Target}\"\n        Order {execution.Order}\n        Draw {execution.Draw}");
        if (execution.Draw == ShaderPassDrawMode.Compute)
        {
            builder.AppendLine($"        OutputColor {execution.OutputColorIndex}\n        Threads {execution.ThreadsX} {execution.ThreadsY} {execution.ThreadsZ}");
            builder.AppendLine(execution.DispatchAuto ? "        Dispatch Auto" : $"        Dispatch {execution.GroupsX} {execution.GroupsY} {execution.GroupsZ}");
        }
        if (execution.InputColor is not null) builder.AppendLine($"        InputColor \"{execution.InputColor}\" {execution.InputColorIndex}");
        if (execution.InputIds is not null) builder.AppendLine($"        InputIds \"{execution.InputIds}\" {execution.InputIdsIndex}");
        if (execution.InputDepth is not null) builder.AppendLine($"        InputDepth \"{execution.InputDepth}\"");
        builder.AppendLine($"        ColorLoad {execution.ColorLoad}\n        DepthLoad {execution.DepthLoad}\n        StencilLoad {execution.StencilLoad}");
        builder.AppendLine($"        ColorStore {execution.ColorStore}\n        DepthStore {execution.DepthStore}\n        StencilStore {execution.StencilStore}");
        builder.AppendLine(FormattableString.Invariant($"        ClearDepth {execution.ClearDepth:R}\n        ClearStencil {execution.ClearStencil}"));
    }
}
