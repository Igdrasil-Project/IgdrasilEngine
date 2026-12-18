using IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;
using IgdrasilEngine.RuneTooling.Core;
using IgdrasilEngine.RuneTooling.Core.Lexer;
using IgdrasilEngine.RuneTooling.Core.Syntax;
using IgdrasilEngine.RuneTooling.Core.LanguageServices;

namespace IgdrasilEngine.RuneTooling.Syntax;

/// <summary>Editor snapshot backed by the new frontend; runtime projection is optional.</summary>
public sealed record RuneEditorSnapshot(RuneSourceText Source, RuneParseResult Parsed,
    RuneWorkspaceAnalysis Analysis, RuneLexicalResult Lexical, RuneShaderDefinition? Definition,
    IReadOnlyList<RuneDiagnostic> Diagnostics)
{
    public RuneModuleSource? Module { get; init; }

    public static RuneEditorSnapshot Create(RuneSourceText source) => Create(source, null);

    public static RuneEditorSnapshot Create(RuneSourceText source, Func<string, string>? read)
    {
        var path = RuneDocumentPath.FromFileUri(source.Document) ??
            (Path.IsPathFullyQualified(source.Document) ? source.Document : Path.Combine(Directory.GetCurrentDirectory(), "__editor__.rune"));
        var workspace = new RuneWorkspace(read);
        workspace.Update(path, source.Text);
        var parsed = workspace.Syntax(path);
        var analysis = workspace.Analyze(path);
        return FromAnalysis(source, parsed, analysis, read);
    }

    public static RuneEditorSnapshot FromAnalysis(RuneSourceText source, RuneParseResult parsed, RuneWorkspaceAnalysis analysis, Func<string, string>? read)
    {
        var path = analysis.Document.Path;
        var lexical = RuneLexer.Scan(source);
        var diagnostics = lexical.Diagnostics.ToList();
        foreach (var diagnostic in analysis.Linked.Diagnostics)
        {
            var local = string.Equals(path, diagnostic.Path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            var range = local ? new RuneRange(source.Position(Math.Clamp(diagnostic.Offset, 0, source.Text.Length)),
                source.Position((int)Math.Clamp((long)diagnostic.Offset + diagnostic.Length, 0, source.Text.Length))) : source.LineRange(0);
            diagnostics.Add(new(diagnostic.Code, RuneDiagnosticSeverity.Error,
                local ? diagnostic.Message : $"{diagnostic.Path}: {diagnostic.Message}", source.Document, range));
        }
        RuneShaderDefinition? definition = null;
        RuneModuleSource? module = null;
        if (analysis.Linked.IsSuccess && analysis.Linked.Root is { } root)
        {
            try
            {
                if (root.IsModule)
                    module = RuneShaderDefinition.ParseModuleSource(source.Text, path);
                else
                    definition = RuneShaderDefinition.FromLinked(analysis.Linked, read);
            }
            catch (Exception error) when (error is FormatException or ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                diagnostics.Add(new("RUNE1101", RuneDiagnosticSeverity.Error, error.Message, source.Document, source.LineRange(0)));
            }
        }
        return new(source, parsed, analysis, lexical, definition, diagnostics.Distinct().ToArray()) { Module = module };
    }
}
