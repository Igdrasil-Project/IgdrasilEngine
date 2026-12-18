using IgdrasilEngine.Engine.Bifrost.Enums;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class PrecompiledRuntimeTests
{
    // Header-only fixtures exercise CPU packaging, not Vulkan module validity.
    private static byte[] Header() => new byte[] {3,2,35,7, 0,0,1,0, 0,0,0,0, 1,0,0,0, 0,0,0,0};
    private static ShaderStageDefinition Stage(ShaderType type) => new(type, ShaderSourceLanguage.Slang, "main", null, "fixture");
    private static ForgeMaterialCompiler Compiler(RecordingCompiler backend) => new(new ShaderCompilerLibrary([backend]), new ShaderCompilationTarget("Vulkan", ShaderArtifactFormat.SpirV));
    private static Fixture Source() => new();

    [Test]
    public void PrecompilePreservesPassOrderAndStagePayloads()
    {
        var backend = new RecordingCompiler();
        var source = Source();
        var compiled = Compiler(backend).Precompile(source);
        Assert.That(compiled.Name, Is.EqualTo(source.Name));
        Assert.That(compiled.Passes.Select(p => p.Name), Is.EqualTo(new[] {"Forward", "Compute"}));
        Assert.That(backend.Requests.Select(r => r.Stage.Type), Is.EqualTo(new[] {ShaderType.VertexShader, ShaderType.FragmentShader, ShaderType.ComputeShader}));
        foreach (var stage in compiled.Passes.SelectMany(p => p.Stages))
        {
            Assert.That(stage.Language, Is.EqualTo(ShaderSourceLanguage.SpirV));
            Assert.That(stage.SpirV, Is.EqualTo(Header()));
            Assert.That(stage.Code, Is.Null);
            Assert.That(stage.SourcePath, Is.Null);
            Assert.That(stage.EntryPoint, Is.EqualTo("main"));
        }
        Assert.That(compiled.Scripts, Is.Empty);
        Assert.That(source.Passes[0].Stages[0].Code, Is.EqualTo("fixture"));
    }

    [Test]
    public void PrecompilePreservesRuntimeMetadata()
    {
        var source = Source();
        var compiled = Compiler(new()).Precompile(source);
        Assert.That(compiled.Properties, Is.EqualTo(source.Properties));
        Assert.That(compiled.Bindings, Is.EqualTo(source.Bindings));
        Assert.That(compiled.Passes[0].RenderState, Is.EqualTo(source.Passes[0].RenderState));
        Assert.That(compiled.Passes[1].Execution, Is.EqualTo(source.Passes[1].Execution));
        var schema = compiled.InstanceSchemas.Single();
        Assert.That(schema.Module, Is.EqualTo("Test/Medium"));
        Assert.That(schema.Tag, Is.EqualTo(7u));
        Assert.That(schema.Properties.Single().DefaultValue, Is.EqualTo("0.25"));
        var implementation = compiled.LinkedImplementations.Single();
        Assert.That(implementation.Contract, Is.EqualTo("Sample"));
        Assert.That(implementation.Name, Is.EqualTo("Test::Medium::Field"));
        Assert.That(implementation.Id, Is.EqualTo(3u));
    }

    [Test]
    public void PrecompileAlreadyCompiledIsIdempotent()
    {
        var backend = new RecordingCompiler();
        var compiler = Compiler(backend);
        var compiled = compiler.Precompile(Source());
        backend.Requests.Clear();
        Assert.That(compiler.Precompile(compiled), Is.SameAs(compiled));
        Assert.That(backend.Requests, Is.Empty);
    }

    [Test]
    public void PrecompileSkipsExistingSpirVStage()
    {
        var ready = ShaderStageDefinition.FromSpirV(ShaderType.VertexShader, Header());
        var source = new Fixture { Passes = [new ShaderPassDefinition("Mixed", [ready, Stage(ShaderType.FragmentShader)])] };
        var backend = new RecordingCompiler();
        var compiled = Compiler(backend).Precompile(source);
        Assert.That(backend.Requests.Single().Stage.Type, Is.EqualTo(ShaderType.FragmentShader));
        Assert.That(compiled.Passes.Single().Stages[0], Is.SameAs(ready));
    }

    [Test]
    public void PrecompileHonorsCancellationBeforeWork()
    {
        var backend = new RecordingCompiler();
        Assert.Throws<OperationCanceledException>((Action)(() => Compiler(backend).Precompile(Source(), cancellationToken: new CancellationToken(true))));
        Assert.That(backend.Requests, Is.Empty);
    }

    [Test]
    public void PrecompileHonorsCancellationBetweenStages()
    {
        using var cancellation = new CancellationTokenSource();
        var backend = new RecordingCompiler { OnCompile = cancellation.Cancel };
        Assert.Throws<OperationCanceledException>((Action)(() => Compiler(backend).Precompile(Source(), cancellationToken: cancellation.Token)));
        Assert.That(backend.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void PrecompileRejectsInvalidArtifactHeader()
    {
        var backend = new RecordingCompiler { Data = new byte[20] };
        Assert.Throws<ArgumentException>((Action)(() => Compiler(backend).Precompile(Source())));
        Assert.That(backend.Requests, Has.Count.EqualTo(1));
    }

    [TestCase(0)]
    [TestCase(19)]
    [TestCase(21)]
    public void InvalidSpirVLengthIsRejected(int length)
    {
        var bytes = new byte[length];
        Header().AsSpan(0, Math.Min(length, 20)).CopyTo(bytes);
        Assert.Throws<ArgumentException>((Action)(() => ShaderStageDefinition.FromSpirV(ShaderType.VertexShader, bytes)));
    }

    [Test]
    public void CompiledStageOwnsBytecodeSnapshot()
    {
        var bytes = Header();
        var stage = ShaderStageDefinition.FromSpirV(ShaderType.VertexShader, bytes, "custom");
        bytes[0] = 0;
        Assert.That(stage.SpirV, Is.EqualTo(Header()));
        Assert.That(stage.EntryPoint, Is.EqualTo("custom"));
    }

    private sealed class Fixture : IShaderDefinitionSource
    {
        public string Name => "Runtime/Fixture";
        public IReadOnlyList<ShaderPropertyDefinition> Properties { get; } = [new(ShaderPropertyType.Float, "Gain", "1")];
        public IReadOnlyList<ShaderBindingDefinition> Bindings { get; } = [];
        public IReadOnlyList<ShaderPassDefinition> Passes { get; init; } = [
            new("Forward", [Stage(ShaderType.VertexShader), Stage(ShaderType.FragmentShader)], new ShaderRenderState { DepthWrite = false }),
            new("Compute", [Stage(ShaderType.ComputeShader)], null, new ShaderPassExecution { Draw = ShaderPassDrawMode.Compute, Target = "Output", ThreadsX = 4 })];
        public IReadOnlyList<RuneInstanceSchema> InstanceSchemas { get; } = [new("Test/Medium", 7, [new(ShaderPropertyType.Float, "Density", "0.25")])];
        public IReadOnlyList<RuneLinkedImplementation> LinkedImplementations { get; } = [new("Sample", "Test::Medium::Field", 3)];
        public IReadOnlyList<ShaderScript> Scripts => [];
    }

    private sealed class RecordingCompiler : IShaderCompiler
    {
        public string Name => "Fixture";
        public string BackendName => "Vulkan";
        public int Priority => 0;
        public List<ShaderCompilationRequest> Requests { get; } = [];
        public byte[] Data { get; init; } = Header();
        public Action? OnCompile { get; init; }
        public bool CanCompile(ShaderCompilationRequest request) => true;
        public ShaderCompilationResult Compile(ShaderCompilationRequest request)
        {
            Requests.Add(request);
            OnCompile?.Invoke();
            return new(Name, request.Target, [new(request.Stage.Type, ShaderArtifactFormat.SpirV, Data, request.EntryPoint, BackendName, Name, request.Target.Profile)]);
        }
    }
}
