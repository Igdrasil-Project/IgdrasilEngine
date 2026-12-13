using System.Globalization;
using System.Text.Json;
using IgdrasilEngine.Engine.Attributes;

namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>A literal attribute argument and its original zero-based UTF-16 source span.</summary>
[Serializable]
public sealed class ShaderAttributeArgument : IEquatable<ShaderAttributeArgument>
{
    [SerializableField] private string _literal = "0";
    /// <summary>Canonical source literal, including quotes for strings.</summary>
    public string Literal => _literal;
    /// <summary>Original source line, or -1 for programmatically created metadata.</summary>
    [SerializableField] public int Line { get; private set; } = -1;
    /// <summary>Original UTF-16 source column.</summary>
    [SerializableField] public int Column { get; private set; }
    /// <summary>Literal length in UTF-16 code units.</summary>
    public int Length => _literal.Length;
    /// <summary>Creates a numeric, boolean or JSON-escaped string literal.</summary>
    public ShaderAttributeArgument(string literal, int line = -1, int column = 0)
    { _literal = literal; Line = line; Column = column; _ = Value; }
    private ShaderAttributeArgument() { }
    /// <summary>Decoded string, Boolean or double value. No executable expressions are accepted.</summary>
    public object Value
    {
        get
        {
            try
            {
                return _literal.StartsWith('"') ? JsonSerializer.Deserialize<string>(_literal) ?? "" :
                    bool.TryParse(_literal, out var boolean) ? boolean : double.TryParse(_literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number :
                    throw new FormatException($"Invalid attribute literal '{_literal}'. Expected a finite number, string or boolean.");
            }
            catch(JsonException error) { throw new FormatException($"Invalid escaped attribute string '{_literal}'.",error); }
        }
    }
    /// <inheritdoc />
    public bool Equals(ShaderAttributeArgument? other) => other is not null && _literal == other._literal;
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ShaderAttributeArgument other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => _literal.GetHashCode(StringComparison.Ordinal);
}
