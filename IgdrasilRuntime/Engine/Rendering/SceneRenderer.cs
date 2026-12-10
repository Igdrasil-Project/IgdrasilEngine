using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.ECS;
using IgdrasilEngine.Engine.Rendering.Components;
using IgdrasilEngine.Engine.SceneManagement;
using IgdrasilEngine.Engine.Transformables;
using System.Runtime.CompilerServices;

namespace IgdrasilEngine.Engine.Rendering;

/// <summary>Translates active ECS entities into Forge draws after game updates have finished.</summary>
public sealed partial class SceneRenderer : IDisposable
{
    private static readonly ConditionalWeakTable<Entity,SceneMeshIdentityCounter> MeshIndices = new();
    private void AssignMeshIndices(Entity entity, MeshRenderer[] renderers)
    {
        var used = new HashSet<int>();
        var counter = MeshIndices.GetValue(entity, _ => new SceneMeshIdentityCounter());
        var next = counter.Next;
        foreach (var renderer in renderers)
        {
            if (renderer.MeshIndex < -1) throw new InvalidOperationException("MeshIndex must be -1 or nonnegative.");
            if (renderer.MeshIndex < 0) continue;
            if (!used.Add(renderer.MeshIndex)) throw new InvalidOperationException($"Duplicate MeshIndex {renderer.MeshIndex} on entity {entity.GUID}.");
            next = Math.Max(next,checked(renderer.MeshIndex+1));
        }
        foreach (var renderer in renderers)
            if (renderer.MeshIndex == -1) { renderer.MeshIndex = next; used.Add(next); next = checked(next+1); }
        counter.Next = next;
    }
    /// <summary>Captures cameras, visible render components and world transforms without accessing the GPU.</summary>
    /// <param name="scene">Scene to inspect; null produces a clear-only snapshot.</param>
    /// <returns>The selected view and visible mesh candidates.</returns>
    public SceneRenderSnapshot Capture(Scene? scene)
    {
        if (scene is null) return new(null, Array.Empty<SceneRenderItem>());
        var items = new List<SceneRenderItem>();
        var collections = new HashSet<Collection>(ReferenceEqualityComparer.Instance);
        var entities = new HashSet<Entity>(ReferenceEqualityComparer.Instance);
        SceneCamera? selected = null;
        FTransform3D? cameraTransform = null;
        Visit(scene);
        ForgeView? view = null;
        if (selected is not null && cameraTransform is not null)
        {
            if (!float.IsFinite(selected.VerticalFieldOfView) || selected.VerticalFieldOfView <= 0 || selected.VerticalFieldOfView >= MathF.PI ||
                !float.IsFinite(selected.NearPlane) || selected.NearPlane <= 0 || !float.IsFinite(selected.FarPlane) || selected.FarPlane <= selected.NearPlane)
                throw new InvalidOperationException("The selected scene camera has invalid perspective settings.");
            var world = cameraTransform.ToMatrix();
            if (!float.IsFinite(world.Determinant) || world.Determinant == 0)
                throw new InvalidOperationException("The selected camera needs an invertible world transform.");
            view = new ForgeView
            {
                View = world.Inverse, VerticalFieldOfView = selected.VerticalFieldOfView,
                NearPlane = selected.NearPlane, FarPlane = selected.FarPlane, ClearColor = selected.BackgroundColor
            };
        }
        return new(view, items.ToArray()) { Camera = selected };

        void Visit(Collection collection)
        {
            if (!collections.Add(collection)) return;
            foreach (var entity in collection.Entities)
            {
                if (!entity.IsActive || !entities.Add(entity)) continue;
                var transform = entity.GetComponent<FTransform3D>();
                if (transform is null) continue;
                foreach (var camera in entity.GetComponents<SceneCamera>())
                    if (camera.IsActive && (selected is null || camera.Priority > selected.Priority))
                    { selected = camera; cameraTransform = transform; }
                var renderers = entity.GetComponents<MeshRenderer>().ToArray();
                AssignMeshIndices(entity,renderers);
                foreach (var renderer in renderers)
                    if (renderer.IsVisible) items.Add(new(entity, renderer, transform.ToMatrix()));
            }
            foreach (var child in collection.Collections.Values) Visit(child);
        }
    }

    /// <summary>Queues bound meshes for the selected camera. The caller owns the frame and its presentation.</summary>
    /// <param name="scene">Scene to render.</param>
    /// <param name="frame">Active borrowed frame.</param>
    /// <returns>Number of queued draws.</returns>
    public int Draw(Scene? scene, ForgeFrame frame)
        => Draw(scene,frame,null);

    /// <summary>Records a complete selected camera into an explicit output, or the presentation window.</summary>
    /// <param name="scene">Scene to capture.</param>
    /// <param name="frame">Acquired frame.</param>
    /// <param name="output">Non-owned output target; null selects the window.</param>
    /// <returns>Number of geometry draws.</returns>
    public int Draw(Scene? scene, ForgeFrame frame, ForgeRenderTarget? output)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ObjectDisposedException.ThrowIf(_disposed,this);
        var snapshot = Capture(scene);
        frame.SetView(snapshot.View ?? new ForgeView());
        if (snapshot.View is null) return 0;
        var draws = 0;
        var direct = new List<Action<ForgeFrame>>();
        var pipelines = new Dictionary<ForgeRenderPipeline,List<Action<ForgePassContext>>>();
        foreach (var item in snapshot.Items)
        {
            var mesh = item.Renderer.Mesh ?? Igdrasil.Assets?.GetMesh(item.Renderer.MeshAsset);
            if (mesh is null) continue;
            var material = item.Renderer.Material ?? Igdrasil.Assets?.GetMaterial(item.Renderer.MaterialAsset);
            if (material is not null)
                direct.Add(target => { target.SetObjectIdentity(item.Entity.GUID,item.Renderer.MeshIndex,item.Renderer.ObjectIdMode); target.Draw(mesh,material,item.Transform); draws++; });
            else
            {
                var pipeline = item.Renderer.Pipeline ?? Igdrasil.Assets?.GetRenderPipeline(item.Renderer.RenderPipelineAsset);
                if (pipeline is null) continue;
                if (!pipelines.TryGetValue(pipeline,out var objects)) pipelines.Add(pipeline,objects = []);
                objects.Add(pass => { pass.Frame.SetObjectIdentity(item.Entity.GUID,item.Renderer.MeshIndex,item.Renderer.ObjectIdMode); pass.Frame.Draw(mesh,pass.Material,item.Transform); draws++; });
            }
        }
        var size = output is null ? frame.Size : (output.Options.Width,output.Options.Height);
        var effects = snapshot.Camera!.PostProcessing.ToArray();
        ValidateEffects(effects);
        var target = output;
        if (effects.Length > 0)
        {
            PrepareTargets(frame.Context!,size.Item1,size.Item2,snapshot.Camera.RenderScale);
            target = _sceneTargets!.Scene;
        }
        var schedule = new ForgeRenderSchedule { GeometryTarget = target };
        if (direct.Count > 0 || effects.Length > 0 || pipelines.Count == 0) schedule.Geometry = destination => { foreach (var draw in direct) draw(destination); };
        foreach (var (pipeline,objects) in pipelines)
        {
            if (effects.Length > 0 && pipeline.Plan.Passes.Any(pass => (pass.Execution?.Draw ?? Bifrost.Primitives.Shaders.ShaderPassDrawMode.Scene) != Bifrost.Primitives.Shaders.ShaderPassDrawMode.Scene ||
                (pass.Execution?.Target ?? "Window") != "Window"))
                throw new InvalidOperationException("Camera effects require direct materials or Window-target geometry pipelines. Keep combined legacy pipelines standalone.");
            schedule.Submit(new(pipeline.SchedulingKey, pipeline,objects) { WindowTarget = target });
        }
        schedule.PassExecuted += key => PassExecuted?.Invoke(key);
        var viewport = effects.Length > 0 ? (_sceneTargets!.Scene.Options.Width,_sceneTargets.Scene.Options.Height) : size;
        schedule.Execute(frame,viewport.Item1,viewport.Item2,snapshot.View);
        if (effects.Length > 0) ExecuteEffects(frame,effects,snapshot.View!,output);
        return draws;
    }
}
