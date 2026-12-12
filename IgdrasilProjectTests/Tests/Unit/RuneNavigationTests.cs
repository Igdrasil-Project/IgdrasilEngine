using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Semantics;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneNavigationTests
{
    private const string Text = """"
        Shader "Navigation"
        {
        Properties
        {
        Float Gain=1
        Texture2D Image = "Gain.png"
        }
        Bindings
        {
        Property Gain -> Strength
        }
        RenderTarget "Color"
        {
        ColorFormats Rgba8
        DepthFormat None
        }
        Pass "Produce"
        {
        Draw Fullscreen
        Target "Color"
        DepthTest Off
        DepthWrite Off
        Fragment = """
            // Gain Strength Color
            float4 main(float2 uv : TEXCOORD0) : SV_Target
            {
                return float4(Gain + Strength, 0, 0, 1);
            }
        """
        }
        Pass "Show"
        {
        Draw Fullscreen
        Target Window
        InputColor "Color"
        After "Produce"
        DepthTest Off
        DepthWrite Off
        Fragment = """
            float4 main(float2 uv : TEXCOORD0) : SV_Target { return RuneSampleColor(uv) * Gain; }
        """
        }
        }
        """";

    [Test]
    public void TargetsPassesPropertiesAndAliasesResolveWithoutMatchingCommentsOrStrings()
    {
        var syntax = Parse(Text);
        Assert.That(syntax.Diagnostics, Is.Empty);
        var index = new RuneNavigationIndex(syntax);
        var gain = index.Symbols.Single(item => item.Name == "Gain");
        Assert.That(gain.References.Count, Is.EqualTo(3));
        Assert.That(index.Symbols.Single(item => item.Name == "Color").References.Count, Is.EqualTo(2));
        Assert.That(index.Symbols.Single(item => item.Name == "Produce").References.Count, Is.EqualTo(1));
        var alias = index.Symbols.Single(item => item.Name == "Strength");
        Assert.That(alias.References.Count, Is.EqualTo(1));
        Assert.That(index.At(alias.References[0].Start), Is.SameAs(alias));
        Assert.That(index.At(alias.References[0].End), Is.SameAs(alias));
        Assert.That(index.Occurrence(alias, alias.References[0].End), Is.EqualTo(alias.References[0]));
        var renamed = Apply(syntax.Source, index.Rename(gain, "Exposure"));
        Assert.That(renamed, Does.Contain("Property Exposure -> Strength"));
        Assert.That(renamed, Does.Contain("// Gain Strength Color"));
        Assert.That(renamed, Does.Contain("\"Gain.png\""));
        Assert.That(Parse(renamed).Diagnostics, Is.Empty);
    }

    [TestCase("float Gain = 2; return Gain;")]
    [TestCase("#define Gain 2\nreturn Gain;")]
    [TestCase("float x = 1, Gain = 2; return Gain;")]
    public void AmbiguousSlangDoesNotProducePartialRename(string code)
    {
        var index = new RuneNavigationIndex(Parse(Text.Replace("return float4(Gain + Strength, 0, 0, 1);", code)));
        var symbol = index.Symbols.Single(item => item.Name == "Gain");
        Assert.That(symbol.RenameBlocker, Is.Not.Null);
        Assert.Throws<ArgumentException>((Action)(() => index.Rename(symbol, "Exposure")));
    }

    [TestCase("Image")]
    [TestCase("Strength")]
    [TestCase("uv")]
    [TestCase("RuneProjection")]
    [TestCase("not a name")]
    [TestCase("return")]
    [TestCase("float4")]
    public void RenameRejectsConflictsCaptureAndInvalidNames(string name)
    {
        var index = new RuneNavigationIndex(Parse(Text));
        Assert.Throws<ArgumentException>((Action)(() => index.Rename(index.Symbols.Single(item => item.Name == "Gain"), name)));
    }

    [Test]
    public void SymbolNamespacesAndDocumentsAreIndependent()
    {
        var syntax = Parse(Text.Replace("Pass \"Produce\"", "Pass \"Color\"").Replace("After \"Produce\"", "After \"Color\""));
        var index = new RuneNavigationIndex(syntax);
        Assert.That(index.Symbols.Single(item => item.Category == "RenderTarget").References.Count, Is.EqualTo(2));
        Assert.That(index.Symbols.Single(item => item.Category == "Pass" && item.Name == "Color").References.Count, Is.EqualTo(1));
        Assert.That(new RuneNavigationIndex(Parse(Text.Replace("Gain", "Other"))).Symbols.Any(item => item.Name == "Gain"), Is.False);
    }

    [TestCase("Color", "HDR Color", 3)]
    [TestCase("Produce", "New Pass", 2)]
    [TestCase("Strength", "Power", 2)]
    [TestCase("Navigation", "Effects/New", 1)]
    public void RenameUsesOnlyResolvedOccurrences(string oldName, string newName, int count)
    {
        var syntax = Parse(Text);
        var index = new RuneNavigationIndex(syntax);
        var edits = index.Rename(index.Symbols.Single(item => item.Name == oldName), newName);
        Assert.That(edits, Has.Count.EqualTo(count));
        Assert.That(Parse(Apply(syntax.Source, edits)).Diagnostics, Is.Empty);
    }

    [Test]
    public void ReferencesUseUtf16ColumnsAndSkipMemberNames()
    {
        var syntax = Parse(Text.Replace("return float4(Gain + Strength, 0, 0, 1);", "/*🚀*/ return Gain + value.Gain;"));
        var index = new RuneNavigationIndex(syntax);
        var gain = index.Symbols.Single(item => item.Name == "Gain");
        Assert.That(gain.References.Count, Is.EqualTo(3));
        var offset = syntax.Source.Text.IndexOf("return Gain", StringComparison.Ordinal) + 7;
        Assert.That(index.At(syntax.Source.Position(offset)), Is.SameAs(gain));
        Assert.That(gain.References, Does.Contain(new RuneRange(syntax.Source.Position(offset), syntax.Source.Position(offset + 4))));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FormatterIsIdempotentPreservesShaderBodiesCommentsAndLineEndings(bool crlf)
    {
        var syntax = Parse(crlf ? Text.Replace("\n", "\r\n") : Text);
        var edits = RuneFormatter.Format(syntax, 2);
        Assert.That(edits, Has.Count.EqualTo(1));
        var formatted = Apply(syntax.Source, edits);
        Assert.That(formatted, Does.Contain("  Properties"));
        Assert.That(formatted, Does.Contain("    Float Gain = 1"));
        var updated = Parse(formatted);
        Assert.That(updated.Diagnostics, Is.Empty);
        Assert.That(updated.Lexical.Tokens.Where(token => token.Kind == RuneTokenKind.EmbeddedSource).Select(token => token.Text),
            Is.EqualTo(syntax.Lexical.Tokens.Where(token => token.Kind == RuneTokenKind.EmbeddedSource).Select(token => token.Text)));
        Assert.That(RuneFormatter.Format(updated, 2), Is.Empty);
        if (crlf) Assert.That(formatted.Replace("\r\n", ""), Does.Not.Contain("\n"));
    }

    [Test]
    public void FormatterPreservesMultilineCommentsAndDoesNotRewriteIncompleteInput()
    {
        var text = Text.Replace("Properties", "/* multi\n    comment { \"x\"\n*/\nProperties");
        var formatted = Apply(Parse(text).Source, RuneFormatter.Format(Parse(text), 4, false));
        Assert.That(formatted, Does.Contain("/* multi\n    comment { \"x\"\n*/"));
        Assert.That(formatted, Does.Contain("\tProperties"));
        Assert.That(RuneFormatter.Format(Parse("Shader \"Broken\"\n{")), Is.Empty);
    }

    [TestCase("diffuse.rune")]
    [TestCase("lit.rune")]
    [TestCase("ssr-effect.rune")]
    [TestCase("sscs-effect.rune")]
    [TestCase("unlit.rune")]
    [TestCase("compute.rune")]
    public void ExistingShadersKeepTheSameModelAndEmbeddedCodeAfterFormatting(string name)
    {
        var original = Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Rune", name)));
        var formatted = Parse(Apply(original.Source, RuneFormatter.Format(original, 2)));
        Assert.That(formatted.Diagnostics, Is.Empty);
        Assert.That(formatted.Definition, Is.EqualTo(original.Definition));
    }

    private static RuneSyntaxResult Parse(string text) => RuneSyntaxAnalyzer.Analyze(new("untitled:navigation.rune", text));
    private static string Apply(RuneSourceText source, IReadOnlyList<RuneTextEdit> edits)
    {
        var result = source.Text;
        foreach (var edit in edits.OrderByDescending(item => source.Offset(item.Range.Start)))
            result = result[..source.Offset(edit.Range.Start)] + edit.NewText + result[source.Offset(edit.Range.End)..];
        return result;
    }
}
