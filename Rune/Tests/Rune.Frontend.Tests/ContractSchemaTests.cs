using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ContractSchemaTests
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

    private const string Requirement = "Requires \"Field\" As \"Demo::IField\"";
    private const string Dispatch = "Dispatch \"Field\" Takes \"Demo::Input\" Returns \"Demo::Output\" Calls \"Evaluate\"";
    private static string Choice(string type, string suffix = "") => $"Implements \"Field\" With \"Demo::{type}\"{suffix}";
    private static string Dynamic(params string[] choices) => string.Join("\n", new[] { Requirement, Dispatch }.Concat(choices));

    [Test]
    public void StaticContractResolvesOneImplementation()
    {
        var result = Link(Shader(Requirement + "\n" + Choice("Linear")));
        Success(result);
        Assert.That(result.Contracts.Single().Interface, Is.EqualTo("Demo::IField"));
        Assert.That(result.Contracts.Single().Dispatch, Is.Null);
        Assert.That(result.Implementations.Single().Type, Is.EqualTo("Demo::Linear"));
    }

    [Test]
    public void MissingImplementationRejected() => Assert.That(Link(Shader(Requirement)).IsSuccess, Is.False);

    [Test]
    public void MultipleStaticImplementationsRejected() => Assert.That(Link(Shader(Requirement + "\n" + Choice("A") + "\n" + Choice("B"))).IsSuccess, Is.False);

    [Test]
    public void ExplicitIdRequiresDispatcher() => Assert.That(Link(Shader(Requirement + "\n" + Choice("A", " At 0"))).IsSuccess, Is.False);

    [Test]
    public void UnknownContractRejected() => Assert.That(Link(Shader(Choice("A"))).IsSuccess, Is.False);

    [Test]
    public void DuplicateExplicitIdRejected() => Assert.That(Link(Shader(Dynamic(Choice("A", " At 2"), Choice("B", " At 2")))).IsSuccess, Is.False);

    [Test]
    public void DuplicateImplementationTypeRejected() => Assert.That(Link(Shader(Dynamic(Choice("A", " At 2"), Choice("A", " At 3")))).IsSuccess, Is.False);

    [Test]
    public void AutomaticIdsSkipReservedIdsAndIgnoreDeclarationOrder()
    {
        var choices = new[] { Choice("Z", " At 0"), Choice("B"), Choice("A"), Choice("Y", " At 2") };
        foreach (var order in new[] { choices, choices.Reverse().ToArray() })
        {
            var result = Link(Shader(Dynamic(order)));
            Success(result);
            Assert.That(result.Implementations.Select(c => (c.Type, c.Id)), Is.EquivalentTo(new[] { ("Demo::A", 1u), ("Demo::B", 3u), ("Demo::Y", 2u), ("Demo::Z", 0u) }));
        }
    }

    [Test]
    public void AbstractRequirementResolvedByChild()
    {
        var result = Link("Shader \"Child\" Extends \"base.runebase\" {\n" + Choice("A") + "\n}",
            ("base.runebase", "Abstract Shader \"Base\" {\n" + Requirement + "\n" + Pass + "\n}"));
        Success(result);
        Assert.That(Path.GetFileName(result.Contracts.Single().Requirement.Path), Is.EqualTo("base.runebase"));
        Assert.That(Path.GetFileName(result.Implementations.Single().Declaration.Path), Is.EqualTo("root.rune"));
    }

    [Test]
    public void SchemaTagsStableAcrossImportOrder()
    {
        var a = ("a.runemodule", "Module \"A\" { InstanceProperties { Float Density = 1 } }");
        var b = ("b.runemodule", "Module \"B\" { InstanceProperties { Float Density = 2 } }");
        foreach (var imports in new[] { "Import \"a.runemodule\"\nImport \"b.runemodule\"", "Import \"b.runemodule\"\nImport \"a.runemodule\"" })
        {
            var result = Link(Shader(imports), a, b);
            Success(result);
            Assert.That(result.InstanceSchemas.Select(x => (x.Module, x.Tag)), Is.EquivalentTo(new[] { ("A", 1u), ("B", 2u) }));
            Assert.That(result.InstanceSchemas.All(x => x.Properties.Single().Name == "Density"), Is.True);
        }
    }

    [Test]
    public void TransitiveInstanceSchemaDeduplicated()
    {
        var result = Link(Shader("Import \"a.runemodule\"\nImport \"b.runemodule\""),
            ("a.runemodule", "Module \"A\" { Import \"b.runemodule\" }"),
            ("b.runemodule", "Module \"B\" { InstanceProperties { Float Density = 1 } }"));
        Success(result);
        Assert.That(result.InstanceSchemas.Single().Module, Is.EqualTo("B"));
    }

    [Test]
    public void DuplicateInstancePropertyRejected()
    {
        var result = Link(Shader("Import \"a.runemodule\""), ("a.runemodule", "Module \"A\" { InstanceProperties {\nFloat Density = 1\nFloat Density = 2\n} }"));
        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Diagnostics.Any(d => d.Code == "RUNE3005" && Path.GetFileName(d.Path) == "a.runemodule" && d.Length > 0), Is.True);
    }
}
