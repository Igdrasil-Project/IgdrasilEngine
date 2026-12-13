using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Immutable declarative property attribute; semantics are resolved by the shared registry.</summary>
[Serializable]
public sealed class ShaderPropertyAttribute : IEquatable<ShaderPropertyAttribute>
{
    [SerializableField] private ShaderAttributeArgument[] _arguments = [];
    /// <summary>Case-sensitive registered attribute name.</summary>
    [SerializableField] public string Name { get; private set; } = "";
    /// <summary>Immutable positional literal arguments.</summary>
    public IReadOnlyList<ShaderAttributeArgument> Arguments => Array.AsReadOnly(_arguments);
    /// <summary>Original zero-based source line, or -1 for programmatic metadata.</summary>
    [SerializableField] public int Line { get; private set; } = -1;
    /// <summary>Original UTF-16 source column of the opening bracket.</summary>
    [SerializableField] public int Column { get; private set; }
    /// <summary>Full attribute source length.</summary>
    [SerializableField] public int Length { get; private set; }
    /// <summary>Creates a declarative attribute without executing user code.</summary>
    public ShaderPropertyAttribute(string name, IEnumerable<ShaderAttributeArgument>? arguments = null, int line = -1, int column = 0, int length = 0)
    { Name = name; _arguments = arguments?.ToArray() ?? []; Line = line; Column = column; Length = length; }
    private ShaderPropertyAttribute() { }
    /// <summary>Returns the canonical editable declaration.</summary>
    public override string ToString()
    {
        var paired=Name=="Enum" && _arguments.Length>0 && _arguments.Length%2==0 &&
            Enumerable.Range(0,_arguments.Length/2).All(index=>_arguments[index*2].Value is string && _arguments[index*2+1].Value is double);
        var arguments=paired ? Enumerable.Range(0,_arguments.Length/2).Select(index=>_arguments[index*2].Literal+" = "+_arguments[index*2+1].Literal) : _arguments.Select(item=>item.Literal);
        return "["+Name+(_arguments.Length==0?"":"("+string.Join(", ",arguments)+")")+"]";
    }
    /// <inheritdoc />
    public bool Equals(ShaderPropertyAttribute? other) => other is not null && Name == other.Name && _arguments.SequenceEqual(other._arguments);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ShaderPropertyAttribute other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() { var hash = new HashCode(); hash.Add(Name); foreach (var argument in _arguments) hash.Add(argument); return hash.ToHashCode(); }
}
