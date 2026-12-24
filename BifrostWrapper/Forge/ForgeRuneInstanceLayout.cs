using System.Buffers.Binary;
using System.Text;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

internal sealed class ForgeRuneInstanceLayout
{
    internal const string StorageProperty = "InstanceData";
    internal const int HeaderWords = 4;
    internal const uint RecordMagic = 0x52494E53;
    internal RuneInstanceSchema Schema { get; }
    internal ForgeParameterLayout Layout { get; }
    internal int WordCount => HeaderWords + Layout.ByteSize / sizeof(uint);

    internal ForgeRuneInstanceLayout(RuneInstanceSchema schema)
    {
        Schema = schema;
        Layout = new ForgeParameterLayout(schema.Properties);
    }

    internal static void Validate(string module, List<ShaderPropertyDefinition> properties)
    {
        try
        {
            foreach (var property in properties)
                if (property.Type is not (ShaderPropertyType.Bool or ShaderPropertyType.Int or ShaderPropertyType.UInt
                    or ShaderPropertyType.Float or ShaderPropertyType.Vector2 or ShaderPropertyType.Vector3
                    or ShaderPropertyType.Vector4 or ShaderPropertyType.Matrix2x2 or ShaderPropertyType.Matrix3x3
                    or ShaderPropertyType.Matrix4x4))
                    throw new FormatException($"Instance property '{property.Name}' has unsupported type {property.Type}. Use Bindings for resources.");
            _ = new ForgeParameterLayout(properties);
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException or NotSupportedException)
        {
            throw new FormatException($"InstanceProperties in module '{module}': {error.Message}", error);
        }
    }

    internal void Write(ForgeParameters parameters, Span<uint> destination)
    {
        destination[0] = RecordMagic;
        destination[1] = Schema.Tag;
        destination[2] = (uint)WordCount;
        for (var index = HeaderWords; index < WordCount; index++)
            destination[index] = BinaryPrimitives.ReadUInt32LittleEndian(parameters.Data[((index - HeaderWords) * sizeof(uint))..]);
    }

    internal object Get(ForgeParameters parameters, ShaderPropertyDefinition property)
    {
        var entry = Layout.Find(property.Name, property.Type);
        var offset = entry.Offset;

        float Read(int row, int column) =>
            BinaryPrimitives.ReadSingleLittleEndian(
                parameters.Data[entry.GetOffset(row, column)..]);
        return property.Type switch
        {
            ShaderPropertyType.Bool => BinaryPrimitives.ReadUInt32LittleEndian(parameters.Data[offset..]) != 0,
            ShaderPropertyType.Int => BinaryPrimitives.ReadInt32LittleEndian(parameters.Data[offset..]),
            ShaderPropertyType.UInt => BinaryPrimitives.ReadUInt32LittleEndian(parameters.Data[offset..]),
            ShaderPropertyType.Float => Read(0,0),
            ShaderPropertyType.Vector2 => new FVector2(Read(0,0), Read(0,1)),
            ShaderPropertyType.Vector3 => new FVector3(Read(0,0), Read(0,1), Read(0,2)),
            ShaderPropertyType.Vector4 => Row(0),
            ShaderPropertyType.Matrix2x2 => new FMatrix2x2(Read(0,0), Read(0,1), Read(1,0), Read(1,1)),
            ShaderPropertyType.Matrix3x3 => new FMatrix3x3(Read(0,0), Read(0,1), Read(0,2),
                Read(1,0), Read(1,1), Read(1,2), Read(2,0), Read(2,1), Read(2,2)),
            ShaderPropertyType.Matrix4x4 => new FMatrix4x4(Read(0,0), Read(0,1), Read(0,2), Read(0,3),
                Read(1,0), Read(1,1), Read(1,2), Read(1,3), Read(2,0), Read(2,1), Read(2,2), Read(2,3),
                Read(3,0), Read(3,1), Read(3,2), Read(3,3)),
            _ => throw new InvalidOperationException($"Unexpected instance property type {property.Type}.")
        };

        FVector4 Row(int row) => new(Read(row,0), Read(row,1), Read(row,2), Read(row,3));
    }

    internal void WriteSlang(StringBuilder code)
    {
        code.AppendLine("struct InstanceProperties {");
        foreach (var property in Layout.Properties)
            code.AppendLine($"    {SlangShape(property.Type).Type} {property.Name};");
        code.AppendLine("};");
        code.AppendLine("bool TryGetInstanceProperties(uint index, out InstanceProperties values) {");
        code.AppendLine("    values = (InstanceProperties)0;");
        code.AppendLine($"    uint count, stride; {StorageProperty}.GetDimensions(count, stride);");
        code.AppendLine($"    if ((index & 3u) != 0u || index >= count || count - index < {WordCount}u) return false;");
        code.AppendLine($"    if ({StorageProperty}[index] != {RecordMagic}u || {StorageProperty}[index + 1u] != {Schema.Tag}u || {StorageProperty}[index + 2u] != {WordCount}u) return false;");
        foreach (var property in Layout.Properties)
        {
            var (type, columns, rows) = SlangShape(property.Type);
            var entry = Layout.Find(property.Name, property.Type);

            string Word(int row, int column)
            {
                var offset = HeaderWords +
                             entry.GetOffset(row, column) / sizeof(uint);

                return $"{StorageProperty}[index + {offset}u]";
            }
            var expression = property.Type switch
            {
                ShaderPropertyType.Bool => Word(0,0) + " != 0u",
                ShaderPropertyType.Int => $"asint({Word(0,0)})",
                ShaderPropertyType.UInt => Word(0,0),
                ShaderPropertyType.Float => $"asfloat({Word(0,0)})",
                _ => $"{type}({string.Join(", ", Enumerable.Range(0, rows).SelectMany(row =>
                    Enumerable.Range(0, columns).Select(column => $"asfloat({Word(row,column)})")))})"
            };
            code.AppendLine($"    values.{property.Name} = {expression};");
        }
        code.AppendLine("    return true;");
        code.AppendLine("}");
        code.AppendLine("InstanceProperties GetInstanceProperties(uint index) { InstanceProperties result; TryGetInstanceProperties(index, result); return result; }");
        code.AppendLine("bool _RuneInstanceValid(uint index) {");
        code.AppendLine("    uint count, stride; InstanceData.GetDimensions(count, stride);");
        code.AppendLine($"    if ((index & 3u) != 0u || index >= count || count - index < {WordCount}u) return false;");
        code.AppendLine($"    return InstanceData[index] == {RecordMagic}u && InstanceData[index + 1u] == {Schema.Tag}u && InstanceData[index + 2u] == {WordCount}u;");
        code.AppendLine("}");
        code.AppendLine($"uint _RuneInstanceWord(uint index, uint wordOffset) {{ if (!_RuneInstanceValid(index)) return 0u; return InstanceData[index + {HeaderWords}u + wordOffset]; }}");
        foreach (var dimension in new[] { 2, 3, 4 })
        {
            var components = string.Join(", ", Enumerable.Range(0, dimension).Select(column =>
                column == 0 ? "asfloat(InstanceData[word])" : $"asfloat(InstanceData[word + {column}u])"));
            code.AppendLine($"float{dimension} _RuneInstanceRow{dimension}(uint index, uint wordOffset, uint row) {{");
            code.AppendLine($"    if (!_RuneInstanceValid(index) || row >= {dimension}u) return float{dimension}(0);");
            code.AppendLine($"    uint word = index + {HeaderWords}u + wordOffset + row * 4u;");
            code.AppendLine($"    return float{dimension}({components});");
            code.AppendLine("}");
            code.AppendLine($"float{dimension} _RuneInstanceFloat{dimension}(uint index, uint wordOffset) {{ return _RuneInstanceRow{dimension}(index, wordOffset, 0u); }}");
            var zeroRows = string.Join(", ", Enumerable.Repeat($"float{dimension}(0)", dimension));
            var rows = new List<string>();
            for (var row = 0; row < dimension; row++)
            {
                var rowComponents = string.Join(", ", Enumerable.Range(0, dimension).Select(column =>
                {
                    var offset = row * 4 + column;
                    return offset == 0 ? "asfloat(InstanceData[word])" : $"asfloat(InstanceData[word + {offset}u])";
                }));
                rows.Add($"float{dimension}({rowComponents})");
            }
            code.AppendLine($"float{dimension}x{dimension} _RuneInstanceMatrix{dimension}(uint index, uint wordOffset) {{");
            code.AppendLine($"    if (!_RuneInstanceValid(index)) return float{dimension}x{dimension}({zeroRows});");
            code.AppendLine($"    uint word = index + {HeaderWords}u + wordOffset;");
            code.AppendLine($"    return float{dimension}x{dimension}({string.Join(", ", rows)});");
            code.AppendLine("}");
        }
    }

    private static (string Type, int Columns, int Rows) SlangShape(ShaderPropertyType type) => type switch
    {
        ShaderPropertyType.Bool => ("bool",1,1),
        ShaderPropertyType.Int => ("int",1,1),
        ShaderPropertyType.UInt => ("uint",1,1),
        ShaderPropertyType.Float => ("float",1,1),
        ShaderPropertyType.Vector2 => ("float2",2,1),
        ShaderPropertyType.Vector3 => ("float3",3,1),
        ShaderPropertyType.Vector4 => ("float4",4,1),
        ShaderPropertyType.Matrix2x2 => ("float2x2",2,2),
        ShaderPropertyType.Matrix3x3 => ("float3x3",3,3),
        ShaderPropertyType.Matrix4x4 => ("float4x4",4,4),
        _ => throw new InvalidOperationException($"Unexpected instance property type {type}.")
    };
}
