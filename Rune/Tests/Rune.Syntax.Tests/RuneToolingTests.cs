using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using IgdrasilEngine.RuneTooling.Core.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneToolingTests
{
    private static string Attachments => File.ReadAllText(
        Path.Combine(TestContext.CurrentContext.TestDirectory, "Assets", "Rune", "attachments.rune"));

    [Test]
    public void EmbeddedSlangErrorsDoNotHideRunePassOrStage()
    {
        var source = new RuneSourceText("test.rune", RuneLanguageTestSource.Basic);
        var parsed = RuneParser.Parse(source);
        Assert.That(parsed.Diagnostics, Is.Empty);
        var shader = RuneAstOutline.Build(source, parsed).Single();
        var pass = shader.Children.Single(node => node.Category == "Pass");
        Assert.That(pass.Name, Is.EqualTo("First"));
        Assert.That(pass.Children.Single(node => node.Category == "Stage").Name, Is.EqualTo("Fragment"));
    }

    [Test]
    public void ImportNavigatesToModuleAndBackToTheImport()
    {
        var root = Path.GetFullPath("root.rune");
        var module = Path.GetFullPath("shared.runemodule");
        var workspace = new RuneWorkspace();
        const string text = "Shader \"Root\" { Import \"shared.runemodule\" }";
        const string library = "Module \"Shared\" { InstanceProperties { Float Density = 1 } }";
        workspace.Update(root, text);
        workspace.Update(module, library);
        var symbols = workspace.Analyze(root).Symbols;
        var definition = RuneNavigation.Definition(symbols, root, text.IndexOf("shared", StringComparison.Ordinal));
        Assert.That(definition?.Document, Is.EqualTo(module));
        var reference = RuneNavigation.References(symbols, module, library.IndexOf("Shared", StringComparison.Ordinal)).Single();
        Assert.That(reference.Document, Is.EqualTo(root));
        Assert.That(text.Substring(reference.Offset, reference.Length), Is.EqualTo("\"shared.runemodule\""));
    }

    [Test]
    public void AttachmentOutlineRetainsDistinctNamedTargets()
    {
        var source = new RuneSourceText("attachments.rune", Attachments);
        var shader = RuneAstOutline.Build(source, RuneParser.Parse(source)).Single();
        var targets = shader.Children.Where(node => node.Category == "RenderTarget");
        Assert.That(targets.Select(node => node.Name), Is.EqualTo(new[] { "Scene", "Other" }));
    }

    [Test]
    public void PropertyAttributesPreserveAuthoredOrder()
    {
        var shader = RuneShaderDefinition.Parse(Attachments);
        var gloss = shader.Properties.Single(property => property.Name == "Gloss");
        Assert.That(gloss.Attributes.Select(attribute => attribute.Name), Is.EqualTo(new[] { "Range", "Tooltip" }));
    }
}
