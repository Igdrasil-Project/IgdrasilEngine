using System.Globalization;
using IgdrasilEngine.RuneTooling.Core.Lexer;
using SynLex.SyntacticAnalysis;

namespace IgdrasilEngine.RuneTooling.Core.Syntax;

// Parts retain their original document, including the additional stages of Extend Pass.
public sealed record RuneLinkedPart(string Path, AbstractSyntaxTree Syntax);
public sealed record RuneLinkedComponent(string Kind, string Name,
    IReadOnlyList<RuneLinkedPart> Parts, IReadOnlyList<RuneLinkedPart> Attributes);
public sealed record RuneLinkedContract(string Alias, string Interface,
    RuneLinkedPart Requirement, RuneLinkedPart? Dispatch);
public sealed record RuneLinkedChoice(string Alias, string Type, uint Id, RuneLinkedPart Declaration);
public sealed record RuneLinkedSchema(string Module, uint Tag, IReadOnlyList<RuneLinkedComponent> Properties);
public sealed record RuneLinkedProgram(RuneSemanticDocument? Root,
    IReadOnlyList<RuneSemanticDocument> Modules, IReadOnlyList<RuneLinkedComponent> Components,
    IReadOnlyList<RuneLinkedContract> Contracts, IReadOnlyList<RuneLinkedChoice> Implementations,
    IReadOnlyList<RuneLinkedSchema> InstanceSchemas, IReadOnlyList<RuneSemanticDiagnostic> Diagnostics)
{
    public bool IsSuccess => Root != null && Diagnostics.Count == 0;
    public IReadOnlyList<RuneLinkedStage> Stages { get; init; } = [];
}

/// <summary>Links syntax without loading files or generating GPU declarations.</summary>
public sealed partial class RuneLinker
{
    private readonly Dictionary<string, RuneSemanticDocument> _documents;
    private readonly HashSet<string> _modulePaths;
    private readonly List<RuneSemanticDocument> _modules = [];
    private readonly List<RuneLinkedPart> _globalImports = [];
    private readonly List<RuneLinkedComponent> _components = [];
    private readonly Dictionary<string, RuneLinkedContract> _contracts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RuneLinkedPart> _dispatch = new(StringComparer.Ordinal);
    private readonly List<Choice> _choices = [];
    private readonly List<RuneSemanticDiagnostic> _diagnostics;
    private sealed record Choice(string Alias, string Type, uint? Id, RuneLinkedPart Part);

    private RuneLinker(RuneSemanticResult input, StringComparer comparer)
    {
        _documents = new(comparer);
        _modulePaths = new(comparer);
        _diagnostics = input.Diagnostics.ToList();
        foreach (var document in input.Dependencies) _documents[document.Path] = document;
        if (input.Root != null) _documents[input.Root.Path] = input.Root;
    }

    public static RuneLinkedProgram Link(RuneSemanticResult input, StringComparer? pathComparer = null)
    {
        var linker = new RuneLinker(input, pathComparer ?? (OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal));
        return linker.Run(input);
    }

    private RuneLinkedProgram Run(RuneSemanticResult input)
    {
        var root = input.Root;
        if (!input.IsSuccess || root == null)
            return new(root, [], [], [], [], [], _diagnostics.ToArray());
        if (root.IsModule) VisitModule(root);
        else
        {
            var chain = new Stack<RuneSemanticDocument>();
            var visited = new HashSet<string>(_documents.Comparer);
            for (RuneSemanticDocument? current = root; current != null;)
            {
                if (!visited.Add(current.Path)) { Error(Part(current, current.Syntax), "Inheritance cycle."); break; }
                chain.Push(current);
                var parent = Nodes(current, RuneSyntaxKind.Extends).FirstOrDefault();
                current = parent == null ? null : Resolve(current, parent, false);
            }
            while (chain.TryPop(out var document))
            {
                Merge(document);
                MergeContracts(document);
                foreach (var import in Nodes(document, RuneSyntaxKind.Import))
                    if (Resolve(document, import, true) is { } module)
                    { _globalImports.Add(Part(document, import)); VisitModule(module); }
            }
        }
        var stages = BuildStages();
        var schemas = _modules.OrderBy(m => m.Name, StringComparer.Ordinal)
            .Select(m => (m, properties: Components(m, true).ToArray()))
            .Where(x => x.properties.Length != 0)
            .Select((x, i) => new RuneLinkedSchema(x.m.Name, checked((uint)i + 1), x.properties)).ToArray();
        if (schemas.Length != 0)
            foreach (var property in _components.Where(c => c.Kind == "Property" &&
                (c.Name == "InstanceData" || Text(c.Parts[0].Syntax, 0) == "StorageBuffer")))
                Error(property.Parts[0], "InstanceProperties conflict with global storage binding.");
        var choices = ResolveContracts(root);
        if (!root.IsModule && !root.IsAbstract && !_components.Any(c => c.Kind == "Pass"))
            Error(Part(root, root.Syntax), "Concrete shader requires a pass.");
        return new(root, _modules.ToArray(), _components.ToArray(), _contracts.Values.ToArray(),
            choices, schemas, _diagnostics.ToArray()) { Stages = stages };
    }

    private static RuneLinkedPart Part(RuneSemanticDocument d, AbstractSyntaxTree n) => new(d.Path, n);
    private static bool Is(AbstractSyntaxTree n, RuneSyntaxKind k) => n.Token.Type == (int)k;
    private static IEnumerable<AbstractSyntaxTree> Nodes(RuneSemanticDocument d, RuneSyntaxKind k) => d.Syntax.Branches.Where(n => Is(n,k));
    private static string Text(AbstractSyntaxTree n, int i) => n.Branches.ElementAtOrDefault(i)?.Token.Content ?? "";
    private static string Name(AbstractSyntaxTree n, int i) => Text(n,i).Trim('"');
    private void Error(RuneLinkedPart p, string message) => _diagnostics.Add(new("RUNE4001", message, p.Path, p.Syntax.Token.Offset, p.Syntax.Token.Length));

    private RuneSemanticDocument? Resolve(RuneSemanticDocument owner, AbstractSyntaxTree node, bool module)
    {
        var reference = Name(node, 1).Replace('\\', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(reference) || !(module ? reference.EndsWith(".runemodule", StringComparison.OrdinalIgnoreCase) :
            reference.EndsWith(".rune", StringComparison.OrdinalIgnoreCase) || reference.EndsWith(".runebase", StringComparison.OrdinalIgnoreCase)))
        { Error(Part(owner,node), "Invalid relative dependency reference."); return null; }
        var path = Path.GetFullPath(reference, Path.GetDirectoryName(owner.Path)!);
        if (_documents.TryGetValue(path, out var result) && result.IsModule == module) return result;
        Error(Part(owner,node), $"Unresolved dependency '{reference}'."); return null;
    }

    private IEnumerable<RuneLinkedComponent> Components(RuneSemanticDocument d, bool instance = false)
    {
        foreach (var node in d.Syntax.Branches)
        {
            if (Is(node, instance ? RuneSyntaxKind.InstanceProperties : RuneSyntaxKind.Properties))
            {
                var attributes = new List<RuneLinkedPart>();
                foreach (var child in node.Branches)
                {
                    if (Is(child,RuneSyntaxKind.Attribute)) attributes.Add(Part(d,child));
                    if (!Is(child,RuneSyntaxKind.Property)) continue;
                    yield return new(instance ? "InstanceProperty" : "Property", Text(child,1), [Part(d,child)], attributes.ToArray());
                    attributes.Clear();
                }
                if (attributes.Count != 0) Error(attributes[0], "Attribute has no property.");
            }
            if (instance) continue;
            if (Is(node,RuneSyntaxKind.Bindings))
                foreach (var binding in node.Branches.Where(n => Is(n,RuneSyntaxKind.Binding)))
                {
                    var tokens = binding.Branches.Select(n => n.Token.Content).ToArray();
                    var arrow = Array.IndexOf(tokens,"->");
                    if (arrow < 0) arrow = Array.IndexOf(tokens,">");
                    if (arrow < 0 || arrow+1 >= tokens.Length) { Error(Part(d,binding), "Invalid binding."); continue; }
                    yield return new("Binding",tokens[arrow+1],[Part(d,binding)],[]);
                }
            if (Is(node,RuneSyntaxKind.Pass) || Is(node,RuneSyntaxKind.RenderTarget))
                yield return new(Is(node,RuneSyntaxKind.Pass) ? "Pass" : "RenderTarget", Text(node,1)=="{" ? "" : Name(node,1),[Part(d,node)],[]);
        }
    }

    private void VisitModule(RuneSemanticDocument module)
    {
        if (!_modulePaths.Add(module.Path)) return;
        foreach (var import in Nodes(module,RuneSyntaxKind.Import).Concat(Nodes(module,RuneSyntaxKind.StageBlock).SelectMany(b => b.Branches.Where(n => Is(n,RuneSyntaxKind.Import)))))
            if (Resolve(module,import,true) is { } dependency) VisitModule(dependency);
        if (module.Name.Split('/')[0] == "RuneContracts" || _modules.Any(m => m.Name == module.Name))
            Error(Part(module,module.Syntax), "Reserved or duplicate module namespace.");
        _modules.Add(module);
        foreach (var component in Components(module))
        {
            if (Find(component.Kind,component.Name)>=0) Error(component.Parts[0], "Module component conflicts with existing declaration.");
            else _components.Add(component);
        }
    }

    private int Find(string kind,string name) => _components.FindIndex(c => c.Kind==kind && c.Name==name);
    private void Merge(RuneSemanticDocument document)
    {
        var operations = new Dictionary<(string,string),RuneLinkedPart>();
        foreach (var node in Nodes(document,RuneSyntaxKind.InheritanceOperation))
            if (!operations.TryAdd((Text(node,1),Name(node,2)),Part(document,node))) Error(Part(document,node),"Duplicate inheritance operation.");
        var derived = Nodes(document,RuneSyntaxKind.Extends).Any();
        var seen = new HashSet<(string,string)>();
        foreach (var component in Components(document))
        {
            var key = (component.Kind,component.Name);
            if ((component.Name.Length != 0 || derived) && !seen.Add(key)) { Error(component.Parts[0],"Duplicate local component."); continue; }
            if (derived && component.Name.Length == 0) { Error(component.Parts[0],"Derived components require names."); continue; }
            operations.Remove(key,out var operation);
            var verb = operation == null ? "" : Text(operation.Syntax,0);
            var index = component.Name.Length == 0 ? -1 : Find(key.Kind,key.Name);
            if (index < 0 && (verb is "" or "Add")) { _components.Add(component); continue; }
            if (!derived || index < 0) { Error(component.Parts[0],"Operation requires inherited component."); continue; }
            var old = _components[index];
            if (verb == "Override" || verb == "Replace")
            {
                if (component.Kind == "Property")
                {
                    var a = Text(old.Parts[0].Syntax,0); var b = Text(component.Parts[0].Syntax,0);
                    if (a != b && (verb == "Override" || Resource(a) || Resource(b)))
                    { Error(component.Parts[0],"Incompatible property replacement."); continue; }
                }
                if (verb == "Override" && component.Kind == "Binding" && !string.Equals(Text(old.Parts[0].Syntax,0),Text(component.Parts[0].Syntax,0),StringComparison.OrdinalIgnoreCase))
                { Error(component.Parts[0],"Incompatible binding override."); continue; }
                _components[index] = component;
            }
            else if (verb == "Extend" && component.Kind == "Pass")
            {
                var additions = component.Parts[0].Syntax.Branches.Where(n => IsStage(n)).ToArray();
                var stages = old.Parts.SelectMany(p => p.Syntax.Branches.Where(n => IsStage(n))).Concat(additions);
                if (additions.Length == 0 || component.Parts[0].Syntax.Branches.Any(n => Is(n,RuneSyntaxKind.Directive)) || stages.GroupBy(n => Text(n,0),StringComparer.OrdinalIgnoreCase).Any(g => g.Count()>1))
                { Error(component.Parts[0],"Extend Pass requires distinct stages and no settings."); continue; }
                _components[index] = old with { Parts = old.Parts.Concat(component.Parts).ToArray() };
            }
            else Error(component.Parts[0],"Invalid or missing inheritance operation.");
        }
        foreach (var (key,operation) in operations)
        {
            var index = Find(key.Item1,key.Item2);
            if (derived && Text(operation.Syntax,0)=="Remove" && index>=0) _components.RemoveAt(index);
            else Error(operation,"Unmatched inheritance operation.");
        }
    }
    private static bool Resource(string type) => type is "Texture2D" or "UIntTexture2D" or "Texture3D" or "TextureCube" or "StorageBuffer";

    private void MergeContracts(RuneSemanticDocument d)
    {
        foreach (var n in Nodes(d,RuneSyntaxKind.Requires))
        {
            var alias = Name(n,1);
            if (!_contracts.TryAdd(alias,new(alias,Name(n,3),Part(d,n),null))) Error(Part(d,n),"Duplicate contract requirement.");
        }
        foreach (var n in Nodes(d,RuneSyntaxKind.Dispatch))
            if (!_dispatch.TryAdd(Name(n,1),Part(d,n))) Error(Part(d,n),"Duplicate dispatcher.");
        var local = new List<Choice>();
        foreach (var n in Nodes(d,RuneSyntaxKind.Implements))
        {
            uint? id = null;
            if (Text(n,4)=="At")
            {
                if (!uint.TryParse(Text(n,5),NumberStyles.None,CultureInfo.InvariantCulture,out var parsed)) { Error(Part(d,n),"Invalid implementation ID."); continue; }
                id=parsed;
            }
            var choice = new Choice(Name(n,1),Name(n,3),id,Part(d,n));
            if (local.Any(c => SameKey(c,choice))) Error(choice.Part,"Duplicate local implementation.");
            else local.Add(choice);
        }
        foreach (var group in local.GroupBy(c => c.Alias))
        {
            if (!_dispatch.ContainsKey(group.Key)) _choices.RemoveAll(c => c.Alias==group.Key);
            foreach (var choice in group) { _choices.RemoveAll(c => SameKey(c,choice)); _choices.Add(choice); }
        }
    }
    private static bool SameKey(Choice a,Choice b) => a.Alias==b.Alias && a.Id==b.Id && (a.Id.HasValue || a.Type==b.Type);
    private RuneLinkedChoice[] ResolveContracts(RuneSemanticDocument root)
    {
        foreach (var (alias,part) in _dispatch)
            if (_contracts.TryGetValue(alias,out var contract)) _contracts[alias]=contract with { Dispatch=part };
            else Error(part,"Unknown dispatch contract.");
        foreach (var choice in _choices)
            if (!_contracts.ContainsKey(choice.Alias) || choice.Id.HasValue && !_dispatch.ContainsKey(choice.Alias)) Error(choice.Part,"Unknown contract or At without Dispatch.");
        var ids = new Dictionary<string, uint>(StringComparer.Ordinal);
        var reserved = new Dictionary<uint, string>();
        foreach (var choice in _choices)
        {
            if (choice.Id is not { } id) continue;
            if (ids.TryGetValue(choice.Type, out var previous) && previous != id)
                Error(choice.Part, $"Rune implementation '{choice.Type}' declares conflicting IDs {previous} and {id}.");
            if (reserved.TryGetValue(id, out var owner) && owner != choice.Type)
                Error(choice.Part, $"Rune ID {id} is reserved by both '{owner}' and '{choice.Type}'.");
            ids.TryAdd(choice.Type, id);
            reserved.TryAdd(id, choice.Type);
        }

        uint candidate = 0;
        foreach (var type in _choices.Select(choice => choice.Type).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (ids.ContainsKey(type)) continue;
            while (reserved.ContainsKey(candidate)) candidate++;
            ids.Add(type, candidate++);
        }

        var result = new List<RuneLinkedChoice>();
        foreach (var contract in _contracts.Values.OrderBy(c=>c.Alias,StringComparer.Ordinal))
        {
            var choices = _choices.Where(c=>c.Alias==contract.Alias).OrderBy(c=>c.Type,StringComparer.Ordinal).ToArray();
            if (choices.Length==0) { if (!root.IsAbstract) Error(contract.Requirement,"Missing implementation."); continue; }
            if (contract.Dispatch==null && choices.Length!=1) { Error(contract.Requirement,"Static contract requires one implementation."); continue; }
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var choice in choices)
            {
                if (!names.Add(choice.Type)) { Error(choice.Part,"Duplicate implementation type."); continue; }
                result.Add(new(choice.Alias, choice.Type, ids[choice.Type], choice.Part));
            }
        }
        return result.ToArray();
    }
}
