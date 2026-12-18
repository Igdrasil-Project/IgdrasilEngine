using System.Globalization;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using System.Text;
using System.Text.RegularExpressions;

namespace IgdrasilEngine.Engine.Bifrost.Shaders.Rune.Syntax;

public partial class RuneShaderDefinition
{
    private const string ContractsNamespace = "RuneContracts";
    private const string Identifier = "[A-Za-z][A-Za-z0-9_]*";
    private const string SlangType = "[A-Za-z_][A-Za-z0-9_]*(?:::[A-Za-z_][A-Za-z0-9_]*)*";

    private readonly Dictionary<string, string> _contracts = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Alias, uint? Id, string? AutomaticName), string> _implementations = [];
    private readonly Dictionary<string, (string Input, string Output, string Method)> _dispatch = new(StringComparer.Ordinal);

    [GeneratedRegex("^Requires\\s+\"(?<alias>" + Identifier + ")\"\\s+As\\s+\"(?<type>" + SlangType + ")\"$")]
    private static partial Regex RequireRegex();

    [GeneratedRegex("^Implements\\s+\"(?<alias>" + Identifier + ")\"\\s+With\\s+\"(?<type>" + SlangType + ")\"(?:\\s+At\\s+(?<id>[0-9]+))?$")]
    private static partial Regex ImplementRegex();

    [GeneratedRegex("^Dispatch\\s+\"(?<alias>" + Identifier + ")\"\\s+Takes\\s+\"(?<input>" + SlangType + ")\"\\s+Returns\\s+\"(?<output>" + SlangType + ")\"\\s+Calls\\s+\"(?<method>" + Identifier + ")\"$")]
    private static partial Regex DispatchRegex();

    private bool TryDeclareContract(string line)
    {
        if (RequireRegex().Match(line) is { Success: true } requirement)
        {
            var alias = requirement.Groups["alias"].Value;
            if (!_contracts.TryAdd(alias, requirement.Groups["type"].Value))
                throw new FormatException($"Duplicate requirement for contract '{alias}'.");
            return true;
        }

        if (ImplementRegex().Match(line) is { Success: true } implementation)
        {
            var alias = implementation.Groups["alias"].Value;
            var idGroup = implementation.Groups["id"];
            uint? id = idGroup.Success ? uint.Parse(idGroup.Value, CultureInfo.InvariantCulture) : null;
            var type = implementation.Groups["type"].Value;
            if (!_implementations.TryAdd((alias, id, id is null ? type : null), type))
                throw new FormatException($"Duplicate implementation for contract '{alias}'{(id is null ? "" : $" at ID {id}")}.");
            return true;
        }

        if (DispatchRegex().Match(line) is not { Success: true } dispatch) return false;
        if (!_dispatch.TryAdd(dispatch.Groups["alias"].Value,
                (dispatch.Groups["input"].Value, dispatch.Groups["output"].Value, dispatch.Groups["method"].Value)))
            throw new FormatException($"Duplicate dispatch for contract '{dispatch.Groups["alias"].Value}'.");
        return true;
    }

    private void InheritContracts(RuneShaderDefinition parent)
    {
        foreach (var contract in parent._contracts)
            if (!_contracts.TryAdd(contract.Key, contract.Value))
                throw new FormatException($"Contract '{contract.Key}' is already declared by the parent.");
        foreach (var implementation in parent._implementations)
        {
            if (!parent._dispatch.ContainsKey(implementation.Key.Alias) &&
                _implementations.Keys.Any(key => key.Alias == implementation.Key.Alias)) continue;
            _implementations.TryAdd(implementation.Key, implementation.Value);
        }
        foreach (var dispatch in parent._dispatch)
            if (!_dispatch.TryAdd(dispatch.Key, dispatch.Value))
                throw new FormatException($"Dispatcher for '{dispatch.Key}' is already declared by the parent.");
    }

    private Dictionary<string, uint> AssignImplementationIds()
    {
        var ids = new Dictionary<string, uint>(StringComparer.Ordinal);
        var reserved = new Dictionary<uint, string>();
        foreach (var (key, type) in _implementations)
        {
            if (key.Id is not { } id) continue;
            if (ids.TryGetValue(type, out var previous) && previous != id)
                throw new FormatException($"Rune implementation '{type}' declares conflicting IDs {previous} and {id}.");
            if (reserved.TryGetValue(id, out var owner) && owner != type)
                throw new FormatException($"Rune ID {id} is reserved by both '{owner}' and '{type}'.");
            ids[type] = id;
            reserved[id] = type;
        }

        uint candidate = 0;
        foreach (var type in _implementations.Values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (ids.ContainsKey(type)) continue;
            while (reserved.ContainsKey(candidate)) candidate++;
            ids.Add(type, candidate++);
        }
        return ids;
    }

    private void LinkContracts(string? document, IReadOnlyDictionary<string, uint>? linkedIds = null)
    {
        foreach (var alias in _implementations.Keys.Select(key => key.Alias).Concat(_dispatch.Keys))
            if (!_contracts.ContainsKey(alias)) throw new FormatException($"Unknown contract '{alias}'. Declare it with Requires.");
        foreach (var (alias, id, _) in _implementations.Keys)
            if (id.HasValue && !_dispatch.ContainsKey(alias))
                throw new FormatException($"Implementation for '{alias}' may specify At only when the contract declares Dispatch.");
        if (_contracts.Count == 0 || IsAbstract) return;

        var implementationIds = linkedIds ?? AssignImplementationIds();
        var code = new StringBuilder();
        var index = 0;
        foreach (var (alias, interfaceName) in _contracts.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            var implementations = _implementations.Where(item => item.Key.Alias == alias).OrderBy(item => item.Key.Id).ToArray();
            if (implementations.Length == 0)
                throw new FormatException($"Shader '{Name}' requires an implementation of contract '{alias}' ({interfaceName}).");

            if (_dispatch.TryGetValue(alias, out var dispatch))
            {
                // Both the constraint and the requested call are checked by Slang for every ID.
                code.AppendLine($"{dispatch.Output} _rune_invoke_{index}<T : {interfaceName}>({dispatch.Input} input)");
                code.AppendLine($"{{ T implementation; return implementation.{dispatch.Method}(input); }}");
                code.AppendLine($"bool {alias}(uint implementationID, {dispatch.Input} input, out {dispatch.Output} result)");
                code.AppendLine("{ switch (implementationID) {");
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var type in implementations.Select(item => item.Value).Order(StringComparer.Ordinal))
                {
                    if (!names.Add(type)) throw new FormatException($"Implementation '{type}' is linked twice for '{alias}'.");
                    var id = implementationIds[type];
                    _linkedImplementations.Add(new RuneLinkedImplementation(alias, type, id));
                    code.AppendLine($"case {id}u: result = _rune_invoke_{index}<{type}>(input); return true;");
                }
                code.AppendLine($"default: result = ({dispatch.Output})0; return false;");
                code.AppendLine("} }");
            }
            else
            {
                if (implementations.Length != 1) throw new FormatException($"Static contract '{alias}' requires exactly one implementation.");
                _linkedImplementations.Add(new RuneLinkedImplementation(alias, implementations[0].Value, implementationIds[implementations[0].Value]));
                code.AppendLine($"typealias {alias} = {implementations[0].Value};");
                code.AppendLine($"void _rune_check_contract_{index}<T : {interfaceName}>() {{}}");
                code.AppendLine($"void _rune_validate_contract_{index}() {{ _rune_check_contract_{index}<{alias}>(); }}");
            }
            index++;
        }
        _modules.Add(new RuneModuleSource(ContractsNamespace, document ?? "untitled:rune", code.ToString(), 0, [], []));
    }
}
