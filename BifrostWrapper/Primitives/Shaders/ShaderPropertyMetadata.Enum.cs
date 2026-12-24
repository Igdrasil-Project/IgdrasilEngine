namespace IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

public sealed partial class ShaderPropertyMetadata
{
    private (IReadOnlyList<double>,IReadOnlyList<ShaderEnumOption>) CreateEnum()
    {
        var attribute=Find("Enum");
        if(attribute is null) return (Array.Empty<double>(),Array.Empty<ShaderEnumOption>());
        var arguments=attribute.Arguments.Select(item=>item.Value).ToArray();
        var numeric=arguments.All(item=>item is double);
        var automatic=arguments.All(item=>item is string);
        if(!numeric && Type is not (ShaderPropertyType.Int or ShaderPropertyType.UInt))
            throw Error("Textual Enum requires Int or UInt.",attribute);
        if(!numeric && !automatic && arguments.Length%2!=0)
            throw Error("Enum expects numbers, labels, or complete label/value pairs.",attribute,arguments.Length-1);
        var values=new List<double>(); var choices=new List<ShaderEnumOption>();
        var labels=new HashSet<string>(StringComparer.Ordinal);
        for(var index=0;index<arguments.Length;index+=numeric || automatic?1:2)
        {
            string? label=null;
            var valueIndex=index;
            double value;
            if(numeric) value=(double)arguments[index];
            else
            {
                if(arguments[index] is not string text || string.IsNullOrWhiteSpace(text))
                    throw Error("Enum label must be a nonempty string.",attribute,index);
                label=text;
                if(!labels.Add(label)) throw Error($"Duplicate Enum label '{label}'.",attribute,index);
                if(automatic) value=index;
                else
                {
                    valueIndex=index+1;
                    if(arguments[valueIndex] is not double number) throw Error("Expected a numeric value after the Enum label.",attribute,valueIndex);
                    value=number;
                }
            }
            if(Type is ShaderPropertyType.Int or ShaderPropertyType.UInt &&
                (value!=Math.Truncate(value) || value<(Type==ShaderPropertyType.UInt?0:int.MinValue) || value>(Type==ShaderPropertyType.UInt?uint.MaxValue:int.MaxValue)))
                throw Error($"Enum value {value} is not representable by {Type}.",attribute,valueIndex);
            value=Normalize(value);
            if(!double.IsFinite(value)) throw Error("Enum value must be finite and representable.",attribute,valueIndex);
            if(values.Contains(value)) throw Error($"Duplicate Enum value {value}.",attribute,valueIndex);
            values.Add(value);
            if(label is not null) choices.Add(new(label,value));
        }
        return (Array.AsReadOnly(values.ToArray()),Array.AsReadOnly(choices.ToArray()));
    }

    /// <summary>Resolves an exact, case-sensitive Enum label without changing material state.</summary>
    /// <param name="label">A declared textual Enum label.</param>
    /// <returns>The associated integer value.</returns>
    /// <exception cref="ShaderPropertyValidationException">No labeled Enum or no matching label exists.</exception>
    public double ResolveEnum(string label)
    {
        ArgumentNullException.ThrowIfNull(label);
        if(EnumOptions.Count==0) throw Error("No textual Enum is declared; use the typed numeric setter.",Find("Enum"));
        return EnumOptions.FirstOrDefault(item=>item.Label==label)?.Value ??
            throw Error($"Unknown Enum label '{label}'. Expected one of: {string.Join(", ",EnumOptions.Select(item=>item.Label))}.",Find("Enum"));
    }
}
