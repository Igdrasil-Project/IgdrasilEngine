namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public sealed record RuneGraphOptions
{
    public RuneGraphSections Sections { get; init; }
        = RuneGraphSections.Architecture;

    public RuneGraphDiagram Diagram { get; init; }
        = RuneGraphDiagram.Auto;

    public RuneGraphDirection Direction { get; init; }
        = RuneGraphDirection.TopToBottom;

    public RuneGraphView View { get; init; }
        = RuneGraphView.Resolved;

    public bool IncludeUnresolved { get; init; } = true;

    public bool IncludeGenerated { get; init; } = true;

    public bool IncludeSourceLocations { get; init; } = false;

    public bool QualifiedNames { get; init; } = true;
    
    public RuneGraphProjectionOptions Projection { get; init; } = new();
}