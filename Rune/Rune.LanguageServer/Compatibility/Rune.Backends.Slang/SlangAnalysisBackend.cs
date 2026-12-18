using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Shaders.Compilation;
using IgdrasilEngine.Engine.Bifrost.Shaders.Models;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Lowering;
using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.Engine.Bifrost.Vulkan.Shaders.Compilation;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Syntax;

namespace IgdrasilEngine.RuneTooling.Backends.Slang;

/// <summary>Serial, cancellable compiler analysis. Reuses runtime lowering and process wrapper; never opens Vulkan.</summary>
public sealed class SlangAnalysisBackend(string compilerPath = "slangc", TimeSpan? timeout = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<string> _validStages = new(StringComparer.Ordinal);
    public long CompilerInvocations { get; private set; }

    public async Task<IReadOnlyList<RuneDiagnostic>> AnalyzeAsync(RuneEditorSnapshot syntax,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => Analyze(syntax, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private IReadOnlyList<RuneDiagnostic> Analyze(RuneEditorSnapshot syntax, CancellationToken cancellationToken)
    {
        var diagnostics = new List<RuneDiagnostic>();
        var definition = syntax.Definition;
        // Abstract shaders are checked by the frontend and slangd projection, not SPIR-V compilation.
        if (definition is null || definition.IsAbstract || syntax.Diagnostics.Any(item => item.Severity == RuneDiagnosticSeverity.Error))
            return diagnostics;
        var compiler = new VulkanSlangShaderCompiler(compilerPath, null, null, true,
            new() { Timeout = timeout ?? TimeSpan.FromSeconds(10) });
        foreach (var pass in definition.Passes)
        foreach (var stage in pass.Stages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Canonicalize only the selected stage/pass. Other pass bodies, comments and header edits do not recompile valid stages.
            var isolated = new RuneShaderDefinition(definition.Name, definition.Properties, definition.Bindings,
                [new ShaderPassDefinition(pass.Name, [stage], pass.RenderState, pass.Execution)],
                definition.RenderTargets);
            var canonical = isolated.ToEditable(definition.Name ?? "Rune");
            var modules = string.Join('\n',
                definition.Modules.Select(module => $"{module.Name}\n{module.Document}\n{module.Code}"));
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(syntax.Source.Document + "\n" +
                canonical + "\n" + stage.SourcePath + "\n" + modules)));
            var cacheable = stage.SourcePath is null && !Regex.IsMatch(canonical + "\n" + modules,
                @"\b(import|include|__FILE__|__LINE__|__DATE__|__TIME__)\b");
            // Disable the legacy cache until stage-specific dependency keys are available.
            cacheable = false;
            RuneStageSourceMap? mapping = stage.SourceMap;
            if (mapping is null && stage.SourcePath is { } path && stage.Code is { } externalCode)
                mapping = new(new Uri(path).AbsoluteUri, 0,
                    Enumerable.Repeat(0, externalCode.Split('\n').Length).ToArray());
            try
            {
                var request = new ShaderCompilationRequest(new("Vulkan", ShaderArtifactFormat.SpirV), stage, pass.Name)
                    { UseForgeParameters = true, PassName = pass.Name, RuneDefinition = definition };
                var lowered = new RuneSemanticToSlangLowerer().Lower(request);
                mapping = lowered.Stage.SourceMap;
                var result = compiler.Compile(request.WithStage(lowered.Stage), cancellationToken);
                foreach (var warning in result.Warnings)
                    diagnostics.AddRange(SlangDiagnosticMapper.Map(warning, syntax.Source, mapping,
                        RuneDiagnosticSeverity.Warning));
                if (cacheable && result.Warnings.Count == 0)
                {
                    if (_validStages.Count >= 256) _validStages.Clear();
                    _validStages.Add(key);
                }
            }
            catch (ShaderCompilationException error)
            {
                diagnostics.AddRange(SlangDiagnosticMapper.Map(error.Message, syntax.Source, mapping));
            }
            catch (NotSupportedException error)
            {
                diagnostics.Add(new("RUNE2301", RuneDiagnosticSeverity.Warning,
                    "Slang analysis deferred for a configuration outside the Forge profile: " + error.Message,
                    syntax.Source.Document, mapping?.Range ?? syntax.Source.LineRange(0)));
            }
        }

        CompilerInvocations += compiler.CompilerInvocations;
        return diagnostics.AsReadOnly();
    }
}
