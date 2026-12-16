using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;
using IgdrasilEngine.RuneTooling.Semantics;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneLanguageSyntaxTests
{
    [Test]
    public void IncompleteShaderBodiesStillOfferOnlyAvailableGeneratedSymbols()
    {
        var text=RuneLanguageTestSource.Basic;
        text=text[..text.LastIndexOf("\"\"\"",StringComparison.Ordinal)];
        var source=new RuneSourceText("untitled:partial",text);
        var syntax=RuneSyntaxAnalyzer.Analyze(source);
        Assert.That(syntax.Diagnostics.Any(item=>item.Code=="RUNE1001"),Is.True);
        var completion=RuneEditorFeatures.Complete(syntax,source.Position(text.Length));
        Assert.That(completion.Any(item=>item.Label=="RuneProjection"),Is.True);
        Assert.That(completion.Single(item => item.Label == "RuneTime").Detail, Is.EqualTo("float RuneTime"));
        Assert.That(completion.Single(item => item.Label == "RuneDeltaTime").Detail, Is.EqualTo("float RuneDeltaTime"));
        Assert.That(completion.Single(item => item.Label == "RuneFrameIndex").Detail, Is.EqualTo("uint RuneFrameIndex"));
        Assert.That(completion.Any(item=>item.Label=="RuneStore"),Is.False);
    }
    [Test]
    public void FullscreenDepthWritesRemainLegalAndDescriptorAliasesAreConditionalWarnings()
    {
        var valid=RuneLanguageTestSource.Basic.Replace("MissingIdentifier","1").Replace("DepthWrite Off","DepthWrite On");
        Assert.That(RuneSemanticAnalyzer.Analyze(RuneSyntaxAnalyzer.Analyze(new("untitled:depth",valid))).Any(item=>item.Severity==RuneDiagnosticSeverity.Error),Is.False);
        var alias=valid.Replace("float4 main", "[[vk::binding(1,0)]] Sampler2D ExplicitColor;\n            float4 main");
        var diagnostics=RuneSemanticAnalyzer.Analyze(RuneSyntaxAnalyzer.Analyze(new("untitled:alias",alias)));
        Assert.That(diagnostics.Any(item=>item.Code=="RUNE2300"&&item.Severity==RuneDiagnosticSeverity.Warning),Is.True);
        Assert.That(diagnostics.Any(item=>item.Severity==RuneDiagnosticSeverity.Error),Is.False);
    }
    [TestCase(true)]
    [TestCase(false)]
    public void VolumeBuiltInsFollowThePassDepthInput(bool hasDepth)
    {
        var text = RuneLanguageTestSource.Basic
            .Replace("Float Gain = 1", """
                UInt VolumeDepthEncoding = 0
                UIntTexture2D VolumeIntervals0 = ""
                UIntTexture2D VolumeIntervals1 = ""
                UIntTexture2D VolumeIntervals2 = ""
                UIntTexture2D VolumeIntervals3 = ""
                UIntTexture2D VolumeIntervals4 = ""
                UIntTexture2D VolumeDescriptors = ""
                """)
            .Replace("DepthTest Off", hasDepth ? "DepthTexture On" + Environment.NewLine + "        DepthTest Off" : "DepthTest Off")
            .Replace("MissingIdentifier", "RuneGetVolumeDescriptor(0).VolumeID");
        var source = new RuneSourceText("untitled:volume.rune", text);
        var syntax = RuneSyntaxAnalyzer.Analyze(source);
        var position = source.Position(text.IndexOf("RuneGetVolumeDescriptor", StringComparison.Ordinal) + 2);
        var items = RuneEditorFeatures.Complete(syntax, position);
        using var assertions = Assert.EnterMultipleScope();
        Assert.That(items.Any(item => item.Label == "RuneGetVolumeDescriptor"), Is.EqualTo(hasDepth));
        Assert.That(items.Any(item => item.Label == "RuneGetVolumeDescriptorCount"), Is.EqualTo(hasDepth));
        Assert.That(items.Any(item => item.Label == "RuneGetVolumeInterval"), Is.EqualTo(hasDepth));
        Assert.That(items.Any(item => item.Label == "RuneGetVolumeRay"), Is.EqualTo(hasDepth));
        Assert.That(items.Any(item => item.Label == "RuneVolumeOverflowed"), Is.EqualTo(hasDepth));
        if (hasDepth)
        {
            Assert.That(items.Single(item => item.Label == "RuneVolumeDescriptor").Kind, Is.EqualTo(22));
            Assert.That(RuneEditorFeatures.Hover(syntax, position), Does.Contain("RuneVolumeDescriptor RuneGetVolumeDescriptor(uint descriptorIndex)"));
        }
    }

    [TestCase("diffuse.rune")]
    [TestCase("lit.rune")]
    [TestCase("ssr-effect.rune")]
    [TestCase("sscs-effect.rune")]
    [TestCase("unlit.rune")]
    [TestCase("compute.rune")]
    public void ExistingShaderDocumentsAreAcceptedWithoutInitializingGraphics(string name)
    {
        var path=Path.Combine(AppContext.BaseDirectory,"Assets","Rune",name);
        var syntax=RuneSyntaxAnalyzer.Analyze(new(new Uri(path).AbsoluteUri,File.ReadAllText(path)));
        Assert.That(syntax.Diagnostics,Is.Empty);
        Assert.That(RuneSemanticAnalyzer.Analyze(syntax).Where(item=>item.Severity==RuneDiagnosticSeverity.Error),Is.Empty);
    }
    [Test]
    public void Utf16RangesAndCommentsRemainLossless()
    {
        var source=new RuneSourceText("untitled:unicode","// 🚀\r\nShader \"https://example.test/Shader\"\r\n{\r\n}");
        Assert.That(source.Position(source.Text.IndexOf("Shader",StringComparison.Ordinal)),Is.EqualTo(new RunePosition(1,0)));
        var lexical=RuneLexer.Scan(source);
        Assert.That(lexical.Tokens.Count(item=>item.Kind==RuneTokenKind.Comment),Is.EqualTo(1));
        Assert.That(lexical.Tokens.Any(item=>item.Kind==RuneTokenKind.String&&item.Text.Contains("https://")),Is.True);
    }
    [Test]
    public void EnumCompletionAndOutlineUseTheActualBlock()
    {
        var text=""""
            Shader "Outline"
            {
                RenderTarget "Scene"
                {
                    External On
                }
                Pass "Apply"
                {
                    Draw Fullscreen
                    DepthTest Off
                    DepthWrite Off
                    DepthCompare Less
                    InputColor "Scene"
                    Fragment = """
                        float4 main(float2 uv:TEXCOORD0):SV_Target { return RuneSampleColor(uv); }
                    """
                }
            }
            """";
        var source=new RuneSourceText("untitled:outline",text);var syntax=RuneSyntaxAnalyzer.Analyze(source);
        var position=source.Position(text.IndexOf("DepthCompare",StringComparison.Ordinal)+"DepthCompare ".Length);
        var items=RuneEditorFeatures.Complete(syntax,position);
        Assert.That(items.Any(item=>item.Label=="Less"),Is.True);
        Assert.That(items.Any(item=>item.Label=="Shader"),Is.False);
        var resource=RuneEditorFeatures.Complete(syntax,source.Position(text.IndexOf("InputColor",StringComparison.Ordinal)+"InputColor ".Length));
        Assert.That(resource.Any(item=>item.Label=="Scene"),Is.True);
        var symbols=RuneSymbolProvider.Flatten(RuneSymbolProvider.GetSymbols(syntax)).ToArray();
        Assert.That(symbols.Any(item=>item.Category=="Stage"&&item.Name=="Fragment"),Is.True);
        Assert.That(symbols.Any(item=>item.Category=="Pass"&&item.Name=="Apply"),Is.True);
        var shader=RuneEditorFeatures.Complete(syntax,source.Position(text.IndexOf("return RuneSampleColor",StringComparison.Ordinal)));
        Assert.That(shader.Any(item=>item.Label=="RuneSampleColor"),Is.True);
        Assert.That(shader.Any(item=>item.Label=="RuneStore"),Is.False,"Compute-only built-ins cannot leak into fragment completion.");
    }
    [Test]
    public void BindingCollisionsAndBadValuesAreDetectedWithoutGraphics()
    {
        var source=""""
            Shader "InvalidValues"
            {
                Properties
                {
                    Float Gain = nope
                    Float Gain = 1
                }
                Pass "Apply"
                {
                    Draw Fullscreen
                    DepthTest Off
                    DepthWrite Off
                    Fragment = """
                    float4 main():SV_Target { return 1; }
                    """
                }
            }
            """";
        var diagnostics=RuneSemanticAnalyzer.Analyze(RuneSyntaxAnalyzer.Analyze(new("untitled:values",source)));
        Assert.That(diagnostics.Any(item=>item.Code=="RUNE2001"),Is.True);
        Assert.That(diagnostics.Any(item=>item.Code=="RUNE2002"),Is.True);
    }
}
