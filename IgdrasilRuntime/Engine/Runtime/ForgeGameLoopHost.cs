using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Rendering;
using IgdrasilEngine.Engine.SceneManagement;
using IgdrasilEngine.Engine.Input;
using IgdrasilEngine.Engine.Input.Forge;
using IgdrasilEngine.Engine.Input.Sources;

namespace IgdrasilEngine.Engine.Runtime;

internal sealed class ForgeGameLoopHost(Func<ForgeContext> factory, ForgeWindowOptions options) : IGameLoopHost
{
    private ForgeContext? _context;
    private ForgeWindow? _window;
    private IInputSource? _input;
    private readonly SceneRenderer _renderer = new();

    public ForgeContext Context => _context ?? throw new InvalidOperationException("The application has not opened its Forge context.");
    public ForgeWindow Window => _window ?? throw new InvalidOperationException("The application has not opened its Forge window.");
    public IInputSource InputSource => _input ?? throw new InvalidOperationException("The application has not initialized its input source.");

    public void Initialize()
    {
        var context = factory();
        try { _window = context.OpenWindow(options); _context = context; _input = new ForgeInputSource(_window); }
        catch { context.Dispose(); throw; }
    }

    public bool PumpEvents()
    {
        if (_window is null || !_window.Update()) return false;
        var (width, height) = _window.ClientSize;
        if (width > 0 && height > 0) InputSystem.SetClientSize(width, height);
        return true;
    }

    public bool Render(Scene? scene, float delta, Action<ForgeFrame, float>? rendering)
    {
        using var frame = _window?.BeginFrame();
        if (frame is null) return false;
        _renderer.Draw(scene, frame);
        rendering?.Invoke(frame, delta);
        if (scene is not null)
            DrawOverlays(scene, frame, InputSystem.ClientWidth, InputSystem.ClientHeight);
        frame.Present();
        return true;
    }

    private static void DrawOverlays(Scene scene, ForgeFrame frame, int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        var collections = new HashSet<Collection>(ReferenceEqualityComparer.Instance);
        var drawn = new HashSet<IForgeOverlaySystem>(ReferenceEqualityComparer.Instance);
        var passStarted = false;
        Visit(scene);
        if (passStarted) frame.EndPass();

        void Visit(Collection collection)
        {
            if (!collections.Add(collection)) return;
            foreach (var system in collection.Systems)
                if (system.IsActive && system is IForgeOverlaySystem overlay && drawn.Add(overlay))
                {
                    if (!passStarted)
                    {
                        frame.BeginWindowOverlayPass();
                        frame.LabelGpuPass("Scene/UI");
                        passStarted = true;
                    }
                    overlay.RenderOverlay(frame, width, height);
                }
            foreach (var child in collection.Collections.Values) Visit(child);
        }
    }

    public void Dispose()
    {
        try { _renderer.Dispose(); _window?.Dispose(); }
        finally { _input = null; _window = null; _context?.Dispose(); _context = null; }
    }
}
