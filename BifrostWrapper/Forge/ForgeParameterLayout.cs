using System.Text;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Deterministic material schema: 16-byte numeric slots and up to eight named sampled textures.</summary>
public sealed class ForgeParameterLayout
{
    private readonly Dictionary<string,(ShaderPropertyDefinition Property,int Offset,int Texture)> _entries = new(StringComparer.Ordinal);
    /// <summary>Definitions in declaration order.</summary>
    public IReadOnlyList<ShaderPropertyDefinition> Properties { get; }
    /// <summary>Numeric uniform bytes, at most 16384.</summary>
    public int ByteSize { get; }
    /// <summary>Number of named textures.</summary>
    public int TextureCount { get; }
    internal string? StorageName { get; }
    /// <summary>Validates supported types, names, duplicates and portable resource limits.</summary>
    /// <param name="properties">Rune property declarations.</param>
    public ForgeParameterLayout(IEnumerable<ShaderPropertyDefinition> properties)
    {
        ArgumentNullException.ThrowIfNull(properties); Properties = Array.AsReadOnly(properties.ToArray());
        var offset = 0; var texture = 0;
        foreach (var property in Properties)
        {
            _ = property.CreateDefaultValue(); // Also validates metadata after deserialization, before any native allocation/upload.
            ValidateName(property.Name);
            if (property.Type == ShaderPropertyType.StorageBuffer)
            {
                if (StorageName is not null || (string)property.CreateDefaultValue()! != "")
                    throw new ArgumentException("Forge supports one StorageBuffer with an empty default.");
                StorageName = property.Name;
                if (!_entries.TryAdd(property.Name, (property, 0, -1)))
                    throw new ArgumentException($"Duplicate property '{property.Name}'.");
                continue;
            }
            var slots = property.Type switch
            {
                ShaderPropertyType.Float or ShaderPropertyType.Int or ShaderPropertyType.UInt or ShaderPropertyType.Bool or
                ShaderPropertyType.Vector2 or ShaderPropertyType.Vector3 or ShaderPropertyType.Vector4 => 1,
                ShaderPropertyType.Matrix2x2 => 2, ShaderPropertyType.Matrix3x3 => 3, ShaderPropertyType.Matrix4x4 => 4,
                ShaderPropertyType.Texture2D or ShaderPropertyType.UIntTexture2D or ShaderPropertyType.Texture3D or ShaderPropertyType.TextureCube => 0,
                _ => throw new NotSupportedException($"Forge property '{property.Name}' has unsupported type {property.Type}.")
            };
            if (!_entries.TryAdd(property.Name,(property,offset,slots == 0 ? texture++ : -1))) throw new ArgumentException($"Duplicate property '{property.Name}'.");
            offset += slots * 16;
        }
        if (offset > 16384 || texture > 8) throw new ArgumentException("Forge supports at most 16 KiB of numeric properties and sixteen named textures.");
        ByteSize = offset; TextureCount = texture;
    }
    internal static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !Regex.IsMatch(name,@"^[A-Za-z_][A-Za-z0-9_]*$") || name.StartsWith("Rune",StringComparison.Ordinal) || name.StartsWith("_Rune",StringComparison.Ordinal) || name == "main")
            throw new ArgumentException($"Invalid or reserved property identifier '{name}'.");
    }
    internal (ShaderPropertyDefinition Property,int Offset,int Texture) Find(string name, ShaderPropertyType type)
    {
        if (!_entries.TryGetValue(name,out var entry)) throw new KeyNotFoundException($"Unknown material property '{name}'.");
        if (entry.Property.Type != type) throw new ArgumentException($"Property '{name}' is {entry.Property.Type}, not {type}.");
        return entry;
    }
    internal (ShaderPropertyDefinition Property,int Offset,int Texture) FindTexture(string name)
    {
        if (!_entries.TryGetValue(name,out var entry)) throw new KeyNotFoundException($"Unknown material property '{name}'.");
        if (entry.Texture < 0) throw new ArgumentException($"Property '{name}' is not a texture.");
        return entry;
    }
    internal bool TryGetNumericProperty(string name, out ForgeNumericProperty property)
    {
        if (_entries.TryGetValue(name, out var entry) && entry.Texture < 0 && entry.Property.Type != ShaderPropertyType.StorageBuffer)
        {
            property = new ForgeNumericProperty(entry.Property.Name, entry.Property.Type, entry.Offset / 16);
            return true;
        }
        property = default;
        return false;
    }
    internal static string SlangTypeName(ShaderPropertyType type) => type switch
    {
        ShaderPropertyType.Float => "float", ShaderPropertyType.Int => "int", ShaderPropertyType.UInt => "uint", ShaderPropertyType.Bool => "bool",
        ShaderPropertyType.Vector2 => "float2", ShaderPropertyType.Vector3 => "float3", ShaderPropertyType.Vector4 => "float4",
        ShaderPropertyType.Matrix2x2 => "float2x2", ShaderPropertyType.Matrix3x3 => "float3x3", _ => "float4x4"
    };
    internal static string ToSlangPropertyValue(ShaderPropertyType type, int slot)
    {
        var data = $"_RunePropertyData[{slot}]";
        return type switch
        {
            ShaderPropertyType.Float => data + ".x", ShaderPropertyType.Int => $"asint({data}.x)", ShaderPropertyType.UInt => $"asuint({data}.x)", ShaderPropertyType.Bool => $"(asuint({data}.x) != 0)",
            ShaderPropertyType.Vector2 => data + ".xy", ShaderPropertyType.Vector3 => data + ".xyz", ShaderPropertyType.Vector4 => data,
            _ => SlangTypeName(type) + "(" + string.Join(",", Enumerable.Range(slot, type == ShaderPropertyType.Matrix2x2 ? 2 : type == ShaderPropertyType.Matrix3x3 ? 3 : 4)
                .Select(index => $"_RunePropertyData[{index}]" + (type == ShaderPropertyType.Matrix2x2 ? ".xy" : type == ShaderPropertyType.Matrix3x3 ? ".xyz" : ""))) + ")"
        };
    }
    /// <summary>Validates Forge aliases against the same declarations emitted by runtime lowering, without initializing graphics.</summary>
    public void ValidateBindings(IReadOnlyList<ShaderBindingDefinition> bindings) => _=ToSlang(bindings);
    internal string ToSlang(IReadOnlyList<ShaderBindingDefinition> bindings) => ToSlang(bindings, null);
    internal string ToSlang(IReadOnlyList<ShaderBindingDefinition> bindings, IReadOnlySet<string>? materializedProperties)
    {
        var builder = new StringBuilder();
        if (ByteSize != 0) builder.AppendLine($"[[vk::binding(3, 0)]] cbuffer RuneMaterialParameters {{ float4 _RunePropertyData[{ByteSize / 16}]; }};");
        foreach (var property in Properties)
        {
            var entry = _entries[property.Name]; var slot = entry.Offset / 16;
            if (property.Type == ShaderPropertyType.StorageBuffer)
            {
                builder.AppendLine($"[[vk::binding(15, 0)]] StructuredBuffer<uint> {property.Name};");
                continue;
            }
            if (entry.Texture >= 0)
            {
                var sampler = property.Type switch
                {
                    ShaderPropertyType.Texture3D => "Sampler3D",
                    ShaderPropertyType.TextureCube => "SamplerCube",
                    ShaderPropertyType.UIntTexture2D => "Sampler2D<uint4>",
                    _ => "Sampler2D"
                };
                var format = property.Type == ShaderPropertyType.UIntTexture2D ? "[vk::image_format(\"unknown\")] " : "";
                builder.AppendLine($"[[vk::binding({4 + entry.Texture}, 0)]] {format}{sampler} {property.Name};");
                continue;
            }
            if (materializedProperties is not null && !materializedProperties.Contains(property.Name))
                continue;
            var type = SlangTypeName(property.Type);
            var value = ToSlangPropertyValue(property.Type, slot);
            builder.AppendLine($"static {type} {property.Name} = {value};");
        }
        var symbols = new HashSet<string>(_entries.Keys,StringComparer.Ordinal);
        foreach (var binding in bindings)
        {
            if (binding.SourceKind == ShaderBindingSourceKind.Engine)
            {
                var cameraSymbol = binding.SourceName switch
                {
                    "Projection" => "RuneProjection",
                    "InverseProjection" => "RuneInverseProjection",
                    "View" => "RuneView",
                    "InverseView" => "RuneInverseView",
                    "CameraPosition" => "RuneCameraPosition",
                    "AmbientColor" => "RuneAmbientColor",
                    "AmbientIntensity" => "RuneAmbientIntensity",
                    "LightCount" => "RuneLightCount",
                    "Time" => "RuneTime",
                    "DeltaTime" => "RuneDeltaTime",
                    "FrameIndex" => "RuneFrameIndex",
                    "ViewportSize" => "RuneViewportSize",
                    "InverseViewportSize" => "RuneInverseViewportSize",
                    "RenderTargetSize" => "RuneRenderTargetSize",
                    "TexelSize" => "RuneTexelSize",
                    _ => throw new NotSupportedException($"Unsupported Forge Engine binding '{binding.SourceName}'.")
                };
                if (binding.Transpose && binding.SourceName is not ("View" or "InverseView" or "Projection" or "InverseProjection"))
                    throw new ArgumentException("Transpose requires a matrix engine binding.");
                ValidateName(binding.TargetName);
                if (!symbols.Add(binding.TargetName)) throw new ArgumentException($"Duplicate engine alias '{binding.TargetName}'.");
                builder.AppendLine($"#define {binding.TargetName} {(binding.Transpose ? $"transpose({cameraSymbol})" : cameraSymbol)}");
                continue;
            }
            if (binding.Transpose) throw new NotSupportedException("Forge properties use mathematical matrix rows; transpose aliases are not supported.");
            if (binding.SourceKind != ShaderBindingSourceKind.Property) throw new NotSupportedException("Forge custom parameters support Property aliases, not Engine bindings.");
            if (!_entries.TryGetValue(binding.SourceName,out var source)) throw new ArgumentException($"Unknown property binding '{binding.SourceName}'.");
            ValidateName(binding.TargetName);
            if (binding.TargetName == binding.SourceName) continue;
            if (!symbols.Add(binding.TargetName)) throw new ArgumentException($"Duplicate property alias '{binding.TargetName}'.");
            builder.AppendLine($"#define {binding.TargetName} {source.Property.Name}");
        }
        return builder.ToString();
    }
}
