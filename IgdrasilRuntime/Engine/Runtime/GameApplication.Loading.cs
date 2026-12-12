using System.Diagnostics;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Runtime;

public sealed partial class GameApplication
{
    private readonly Stopwatch _loadingClock = new();
    private long _lastLoadingFrame = -1;
    private bool _pumpingLoadingFrame;
    /// <summary>Whether synchronous startup callbacks are currently running on the owner thread.</summary>
    public bool IsLoading { get; private set; }
    /// <summary>Number of startup frames, separate from normal PresentedFrames.</summary>
    public ulong LoadingFramesPresented { get; private set; }
    /// <summary>Time spent in the loading phase after native graphics initialization.</summary>
    public TimeSpan LoadingDuration => _loadingClock.Elapsed;
    /// <summary>Draws a custom loading visual on the borrowed frame. The float is elapsed loading seconds. Never present/dispose this frame.</summary>
    public event Action<ForgeFrame,float>? LoadingRendering;
    /// <summary>Pumps close/resize events and paints startup, throttled to approximately 60 Hz. No-op outside loading or inside a nested loading render.</summary>
    /// <remarks>Call between loading steps or pass this method to the shader compiler's compilationWait callback. GPU work stays on the owner thread.</remarks>
    /// <exception cref="OperationCanceledException">The window or application was closed during startup.</exception>
    public void PumpLoadingFrame()
    {
        CheckThread();
        if (!IsLoading || _pumpingLoadingFrame) return;
        if (Volatile.Read(ref _closeRequested)) throw new OperationCanceledException("Game loading was cancelled.");
        var now = _loadingClock.ElapsedTicks;
        if (_lastLoadingFrame >= 0 && now - _lastLoadingFrame < Stopwatch.Frequency / 60) return;
        _pumpingLoadingFrame = true;
        try
        {
            if (!_host.PumpEvents()) { RequestClose(); throw new OperationCanceledException("The window was closed during loading."); }
            if (_host.Render(null,(float)_loadingClock.Elapsed.TotalSeconds,LoadingRendering)) LoadingFramesPresented++;
            _lastLoadingFrame = now;
            if (Volatile.Read(ref _closeRequested)) throw new OperationCanceledException("Game loading was cancelled.");
        }
        finally { _pumpingLoadingFrame = false; }
    }
}
