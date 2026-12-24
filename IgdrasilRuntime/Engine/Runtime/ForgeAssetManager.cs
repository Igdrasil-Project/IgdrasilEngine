using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using IgdrasilEngine.Engine.Runtime.ResourceManagement;

namespace IgdrasilEngine.Engine.Runtime;

/// <summary>In-memory Forge asset cache shared by the loader and application threads.</summary>
internal sealed class ForgeAssetManager : IAssetManager
{
    private readonly object _gate = new();
    private readonly Dictionary<string, List<Action<object?>>> _requests = [];
    private readonly Dictionary<string, object?> _assets = [];

    /// <inheritdoc />
    public IReadOnlyCollection<string> RequestedAssets
    {
        get { lock (_gate) return _requests.Keys.ToArray(); }
    }

    /// <inheritdoc />
    public void LoadAsset<T>(string path, T asset)
    {
        List<Action<object?>>? callbacks;
        lock (_gate)
        {
            _assets[path] = asset;
            if (!_requests.Remove(path, out callbacks)) return;
            Monitor.PulseAll(_gate);
        }
        foreach (var callback in callbacks) callback(asset);
    }

    /// <inheritdoc />
    public void RequestAsset<T>(string path, Action<T> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        T cached;
        lock (_gate)
        {
            if (!_assets.TryGetValue(path, out var value) || value is not T asset)
            {
                if (!_requests.TryGetValue(path, out var callbacks)) _requests[path] = callbacks = [];
                callbacks.Add(loaded => { if (loaded is T typed) callback(typed); });
                return;
            }
            cached = asset;
        }
        callback(cached);
    }

    /// <inheritdoc />
    public bool TryGetAsset<T>(string path, [NotNullWhen(true)] out T? value)
    {
        lock (_gate)
        {
            if (_assets.TryGetValue(path, out var cached) && cached is T asset)
            {
                value = asset;
                return true;
            }
        }
        value = default;
        return false;
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_gate)
        {
            _requests.Clear();
            _assets.Clear();
            Monitor.PulseAll(_gate);
        }
    }

    /// <inheritdoc />
    public void WaitRequests()
    {
        lock (_gate)
            while (_requests.Count > 0) Monitor.Wait(_gate);
    }

    /// <inheritdoc />
    public bool WaitRequests(TimeSpan timeout)
    {
        var clock = Stopwatch.StartNew();
        lock (_gate)
        {
            while (_requests.Count > 0)
            {
                var remaining = timeout - clock.Elapsed;
                if (remaining <= TimeSpan.Zero) return false;
                Monitor.Wait(_gate, remaining);
            }
            return true;
        }
    }

    /// <inheritdoc />
    public void CreateExceptionDump(StringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        lock (_gate)
        {
            builder.AppendLine("## Requested:");
            foreach (var (path, callbacks) in _requests) builder.AppendLine($"- {path}: {callbacks.Count}");
            builder.AppendLine("## Cached Assets:");
            foreach (var (path, asset) in _assets) builder.AppendLine($"- {path}: {asset?.GetType().Name}");
        }
    }
}
