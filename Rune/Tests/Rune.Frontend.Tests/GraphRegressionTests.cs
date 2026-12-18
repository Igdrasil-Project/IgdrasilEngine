using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.Core.LanguageServices;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class GraphRegressionTests
{
    private static string PathFor(string name) => Path.Combine(Path.GetTempPath(), "RuneGraphRegression", name);
    private const string Pass = "Pass \"Main\" {\nDraw Fullscreen\nFragment = \"\"\"\nfloat4 main() : SV_Target { return 1; }\n\"\"\"\n}";
    private static string Shader(string members) => "Shader \"Root\" {\n" + members + "\n" + Pass + "\n}";
    private static RuneWorkspace Workspace(params (string Name, string Text)[] files)
    {
        var disk = files.ToDictionary(f => PathFor(f.Name), f => f.Text);
        return new RuneWorkspace(p => disk.TryGetValue(p, out var text) ? text : throw new FileNotFoundException(p));
    }
    private static RuneLinkedProgram Success(RuneWorkspace w)
    {
        var linked = w.Analyze(PathFor("root.rune")).Linked;
        Assert.That(linked.IsSuccess, Is.True, string.Join("\n", linked.Diagnostics));
        return linked;
    }

    [Test]
    public void DiamondImportsHaveOneSharedModuleBeforeBothConsumers()
    {
        var w = Workspace(("root.rune", Shader("Import \"a.runemodule\"\nImport \"b.runemodule\"")),
            ("a.runemodule", "Module \"A\" { Import \"shared.runemodule\" }"),
            ("b.runemodule", "Module \"B\" { Import \"shared.runemodule\" }"),
            ("shared.runemodule", "Module \"Shared\" { InstanceProperties { Float Density = 1 } }"));
        var linked = Success(w);
        var names = linked.Stages.Single(s => s.Stage == "Fragment").Modules.Select(m => m.Module.Name).ToArray();
        Assert.That(names, Is.EquivalentTo(new[] { "Shared", "A", "B" }));
        Assert.That(Array.IndexOf(names, "Shared"), Is.LessThan(Array.IndexOf(names, "A")));
        Assert.That(Array.IndexOf(names, "Shared"), Is.LessThan(Array.IndexOf(names, "B")));
        Assert.That(linked.InstanceSchemas.Single().Module, Is.EqualTo("Shared"));
    }

    [Test]
    public void TransitiveOverlayInvalidatesBothRootsButNotIndependentRoot()
    {
        var w = Workspace(("root.rune", Shader("Import \"a.runemodule\"")),
            ("other.rune", Shader("Import \"a.runemodule\"")), ("independent.rune", Shader("")),
            ("a.runemodule", "Module \"A\" { Import \"shared.runemodule\" }"),
            ("shared.runemodule", "Module \"Shared\" {}"));
        var root = w.Analyze(PathFor("root.rune"));
        var other = w.Analyze(PathFor("other.rune"));
        var independent = w.Analyze(PathFor("independent.rune"));
        w.Update(PathFor("shared.runemodule"), "Module \"Shared\" { InstanceProperties { Float Density = 1 } }");
        Assert.That(w.Analyze(PathFor("root.rune")), Is.Not.SameAs(root));
        Assert.That(w.Analyze(PathFor("other.rune")), Is.Not.SameAs(other));
        Assert.That(w.Analyze(PathFor("independent.rune")), Is.SameAs(independent));
        Assert.That(Success(w).InstanceSchemas.Single().Module, Is.EqualTo("Shared"));
        w.Close(PathFor("shared.runemodule"));
        Assert.That(Success(w).InstanceSchemas, Is.Empty);
    }

    [Test]
    public void MissingDependencyCanBeRestoredByOverlay()
    {
        var w = Workspace(("root.rune", Shader("Import \"missing.runemodule\"")));
        Assert.That(w.Analyze(PathFor("root.rune")).Linked.IsSuccess, Is.False);
        w.Update(PathFor("missing.runemodule"), "Module \"Recovered\" {}");
        Assert.That(Success(w).Stages.Single(s => s.Stage == "Fragment").Modules.Single().Module.Name, Is.EqualTo("Recovered"));
        w.Close(PathFor("missing.runemodule"));
        Assert.That(w.Analyze(PathFor("root.rune")).Linked.IsSuccess, Is.False);
    }

    [Test]
    public void ImportCycleCanBeRepairedWithoutReopeningRoot()
    {
        var w = Workspace(("root.rune", Shader("Import \"a.runemodule\"")),
            ("a.runemodule", "Module \"A\" { Import \"b.runemodule\" }"),
            ("b.runemodule", "Module \"B\" { Import \"a.runemodule\" }"));
        Assert.That(w.Analyze(PathFor("root.rune")).Linked.IsSuccess, Is.False);
        w.Update(PathFor("b.runemodule"), "Module \"B\" {}");
        Assert.That(Success(w).Stages.Single(s => s.Stage == "Fragment").Modules.Select(m => m.Module.Name), Is.EqualTo(new[] { "B", "A" }));
    }

    [Test]
    public void ThreeLevelInheritanceRetainsOriginalPassProvenance()
    {
        var w = Workspace(("root.rune", "Shader \"Root\" Extends \"middle.runebase\" {}"),
            ("middle.runebase", "Abstract Shader \"Middle\" Extends \"base.runebase\" {}"),
            ("base.runebase", "Abstract Shader \"Base\" {\n" + Pass + "\n}"));
        var linked = Success(w);
        Assert.That(linked.Stages.Single(s => s.Stage == "Fragment").Source!.Path, Is.EqualTo(PathFor("base.runebase")));
        Assert.That(linked.Stages.Single(s => s.Stage == "Vertex").IsGenerated, Is.True);
    }
}
