using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

internal static class ForgePassOrdering
{
    internal static ShaderPassDefinition[] Local(IReadOnlyList<ShaderPassDefinition> passes)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pass in passes)
            if (string.IsNullOrWhiteSpace(pass.Name) || !names.Add(pass.Name))
                throw new ArgumentException("Pass names must be nonempty and unique.");
        var remaining = passes.Select((pass,index) => (Pass:pass, Index:index)).ToList();
        var result = new List<ShaderPassDefinition>();
        while (remaining.Count > 0)
        {
            foreach (var item in remaining)
            {
                var after = item.Pass.Execution?.After;
                if (after is not null && !after.Contains('/') && !names.Contains(after))
                    throw new ArgumentException($"Unknown dependency '{after}' in '{item.Pass.Name}'.");
            }
            var ready = remaining.Where(item => item.Pass.Execution?.After is not { } after || (after.Contains('/') && !names.Contains(after)) || result.Any(pass => pass.Name == after))
                .OrderBy(item => item.Pass.Execution?.Order ?? 0).ThenBy(item => item.Index).ToArray();
            if (ready.Length == 0) throw new ArgumentException("Render pass dependency cycle.");
            var next = ready[0]; result.Add(next.Pass); remaining.Remove(next);
        }
        return result.ToArray();
    }
}
