using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.Mathematics.Matrices;

namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture, NonParallelizable, Category("RuneGpu")]
public class RuneInstanceLifecycleTests
{
    private ForgeContext _context = null!;
    private ForgeWindow _window = null!;
    private bool _loggingInitialized;
    private ForgeRenderPipeline _pipeline = null!;
    private DirectoryInfo _directory = null!;
    private readonly ConcurrentQueue<string> _errors = new();
    private const string A = "Test::A::Value";
    private const string B = "Test::B::Value";

    [SetUp]
    public void Setup()
    {
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Set IGDRASIL_TEST_SLANGC and provide native Vulkan Forge.");
        _errors.Clear();
        _directory = Directory.CreateTempSubdirectory("rune-lifecycle-");
        ForgeLogging.SetCallback(m => { if (m.Level >= ForgeLogLevel.Error) _errors.Enqueue(m.Message); });
        _loggingInitialized = true;
        try
        {
            File.WriteAllText(Path.Combine(_directory.FullName, "a.runemodule"), """"
                Module "Test/A"
                {
                    InstanceProperties
                    {
                        Float Density = 0.25
                    }
                    Source = """
                        interface IValue { float Evaluate(uint index); }
                        struct Value : IValue {
                            float Evaluate(uint index) {
                                InstanceProperties p;
                                return TryGetInstanceProperties(index, p) ? p.Density : 0;
                            }
                        };
                    """
                }
                """");
            File.WriteAllText(Path.Combine(_directory.FullName, "b.runemodule"), """"
                Module "Test/B"
                {
                    Import "a.runemodule"
                    InstanceProperties
                    {
                        Float Density = 0.5
                    }
                    Source = """
                        struct Value : Test::A::IValue {
                            float Evaluate(uint index) {
                                InstanceProperties p;
                                return TryGetInstanceProperties(index, p) ? p.Density : 0;
                            }
                        };
                    """
                }
                """");
            var shader = RuneShaderDefinition.Parse(""""
                Shader "Test/Lifecycle"
                {
                    Import "b.runemodule"
                    Requires "Evaluate" As "Test::A::IValue"
                    Dispatch "Evaluate" Takes "uint" Returns "float" Calls "Evaluate"
                    Implements "Evaluate" With "Test::A::Value" At 2
                    Implements "Evaluate" With "Test::B::Value" At 5
                    Properties
                    {
                        UInt Row = 0
                        UInt Kind = 2
                    }
                    RenderTarget "Output"
                    {
                        ColorFormats Rgba8
                    }
                    Pass "Read"
                    {
                        Draw Fullscreen
                        Target "Output"
                        DepthTest Off
                        DepthWrite Off
                        Fragment = """
                            float4 main() : SV_Target {
                                float value;
                                bool ok = RuneContracts::Evaluate(Kind, Row, value);
                                return float4(value, ok ? 1 : 0, 0, 1);
                            }
                        """
                    }
                }
                """", Path.Combine(_directory.FullName, "test.rune"));
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
            var compiled = compiler.Precompile(shader);
            _context = ForgeContext.CreateVulkan(true);
            _window = _context.OpenWindow(new() { Width = 32, Height = 32, Title = "Rune lifecycle" });
            _pipeline = _context.CreateRenderPipeline(compiled,
                VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(Path.Combine(_directory.FullName, "missing-slang")));
        }
        catch { Cleanup(); throw; }
    }

    [TearDown]
    public void Cleanup()
    {
        try { _pipeline?.Dispose(); }
        finally
        {
            try { _window?.Dispose(); }
            finally
            {
                try { _context?.Dispose(); }
                finally
                {
                    if (_loggingInitialized) ForgeLogging.SetCallback(null);
                    _loggingInitialized = false;
                    _directory?.Delete(true);
                    _directory = null!; _pipeline = null!; _window = null!; _context = null!;
                }
            }
        }
        Assert.That(_errors, Is.Empty);
    }

    [Test]
    public void ModuleAndContractInstancesHaveIndependentDefaults()
    {
        using var a = _pipeline.CreateInstance(A, "Evaluate");
        using var b = _pipeline.CreateModuleInstance("Test/A");
        Assert.That(a.Implementation!.Id, Is.EqualTo(2u));
        Assert.That(b.Implementation, Is.Null);
        Assert.That(a.InstanceIndex, Is.Not.EqualTo(b.InstanceIndex));
        a.SetFloat("Density", 0.9f);
        Assert.That(b.Get<float>("Density"), Is.EqualTo(0.25f));
        a.Reset();
        Assert.That(a.Get<float>("Density"), Is.EqualTo(0.25f));
    }

    [Test]
    public void FreedSlotIsReusedWithNewDefaultsAndDoubleDisposeIsHarmless()
    {
        using var a = _pipeline.CreateInstance(A);
        using var survivor = _pipeline.CreateInstance(A);
        var index = a.InstanceIndex;
        a.SetFloat("Density", 0.9f);
        a.Dispose();
        a.Dispose();
        using var b = _pipeline.CreateInstance(B);
        using var next = _pipeline.CreateInstance(A);
        Assert.That(b.InstanceIndex, Is.EqualTo(index));
        Assert.That(next.InstanceIndex, Is.Not.EqualTo(index));
        Assert.That(next.InstanceIndex, Is.Not.EqualTo(survivor.InstanceIndex));
        Assert.That(b.Get<float>("Density"), Is.EqualTo(0.5f));
        Assert.That(survivor.Get<float>("Density"), Is.EqualTo(0.25f));
    }

    [Test]
    public void InvalidNamesAndTypesAreRejectedWithoutMutation()
    {
        using var a = _pipeline.CreateInstance(A);
        Assert.Throws<KeyNotFoundException>((Action)(() => _pipeline.CreateInstance("Missing")));
        Assert.Throws<KeyNotFoundException>((Action)(() => _pipeline.CreateInstance(A, "Missing")));
        Assert.Throws<KeyNotFoundException>((Action)(() => _pipeline.CreateModuleInstance("Missing")));
        Assert.Throws<KeyNotFoundException>((Action)(() => a.SetFloat("Missing", 1)));
        Assert.Throws<ArgumentException>((Action)(() => a.Set("Density", 1)));
        Assert.Throws<ArgumentException>((Action)(() => a.Get<int>("Density")));
        Assert.That(a.Get<float>("Density"), Is.EqualTo(0.25f));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DisposedInstanceCannotBeUsed(bool disposePipeline)
    {
        using var a = _pipeline.CreateInstance(A);
        if (disposePipeline) _pipeline.Dispose(); else a.Dispose();
        Assert.Throws<ObjectDisposedException>((Action)(() => a.Get<float>("Density")));
        Assert.Throws<ObjectDisposedException>((Action)(() => a.SetFloat("Density", 1)));
        Assert.Throws<ObjectDisposedException>((Action)(() => a.Reset()));
        Assert.Throws<ObjectDisposedException>((Action)(() => { _ = a.InstanceIndex; }));
        Assert.DoesNotThrow((Action)a.Dispose);
    }

    [Test]
    public void InstanceMutationIsForbiddenDuringExecution()
    {
        using var a = _pipeline.CreateInstance(A);
        _pipeline.EnterExecution();
        try
        {
            Assert.Throws<InvalidOperationException>((Action)(() => a.SetFloat("Density", 1)));
            Assert.Throws<InvalidOperationException>((Action)(() => a.Reset()));
            Assert.Throws<InvalidOperationException>((Action)(() => a.Dispose()));
            Assert.Throws<InvalidOperationException>((Action)(() => _pipeline.CreateInstance(A)));
        }
        finally { _pipeline.LeaveExecution(); }
        Assert.That(a.Get<float>("Density"), Is.EqualTo(0.25f));
    }

    [Test]
    public void VolumeTracksLiveInstanceAndRejectsModuleOnlyInstance()
    {
        using var a = _pipeline.CreateInstance(A);
        using var module = _pipeline.CreateModuleInstance("Test/A");
        var volume = ForgeVolume.FromInstance(1, FMatrix4x4.Identity, new(default, 1), a);
        Assert.That(volume.Medium, Is.EqualTo(new RuneMediumInstance(2, a.InstanceIndex)));
        Assert.Throws<InvalidOperationException>((Action)(() => ForgeVolume.FromInstance(2, FMatrix4x4.Identity, new(default, 1), module)));
        a.Dispose();
        Assert.Throws<ObjectDisposedException>((Action)(() => { _ = volume.Medium; }));
        volume.Medium = new(5, 0);
        Assert.That(volume.Medium, Is.EqualTo(new RuneMediumInstance(5, 0)));
    }

    [Test]
    public void GpuReadbackTracksUpdatesResetReleaseAndSchemaReuse()
    {
        using var a = _pipeline.CreateInstance(A);
        var index = a.InstanceIndex;
        Check(2, index, 64, 255);
        a.SetFloat("Density", 0.75f);
        Check(2, index, 191, 255);
        a.Reset();
        Check(2, index, 64, 255);
        Check(99, index, 0, 0);
        a.Dispose();
        Check(2, index, 0, 255);
        using var b = _pipeline.CreateInstance(B);
        Assert.That(b.InstanceIndex, Is.EqualTo(index));
        Check(2, index, 0, 255);
        Check(5, index, 128, 255);
        Check(5, uint.MaxValue, 0, 255);

        void Check(uint kind, uint row, byte red, byte green)
        {
            _pipeline.Parameters.SetUInt("Kind", kind);
            _pipeline.Parameters.SetUInt("Row", row);
            using var frame = _window.BeginFrame() ?? throw new InvalidOperationException("No frame acquired.");
            _pipeline.Execute(frame, 8, 8);
            frame.Present();
            var pixels = _pipeline.ReadColorRgba8("Output");
            Assert.That(pixels.Length, Is.EqualTo(8 * 8 * 4));
            for (var i = 0; i < pixels.Length; i += 4)
            {
                Assert.That(pixels[i], Is.EqualTo(red).Within(1));
                Assert.That(pixels[i + 1], Is.EqualTo(green));
                Assert.That(pixels[i + 2], Is.Zero);
                Assert.That(pixels[i + 3], Is.EqualTo(255));
            }
        }
    }
}
