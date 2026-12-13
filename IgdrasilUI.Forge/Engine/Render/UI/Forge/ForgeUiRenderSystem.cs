using System.Collections.Concurrent;
using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Render.UI.Components;
using IgdrasilEngine.Engine.Render.UI.Rendering;
using IgdrasilEngine.Engine.Rendering;

namespace IgdrasilEngine.Engine.Render.UI.Forge;

/// <summary>Renders Forge UI components for entities in the system's ECS collection.</summary>
/// <remarks>Register once per collection branch. Rendering runs on the Forge owner thread.</remarks>
public sealed class ForgeUiRenderSystem : IgdrasilEngine.Engine.ECS.System, IForgeOverlaySystem
{
    private readonly ConcurrentDictionary<Entity, byte> _entities = new();
    private readonly UiRenderTreeBuilder _layout = new();

    /// <inheritdoc />
    public override void OnStart(Entity entity) => _entities.TryAdd(entity, 0);

    /// <inheritdoc />
    public override void OnEnd(Entity entity) => _entities.TryRemove(entity, out _);

    /// <inheritdoc />
    public override void OnEndScene() => _entities.Clear();

    /// <inheritdoc />
    public void RenderOverlay(ForgeFrame frame, int width, int height)
    {
        var documents = from entity in _entities.Keys
                        where entity.IsActive
                        let document = entity.GetComponent<UiDocumentComponent>()
                        where document is not null
                        from view in entity.GetComponents<ForgeUiRenderComponent>()
                        where view.IsVisible && view.Renderer is not null
                        orderby view.Layer, entity.GUID
                        select (Document: document, View: view);

        foreach (var (document, view) in documents)
        {
            var logicalWidth = view.LogicalWidth > 0 ? view.LogicalWidth : width;
            var logicalHeight = view.LogicalHeight > 0 ? view.LogicalHeight : height;
            if (logicalWidth <= 0 || logicalHeight <= 0 || view.Renderer is not { } renderer) continue;
            var commands = view.Commands;
            if (commands is null)
            {
                var runtime = document.EnsureRuntime();
                runtime.Update();
                commands = _layout.Build(runtime, logicalWidth, logicalHeight, view.PixelSnap);
            }
            renderer.Render(frame, commands, (uint)logicalWidth, (uint)logicalHeight);
            view.DrawnLogicalSize = (logicalWidth, logicalHeight);
        }
    }
}
