using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture, Category("RuneSerialization")]
public class RuneBinaryMetadataTests
{
    private static byte[] Header() => [3,2,35,7,0,0,1,0,0,0,0,0,1,0,0,0,0,0,0,0];
    private static SpirVShaderDefinition Source() => new SpirVShaderDefinition("Test/Portable",
        [new(ShaderPropertyType.Float, "Gain", "0.5"), new(ShaderPropertyType.StorageBuffer, "InstanceData", "\"\"")],
        [new(ShaderBindingSourceKind.Property, "Gain", "Exposure")],
        [new("Write", [ShaderStageDefinition.FromSpirV(ShaderType.VertexShader, Header(), "main"),
            ShaderStageDefinition.FromSpirV(ShaderType.FragmentShader, Header(), "main")],
            new ShaderRenderState { DepthTest = false, DepthWrite = false },
            new ShaderPassExecution { Draw = ShaderPassDrawMode.Fullscreen, Target = "Output" }),
         new("Read", [ShaderStageDefinition.FromSpirV(ShaderType.VertexShader, Header()),
            ShaderStageDefinition.FromSpirV(ShaderType.FragmentShader, Header())],
            new ShaderRenderState { DepthTest = false, DepthWrite = false },
            new ShaderPassExecution { Draw = ShaderPassDrawMode.Fullscreen, InputColor = "Output", After = "Write" })],
        [new("Output", [ForgeRenderTargetColorFormat.Rgba8], ForgeRenderTargetDepthFormat.None)])
        .CopyInstanceMetadata(new Metadata());

    private sealed class Metadata : IShaderDefinitionSource
    {
        public string Name => "Metadata";
        public IReadOnlyList<ShaderPropertyDefinition> Properties => [];
        public IReadOnlyList<ShaderBindingDefinition> Bindings => [];
        public IReadOnlyList<ShaderPassDefinition> Passes => [];
        public IReadOnlyList<ShaderScript> Scripts => [];
        public IReadOnlyList<RuneInstanceSchema> InstanceSchemas { get; } = [
            new("Test/A", 7, [new(ShaderPropertyType.Float, "Density", "0.25"), new(ShaderPropertyType.Vector3, "Tint", "(1, 0, 0)")]),
            new("Test/B", 9, [new(ShaderPropertyType.UInt, "Index", "6")])];
        public IReadOnlyList<RuneLinkedImplementation> LinkedImplementations { get; } = [new("Evaluate", "Test::A::Value", 2), new("Evaluate", "Test::B::Value", 5)];
    }

    private static SpirVShaderDefinition RoundTrip(SpirVShaderDefinition source)
    {
        var id = Guid.NewGuid();
        var bundle = new AssetBundle();
        bundle.Serialize(id, source);
        var serializer = new AssetBundleBinarySerializer();
        var restored = serializer.Deserialize(serializer.Serialize(bundle))!;
        return (SpirVShaderDefinition)restored.Deserialize(id)!;
    }

    [Test]
    public void BinaryRoundTripPreservesShaderAndPassMetadata()
    {
        var source = Source();
        var restored = RoundTrip(source);
        Assert.That(restored.Name, Is.EqualTo(source.Name));
        Assert.That(restored.Properties, Is.EqualTo(source.Properties));
        Assert.That(restored.Bindings, Is.EqualTo(source.Bindings));
        Assert.That(restored.RenderTargets, Is.EqualTo(source.RenderTargets));
        Assert.That(restored.Passes.Select(p => p.Name), Is.EqualTo(source.Passes.Select(p => p.Name)));
        for (var i = 0; i < source.Passes.Count; i++)
        {
            var expected = source.Passes[i]; var actual = restored.Passes[i];
            Assert.That(actual.RenderState, Is.EqualTo(expected.RenderState));
            Assert.That(actual.Execution, Is.EqualTo(expected.Execution));
            Assert.That(actual.Stages.Count, Is.EqualTo(expected.Stages.Count));
            for (var j = 0; j < expected.Stages.Count; j++)
            {
                Assert.That(actual.Stages[j].Type, Is.EqualTo(expected.Stages[j].Type));
                Assert.That(actual.Stages[j].Language, Is.EqualTo(ShaderSourceLanguage.SpirV));
                Assert.That(actual.Stages[j].EntryPoint, Is.EqualTo(expected.Stages[j].EntryPoint));
                Assert.That(actual.Stages[j].SpirV, Is.EqualTo(expected.Stages[j].SpirV));
                Assert.That(actual.Stages[j].Code, Is.Null.Or.Empty);
            }
        }
        Assert.That(new ForgeRenderPipelinePlan(restored).Passes.Select(p => p.Name), Is.EqualTo(new[] { "Write", "Read" }));
    }

    [Test]
    public void BinaryRoundTripPreservesInstanceSchemasAndDispatchIds()
    {
        var source = Source(); var restored = RoundTrip(source);
        Assert.That(restored.InstanceSchemas.Count, Is.EqualTo(source.InstanceSchemas.Count));
        for (var i = 0; i < source.InstanceSchemas.Count; i++)
        {
            var expected = source.InstanceSchemas[i]; var actual = restored.InstanceSchemas[i];
            Assert.That(actual.Module, Is.EqualTo(expected.Module));
            Assert.That(actual.Tag, Is.EqualTo(expected.Tag));
            Assert.That(actual.Properties, Is.EqualTo(expected.Properties));
            Assert.That(new ForgeRuneInstanceLayout(actual).WordCount, Is.EqualTo(new ForgeRuneInstanceLayout(expected).WordCount));
        }
        Assert.That(restored.LinkedImplementations.Select(x => (x.Contract, x.Name, x.Id)),
            Is.EqualTo(source.LinkedImplementations.Select(x => (x.Contract, x.Name, x.Id))));
    }

    [Test]
    public void NonMainEntryPointSurvivesSerializationButForgeRejectsIt()
    {
        var source = new SpirVShaderDefinition("Test/Entry", [], [], [new("Main", [
            ShaderStageDefinition.FromSpirV(ShaderType.VertexShader, Header(), "vertexMain"),
            ShaderStageDefinition.FromSpirV(ShaderType.FragmentShader, Header())])]);
        var restored = RoundTrip(source);
        Assert.That(restored.Passes[0].Stages[0].EntryPoint, Is.EqualTo("vertexMain"));
        var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler("missing-slang-" + Guid.NewGuid());
        Assert.Throws<NotSupportedException>((Action)(() => compiler.Compile(restored, "Main")));
    }

    [Test]
    public void RestoredStagesDoNotRequireSlangExecutable()
    {
        var restored = RoundTrip(Source());
        var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler("missing-slang-" + Guid.NewGuid());
        foreach (var pass in restored.Passes)
        {
            var material = compiler.Compile(restored, pass.Name);
            Assert.That(material.Vertex.Code, Is.EqualTo(Header()));
            Assert.That(material.Fragment.Code, Is.EqualTo(Header()));
        }
    }
}
