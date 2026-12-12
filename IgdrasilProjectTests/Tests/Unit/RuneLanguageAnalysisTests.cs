using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;
using IgdrasilEngine.RuneTooling.Semantics;
using IgdrasilEngine.RuneTooling.Backends.Slang;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class RuneLanguageAnalysisTests
{
    internal const string Source = RuneLanguageTestSource.Basic;
    [Test]
    public async Task ValidStagesAreReusedWhenUnrelatedDocumentTextChanges()
    {
        var tool=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if(string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires the real Slang compiler.");
        var backend=new SlangAnalysisBackend(tool!);
        var valid=Source.Replace("MissingIdentifier","1");
        await backend.AnalyzeAsync(RuneSyntaxAnalyzer.Analyze(new("untitled:reuse",valid)),CancellationToken.None);
        var launched=backend.CompilerInvocations;
        var result=await backend.AnalyzeAsync(RuneSyntaxAnalyzer.Analyze(new("untitled:reuse","// unrelated header\n"+valid)),CancellationToken.None);
        Assert.That(result,Is.Empty);Assert.That(backend.CompilerInvocations,Is.EqualTo(launched));
    }
    [Test]
    public void GeneratedInfrastructureErrorsAreDistinguishedFromUserErrors()
    {
        var source=new RuneSourceText("untitled:generated",Source);
        var diagnostics=SlangDiagnosticMapper.Map("error[E30015]: undefined generated symbol\n --> bifrost-shaders/generated.slang:2:1\n",source,new(source.Document,12,[]));
        Assert.That(diagnostics.Single().IsGenerated,Is.True);
        Assert.That(diagnostics.Single().Document,Is.EqualTo(source.Document));
        Assert.That(diagnostics.Single().Related,Has.Count.EqualTo(1));
    }
    [Test]
    public async Task ExternalStageErrorsKeepTheirOwnDocumentIdentity()
    {
        var tool=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if(string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires the real Slang compiler.");
        var folder=Path.Combine(Path.GetTempPath(),"rune-external-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            var file=Path.Combine(folder,"vertex.slang");File.WriteAllText(file,"float4 main(float3 p:POSITION):SV_Position { return ExternalMissing; }");
            var text=""""
                Shader "ExternalStage"
                {
                    Pass "Geometry"
                    {
                        Vertex = "vertex.slang"
                        Fragment = """
                        float4 main():SV_Target { return 1; }
                        """
                    }
                }
                """";
            var source=new RuneSourceText(new Uri(Path.Combine(folder,"unsaved.rune")).AbsoluteUri,text);
            var diagnostics=await new SlangAnalysisBackend(tool!).AnalyzeAsync(RuneSyntaxAnalyzer.Analyze(source),CancellationToken.None);
            Assert.That(diagnostics.Any(item=>item.Document==new Uri(file).AbsoluteUri&&!item.IsGenerated),Is.True);
        }
        finally{Directory.Delete(folder,true);}
    }
    [TestCase("diffuse.rune")]
    [TestCase("lit.rune")]
    [TestCase("ssr-effect.rune")]
    [TestCase("sscs-effect.rune")]
    [TestCase("unlit.rune")]
    [TestCase("compute.rune")]
    public async Task ExistingShaderStagesCompileHeadlessly(string name)
    {
        var tool=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if(string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires the real Slang compiler.");
        var path=Path.Combine(AppContext.BaseDirectory,"Assets","Rune",name);
        var syntax=RuneSyntaxAnalyzer.Analyze(new(new Uri(path).AbsoluteUri,File.ReadAllText(path)));
        var diagnostics=await new SlangAnalysisBackend(tool!).AnalyzeAsync(syntax,CancellationToken.None);
        Assert.That(diagnostics.Where(item=>item.Severity==RuneDiagnosticSeverity.Error),Is.Empty,string.Join("\n",diagnostics.Select(item=>item.Message)));
    }
    [Test]
    public async Task MultiplePassNamesAndMissingSemicolonsRetainOriginalLocations()
    {
        var tool=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if(string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires the real Slang compiler.");
        var text=Source[..^1]+Source[Source.IndexOf("    Pass",StringComparison.Ordinal)..^1].Replace("\"First\"","\"FirstLong\"").Replace("MissingIdentifier","SecondIdentifier")+"}";
        var source=new RuneSourceText("untitled:multiple.rune",text);
        var backend=new SlangAnalysisBackend(tool!);
        var diagnostics=await backend.AnalyzeAsync(RuneSyntaxAnalyzer.Analyze(source),CancellationToken.None);
        var errors=diagnostics.Where(item=>item.Severity==RuneDiagnosticSeverity.Error).ToArray();
        Assert.That(errors.Any(item=>item.Range.Start==source.Position(text.IndexOf("MissingIdentifier",StringComparison.Ordinal))),Is.True);
        Assert.That(errors.Any(item=>item.Range.Start==source.Position(text.IndexOf("SecondIdentifier",StringComparison.Ordinal))),Is.True);
        text=Source.Replace("/*🚀*/ return MissingIdentifier;","return float4(1,0,0,1)"); source=new("untitled:semicolon.rune",text);
        var semicolon=await backend.AnalyzeAsync(RuneSyntaxAnalyzer.Analyze(source),CancellationToken.None);
        var line=source.Position(text.IndexOf("return float4",StringComparison.Ordinal)).Line;
        Assert.That(semicolon.Any(item=>!item.IsGenerated && item.Range.Start.Line is var actual && actual>=line && actual<=line+1),Is.True);
    }
    [Test]
    public void RecoveryUsesTheRuntimeParserAndReportsMultipleInvalidDeclarations()
    {
        var text=Source.Replace("Float Gain = 1","Float Gain = 1\n        InvalidType Bad = 1\n        AnotherInvalidType Invalid = (1,2)");
        var syntax=RuneSyntaxAnalyzer.Analyze(new("untitled:shader.rune",text));
        Assert.That(syntax.Diagnostics.Count,Is.GreaterThanOrEqualTo(2));
        Assert.That(syntax.Diagnostics.All(item=>item.Document=="untitled:shader.rune"),Is.True);
        Assert.That(syntax.Diagnostics.Select(item=>item.Range.Start.Line).Distinct().Count(),Is.GreaterThanOrEqualTo(2));
    }
    [Test]
    public void MissingDelimitersAreRejectedWhileShaderBodyBracesRemainOpaque()
    {
        var valid=Source.Replace("MissingIdentifier","1");
        Assert.That(RuneSyntaxAnalyzer.Analyze(new("untitled:rune",valid)).Diagnostics,Is.Empty);
        Assert.That(RuneSyntaxAnalyzer.Analyze(new("untitled:rune",valid[..^1])).Diagnostics.Any(item=>item.Code=="RUNE1005"),Is.True);
        var quote=valid.LastIndexOf("\"\"\"",StringComparison.Ordinal);
        Assert.That(RuneSyntaxAnalyzer.Analyze(new("untitled:rune",valid.Remove(quote,3))).Diagnostics.Any(item=>item.Code=="RUNE1001"),Is.True);
    }
    [Test]
    public async Task SlangLocationsMapToOriginalUtf16EvenWhenGeneratedDeclarationsChange()
    {
        var tool=Environment.GetEnvironmentVariable("IGDRASIL_TEST_SLANGC");
        if(string.IsNullOrWhiteSpace(tool) || !File.Exists(tool)) Assert.Ignore("Requires the real Slang compiler.");
        var backend=new SlangAnalysisBackend(tool!);
        foreach(var text in new[] { Source,Source.Replace("Float Gain = 1","Float Gain = 1\n        Matrix4x4 ProjectionCopy = (1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1)") })
        {
            var source=new RuneSourceText("file:///D:/Rune/unsaved.rune",text);
            var syntax=RuneSyntaxAnalyzer.Analyze(source);
            Assert.That(syntax.Diagnostics,Is.Empty);
            var diagnostics=await backend.AnalyzeAsync(syntax,CancellationToken.None);
            var error=diagnostics.First(item=>item.Severity==RuneDiagnosticSeverity.Error);
            var offset=text.IndexOf("MissingIdentifier",StringComparison.Ordinal);
            Assert.That(error.Document,Is.EqualTo(source.Document));
            Assert.That(error.IsGenerated,Is.False,error.Message);
            Assert.That(error.Range.Start,Is.EqualTo(source.Position(offset)),error.Message);
            Assert.That(error.Range.End,Is.EqualTo(source.Position(offset+"MissingIdentifier".Length)));
        }
    }
    [Test]
    public void ExternalTargetsAreInformationAndInvalidReferencesAreErrors()
    {
        var source=Source.Replace("MissingIdentifier","1").Replace("    Pass \"First\"","    RenderTarget \"Scene\"\n    {\n        External On\n    }\n    Pass \"First\"")
            .Replace("Draw Fullscreen","Draw Fullscreen\n        InputColor \"Scene\"");
        var valid=RuneSemanticAnalyzer.Analyze(RuneSyntaxAnalyzer.Analyze(new("untitled:rune",source)));
        Assert.That(valid.Any(item=>item.Severity==RuneDiagnosticSeverity.Error),Is.False);
        Assert.That(valid.Any(item=>item.Code=="RUNE2200"),Is.True);
        var invalid=RuneSemanticAnalyzer.Analyze(RuneSyntaxAnalyzer.Analyze(new("untitled:rune",source.Replace("InputColor \"Scene\"","InputColor \"Missing\""))));
        Assert.That(invalid.Any(item=>item.Severity==RuneDiagnosticSeverity.Error),Is.True);
    }
}
