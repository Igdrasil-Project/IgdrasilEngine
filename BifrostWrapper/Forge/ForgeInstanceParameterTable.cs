using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

/// <summary>A fixed-stride table of 32-bit instance words backed by a Forge storage buffer.</summary>
/// <remarks>Rows are contiguous. Slang reads words through StructuredBuffer&lt;uint&gt; and uses the stride to locate a row.</remarks>
public sealed class ForgeInstanceParameterTable : IDisposable
{
    private readonly ForgeContext _context;
    private readonly int _stride;
    private ForgeStorageBuffer? _buffer;
    private uint[] _words = [];
    private bool _disposed;

    /// <summary>Sets the number of 32-bit words in one instance row.</summary>
    public ForgeInstanceParameterTable(ForgeContext context, int wordsPerInstance)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(wordsPerInstance);
        _context = context;
        _stride = wordsPerInstance;
    }

    /// <summary>Replaces all rows on the render thread; identical data keeps the existing buffer.</summary>
    /// <returns>True when a new buffer was uploaded.</returns>
    public bool Update(ReadOnlySpan<uint> words)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _context.CheckUsable();
        if (words.Length == 0 || words.Length % _stride != 0)
            throw new ArgumentException("Supply at least one complete instance row.", nameof(words));
        if (words.SequenceEqual(_words)) return false;

        var snapshot = words.ToArray();
        var next = _context.CreateStorageBuffer(snapshot);
        _buffer?.Dispose();
        _buffer = next;
        _words = snapshot;
        return true;
    }

    /// <summary>Binds the current table and its row stride to Rune StorageBuffer and UInt properties.</summary>
    public void Bind(ForgeParameters parameters, string property, string strideProperty)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(parameters);
        var buffer = _buffer ?? throw new InvalidOperationException("Upload instance rows before binding the table.");
        _ = parameters.Layout.Find(strideProperty, ShaderPropertyType.UInt);
        parameters.SetStorageBuffer(property, buffer);
        parameters.SetUInt(strideProperty, (uint)_stride);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _buffer?.Dispose();
        _buffer = null;
        _words = [];
        _disposed = true;
    }
}
