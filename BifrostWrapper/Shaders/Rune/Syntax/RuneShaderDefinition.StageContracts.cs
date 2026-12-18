using System.Text;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

public partial class RuneShaderDefinition
{
    // Abstract definitions intentionally omit executable dispatchers. Only the editor
    // receives a preview dispatcher (unknown IDs return false, with zero output).
    internal IReadOnlyList<RuneModuleSource> GetEditorContractModules(IReadOnlyList<RuneModuleSource> modules)
    {
        var contract = BuildStageContracts("generated-rune-editor", modules);
        return contract is null ? modules : modules.Append(contract).ToArray();
    }

    // Rune module names determine Slang namespaces. Unqualified types are left to Slang.
    private RuneModuleSource? BuildStageContracts(string document, IReadOnlyList<RuneModuleSource> modules)
    {
        var available = modules.Where(m => !string.IsNullOrWhiteSpace(m.Code))
            .Select(m => m.Name.Replace("/", "::", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);
        bool Visible(string type)
        {
            var separator = type.LastIndexOf("::", StringComparison.Ordinal);
            if (separator < 0) return true;
            var ns = type[..separator];
            return available.Any(m => ns == m || ns.StartsWith(m + "::", StringComparison.Ordinal));
        }
        var code = new StringBuilder();
        var index = 0;
        foreach (var (alias, interfaceName) in _contracts.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (!Visible(interfaceName)) continue;
            var choices = _linkedImplementations.Where(i => i.Contract == alias && Visible(i.Name))
                .OrderBy(i => i.Id).ToArray();
            if (_dispatch.TryGetValue(alias, out var dispatch))
            {
                if (!Visible(dispatch.Input) || !Visible(dispatch.Output)) continue;
                if (choices.Length != 0)
                {
                    code.AppendLine($"{dispatch.Output} _rune_invoke_{index}<T : {interfaceName}>({dispatch.Input} input)");
                    code.AppendLine($"{{ T implementation; return implementation.{dispatch.Method}(input); }}");
                }
                code.AppendLine($"bool {alias}(uint implementationID, {dispatch.Input} input, out {dispatch.Output} result)");
                code.AppendLine("{ switch (implementationID) {");
                foreach (var choice in choices)
                    code.AppendLine($"case {choice.Id}u: result = _rune_invoke_{index}<{choice.Name}>(input); return true;");
                code.AppendLine($"default: result = ({dispatch.Output})0; return false;");
                code.AppendLine("} }");
            }
            else if (choices.Length == 1)
            {
                code.AppendLine($"typealias {alias} = {choices[0].Name};");
                code.AppendLine($"void _rune_check_contract_{index}<T : {interfaceName}>() {{}}");
                code.AppendLine($"void _rune_validate_contract_{index}() {{ _rune_check_contract_{index}<{alias}>(); }}");
            }
            index++;
        }
        return code.Length == 0 ? null : new RuneModuleSource(ContractsNamespace, document, code.ToString(), 0, [], []);
    }
}
