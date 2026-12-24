using System.Buffers.Binary;
using System.Runtime.InteropServices;
using IgdrasilEngine.Engine.Bifrost.Forge.Interop;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Typed named values and retained texture bindings for one material, compute program or pipeline.</summary>
public sealed class ForgeParameters : IDisposable
{
    private readonly Action _checkOwner, _checkDispose;
    private readonly Action<ForgeObject> _validateResource;
    internal ForgeStorageBuffer? StorageBuffer { get; private set; }
    private byte[] _data;
    private ForgeTexture?[] _textures;
    private bool[] _textureAssigned;
    private bool _disposed;
    internal bool Dirty { get; set; }
    internal long Version { get; private set; }
    internal ReadOnlySpan<byte> Data => _data;
    internal IReadOnlyList<ForgeTexture?> Textures => _textures;
    /// <summary>Immutable schema used to validate all setters.</summary>
    public ForgeParameterLayout Layout { get; }

    /// <summary>Creates an independent parameter collection with Rune defaults.</summary>
    /// <param name="properties">Supported property declarations.</param>
    public ForgeParameters(IEnumerable<ShaderPropertyDefinition> properties)
        : this(new ForgeParameterLayout(properties),() => { },texture => texture.CheckUsable(),() => { }) { }

    internal ForgeParameters(ForgeParameterLayout layout, Action check, Action<ForgeObject> validateResource, Action checkDispose)
    {
        Layout = layout; _checkOwner = check; _checkDispose = checkDispose; _validateResource = validateResource;
        _data = new byte[layout.ByteSize]; _textures = new ForgeTexture?[layout.TextureCount]; _textureAssigned = new bool[layout.TextureCount];
        foreach (var property in layout.Properties)
        {
            var value = property.CreateDefaultValue();
            switch (value)
            {
                case float number: SetFloat(property.Name,number); break;
                case int number: SetInt(property.Name,number); break;
                case uint number: SetUInt(property.Name,number); break;
                case bool boolean: SetBool(property.Name,boolean); break;
                case FVector2 vector: SetVector(property.Name,vector); break;
                case FVector3 vector: SetVector(property.Name,vector); break;
                case FVector4 vector: SetVector(property.Name,vector); break;
                case FMatrix2x2 matrix: SetMatrix(property.Name,matrix); break;
                case FMatrix3x3 matrix: SetMatrix(property.Name,matrix); break;
                case FMatrix4x4 matrix: SetMatrix(property.Name,matrix); break;
            }
        }
        Version = 0; Dirty = layout.Properties.Count != 0;
    }
    private void Check() { _checkOwner(); ObjectDisposedException.ThrowIf(_disposed,this); }
    private void Changed() { Dirty = true; Version++; }
    private int Offset(string name, ShaderPropertyType type) { Check(); return Layout.Find(name,type).Offset; }

    private void Floats(
        string name,
        ShaderPropertyType type,
        ReadOnlySpan<float> values,
        int columns = 0)
    {
        Check();

        var entry = Layout.Find(name, type);
        var metadata = entry.Property.Metadata;

        Span<float> accepted = stackalloc float[values.Length];

        values.CopyTo(accepted);

        for (var index = 0; index < accepted.Length; index++)
        {
            if (!float.IsFinite(accepted[index]))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(values),
                    "Parameters must contain finite values.");
            }

            accepted[index] =
                (float)metadata.ValidateNumber(accepted[index]);
        }

        for (var index = 0; index < accepted.Length; index++)
        {
            var offset = columns == 0
                ? entry.GetOffset(0, index)
                : entry.GetOffset(
                    index / columns,
                    index % columns);

            BinaryPrimitives.WriteSingleLittleEndian(
                _data.AsSpan(offset, sizeof(float)),
                accepted[index]);
        }

        Changed();
    }

    /// <summary>Determines whether this parameter collection contains a property with the specified name.</summary>
    /// <param name="name">The property name to search for.</param>
    /// <returns>True if a property with the specified name exists; otherwise, false.</returns>
    public bool Has(string name) => Layout.Properties.Any(property => property.Name == name);

    /// <summary>Sets an Int/UInt property by an exact textual Enum label. Failed assignments leave state unchanged.</summary>
    /// <param name="name">Property identifier.</param>
    /// <param name="label">Case-sensitive declared Enum label.</param>
    public void SetEnum(string name,string label)
    {
        Check();
        var property=Layout.Properties.FirstOrDefault(item=>item.Name==name) ?? throw new KeyNotFoundException($"Unknown material property '{name}'.");
        var value=property.Metadata.ResolveEnum(label);
        if(property.Type==ShaderPropertyType.Int) SetInt(name,checked((int)value));
        else if(property.Type==ShaderPropertyType.UInt) SetUInt(name,checked((uint)value));
        else throw new ArgumentException($"Property '{name}' is not an Int/UInt textual Enum.");
    }

    /// <summary>Sets a Float property for subsequent draws/dispatches.</summary>
    public void SetFloat(string name, float value) => Floats(name,ShaderPropertyType.Float,[value]);
    /// <summary>Sets an Int property.</summary>
    public void SetInt(string name, int value) { var offset = Offset(name,ShaderPropertyType.Int); value=checked((int)Layout.Find(name,ShaderPropertyType.Int).Property.Metadata.ValidateNumber(value)); BinaryPrimitives.WriteInt32LittleEndian(_data.AsSpan(offset,4),value); Changed(); }
    /// <summary>Sets a UInt property.</summary>
    public void SetUInt(string name, uint value) { var offset = Offset(name,ShaderPropertyType.UInt); value=checked((uint)Layout.Find(name,ShaderPropertyType.UInt).Property.Metadata.ValidateNumber(value)); BinaryPrimitives.WriteUInt32LittleEndian(_data.AsSpan(offset,4),value); Changed(); }
    /// <summary>Sets a Bool property.</summary>
    public void SetBool(string name, bool value) { var offset = Offset(name,ShaderPropertyType.Bool); BinaryPrimitives.WriteUInt32LittleEndian(_data.AsSpan(offset,4),value ? 1u : 0u); Changed(); }
    /// <summary>Sets a Vector2 property.</summary>
    public void SetVector(string name, FVector2 value) => Floats(name,ShaderPropertyType.Vector2,[value.X,value.Y]);
    /// <summary>Sets a Vector3 property.</summary>
    public void SetVector(string name, FVector3 value) => Floats(name,ShaderPropertyType.Vector3,[value.X,value.Y,value.Z]);
    /// <summary>Sets a Vector4/Color property.</summary>
    public void SetVector(string name, FVector4 value) => Floats(name,ShaderPropertyType.Vector4,[value.X,value.Y,value.Z,value.W]);
    /// <summary>Sets a Matrix2x2 in IgdrasilMath's mathematical row order.</summary>
    public void SetMatrix(string name, FMatrix2x2 value) => Floats(name,ShaderPropertyType.Matrix2x2,MemoryMarshal.Cast<FMatrix2x2,float>(MemoryMarshal.CreateReadOnlySpan(ref value,1)),2);
    /// <summary>Sets a Matrix3x3 in IgdrasilMath's mathematical row order.</summary>
    public void SetMatrix(string name, FMatrix3x3 value) => Floats(name,ShaderPropertyType.Matrix3x3,MemoryMarshal.Cast<FMatrix3x3,float>(MemoryMarshal.CreateReadOnlySpan(ref value,1)),3);
    /// <summary>Sets a Matrix4x4 in IgdrasilMath's mathematical row order; no transpose is required.</summary>
    public void SetMatrix(string name, FMatrix4x4 value) => Floats(name,ShaderPropertyType.Matrix4x4,MemoryMarshal.Cast<FMatrix4x4,float>(MemoryMarshal.CreateReadOnlySpan(ref value,1)),4);
    /// <summary>Retains a sampled texture independently of the caller's handle. Null selects white for Texture2D; UIntTexture2D must be bound before execution.</summary>
    public void SetTexture(string name, ForgeTexture? texture)
    {
        Check(); var entry = Layout.FindTexture(name);
        ForgeTexture? retained = null;
        if (texture is not null)
        {
            _validateResource(texture);
            var expectedKind = entry.Property.Type switch
            {
                ShaderPropertyType.Texture3D => ForgeTextureKind.Texture3D,
                ShaderPropertyType.TextureCube => ForgeTextureKind.TextureCube,
                _ => ForgeTextureKind.Texture2D
            };
            if (texture.Kind != expectedKind)
                throw new ArgumentException($"Texture dimension does not match property '{name}'.");
            var unsigned = texture.ColorFormat is ForgeRenderTargetColorFormat.R32Uint or ForgeRenderTargetColorFormat.Rg32Uint or ForgeRenderTargetColorFormat.Rgba32Uint;
            if (unsigned != (entry.Property.Type == ShaderPropertyType.UIntTexture2D) || texture.ColorFormat == ForgeRenderTargetColorFormat.None)
                throw new ArgumentException($"Texture numeric type does not match property '{name}'.");
            entry.Property.Metadata.ValidateTexture(texture.ColorFormat,texture.MipLevels);
            retained = Retain(texture);
        }
        else entry.Property.Metadata.ValidateTexture(ForgeRenderTargetColorFormat.Rgba8,1); // Native null fallback is linear white.
        _textures[entry.Texture]?.Dispose(); _textures[entry.Texture] = retained; _textureAssigned[entry.Texture] = true; Changed();
    }
    private static ForgeTexture Retain(ForgeTexture texture)
    {
        texture.CheckUsable(); ForgeNative.Check(ForgeNative.RetainTexture(texture.Handle,out var result));
        return new ForgeTexture(result, texture.Context!, texture.IsReadOnlyDefault, texture.Kind);
    }
    /// <summary>Resolves unassigned sampled-texture defaults through the application's asset loader. Returned source handles remain loader-owned.</summary>
    /// <param name="loader">Loads a path or asset identifier declared as the property's default.</param>
    public void LoadTextures(Func<string,ForgeTexture> loader)
    {
        Check(); ArgumentNullException.ThrowIfNull(loader);
        foreach (var property in Layout.Properties.Where(property => property.Type is ShaderPropertyType.Texture2D or ShaderPropertyType.UIntTexture2D or ShaderPropertyType.Texture3D or ShaderPropertyType.TextureCube))
        {
            var entry = Layout.FindTexture(property.Name); var path = (string)property.CreateDefaultValue()!;
            if (!_textureAssigned[entry.Texture] && path.Length != 0 && !IsDefaultTexture(path))
                SetTexture(property.Name,loader(path) ?? throw new InvalidOperationException($"Texture loader returned null for '{path}'."));
        }
    }
    internal static bool IsDefaultTexture(string name) => name.Equals("white",StringComparison.OrdinalIgnoreCase) || name.Equals("black",StringComparison.OrdinalIgnoreCase) || name.Equals("normal",StringComparison.OrdinalIgnoreCase);
    internal void ResolveDefaultTextures(ForgeContext context)
    {
        foreach (var property in Layout.Properties)
        {
            if (property.Type != ShaderPropertyType.Texture2D) continue;
            var entry = Layout.FindTexture(property.Name); var name = (string)property.CreateDefaultValue()!;
            if (_textureAssigned[entry.Texture] || !IsDefaultTexture(name) || name.Equals("white",StringComparison.OrdinalIgnoreCase)) continue;
            using var texture = context.GetDefaultTexture(name); SetTexture(property.Name,texture);
        }
    }
    /// <summary>Retains the storage buffer bound to a Rune StorageBuffer property.</summary>
    public void SetStorageBuffer(string name, ForgeStorageBuffer buffer)
    {
        Check();
        ArgumentNullException.ThrowIfNull(buffer);
        _ = Layout.Find(name, ShaderPropertyType.StorageBuffer);
        _validateResource(buffer);
        var retained = buffer.Retain();
        StorageBuffer?.Dispose();
        StorageBuffer = retained;
        Changed();
    }

    internal void ValidateResources()
    {
        Check();
        if (Layout.StorageName is { } storageName && StorageBuffer is null)
            throw new InvalidOperationException($"StorageBuffer property '{storageName}' is unbound.");
        foreach (var property in Layout.Properties.Where(property => property.Type is ShaderPropertyType.Texture2D or ShaderPropertyType.UIntTexture2D or ShaderPropertyType.Texture3D or ShaderPropertyType.TextureCube))
        {
            var entry = Layout.FindTexture(property.Name); var path = (string)property.CreateDefaultValue()!;
            if(_textures[entry.Texture] is null && property.Type==ShaderPropertyType.Texture2D)
                property.Metadata.ValidateTexture(ForgeRenderTargetColorFormat.Rgba8,1);
            if ((property.Type != ShaderPropertyType.Texture2D && _textures[entry.Texture] is null) || (!_textureAssigned[entry.Texture] && path.Length != 0 && !IsDefaultTexture(path)))
                throw new InvalidOperationException($"Texture property '{property.Name}' default '{path}' is not loaded. Use SetTexture or LoadTextures.");
        }
    }
    internal void CopyFrom(ForgeParameters source)
    {
        Check(); source.Check();
        if (!Layout.Properties.SequenceEqual(source.Layout.Properties)) throw new ArgumentException("Parameter schemas differ.");
        ForgeStorageBuffer? storage = null;
        var copies = new ForgeTexture?[_textures.Length];
        try
        {
            for (var index = 0; index < copies.Length; index++)
            {
                if (source._textures[index] is not { } texture) continue;
                _validateResource(texture);
                copies[index] = Retain(texture);
            }
            if (source.StorageBuffer is { } buffer)
            {
                _validateResource(buffer);
                storage = buffer.Retain();
            }
        }
        catch
        {
            foreach (var texture in copies) texture?.Dispose();
            throw;
        }
        StorageBuffer?.Dispose();
        StorageBuffer = storage;
        foreach (var texture in _textures) texture?.Dispose();
        _textures = copies; source._textureAssigned.CopyTo(_textureAssigned,0); source._data.CopyTo(_data,0); Changed();
    }
    /// <summary>Releases retained texture and buffer handles. Materials and pipelines dispose their owned collections automatically.</summary>
    public void Dispose()
    {
        if (_disposed) return; _checkDispose();
        foreach (var texture in _textures) texture?.Dispose();
        StorageBuffer?.Dispose();
        _disposed = true;
    }
}
