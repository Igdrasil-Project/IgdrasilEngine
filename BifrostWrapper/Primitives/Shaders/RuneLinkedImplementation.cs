using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>A named implementation in the linked GPU program.</summary>
public sealed class RuneLinkedImplementation
{
    [SerializableField] public string Contract { get; private set; }
    [SerializableField] public string Name { get; private set; }
    [SerializableField] public uint Id { get; private set; }
    private RuneLinkedImplementation() : this("", "", 0) { }

    internal RuneLinkedImplementation(string contract, string name, uint id)
    {
        Contract = contract;
        Name = name;
        Id = id;
    }

    internal string Module => Name.LastIndexOf("::", StringComparison.Ordinal) is var separator && separator >= 0
        ? Name[..separator].Replace("::", "/", StringComparison.Ordinal) : "";
}
