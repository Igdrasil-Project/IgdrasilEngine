using System.Globalization;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

/// <summary>Immutable validated material metadata shared by runtime, compiler and material editors.</summary>
public sealed partial class ShaderPropertyMetadata
{
    private readonly ShaderPropertyDefinition _property;
    private readonly Dictionary<string,ShaderPropertyAttribute> _byName = new(StringComparer.Ordinal);
    /// <summary>Property identifier.</summary>
    public string Name => _property.Name;
    /// <summary>Shader property type.</summary>
    public ShaderPropertyType Type => _property.Type;
    /// <summary>Authored default literal.</summary>
    public string DefaultValue => _property.DefaultValue;
    /// <summary>Immutable declared attributes.</summary>
    public IReadOnlyList<ShaderPropertyAttribute> Attributes { get; }
    /// <summary>Combined inclusive lower bound.</summary>
    public double? Minimum { get; }
    /// <summary>Combined inclusive upper bound.</summary>
    public double? Maximum { get; }
    /// <summary>Allowed numeric scalar values, empty if unrestricted.</summary>
    public IReadOnlyList<double> EnumValues { get; }
    /// <summary>Named integer choices in declaration order; empty for a numeric-only Enum.</summary>
    public IReadOnlyList<ShaderEnumOption> EnumOptions { get; }
    /// <summary>Whether explicit numeric range correction is enabled.</summary>
    public bool Clamp => Has("Clamp");
    /// <summary>Editor display label, falling back to legacy label and property name.</summary>
    public string DisplayName => Text("DisplayName") ?? _property.DisplayName ?? Name;
    /// <summary>Documentation text.</summary>
    public string? Tooltip => Text("Tooltip");
    /// <summary>Editor group.</summary>
    public string? Group => Text("Group");
    /// <summary>Display units without numeric conversion.</summary>
    public string? Unit => Text("Unit");
    /// <summary>Positive editor step, without assignment quantization.</summary>
    public double? Step => Find("Step") is { } attribute ? (double)attribute.Arguments[0].Value : null;
    /// <summary>Requests a color editor.</summary>
    public bool Color => Has("Color");
    /// <summary>Requests an HDR color editor.</summary>
    public bool HDR => Has("HDR");
    /// <summary>Requests a hidden editor field.</summary>
    public bool Hidden => Has("Hidden");
    /// <summary>Editor-only read-only hint; runtime setters remain available.</summary>
    public bool ReadOnly => Has("ReadOnly");
    /// <summary>Requests logarithmic editor scaling.</summary>
    public bool Logarithmic => Has("Logarithmic");
    /// <summary>Whether an attribute is present.</summary>
    public bool Has(string name) => _byName.ContainsKey(name);
    private ShaderPropertyAttribute? Find(string name) => _byName.GetValueOrDefault(name);
    private string? Text(string name) => Find(name)?.Arguments[0].Value as string;
    private ShaderPropertyValidationException Error(string message, ShaderPropertyAttribute? attribute = null, int argument = -1) => new(Name, message, attribute, argument);

    internal ShaderPropertyMetadata(ShaderPropertyDefinition property)
    {
        _property = property;
        Attributes = property.Attributes;
        double? minimum = null, maximum = null;
        foreach (var attribute in Attributes)
        {
            var descriptor = ShaderPropertyAttributeRegistry.Find(attribute.Name) ?? throw Error($"Unknown attribute [{attribute.Name}].", attribute);
            if (!_byName.TryAdd(attribute.Name,attribute)) throw Error($"Duplicate [{attribute.Name}].", attribute);
            if (!descriptor.Supports(Type)) throw Error($"[{attribute.Name}] is incompatible with {Type}.", attribute);
            if (attribute.Arguments.Count < descriptor.MinimumArguments || attribute.Arguments.Count > descriptor.MaximumArguments)
                throw Error($"Expected {descriptor.Signature}.", attribute);
            for (var index = 0; index < attribute.Arguments.Count; index++)
            {
                var value = attribute.Arguments[index].Value;
                if (descriptor.ArgumentKind == "number" ? value is not double : descriptor.ArgumentKind == "string" && value is not string)
                    throw Error($"[{attribute.Name}] argument {index + 1} must be {descriptor.ArgumentKind}.", attribute, index);
            }
            if (attribute.Name is "Range" or "Min" or "Max")
            {
                var low = (double)attribute.Arguments[0].Value;
                if (Type is ShaderPropertyType.Int or ShaderPropertyType.UInt)
                    foreach (var argument in attribute.Arguments)
                    {
                        var number = (double)argument.Value;
                        if (number != Math.Truncate(number) || number < (Type == ShaderPropertyType.UInt ? 0 : int.MinValue) || number > (Type == ShaderPropertyType.UInt ? uint.MaxValue : int.MaxValue))
                            throw Error("Integer bounds must be representable whole numbers.", attribute);
                    }
                if (attribute.Name == "Range")
                {
                    var high = (double)attribute.Arguments[1].Value;
                    if (low > high) throw Error("Range minimum exceeds maximum.", attribute);
                    minimum = Math.Max(minimum ?? double.NegativeInfinity, low);
                    maximum = Math.Min(maximum ?? double.PositiveInfinity, high);
                }
                else if (attribute.Name == "Min") minimum = Math.Max(minimum ?? double.NegativeInfinity, low);
                else maximum = Math.Min(maximum ?? double.PositiveInfinity, low);
            }
        }
        Minimum = minimum; Maximum = maximum;
        if(minimum is { } lowBound && !double.IsFinite(Normalize(lowBound)) || maximum is { } highBound && !double.IsFinite(Normalize(highBound)))
            throw Error("Numeric bounds must be representable by the property type.",Find("Range") ?? Find("Min") ?? Find("Max"));
        if (minimum > maximum) throw Error("Numeric constraints have an empty intersection.", Find("Range") ?? Find("Max"));
        if (Clamp && minimum is null && maximum is null) throw Error("[Clamp] requires Range, Min or Max.", Find("Clamp"));
        if (Has("NonZero") && minimum == 0 && maximum == 0) throw Error("[NonZero] conflicts with the zero-only range.", Find("NonZero"));
        if (Has("SRGB") && (Has("Linear") || Has("NormalMap"))) throw Error("SRGB conflicts with Linear/NormalMap resource requirements.", Find("SRGB"));
        if (Step is <= 0) throw Error("Step must be positive.", Find("Step"), 0);
        if (Logarithmic && (minimum is null or <= 0 || maximum is null || maximum <= minimum || Normalize(minimum.Value)<=0 || Normalize(maximum.Value)<=Normalize(minimum.Value)))
            throw Error("Logarithmic requires positive finite bounds with min < max.", Find("Logarithmic"));
        (EnumValues,EnumOptions) = CreateEnum();
        foreach (var value in EnumValues) ValidateNumber(value, false);
        if (Has("PowerOfTwo"))
        {
            var first = Math.Pow(2, Math.Ceiling(Math.Log2(Math.Max(1, minimum ?? 1))));
            if (first > (maximum ?? (Type == ShaderPropertyType.UInt ? uint.MaxValue : int.MaxValue))) throw Error("No power of two satisfies the range.", Find("PowerOfTwo"));
        }
    }

    private double Normalize(double number)
    {
        if (Type is ShaderPropertyType.Int or ShaderPropertyType.UInt)
        {
            if (number != Math.Truncate(number) || number < (Type == ShaderPropertyType.UInt ? 0 : int.MinValue) || number > (Type == ShaderPropertyType.UInt ? uint.MaxValue : int.MaxValue))
                throw Error($"Enum value {number} is not representable by {Type}.", Find("Enum"));
        }
        return Type is ShaderPropertyType.Float or ShaderPropertyType.Vector2 or ShaderPropertyType.Vector3 or ShaderPropertyType.Vector4 ? (float)number : number;
    }

    /// <summary>Validates one scalar/component and returns an explicitly clamped value, if enabled.</summary>
    /// <param name="value">Assigned numeric value.</param>
    /// <returns>Accepted value. Failure never changes material state.</returns>
    public double ValidateNumber(double value) => ValidateNumber(value, true);
    private double ValidateNumber(double value, bool allowClamp)
    {
        var original = value;
        if (!double.IsFinite(value))
        {
            if(Has("Finite")) throw Error($"Rejected {value}: expected a finite value.", Find("Finite"));
            throw new ArgumentOutOfRangeException(nameof(value),$"Property '{Name}' rejected {value}: expected a finite value.");
        }
        if(Type is ShaderPropertyType.Int or ShaderPropertyType.UInt && (value!=Math.Truncate(value) || value<(Type==ShaderPropertyType.UInt?0:int.MinValue) || value>(Type==ShaderPropertyType.UInt?uint.MaxValue:int.MaxValue)))
            throw Error($"Rejected {value}: not representable by {Type}.");
        // Float bounds use the representable float endpoint, avoiding Range(0.1,...) rejecting float 0.1.
        var low = Minimum is { } minimum ? Normalize(minimum) : double.NegativeInfinity;
        var high = Maximum is { } maximum ? Normalize(maximum) : double.PositiveInfinity;
        if (allowClamp && Clamp) value = Math.Clamp(value, low, high);
        if (value < low || value > high) throw Error($"Rejected {original.ToString(CultureInfo.InvariantCulture)}: expected [{low}, {high}].", Find("Range") ?? Find("Min") ?? Find("Max"));
        if (Has("NonZero") && value == 0) throw Error($"Rejected {original}: NonZero requires a nonzero value.", Find("NonZero"));
        if (Has("PowerOfTwo") && (value <= 0 || value != Math.Truncate(value) || ((ulong)value & ((ulong)value - 1)) != 0))
            throw Error($"Rejected {original}: PowerOfTwo requires a positive integer power of two.", Find("PowerOfTwo"));
        if (EnumValues.Count > 0 && !EnumValues.Contains(value)) throw Error($"Rejected {original}: expected Enum({string.Join(", ", EnumValues)}).", Find("Enum"));
        return value;
    }

    /// <summary>Checks an actual sampled view without reinterpreting its pixels or color space.</summary>
    /// <param name="format">Actual sampled image format.</param>
    /// <param name="mipLevels">Actual number of mip levels.</param>
    public void ValidateTexture(ForgeRenderTargetColorFormat format, uint mipLevels)
    {
        if (Has("SRGB") && format != ForgeRenderTargetColorFormat.Rgba8Srgb) throw Error($"Texture {format} violates SRGB; supply an sRGB view.", Find("SRGB"));
        if ((Has("Linear") || Has("NormalMap")) && format == ForgeRenderTargetColorFormat.Rgba8Srgb) throw Error("Texture sRGB view violates Linear/NormalMap.", Find("Linear") ?? Find("NormalMap"));
        if (Has("NoMipmaps") && mipLevels != 1) throw Error($"Texture has {mipLevels} mip levels; NoMipmaps requires one.", Find("NoMipmaps"));
    }
}
