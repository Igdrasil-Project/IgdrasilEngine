using IgdrasilEngine.Editor.Build;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneModuleTests
{
    [Test]
    public void DiamondImportsLinkOnceAndPackPortableSnapshots()
    {
        WithDirectory(root =>
        {
            var assets = Directory.CreateDirectory(Path.Combine(root, "Assets")).FullName;
            var shared = Path.Combine(assets, "common.runemodule");
            File.WriteAllText(shared, Module("Demo/Common", "", "GlobalGain"));
            File.WriteAllText(Path.Combine(assets, "left.runemodule"), Module("Demo/Left", "Import \"common.runemodule\"", "Demo::Common::Value()"));
            File.WriteAllText(Path.Combine(assets, "right.runemodule"), Module("Demo/Right", "Import \"./common.runemodule\"", "Demo::Common::Value()"));
            var path = Path.Combine(assets, "demo.rune");
            File.WriteAllText(path, Shader("Import \"left.runemodule\"\nImport \"right.runemodule\""));

            var definition = new RuneShaderDefinition(path);
            Assert.That(definition.Modules.Select(module => module.Name), Is.EqualTo(new[] { "Demo/Common", "Demo/Left", "Demo/Right" }));
            Assert.That(definition.Properties.Select(property => property.Name), Is.EqualTo(new[] { "GlobalGain" }));
            Assert.That(definition, Is.EqualTo(RuneShaderDefinition.Parse(definition.ToEditable("Demo"), path)));

            var packed = new ProjectAssetPackager().Pack(new AssetPackRequest
            {
                AssetDirectory = assets, OutputDirectory = Path.Combine(root, "packed"), RootBundleName = "root.bin"
            });
            var bundle = new AssetBundleBinarySerializer().Deserialize(File.ReadAllBytes(packed))!;
            var loaded = bundle.Guids.Select(id => bundle.Deserialize(id)).OfType<RuneShaderDefinition>().Single();
            Assert.That(loaded, Is.EqualTo(definition));
            File.Delete(shared);

            var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
            if (File.Exists(slang))
            {
                var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
                var result = compiler.Precompile(loaded);
                Assert.That(result, Is.TypeOf<SpirVShaderDefinition>());
                Assert.That(result.Passes[0].Stages, Has.Count.EqualTo(2));
            }
        });
    }

    [Test]
    public void CyclesAndNamespaceCollisionsIdentifyTheImportChain()
    {
        WithDirectory(root =>
        {
            File.WriteAllText(Path.Combine(root, "left.runemodule"), Module("Demo/Left", "Import \"right.runemodule\"", "1"));
            File.WriteAllText(Path.Combine(root, "right.runemodule"), Module("Demo/Right", "Import \"left.runemodule\"", "1"));
            var path = Path.Combine(root, "demo.rune");
            var cycle = Assert.Throws<FormatException>((Action)(() => RuneShaderDefinition.Parse(Shader("Import \"left.runemodule\""), path)));
            Assert.That(cycle!.Message, Does.Contain("Cyclic module import").And.Contain("left.runemodule").And.Contain("right.runemodule"));

            File.WriteAllText(Path.Combine(root, "left.runemodule"), Module("Demo/Repeated", "Import \"right.runemodule\"", "1"));
            File.WriteAllText(Path.Combine(root, "right.runemodule"), Module("Demo/Repeated", "", "2"));
            var conflict = Assert.Throws<FormatException>((Action)(() => RuneShaderDefinition.Parse(Shader("Import \"left.runemodule\""), path)));
            Assert.That(conflict!.Message, Does.Contain("Duplicate module namespace 'Demo/Repeated'"));
        });
    }

    [Test]
    public void EditingAnImportedModuleChangesTheCompiledStageAndSlangReportsItsFile()
    {
        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        WithDirectory(root =>
        {
            var path = Path.Combine(root, "demo.rune");
            File.WriteAllText(path, Shader("Import \"left.runemodule\"\nImport \"right.runemodule\""));
            var module = Path.Combine(root, "left.runemodule");
            File.WriteAllText(Path.Combine(root, "right.runemodule"), Module("Demo/Right", "", "1"));
            var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
            File.WriteAllText(module, Module("Demo/Left", "", "0.5"));
            var before = compiler.Compile(new RuneShaderDefinition(path), "Forward");
            File.WriteAllText(module, Module("Demo/Left", "", "0.75"));
            var after = compiler.Compile(new RuneShaderDefinition(path), "Forward");
            Assert.That(after.Vertex.Code, Is.Not.EqualTo(before.Vertex.Code));
            Assert.That(after.Fragment.Code, Is.Not.EqualTo(before.Fragment.Code));
            File.WriteAllText(module, Module("Demo/Left", "", "UndefinedModuleSymbol"));
            var error = Assert.Throws<IgdrasilEngine.Engine.Bifrost.Shaders.Compilation.ShaderCompilationException>(
                (Action)(() => compiler.Compile(new RuneShaderDefinition(path), "Forward")));
            Assert.That(error!.Message, Does.Contain("left.runemodule").And.Contain("UndefinedModuleSymbol"));
        });
    }

    [TestCase("Demo::First", " At 8", "conflicting IDs")]
    [TestCase("Demo::Second", " At 7", "reserved by both")]
    [TestCase("Demo::First", " At 7", null)]
    [TestCase("Demo::Second", "", null)]
    public void ContractIdsAreSharedAndExplicitReservationsAreConsistent(string secondType, string at, string? error)
    {
        var source = $$""""
            Shader "Test/SharedIds"
            {
                Requires "First" As "Demo::ITest"
                Dispatch "First" Takes "uint" Returns "uint" Calls "Run"
                Requires "Second" As "Demo::ITest"
                Dispatch "Second" Takes "uint" Returns "uint" Calls "Run"
                Implements "Second" With "{{secondType}}"{{at}}
                Implements "First" With "Demo::First" At 7
                Pass "Test"
                {
                    Draw Fullscreen
                    Fragment = """
                        float4 main() : SV_Target { return 0; }
                    """
                }
            }
            """";
        if (error is not null)
        {
            Assert.That(Assert.Catch<FormatException>((Action)(() => RuneShaderDefinition.Parse(source)))!.Message,
                Does.Contain(error));
            return;
        }

        var definition = RuneShaderDefinition.Parse(source);
        Assert.That(definition.LinkedImplementations.Single(link => link.Contract == "First").Id, Is.EqualTo(7u));
        Assert.That(definition.LinkedImplementations.Single(link => link.Contract == "Second").Id,
            Is.EqualTo(secondType == "Demo::First" ? 7u : 0u));
    }

    private static void WithDirectory(Action<string> action)
    {
        var root = Path.Combine(Path.GetTempPath(), "rune-modules-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { action(root); }
        finally { Directory.Delete(root, true); }
    }

    private static string Module(string name, string imports, string value) => $$""""
        Module "{{name}}"
        {
            {{imports}}
            {{(name == "Demo/Common" ? "Properties\n    {\n        Float GlobalGain = 1\n    }" : "")}}
            Source = """
                float Value() { return {{value}}; }
            """
        }
        """";

    private static string Shader(string imports) => $$""""
        Shader "Demo"
        {
            {{imports}}
            Pass "Forward"
            {
                Vertex = """
                    float4 main(float3 p : POSITION) : SV_Position { return float4(p * Demo::Left::Value(), 1); }
                """
                Fragment = """
                    float4 main() : SV_Target { return float4(Demo::Left::Value(), Demo::Right::Value(), 0, 1); }
                """
            }
        }
        """";
}
