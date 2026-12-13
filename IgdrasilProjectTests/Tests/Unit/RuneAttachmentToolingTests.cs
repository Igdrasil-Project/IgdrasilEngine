using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Semantics;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneAttachmentToolingTests
{
    private const string Text = """"
        Shader "Attachments"
        {
        Properties
        {
        Texture2D Normals = ""
        Bool HasNormals = false
        Float Weight = 1
        }
        RenderTarget "Scene"
        {
        ColorFormats Rgba8 Rgba16Float
        ColorNames Color Normal
        DepthFormat None
        External On
        }
        RenderTarget "Other"
        {
        ColorFormats Rgba8 Rgba16Float
        ColorNames Color Normal
        DepthFormat None
        External On
        }
        Pass "Show"
        {
        Draw Fullscreen
        Target Window
        DepthTest Off
        DepthWrite Off
        InputTexture Normals "Scene" Normal Optional HasNormals Sampler Nearest ClampToEdge ClampToEdge
        Vertex = """
        float4 main(float3 position : POSITION) : SV_Position { return float4(position,1); }
        """
        Fragment = """
        float4 main(float2 uv : TEXCOORD0) : SV_Target { return Normals.Sample(uv) * Weight; }
        """
        }
        }
        """";

    [TestCase("InputTexture ", "Normals", "Weight")]
    [TestCase("InputTexture Normals ", "Scene", "Weight")]
    [TestCase("InputTexture Normals \"Scene\" ", "Normal", "HasNormals")]
    [TestCase("InputTexture Normals \"Scene\" Normal Optional ", "HasNormals", "Weight")]
    [TestCase("InputTexture Normals \"Scene\" Normal Sampler ", "Nearest", "HasNormals")]
    [TestCase("InputTexture Normals \"Scene\" Normal Sampler Nearest ", "ClampToEdge", "Nearest")]
    [TestCase("InputTexture Normals \"Scene\" Normal Sampler Nearest ClampToEdge ", "Repeat", "Normal")]
    [TestCase("ColorAttachment 0 ", "Clear", "Store")]
    [TestCase("ColorAttachment 0 Clear ", "Store", "Clear")]
    [TestCase("ColorAttachment 0 Clear Store ", "UInt", "Normal")]
    public void IncompleteDeclarationsCompleteTheCurrentArgument(string line, string expected, string unrelated)
    {
        var text = Text.Replace("InputTexture Normals \"Scene\" Normal Optional HasNormals Sampler Nearest ClampToEdge ClampToEdge", line);
        var syntax = Parse(text);
        var position = syntax.Source.Position(text.IndexOf(line, StringComparison.Ordinal) + line.Length);
        var labels = RuneEditorFeatures.Complete(syntax, position).Select(item => item.Label).ToArray();
        Assert.That(labels, Does.Contain(expected));
        Assert.That(labels, Does.Not.Contain(unrelated));
    }

    [Test]
    public void AttachmentRenameIsScopedAndIncludesOnlyItsNamedReferences()
    {
        var syntax = Parse(Text);
        Assert.That(syntax.Diagnostics, Is.Empty);
        var index = new RuneNavigationIndex(syntax);
        var normal = index.Symbols.Single(item => item.Category == "Attachment" && item.Name == "Normal" && item.Owner == "Scene");
        Assert.That(normal.References, Has.Count.EqualTo(1));
        Assert.That(index.At(normal.References[0].Start), Is.SameAs(normal));
        Assert.That(RuneEditorFeatures.Hover(syntax, normal.References[0].Start), Does.Contain("SV_Target1, Rgba16Float"));
        var renamed = Apply(syntax.Source, index.Rename(normal, "WorldNormal"));
        Assert.That(renamed, Does.Contain("ColorNames Color WorldNormal"));
        Assert.That(renamed, Does.Contain("ColorNames Color Normal"));
        Assert.That(renamed, Does.Contain("\"Scene\" WorldNormal Optional"));
        Assert.That(Parse(renamed).Diagnostics, Is.Empty);
        Assert.Throws<ArgumentException>((Action)(() => index.Rename(normal, "Color")));
        Assert.Throws<ArgumentException>((Action)(() => index.Rename(normal, "not an identifier")));
    }

    [Test]
    public void InputPropertiesAvailabilityAndTargetParticipateInNavigation()
    {
        var syntax = Parse(Text);
        var index = new RuneNavigationIndex(syntax);
        var flag = index.Symbols.Single(item => item.Category == "Property" && item.Name == "HasNormals");
        Assert.That(flag.References, Has.Count.EqualTo(1));
        Assert.That(Apply(syntax.Source, index.Rename(flag, "Available")), Does.Contain("Optional Available Sampler"));
        var texture = index.Symbols.Single(item => item.Category == "Property" && item.Name == "Normals");
        Assert.That(texture.References, Has.Count.EqualTo(2));
        var target = index.Symbols.Single(item => item.Category == "RenderTarget" && item.Name == "Scene");
        Assert.That(target.References, Has.Count.EqualTo(1));
        Assert.That(Apply(syntax.Source, index.Rename(target, "Geometry")), Does.Contain("InputTexture Normals \"Geometry\" Normal"));
    }

    [Test]
    public void SharedRuntimeValidationRejectsInvalidAttachmentContracts()
    {
        Assert.That(RuneSemanticAnalyzer.Analyze(Parse(Text)).Any(item => item.Severity == RuneDiagnosticSeverity.Error), Is.False);
        foreach (var invalid in new[]
        {
            Text.Replace("\"Scene\" Normal Optional HasNormals", "\"Scene\" Missing"),
            Text.Replace("Optional HasNormals", "Optional Weight"),
            Text.Replace("InputTexture Normals", "InputTexture Weight"),
            Text.Replace("ColorNames Color Normal", "ColorNames Color Color")
        })
            Assert.That(RuneSemanticAnalyzer.Analyze(Parse(invalid)).Any(item => item.Severity == RuneDiagnosticSeverity.Error), Is.True, invalid);
    }

    private static RuneSyntaxResult Parse(string text) => RuneSyntaxAnalyzer.Analyze(new("untitled:attachments.rune", text));
    private static string Apply(RuneSourceText source, IReadOnlyList<RuneTextEdit> edits)
    {
        var text = source.Text;
        foreach (var edit in edits.OrderByDescending(item => source.Offset(item.Range.Start)))
        {
            var start = source.Offset(edit.Range.Start);
            var end = source.Offset(edit.Range.End);
            text = text[..start] + edit.NewText + text[end..];
        }
        return text;
    }
}
