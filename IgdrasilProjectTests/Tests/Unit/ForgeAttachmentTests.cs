using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ForgeAttachmentTests
{
    internal const string Source = """"
        Shader "Routes"
        {
            Properties
            {
                Texture2D Normals = "black"
                Bool HasNormals = false
            }
            RenderTarget "Scene"
            {
                External On
                ColorFormats Rgba8 Rgba16Float
                ColorNames Color Normal
            }
            RenderTarget "Output"
            {
                DepthFormat None
            }
            Pass "Read"
            {
                Draw Fullscreen
                Target "Output"
                InputTexture Normals "Scene" Normal Optional HasNormals Sampler Nearest ClampToEdge Repeat
                ColorAttachment 0 Clear Store 0.1 0.2 0.3 1
                DepthTest Off
                DepthWrite Off
                Fragment = """
                float4 main(float2 uv : TEXCOORD0) : SV_Target { return Normals.SampleLevel(uv,0); }
                """
            }
        }
        """";

    [Test]
    public void NamesOperationsAndRoutesRoundTripByValue()
    {
        var parsed = RuneShaderDefinition.Parse(Source);
        var copy = RuneShaderDefinition.Parse(parsed.ToString());
        Assert.That(copy,Is.EqualTo(parsed));
        Assert.That(copy.RenderTargets,Is.EqualTo(parsed.RenderTargets));
        Assert.That(copy.Passes[0].Execution,Is.EqualTo(parsed.Passes[0].Execution));
        Assert.That(copy.ToString(),Is.EqualTo(parsed.ToString()));
        Assert.That(copy.RenderTargets[0].GetColorIndex("Normal"),Is.EqualTo(1));
        Assert.That(copy.Passes[0].Execution!.TextureInputs[0].Sampler!.AddressV,Is.EqualTo(ForgeSamplerAddressMode.Repeat));
        Assert.That(new ForgeRenderPipelinePlan(copy).Passes.Count,Is.EqualTo(1));
        Assert.That(copy.Passes[0].Execution!.ToPassOptions(),Is.EqualTo(parsed.Passes[0].Execution!.ToPassOptions()));
    }

    [TestCase("ColorNames Color Normal","ColorNames Color Color")]
    [TestCase("ColorNames Color Normal","ColorNames Color")]
    public void DuplicateOrIncompleteAttachmentNamesAreRejected(string oldText,string replacement)
    {
        Assert.That((Action)(() => { _ = RuneShaderDefinition.Parse(Source.Replace(oldText,replacement,StringComparison.Ordinal)); }),Throws.Exception);
    }

    [TestCase("Normal Optional HasNormals Sampler", "Missing Sampler")]
    [TestCase("Optional HasNormals", "Optional MissingFlag")]
    [TestCase("Texture2D Normals", "UIntTexture2D Normals")]
    [TestCase("Target \"Output\"", "Target \"Scene\"")]
    public void InvalidRequiredNamesTypesFlagsAndFeedbackHaveDiagnostics(string oldText,string replacement)
    {
        Assert.That((Action)(() => { _ = new ForgeRenderPipelinePlan(RuneShaderDefinition.Parse(Source.Replace(oldText,replacement,StringComparison.Ordinal))); }),Throws.Exception);
    }

    [Test]
    public void OptionalExternalNameCanBeAbsentFromTheRequiredSubset()
    {
        var parsed = RuneShaderDefinition.Parse(Source.Replace("Rgba8 Rgba16Float","Rgba8",StringComparison.Ordinal).Replace("ColorNames Color Normal","ColorNames Color",StringComparison.Ordinal));
        Assert.That((Action)(() => { _ = new ForgeRenderPipelinePlan(parsed); }),Throws.Nothing);
    }

    [Test]
    public void ExistingMinimalForwardTargetsNeedNoNamesOrExtraAttachments()
    {
        var options = new ForgeRenderTargetOptions(32,16);
        Assert.That((Action)(() => { options.Validate(); }),Throws.Nothing);
        Assert.That(options.ColorNames,Is.Empty);
        Assert.That(options.GetColorIndex("0"),Is.Zero);
        Assert.That((Action)(() => { _ = options.GetColorIndex("Normal"); }),Throws.ArgumentException);
    }

    [Test]
    public void DiscardedAttachmentCannotBeSampledByALaterPropertyRoute()
    {
        var parsed = RuneShaderDefinition.Parse(Source.Replace("ColorAttachment 0 Clear Store","ColorAttachment 0 Clear DontCare",StringComparison.Ordinal));
        var first = parsed.Passes[0];
        var later = new ShaderPassDefinition("Later",first.Stages,first.RenderState,new ShaderPassExecution
        { Draw=ShaderPassDrawMode.Fullscreen, TextureInputs=[new() { Property="Normals",Target="Output",Attachment="0" }] });
        var definition = new RuneShaderDefinition(parsed.Name,parsed.Properties,parsed.Bindings,[first,later],parsed.RenderTargets);
        Assert.That((Action)(() => { _ = new ForgeRenderPipelinePlan(definition); }),Throws.ArgumentException.With.Message.Contains("stored"));
    }

    [Test]
    public void MoreThanEightColorSlotsAreRejectedBeforeAllocation()
    {
        var options = new ForgeRenderTargetOptions(16,16) { ColorFormats=Enumerable.Repeat(ForgeRenderTargetColorFormat.Rgba8,9).ToArray() };
        Assert.That((Action)options.Validate,Throws.ArgumentException);
    }

    [Test]
    public void ComputeCanReadAnotherSlotOfItsTargetButCannotReadItsOutput()
    {
        var target = new ShaderRenderTargetDefinition("Data",[ForgeRenderTargetColorFormat.Rgba8,ForgeRenderTargetColorFormat.Rgba8],ForgeRenderTargetDepthFormat.None,storage:true)
        { External=true, ColorNames=["Output","Input"] };
        var parsed = RuneShaderDefinition.Parse(Source);
        var execution = new ShaderPassExecution { Draw=ShaderPassDrawMode.Compute,Target="Data",TextureInputs=[new() { Property="Normals",Target="Data",Attachment="Input" }] };
        var stage = new ShaderStageDefinition(IgdrasilEngine.Engine.Bifrost.Enums.ShaderType.ComputeShader,IgdrasilEngine.Engine.Bifrost.Shaders.Models.ShaderSourceLanguage.Rune,"main",null,"void main() { }");
        RuneShaderDefinition Definition(ShaderPassExecution value) => new("ComputeSlots",parsed.Properties,[],[new("Compute",[stage],null,value)],[target]);
        Assert.That((Action)(() => { _ = new ForgeRenderPipelinePlan(Definition(execution)); }),Throws.Nothing);
        var feedback = execution with { TextureInputs=[execution.TextureInputs[0] with { Attachment="Output" }] };
        Assert.That((Action)(() => { _ = new ForgeRenderPipelinePlan(Definition(feedback)); }),Throws.ArgumentException);
    }
}
