using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class LinkerTests
{
    private static RuneLinkedProgram Link(string text, params (string Name, string Text)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "RuneLinkerTests", "root.rune");
        var sources = files.ToDictionary(f => Path.Combine(Path.GetDirectoryName(root)!, f.Name), f => f.Text);
        return RuneLinker.Link(RuneSemanticAnalyzer.Analyze(root, new RuneSourceText(root, text),
            path => new RuneSourceText(path, sources[path])));
    }

    private const string Pass = "Pass \"Main\" {\nDraw Fullscreen\nFragment = \"\"\"\nfloat4 main() { return 1; }\n\"\"\"\n}";
    private static string Shader(string members) => "Shader \"Test\" {\n" + members + "\n" + Pass + "\n}";
    private static void Success(RuneLinkedProgram result) => Assert.That(result.IsSuccess, Is.True,
        string.Join("\n", result.Diagnostics.Select(d => d.Message)));

    [Test]
    public void MissingDependencyReportsOwner()
    {
        var result = Link(Shader("Import \"missing.runemodule\""));
        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Diagnostics.Any(d => d.Code == "RUNE3003" && Path.GetFileName(d.Path) == "root.rune"), Is.True);
    }

    [Test]
    public void CyclicImportsAreRejected()
    {
        var result = Link(Shader("Import \"a.runemodule\""),
            ("a.runemodule", "Module \"A\" { Import \"b.runemodule\" }"),
            ("b.runemodule", "Module \"B\" { Import \"a.runemodule\" }"));
        Assert.That(result.Diagnostics.Any(d => d.Code == "RUNE3002"), Is.True);
    }

    [Test]
    public void DuplicatePropertiesAreRejected()
    {
        var result = Link(Shader("Properties {\nFloat Gain = 1\nFloat Gain = 2\n}"));
        Assert.That(result.Diagnostics.Any(d => d.Code == "RUNE3005"), Is.True);
    }

    [Test]
    public void InheritedPropertyOverrideRetainsDerivedProvenance()
    {
        var result = Link("Shader \"Child\" Extends \"base.runebase\" {\nOverride Property \"Gain\"\nProperties { Float Gain = 2 }\n}",
            ("base.runebase", "Abstract Shader \"Base\" {\nProperties { Float Gain = 1 }\n" + Pass + "\n}"));
        Success(result);
        var property = result.Components.Single(c => c.Kind == "Property" && c.Name == "Gain");
        Assert.That(Path.GetFileName(property.Parts.Single().Path), Is.EqualTo("root.rune"));
        Assert.That(result.Components.Count(c => c.Kind == "Pass"), Is.EqualTo(1));
    }

    [Test]
    public void GeneratedVertexDoesNotReceiveUserModules()
    {
        var result = Link(Shader("Import \"a.runemodule\""),
            ("a.runemodule", "Module \"A\" {\nFragment = \"\"\"\nfloat F() { return 1; }\n\"\"\"\n}"));
        Success(result);
        var vertex = result.Stages.Single(s => s.Stage == "Vertex");
        Assert.That(vertex.IsGenerated, Is.True);
        Assert.That(vertex.Modules, Is.Empty);
        Assert.That(result.Stages.Single(s => s.Stage == "Fragment").Modules.Single().Sources, Has.Count.EqualTo(1));
    }

    [Test]
    public void TransitiveModulesAreDeduplicated()
    {
        var result = Link(Shader("Import \"a.runemodule\"\nImport \"b.runemodule\""),
            ("a.runemodule", "Module \"A\" { Import \"b.runemodule\" }"),
            ("b.runemodule", "Module \"B\" {}"));
        Success(result);
        Assert.That(result.Modules.Select(m => m.Name), Is.EquivalentTo(new[] { "A", "B" }));
        Assert.That(result.Stages.Single(s => s.Stage == "Fragment").Modules.Select(m => m.Module.Name), Is.EqualTo(new[] { "B", "A" }));
    }
}
