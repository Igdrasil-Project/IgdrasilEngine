using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Lexer;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.Core.LanguageServices;
using SynLex.SyntacticAnalysis;
using Kind = IgdrasilEngine.RuneTooling.Core.Lexer.RuneLexer.Kind;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class FrontendTests
{
    private static RuneSourceText Source(string text) => new("test.rune", text);
    private static IEnumerable<AbstractSyntaxTree> Walk(AbstractSyntaxTree node)
    {
        yield return node;
        foreach (var child in node.Branches)
            foreach (var nested in Walk(child)) yield return nested;
    }

    [Test]
    public void Utf16TokenSpansPreserveCommentsAndQuotedUrls()
    {
        var source = Source("// 🚀\r\nShader \"https://example.test/Shader\"\r\n{}");
        var tokens = RuneLexer.Tokenize(source).Tokens!;
        Assert.That(tokens.Count(t => t.Type == (int)Kind.Comment), Is.EqualTo(1));
        var shader = tokens.Single(t => t.Content == "Shader");
        Assert.That(source.Position(shader.Offset), Is.EqualTo(new RunePosition(1, 0)));
        Assert.That(tokens.Single(t => t.Type == (int)Kind.String).Content, Is.EqualTo("\"https://example.test/Shader\""));
        foreach (var token in tokens)
            Assert.That(source.Text.Substring(token.Offset, token.Length), Is.EqualTo(token.Content));
    }

    [TestCase("Shader \"X\" { Pass { Fragment = \"\"\"\nfloat4 main()", "RUNE1001")]
    [TestCase("Shader \"X\" { /* unfinished", "RUNE1002")]
    [TestCase("Shader \"unfinished", "RUNE1003")]
    public void UnclosedConstructsProduceDiagnostics(string text, string code)
    {
        var result = RuneParser.Parse(Source(text));
        Assert.That(result.Diagnostics.Any(d => d.Code == code), Is.True);
        Assert.That(result.Ast, Is.Not.Null);
    }

    [TestCase(" ")]
    [TestCase("\r\n")]
    public void ExtendsSupportsBothHeaderLayouts(string separator)
    {
        var result = RuneParser.Parse(Source("Shader \"Child\"" + separator + "Extends \"base.runebase\"\n{}"));
        Assert.That(result.Diagnostics, Is.Empty);
        var extends = Walk(result.Ast).Single(n => n.Token.Type == (int)RuneSyntaxKind.Extends);
        Assert.That(extends.Branches.Last().Token.Content, Is.EqualTo("\"base.runebase\""));
    }

    [TestCase("Vertex")]
    [TestCase("Fragment")]
    [TestCase("Geometry")]
    [TestCase("Compute")]
    public void StageBlocksPreserveImportsAndEmbeddedSource(string stage)
    {
        var text = "Module \"Test\"\n{\nInstanceProperties { Float Density = 1 }\n" + stage +
            " {\nImport \"math.runemodule\"\nSource = \"\"\"\nfloat F() { return 1; }\n\"\"\"\n}\n}";
        var result = RuneParser.Parse(Source(text));
        Assert.That(result.Diagnostics, Is.Empty);
        var nodes = Walk(result.Ast).ToArray();
        Assert.That(nodes.Count(n => n.Token.Type == (int)RuneSyntaxKind.InstanceProperties), Is.EqualTo(1));
        var block = nodes.Single(n => n.Token.Type == (int)RuneSyntaxKind.StageBlock);
        Assert.That(block.Branches.First().Token.Content, Is.EqualTo(stage));
        Assert.That(Walk(block).Any(n => n.Token.Type == (int)RuneSyntaxKind.Import), Is.True);
        Assert.That(Walk(block).Single(n => n.Token.Type == (int)Kind.EmbeddedSource).Token.Content, Does.Contain("float F() { return 1; }"));
    }

    [Test]
    public void MissingBraceRetainsPropertyAndRecoveryPosition()
    {
        const string text = "Shader \"X\" { Properties { Float Gain = 1 }";
        var result = RuneParser.Parse(Source(text));
        Assert.That(result.IsSuccess, Is.False);
        Assert.That(Walk(result.Ast).Any(n => n.Token.Type == (int)RuneSyntaxKind.Property), Is.True);
        Assert.That(result.Recovery.Missing.Any(m => m.Literal == "}" && m.Offset == text.Length), Is.True);
    }

    [TestCase("")]
    [TestCase("Shader \"X\" { Properties { = = = } }")]
    [TestCase("Shader \"X\" { Pass { { { } }")]
    public void InvalidInputReturnsBoundedDiagnosticSpans(string text)
    {
        var result = RuneParser.Parse(Source(text));
        Assert.That(result.IsSuccess, Is.False);
        foreach (var d in result.Diagnostics)
        {
            Assert.That(d.Offset, Is.InRange(0, text.Length));
            Assert.That(d.Length, Is.InRange(0, text.Length - d.Offset));
        }
    }

    [TestCase("diffuse.rune")]
    [TestCase("lit.rune")]
    [TestCase("ssr-effect.rune")]
    [TestCase("sscs-effect.rune")]
    [TestCase("unlit.rune")]
    [TestCase("compute.rune")]
    public void ExistingShaderFixturesParseWithoutGraphics(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Rune", name);
        var result = RuneParser.Parse(new RuneSourceText(path, File.ReadAllText(path)));
        Assert.That(result.Diagnostics, Is.Empty, string.Join("\n", result.Diagnostics));
    }

    [Test]
    public void WorkspaceReusesSyntaxUntilDocumentChanges()
    {
        var path = Path.GetFullPath("test.rune");
        var workspace = new RuneWorkspace(_ => throw new InvalidOperationException("Unexpected disk read"));
        workspace.Update(path, "Shader \"A\" {}");
        var first = workspace.Syntax(path);
        Assert.That(workspace.Syntax(path), Is.SameAs(first));
        workspace.Update(path, "Shader \"B\" {}");
        var second = workspace.Syntax(path);
        Assert.That(second, Is.Not.SameAs(first));
        Assert.That(second.IsSuccess, Is.True);
    }
}
