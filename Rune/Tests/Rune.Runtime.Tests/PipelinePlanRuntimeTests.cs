using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class PipelinePlanRuntimeTests
{
    private const string Fragment = "Fragment = \"\"\"\n float4 main() : SV_Target { return float4(1); }\n \"\"\"";
    private static string Pass(string name, string directives) =>
        $"Pass \"{name}\" {{\n Draw Fullscreen\n {directives}\n {Fragment}\n }}\n";
    private static ForgeRenderPipelinePlan Plan(string body) =>
        new(RuneShaderDefinition.Parse("Shader \"Test/Plan\" {\n" + body + "\n}"));
    private const string Target = "RenderTarget \"Buffer\" {\n ColorFormats Rgba8\n DepthFormat None\n }\n";
    private const string Write = "Target \"Buffer\"\n DepthTest Off\n DepthWrite Off";
    private const string Read = "Target Window\n InputColor \"Buffer\"";

    [Test]
    public void DeclarationOrderIsStableWithoutDependencies()
    {
        var plan = Plan(Pass("First", "Target Window") + Pass("Second", "Target Window"));
        Assert.That(plan.Passes.Select(p => p.Name), Is.EqualTo(new[] { "First", "Second" }));
    }

    [Test]
    public void WriterBeforeReaderProducesValidSchedule()
    {
        var plan = Plan(Target + Pass("Write", Write) + Pass("Read", Read));
        Assert.That(plan.Passes.Select(p => p.Name), Is.EqualTo(new[] { "Write", "Read" }));
        Assert.That(plan.RenderTargets.Single().Name, Is.EqualTo("Buffer"));
    }

    [Test]
    public void ExplicitDependencyReordersReaderAfterWriter()
    {
        var plan = Plan(Target + Pass("Read", Read + "\n After \"Write\"") + Pass("Write", Write));
        Assert.That(plan.Passes.Select(p => p.Name), Is.EqualTo(new[] { "Write", "Read" }));
    }

    [Test]
    public void ReadBeforeStoreIsRejected()
    {
        Assert.Throws<ArgumentException>((Action)(() => Plan(Target + Pass("Read", Read) + Pass("Write", Write))));
    }

    [Test]
    public void MissingTargetIsRejected()
    {
        Assert.Throws<ArgumentException>((Action)(() => Plan(Pass("Write", Write))));
    }

    [Test]
    public void SamplingOwnOutputIsRejected()
    {
        Assert.Throws<ArgumentException>((Action)(() => Plan(Target + Pass("Write", Write + "\n InputColor \"Buffer\""))));
    }

    [Test]
    public void DepthTestWithoutDepthAttachmentIsRejected()
    {
        Assert.Throws<ArgumentException>((Action)(() => Plan(Target + Pass("Write", "Target \"Buffer\"\n DepthTest On\n DepthWrite Off"))));
    }
}
