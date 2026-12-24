using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

public sealed partial class ForgeRenderPipeline
{
    private readonly Dictionary<(ForgeRenderTarget,uint,ForgeSamplerOptions),ForgeTexture> _attachmentViews = [];
    private ForgeTexture? _zero;
    private ForgeRenderTarget? _zeroUint;
    private ForgeTexture? _zeroUintTexture;

    internal void PrepareAttachmentFallbacks(ForgeFrame frame)
    {
        var optional = Plan.Passes.SelectMany(pass => pass.Execution?.TextureInputs ?? []).Where(input => input.Availability is not null).ToArray();
        if (optional.Length == 0) return;
        _zero ??= _context.CreateTexture(1,1,[0,0,0,0],false);
        if (!optional.Any(input => Parameters.Layout.Properties.Single(property => property.Name == input.Property).Type == ShaderPropertyType.UIntTexture2D)) return;
        _zeroUint ??= _context.CreateRenderTarget(new(1,1) { ColorFormat = ForgeRenderTargetColorFormat.Rgba32Uint, DepthFormat = ForgeRenderTargetDepthFormat.None });
        _zeroUintTexture ??= _zeroUint.GetColorTexture();
        // A tiny explicit clear per invocation remains correct if an earlier frame was cancelled.
        frame.BeginPass(_zeroUint); frame.EndPass();
        foreach (var parameters in _materials.Values.Select(material => material.Parameters).Concat(_computePrograms.Values.Select(program => program.Parameters)))
            foreach (var input in optional)
            {
                var entry = parameters.Layout.FindTexture(input.Property);
                if (entry.Property.Type == ShaderPropertyType.UIntTexture2D && parameters.Textures[entry.Texture] is null) parameters.SetTexture(input.Property,_zeroUintTexture);
            }
    }

    private void BindAttachmentInputs(ShaderPassExecution execution, ForgeParameters parameters)
    {
        foreach (var input in execution.TextureInputs)
        {
            var target = _targets[input.Target];
            var present = ForgeAttachmentNames.TryResolve(target.Options.ColorNames,target.Options.GetColorFormats().Length,input.Attachment,out var index);
            if (!present && input.Availability is null) throw new ArgumentException($"Required attachment '{input.Target}/{input.Attachment}' for '{input.Property}' is missing. Configure ColorNames/ColorFormats on the producer.");
            if (input.Availability is not null) parameters.SetBool(input.Availability,present);
            if (present)
            {
                using var texture = target.GetColorTexture(index);
                if (input.Sampler is null) parameters.SetTexture(input.Property,texture);
                else
                {
                    var key = (target,index,input.Sampler);
                    if (!_attachmentViews.TryGetValue(key,out var sampled)) _attachmentViews.Add(key,sampled = texture.WithSampler(input.Sampler));
                    parameters.SetTexture(input.Property,sampled);
                }
            }
            else parameters.SetTexture(input.Property,parameters.Layout.Properties.Single(property => property.Name == input.Property).Type == ShaderPropertyType.UIntTexture2D ? _zeroUintTexture! : _zero!);
        }
    }

    private uint ImportedColorIndex(string targetName, uint index, IReadOnlyDictionary<string,ForgeRenderTarget> resources)
    {
        var declaration = Plan.RenderTargets.Single(target => target.Name == targetName);
        return declaration.ColorNames.Length == 0 ? index : resources[targetName].Options.GetColorIndex(declaration.ColorNames[(int)index]);
    }
}
