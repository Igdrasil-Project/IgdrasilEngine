using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Mathematics.Matrices;
using IgdrasilEngine.Engine.Mathematics.Vectors;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>Named values owned by one pipeline. Use on the creating rendering thread.</summary>
public sealed class ForgeRuneInstance : IDisposable
{
    private readonly ForgeRenderPipeline _pipeline;
    private readonly ForgeRuneInstanceLayout? _layout;
    private readonly int _offset;
    private ForgeParameters? _parameters;
    private bool _disposed;

    internal ForgeRuneInstance(ForgeRenderPipeline pipeline, ForgeRuneInstanceLayout? layout, int offset, RuneLinkedImplementation? implementation)
    {
        _pipeline = pipeline;
        _layout = layout;
        _offset = offset;
        Implementation = implementation;
        _parameters = CreateDefaults();
    }

    /// <summary>Resolved contract and dispatch metadata, when linked to a contract.</summary>
    public RuneLinkedImplementation? Implementation { get; }

    /// <summary>Declared instance parameters and default values.</summary>
    public IReadOnlyList<ShaderPropertyDefinition> Properties => _layout?.Layout.Properties ?? [];

    /// <summary>Opaque index passed to the module's generated accessors.</summary>
    public uint InstanceIndex { get { Check(); return (uint)_offset; } }

    /// <summary>Returns the current typed value of a declared property.</summary>
    public T Get<T>(string name) where T : struct
    {
        var property = Find(name);
        var value = _layout!.Get(_parameters!, property);
        return value is T typed ? typed : throw TypeMismatch(property, typeof(T));
    }

    /// <summary>Sets a scalar, vector or matrix value by name.</summary>
    public void Set(string name, object value)
    {
        var property = Find(name);
        var parameters = _parameters!;
        switch (value)
        {
            case bool item when property.Type == ShaderPropertyType.Bool: parameters.SetBool(name, item); break;
            case int item when property.Type == ShaderPropertyType.Int: parameters.SetInt(name, item); break;
            case uint item when property.Type == ShaderPropertyType.UInt: parameters.SetUInt(name, item); break;
            case float item when property.Type == ShaderPropertyType.Float: parameters.SetFloat(name, item); break;
            case FVector2 item when property.Type == ShaderPropertyType.Vector2: parameters.SetVector(name, item); break;
            case FVector3 item when property.Type == ShaderPropertyType.Vector3: parameters.SetVector(name, item); break;
            case FVector4 item when property.Type == ShaderPropertyType.Vector4: parameters.SetVector(name, item); break;
            case FMatrix2x2 item when property.Type == ShaderPropertyType.Matrix2x2: parameters.SetMatrix(name, item); break;
            case FMatrix3x3 item when property.Type == ShaderPropertyType.Matrix3x3: parameters.SetMatrix(name, item); break;
            case FMatrix4x4 item when property.Type == ShaderPropertyType.Matrix4x4: parameters.SetMatrix(name, item); break;
            default: throw TypeMismatch(property, value.GetType());
        }

        _pipeline.MarkInstanceDataDirty();
    }
    /// <summary>Sets a scalar, vector or matrix value by name.</summary>
    public void Set<T>(string name, T value) where T : struct
    {
        var property = Find(name);
        var parameters = _parameters!;
        switch (value)
        {
            case bool item when property.Type == ShaderPropertyType.Bool: parameters.SetBool(name, item); break;
            case int item when property.Type == ShaderPropertyType.Int: parameters.SetInt(name, item); break;
            case uint item when property.Type == ShaderPropertyType.UInt: parameters.SetUInt(name, item); break;
            case float item when property.Type == ShaderPropertyType.Float: parameters.SetFloat(name, item); break;
            case FVector2 item when property.Type == ShaderPropertyType.Vector2: parameters.SetVector(name, item); break;
            case FVector3 item when property.Type == ShaderPropertyType.Vector3: parameters.SetVector(name, item); break;
            case FVector4 item when property.Type == ShaderPropertyType.Vector4: parameters.SetVector(name, item); break;
            case FMatrix2x2 item when property.Type == ShaderPropertyType.Matrix2x2: parameters.SetMatrix(name, item); break;
            case FMatrix3x3 item when property.Type == ShaderPropertyType.Matrix3x3: parameters.SetMatrix(name, item); break;
            case FMatrix4x4 item when property.Type == ShaderPropertyType.Matrix4x4: parameters.SetMatrix(name, item); break;
            default: throw TypeMismatch(property, typeof(T));
        }

        _pipeline.MarkInstanceDataDirty();
    }

    /// <summary>Sets a named float parameter.</summary>
    public void SetFloat(string name, float value) => Set(name, value);

    /// <summary>Sets a named three-component vector parameter.</summary>
    public void SetVector3(string name, FVector3 value) => Set(name, value);

    /// <summary>Restores all declared defaults.</summary>
    public void Reset()
    {
        Check();
        var defaults = CreateDefaults();
        _parameters?.Dispose();
        _parameters = defaults;
        _pipeline.MarkInstanceDataDirty();
    }

    internal ForgeParameters OwnerParameters => _pipeline.Parameters;

    internal RuneMediumInstance GetMedium() => new(
        (Implementation ?? throw new InvalidOperationException("The Rune instance is not linked to a contract.")).Id,
        InstanceIndex);

    internal void Write(Span<uint> words) => _layout?.Write(_parameters!, words[_offset..]);

    private ForgeParameters? CreateDefaults() => _layout is null
        ? null
        : new ForgeParameters(_layout.Layout, static () => { }, static resource => resource.CheckUsable(), static () => { });

    private ShaderPropertyDefinition Find(string name)
    {
        Check();
        return Properties.FirstOrDefault(property => property.Name == name)
            ?? throw new KeyNotFoundException($"Unknown Rune instance property '{name}' in '{_layout?.Schema.Module ?? Implementation?.Name}'.");
    }

    private static ArgumentException TypeMismatch(ShaderPropertyDefinition property, Type requested)
        => new($"Rune instance property '{property.Name}' has type {property.Type}, incompatible with {requested.Name}.");

    private void Check()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _pipeline.CheckInstanceAccess();
    }

    internal void Invalidate()
    {
        _parameters?.Dispose();
        _parameters = null;
        _disposed = true;
    }

    /// <summary>Releases the instance and its GPU storage slot.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _pipeline.ReleaseInstance(this, _offset, _layout?.WordCount ?? 0);
        Invalidate();
    }
}
