namespace IgdrasilEngine.Editor.Build;

public sealed class ProjectBuildNodeManifest
{
    /// <summary>Parameters scoped to this node in the project build manifest.</summary>
    public System.Text.Json.Nodes.JsonObject Parameters { get; init; } = new();

    public required string Id { get; init; }
    public bool Enabled { get; init; } = true;
    public string[]? DependsOn { get; init; }
}
