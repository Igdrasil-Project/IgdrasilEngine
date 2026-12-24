using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Composes existing pipeline plans. Dependencies precede priority; equal priorities use ordinal invocation keys.</summary>
public sealed class ForgeRenderSchedulePlan
{
    private readonly Dictionary<string,HashSet<string>> _predecessors = new(StringComparer.Ordinal);
    /// <summary>Topologically ordered invocations; geometry prerequisites run before independent post-processing.</summary>
    public IReadOnlyList<ForgeScheduledPass> Passes { get; }

    /// <summary>Builds a schedule without GPU access. Keys must be unique and must not contain '/'.</summary>
    /// <param name="pipelines">Explicit invocation keys and their existing local plans.</param>
    public ForgeRenderSchedulePlan(IEnumerable<KeyValuePair<string,ForgeRenderPipelinePlan>> pipelines)
        : this(pipelines,[]) { }

    internal ForgeRenderSchedulePlan(IEnumerable<KeyValuePair<string,ForgeRenderPipelinePlan>> pipelines,
        IEnumerable<(string Before,string After)> resourceDependencies)
    {
        var nodes = new Dictionary<string,ForgeScheduledPass>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key,plan) in pipelines)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Contains('/') || !keys.Add(key))
                throw new ArgumentException("Schedule invocation keys must be unique, nonempty and contain no '/'.");
            string? previous = null;
            foreach (var pass in plan.Passes)
            {
                var node = new ForgeScheduledPass(key,pass); nodes.Add(node.Key,node);
                var predecessors = new HashSet<string>(StringComparer.Ordinal);
                if (previous is not null) predecessors.Add(previous);
                if (pass.Execution?.After is { } after) predecessors.Add(plan.Passes.Any(item => item.Name == after) ? key + "/" + after : after.Contains('/') ? after : key + "/" + after);
                _predecessors.Add(node.Key,predecessors); previous = node.Key;
            }
        }
        foreach (var (before,after) in resourceDependencies)
        {
            if (!_predecessors.TryGetValue(after,out var dependencies)) throw new ArgumentException($"Unknown resource consumer '{after}'.");
            dependencies.Add(before);
        }
        foreach (var (key,dependencies) in _predecessors)
            foreach (var dependency in dependencies)
                if (!nodes.ContainsKey(dependency)) throw new ArgumentException($"Unknown dependency '{dependency}' for '{key}'.");
        var geometry = new HashSet<string>(StringComparer.Ordinal);
        void Include(string key)
        {
            if (!geometry.Add(key)) return;
            foreach (var dependency in _predecessors[key]) Include(dependency);
        }
        foreach (var node in nodes.Values)
            if ((node.Pass.Execution?.Draw ?? ShaderPassDrawMode.Scene) == ShaderPassDrawMode.Scene) Include(node.Key);
        var remaining = nodes.Values.ToList(); var done = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ForgeScheduledPass>();
        while (remaining.Count > 0)
        {
            var ready = remaining.Where(node => _predecessors[node.Key].All(done.Contains))
                .OrderBy(node => geometry.Contains(node.Key) ? 0 : 1)
                .ThenBy(node => node.Pass.Execution?.Order ?? 0)
                .ThenBy(node => node.Invocation,StringComparer.Ordinal)
                .ThenBy(node => node.Pass.Name,StringComparer.Ordinal).FirstOrDefault();
            if (ready is null) throw new ArgumentException("Composed render schedule contains a dependency cycle.");
            result.Add(ready); done.Add(ready.Key); remaining.Remove(ready);
        }
        Passes = Array.AsReadOnly(result.ToArray());
    }

    internal bool DependsOn(string key, string predecessor)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        bool Visit(string current) => visited.Add(current) && (_predecessors[current].Contains(predecessor) || _predecessors[current].Any(Visit));
        return Visit(key);
    }
}
