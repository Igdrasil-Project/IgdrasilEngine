namespace IgdrasilEngine.RuneTooling.Syntax.Graph;

public sealed record RuneGraphProjectionOptions
{
    public bool CollapseProperties { get; init; } = true;
    public bool CollapseInstanceProperties { get; init; } = true;

    public bool GroupSharedDependencies { get; init; }
    public bool GroupNamespaces { get; init; }
    public bool CollapseNamespaces { get; init; }

    public bool HideSourceNodes { get; init; }
    public bool HideContainment { get; init; }
    public bool HideEdgeLabels { get; init; }

    public bool TransitiveReduction { get; init; }

    public int? MaxDepth { get; init; }
    public string? RootId { get; init; }

    public int NamespaceDepth { get; init; } = 1;
    public int MinSharedDependencies { get; init; } = 3;
}