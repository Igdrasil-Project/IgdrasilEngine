using System.Text;
using System.Text.RegularExpressions;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Deterministic material schema: 16-byte numeric slots and up to sixteen named sampled textures.</summary>
public sealed class ForgeParameterLayout
{
    /// <summary>Maximum number of sampled textures supported by a parameter layout.</summary>
    internal const int MaxTextureCount = 16;

    /// <summary>Bindings 12..16 are reserved. Keep the first eight slots compatible with compiled shaders.</summary>
    internal static int TextureBinding(int slot) => slot < 8 ? 4 + slot : 17 + (slot - 8);
    /// <summary>Gets the numeric layout shape for a supported shader property type.</summary>
    /// <param name="type">Shader property type to describe.</param>
    /// <returns>The number of columns, number of rows, and byte stride between matrix rows.</returns>
    /// <exception cref="NotSupportedException">Thrown when <paramref name="type"/> is not a supported numeric property type.</exception>
    internal static (int Columns, int Rows, int RowStride) GetNumericShape(ShaderPropertyType type) => type switch
    {
        ShaderPropertyType.Float or
            ShaderPropertyType.Int or
            ShaderPropertyType.UInt or
            ShaderPropertyType.Bool => (1, 1, 0),

        ShaderPropertyType.Vector2 => (2, 1, 0),
        ShaderPropertyType.Vector3 => (3, 1, 0),
        ShaderPropertyType.Vector4 => (4, 1, 0),

        ShaderPropertyType.Matrix2x2 => (2, 2, 8),
        ShaderPropertyType.Matrix3x3 => (3, 3, 16),
        ShaderPropertyType.Matrix4x4 => (4, 4, 16),

        _ => throw new NotSupportedException(
            $"Unsupported numeric property type {type}.")
    };
    
    private readonly Dictionary<string, ForgeParameterEntry> _entries = new(StringComparer.Ordinal);
    /// <summary>Definitions in declaration order.</summary>
    public IReadOnlyList<ShaderPropertyDefinition> Properties { get; }
    /// <summary>Numeric uniform bytes, at most 16384.</summary>
    public int ByteSize { get; }
    /// <summary>Number of named textures.</summary>
    public int TextureCount { get; }
    internal string? StorageName { get; }

    /// <summary>Validates supported types, names, duplicates and portable resource limits.</summary>
    /// <param name="properties">Rune property declarations.</param>
    public ForgeParameterLayout(
        IEnumerable<ShaderPropertyDefinition> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);

        Properties = Array.AsReadOnly(properties.ToArray());

        var allocator = new NumericAllocator();
        var numeric = new List<ShaderPropertyDefinition>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        var texture = 0;

        foreach (var property in Properties)
        {
            _ = property.CreateDefaultValue();

            ValidateName(property.Name);

            if (!names.Add(property.Name))
                throw new ArgumentException(
                    $"Duplicate property '{property.Name}'.");

            switch (property.Type)
            {
                case ShaderPropertyType.StorageBuffer:
                {
                    if (StorageName is not null ||
                        (string)property.CreateDefaultValue()! != "")
                    {
                        throw new ArgumentException(
                            "Forge supports one StorageBuffer " +
                            "with an empty default.");
                    }

                    StorageName = property.Name;

                    _entries.Add(
                        property.Name,
                        new ForgeParameterEntry(property, 0, -1));

                    break;
                }

                case ShaderPropertyType.Texture2D:
                case ShaderPropertyType.UIntTexture2D:
                case ShaderPropertyType.Texture3D:
                case ShaderPropertyType.TextureCube:
                {
                    _entries.Add(
                        property.Name,
                        new ForgeParameterEntry(property, 0, texture++));

                    break;
                }

                default:
                {
                    _ = GetNumericShape(property.Type);
                    numeric.Add(property);

                    break;
                }
            }
        }

        // Large properties first, small properties fill remaining gaps.
        foreach (var property in numeric
                     .OrderByDescending(property =>
                     {
                         var shape = GetNumericShape(property.Type);
                         return shape.Columns * shape.Rows;
                     })
                     .ThenByDescending(property =>
                         GetNumericShape(property.Type).Columns))
        {
            var (columns, rows, stride) =
                GetNumericShape(property.Type);

            var offset = allocator.Allocate(
                columns,
                rows,
                stride);

            _entries.Add(
                property.Name,
                new ForgeParameterEntry(
                    property,
                    offset,
                    -1,
                    stride));
        }

        ByteSize = allocator.ByteSize;
        TextureCount = texture;

        if (ByteSize > 16384 || TextureCount > MaxTextureCount)
        {
            throw new ArgumentException(
                "Forge supports at most 16 KiB of numeric " +
                $"properties and {MaxTextureCount} named textures.");
        }
    }

    internal static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !Regex.IsMatch(name,@"^[A-Za-z_][A-Za-z0-9_]*$") || name.StartsWith("Rune",StringComparison.Ordinal) || name.StartsWith("_Rune",StringComparison.Ordinal) || name == "main")
            throw new ArgumentException($"Invalid or reserved property identifier '{name}'.");
    }
    internal ForgeParameterEntry Find(string name, ShaderPropertyType type)
    {
        if (!_entries.TryGetValue(name,out var entry)) throw new KeyNotFoundException($"Unknown material property '{name}'.");
        if (entry.Property.Type != type) throw new ArgumentException($"Property '{name}' is {entry.Property.Type}, not {type}.");
        return entry;
    }
    internal ForgeParameterEntry FindTexture(string name)
    {
        if (!_entries.TryGetValue(name,out var entry)) throw new KeyNotFoundException($"Unknown material property '{name}'.");
        if (entry.Texture < 0) throw new ArgumentException($"Property '{name}' is not a texture.");
        return entry;
    }
    /// <summary>Validates Forge aliases against the same declarations emitted by runtime lowering, without initializing graphics.</summary>
    public void ValidateBindings(IReadOnlyList<ShaderBindingDefinition> bindings) => _=ToSlang(bindings);
    
    internal static string SlangRow(ForgeParameterEntry entry, int row, int columns)
    {
        return ForgeNumericProperty.FormatRow(entry.GetOffset(row, 0), columns);
    }

    internal bool TryGetNumericProperty(string name, out ForgeNumericProperty property)
    {
        if (_entries.TryGetValue(name, out var entry) && entry.Texture < 0 &&
            entry.Property.Type != ShaderPropertyType.StorageBuffer)
        {
            property = new ForgeNumericProperty(entry.Property.Name, entry.Property.Type,
                entry.Offset, entry.RowStride);
            return true;
        }
        property = default;
        return false;
    }

    internal static string SlangTypeName(ShaderPropertyType type) => type switch
    {
        ShaderPropertyType.Float => "float", ShaderPropertyType.Int => "int",
        ShaderPropertyType.UInt => "uint", ShaderPropertyType.Bool => "bool",
        ShaderPropertyType.Vector2 => "float2", ShaderPropertyType.Vector3 => "float3",
        ShaderPropertyType.Vector4 => "float4", ShaderPropertyType.Matrix2x2 => "float2x2",
        ShaderPropertyType.Matrix3x3 => "float3x3", ShaderPropertyType.Matrix4x4 => "float4x4",
        _ => throw new NotSupportedException($"Unsupported numeric property type {type}.")
    };

    internal static string ToSlangPropertyValue(ForgeNumericProperty property)
    {
        var (columns, rows, _) = GetNumericShape(property.Type);
        var data = property.SlangRow(0);
        return property.Type switch
        {
            ShaderPropertyType.Int => $"asint({data})",
            ShaderPropertyType.UInt => $"asuint({data})",
            ShaderPropertyType.Bool => $"(asuint({data}) != 0u)",
            _ when rows == 1 => data,
            _ => $"{SlangTypeName(property.Type)}({string.Join(", ", Enumerable.Range(0, rows).Select(property.SlangRow))})"
        };
    }

    internal string ToSlang(IReadOnlyList<ShaderBindingDefinition> bindings) => ToSlang(bindings, null);

    internal string ToSlang(IReadOnlyList<ShaderBindingDefinition> bindings, IReadOnlySet<string>? materializedProperties)
    {
        var builder = new StringBuilder();
        if (ByteSize != 0) builder.AppendLine($"[[vk::binding(3, 0)]] cbuffer RuneMaterialParameters {{ float4 _RunePropertyData[{ByteSize / 16}]; }};");
        foreach (var property in Properties)
        {
            var entry = _entries[property.Name];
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
                var format = property.Type == ShaderPropertyType.UIntTexture2D
                    ? "[vk::image_format(\"unknown\")] "
                    : "";
                builder.AppendLine($"[[vk::binding({TextureBinding(entry.Texture)}, 0)]] {format}{sampler} {property.Name};");
                continue;
            }

            if (materializedProperties is not null && !materializedProperties.Contains(property.Name))
                continue;
            var type = SlangTypeName(property.Type);
            var value = ToSlangPropertyValue(new ForgeNumericProperty(property.Name, property.Type,
                entry.Offset, entry.RowStride));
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
    
    private sealed class NumericAllocator
    {
        private readonly List<int> _slots = [];

        public int ByteSize => _slots.Count * 16;

        public int Allocate(
            int columns,
            int rows,
            int rowStride)
        {
            var stride = rowStride / sizeof(uint);

            for (var slot = 0; slot <= _slots.Count; slot++)
            {
                for (var component = 0;
                     component <= 4 - columns;
                     component++)
                {
                    var start = slot * 4 + component;

                    if (!CanAllocate(start, columns, rows, stride))
                        continue;

                    Reserve(start, columns, rows, stride);

                    return start * sizeof(uint);
                }
            }

            throw new InvalidOperationException(
                "Unable to allocate numeric property.");
        }

        private bool CanAllocate(
            int start,
            int columns,
            int rows,
            int stride)
        {
            for (var row = 0; row < rows; row++)
            {
                var word = start + row * stride;

                var slot = word / 4;
                var component = word % 4;

                if (component + columns > 4)
                    return false;

                var mask = ((1 << columns) - 1) << component;

                if (slot < _slots.Count &&
                    (_slots[slot] & mask) != 0)
                    return false;
            }

            return true;
        }

        private void Reserve(
            int start,
            int columns,
            int rows,
            int stride)
        {
            for (var row = 0; row < rows; row++)
            {
                var word = start + row * stride;

                var slot = word / 4;
                var component = word % 4;

                while (_slots.Count <= slot)
                    _slots.Add(0);

                _slots[slot] |=
                    ((1 << columns) - 1) << component;
            }
        }
    }
}