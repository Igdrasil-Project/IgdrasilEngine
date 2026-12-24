using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneInheritanceTests
{
    private const string Base = """"
        Abstract Shader "Base"
        {
            Import "typed.runemodule"
            Requires "Medium" As "Demo::IMedium"
            Properties
            {
                Float Gain = 1
                Float Legacy = 1
            }
            Bindings
            {
                Property Gain -> MediumGain
            }
            RenderTarget "Intermediate"
            {
                ColorFormats Rgba8
            }
            Pass "Main"
            {
                Draw Fullscreen
                Fragment = """
                    float4 main() : SV_Target { RuneContracts::Medium m; return m.Density() * MediumGain; }
                """
            }
        }
        """";

    private const string Module = """"
        Module "Demo"
        {
            Source = """
                interface IMedium { float Density(); }
                struct Fog : IMedium { float Density() { return 0.1; } };
                struct Dust : IMedium { float Density() { return 0.5; } };
                struct Incompatible { float Intensity() { return 1; } };
            """
        }
        """";

    [Test]
    public void InheritsAbstractBaseAndCompilesDifferentStaticImplementations()
    {
        var derived = Shader("Variant", "base.runebase", """
            Override Property "Gain"
            Remove Property "Legacy"
            Add Property "Scale"
            Properties
            {
                Float Gain = 0.75
                Float Scale = 1
            }
            Implements "Medium" With "Demo::Fog"
            Import "./typed.runemodule"
            """);
        var definition = Parse(Shader("Final", "variant.rune", ""), derived);
        Assert.That(definition.Properties.Select(item => (item.Name, item.DefaultValue)),
            Is.EqualTo(new[] { ("Gain", "0.75"), ("Scale", "1") }));
        Assert.That(definition.Bindings.Single().TargetName, Is.EqualTo("MediumGain"));
        Assert.That(definition.RenderTargets.Single().Name, Is.EqualTo("Intermediate"));
        Assert.That(definition.Passes.Single().Name, Is.EqualTo("Main"));
        Assert.That(definition.Modules.Select(item => item.Name), Is.EqualTo(new[] { "Demo", "RuneContracts" }));
        Assert.That(definition.ToEditable("Renamed"), Does.StartWith("Shader \"Renamed\""));
        Assert.Throws<ArgumentException>((Action)(() => new ForgeRenderPipelinePlan(Parse(Base))));

        var slang = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (!File.Exists(slang)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC.");
        var compiler = VulkanShaderCompilerLibraryFactory.CreateForgeCompiler(slang);
        var fog = compiler.Compile(definition, "Main");
        var dust = compiler.Compile(Parse(Shader("Final", "variant.rune", "Implements \"Medium\" With \"Demo::Dust\""), derived), "Main");
        Assert.That(fog.Fragment.Code, Is.Not.EqualTo(dust.Fragment.Code));
        var error = Assert.Throws<ShaderCompilationException>((Action)(() =>
            compiler.Compile(Parse(Shader("Rejected", "base.runebase", "Implements \"Medium\" With \"Demo::Incompatible\"")), "Main")));
        Assert.That(error!.Message, Does.Contain("IMedium").And.Contain("Incompatible"));
    }

    [Test]
    public void RejectsCyclesAndMissingOrImplicitOverrides()
    {
        var cycle = Assert.Throws<RuneSyntaxException>((Action)(() =>
            Parse(Shader("Cycle", "variant.rune", ""), Shader("Variant", "current.rune", ""))));
        Assert.That(cycle!.Message, Does.Contain("Cyclic shader inheritance").And.Contain("variant.rune").And.Contain("current.rune"));

        var missing = Assert.Throws<RuneSyntaxException>((Action)(() => Parse(Shader("Missing", "base.runebase", ""))));
        Assert.That(missing!.Message, Does.Contain("requires an implementation").And.Contain("Medium"));

        var replacement = Assert.Throws<RuneSyntaxException>((Action)(() =>
            Parse(Shader("Invalid", "base.runebase", "Properties\n{\nFloat Gain = 3\n}"))));
        Assert.That(replacement!.Message, Does.Contain("implicit replacement").And.Contain("Gain"));

        var incompatible = Assert.Throws<RuneSyntaxException>((Action)(() =>
            Parse(Shader("Invalid", "base.runebase", "Override Property \"Gain\"\nProperties\n{\nInt Gain = 3\n}"))));
        Assert.That(incompatible!.Message, Does.Contain("Incompatible Override").And.Contain("Gain"));
    }

    [Test]
    public void ExtendsAnIncompleteBasePassAndReplacesNumericPropertiesExplicitly()
    {
        const string parent = """"
            Abstract Shader "SingleStage"
            {
                Properties
                {
                    Float Count = 2
                }
                Pass "Draw"
                {
                    DepthWrite Off
                    Vertex = """
                        float4 main(float3 position : POSITION) : SV_Position { return float4(position, 1); }
                    """
                }
            }
            """";
        const string additions = """"
            Replace Property "Count"
            Properties
            {
                Int Count = 3
            }
            Extend Pass "Draw"
            Pass "Draw"
            {
                Fragment = """
                    float4 main() : SV_Target { return float4(1,0,0,1); }
                """
            }
            """";
        var definition = Parse(Shader("Complete", "variant.rune", additions), parent);
        var pass = definition.Passes.Single();
        Assert.That(pass.Stages, Has.Count.EqualTo(2));
        Assert.That(pass.RenderState!.DepthWrite, Is.False);
        Assert.That(definition.Properties.Single().CreateDefaultValue(), Is.EqualTo(3));
    }

    private static RuneShaderDefinition Parse(string shader, string variant = "") =>
        RuneShaderDefinition.ParseWithSourceLocations(shader, Path.Combine(Path.GetTempPath(), "current.rune"),
            path => Path.GetFileName(path) switch
            {
                "base.runebase" => Base,
                "variant.rune" => variant,
                "current.rune" => shader,
                "typed.runemodule" => Module,
                _ => throw new FileNotFoundException(path)
            });

    private static string Shader(string name, string parent, string body) => $$"""
        Shader "{{name}}"
        Extends "{{parent}}"
        {
            {{body}}
        }
        """;
}
