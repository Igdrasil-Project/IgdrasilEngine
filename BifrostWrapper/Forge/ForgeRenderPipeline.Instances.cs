using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;

namespace IgdrasilEngine.Engine.Bifrost.Forge;

public sealed partial class ForgeRenderPipeline
{
    private readonly Dictionary<string, ForgeRuneInstanceLayout> _instanceLayouts;
    private readonly IReadOnlyList<RuneLinkedImplementation> _linkedImplementations;
    private readonly HashSet<ForgeRuneInstance> _instances = [];
    private readonly Dictionary<int, Stack<int>> _freeInstanceOffsets = [];
    private int _instanceWordCount = ForgeRuneInstanceLayout.HeaderWords;
    private bool _instanceDataDirty = true;

    /// <summary>Returns the current dispatch ID for a linked implementation.</summary>
    public uint GetImplementationId(string implementation, string? contract = null)
        => ResolveImplementation(implementation, contract).Id;

    /// <summary>Creates an instance of the named implementation with its module defaults.</summary>
    public ForgeRuneInstance CreateInstance(string implementation, string? contract = null)
    {
        var link = ResolveImplementation(implementation, contract);
        return AllocateInstance(_instanceLayouts.GetValueOrDefault(link.Module), link);
    }

    /// <summary>Creates an instance of a module independently of contract dispatch.</summary>
    public ForgeRuneInstance CreateModuleInstance(string module)
    {
        CheckInstanceAccess();
        if (!_instanceLayouts.TryGetValue(module, out var layout))
            throw new KeyNotFoundException($"Module '{module}' has no InstanceProperties in this pipeline.");
        return AllocateInstance(layout, null);
    }

    private RuneLinkedImplementation ResolveImplementation(string implementation, string? contract)
    {
        Check();
        var matches = _linkedImplementations.Where(link =>
            link.Name == implementation && (contract is null || contract == link.Contract)).ToArray();
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new KeyNotFoundException($"Rune implementation '{implementation}' is not linked{(contract is null ? "" : $" for contract '{contract}'")}."),
            _ => throw new ArgumentException($"Rune implementation '{implementation}' is linked to multiple contracts. Specify the contract.", nameof(contract))
        };
    }

    private ForgeRuneInstance AllocateInstance(ForgeRuneInstanceLayout? layout, RuneLinkedImplementation? link)
    {
        CheckInstanceAccess();
        var offset = 0;
        if (layout is not null)
        {
            if (!_freeInstanceOffsets.TryGetValue(layout.WordCount, out var offsets) || !offsets.TryPop(out offset))
            {
                offset = _instanceWordCount;
                _instanceWordCount = checked(offset + layout.WordCount);
            }
            _instanceDataDirty = true;
        }

        var instance = new ForgeRuneInstance(this, layout, offset, link);
        _instances.Add(instance);
        return instance;
    }

    internal void CheckInstanceAccess()
    {
        Check();
        if (_executing) throw new InvalidOperationException("Update Rune instances before executing the pipeline.");
    }

    internal void MarkInstanceDataDirty() => _instanceDataDirty = true;

    internal void ReleaseInstance(ForgeRuneInstance instance, int offset, int wordCount)
    {
        CheckInstanceAccess();
        _instances.Remove(instance);
        if (wordCount == 0) return;
        if (!_freeInstanceOffsets.TryGetValue(wordCount, out var offsets))
            _freeInstanceOffsets.Add(wordCount, offsets = new Stack<int>());
        offsets.Push(offset);
        MarkInstanceDataDirty();
    }

    private void UploadInstances()
    {
        if (!_instanceDataDirty || _instanceLayouts.Count == 0) return;
        var words = new uint[_instances.Count == 0 ? ForgeRuneInstanceLayout.HeaderWords : _instanceWordCount];
        foreach (var instance in _instances) instance.Write(words);
        using var buffer = _context.CreateStorageBuffer(words);
        Parameters.SetStorageBuffer(ForgeRuneInstanceLayout.StorageProperty, buffer);
        _instanceDataDirty = false;
    }
}
