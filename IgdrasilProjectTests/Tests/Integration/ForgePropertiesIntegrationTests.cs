namespace IgdrasilProjectTests.Tests.Integration;

[TestFixture]
[NonParallelizable]
public class ForgePropertiesIntegrationTests
{
    // [Test]
    // public void TextureAttributesRejectIncompatibleViewsWithoutReplacingTheRetainedBinding()
    // {
    //     if(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC"))) Assert.Ignore("Requires the native Forge integration environment.");
    //     using var context=IgdrasilEngine.Engine.Bifrost.Forge.ForgeContext.CreateVulkan(true);
    //     using var window=context.OpenWindow(new() {Width=32,Height=32,Title="Property texture attributes"});
    //     var shader=IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax.RuneShaderDefinition.Parse(IgdrasilProjectTests.Tests.Unit.RunePropertyAttributeTests.Shader("[SRGB] [NoMipmaps] Texture2D Albedo=\"\""));
    //     using var parameters=new IgdrasilEngine.Engine.Bifrost.Forge.ForgeParameters(shader.Properties);
    //     using var srgb=context.CreateTexture(1,1,[128,128,128,255],true);
    //     using var linear=context.CreateTexture(1,1,[128,128,128,255],false);
    //     parameters.SetTexture("Albedo",srgb);
    //     var version=typeof(IgdrasilEngine.Engine.Bifrost.Forge.ForgeParameters).GetProperty("Version",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
    //     var before=version.GetValue(parameters);
    //     Assert.Throws<IgdrasilEngine.Engine.Bifrost.Primitives.Shaders.ShaderPropertyValidationException>((Action)(()=>parameters.SetTexture("Albedo",linear)));
    //     Assert.That(version.GetValue(parameters),Is.EqualTo(before));
    //     var retained=(IgdrasilEngine.Engine.Bifrost.Forge.ForgeTexture?[])typeof(IgdrasilEngine.Engine.Bifrost.Forge.ForgeParameters).GetField("_textures",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(parameters)!;
    //     Assert.That(retained[0]!.ColorFormat,Is.EqualTo(IgdrasilEngine.Engine.Bifrost.Forge.ForgeRenderTargetColorFormat.Rgba8Srgb));
    // }
    [Test]
    public void NamedPropertiesTexturesMatricesAndSnapshotsReachGraphicsAndCompute()
    {
        var compiler = Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if (string.IsNullOrWhiteSpace(compiler) || !File.Exists(compiler)) Assert.Ignore("Requires IGDRASIL_TEST_SLANGC and Vulkan validation layers.");
        ForgePropertiesScenario.Run(compiler!);
    }
    [Test]
    public void TextualEnumsReachMaterialsComputeAndPrecompiledPipelines()
    {
        var compiler=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if(string.IsNullOrWhiteSpace(compiler)||!File.Exists(compiler)) Assert.Ignore("Requires the native Forge integration environment.");
        ForgePropertiesScenario.Run(compiler!,true);
    }
}
