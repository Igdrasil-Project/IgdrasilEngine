using System.Collections.ObjectModel;
using IgdrasilEngine.Engine.Bifrost.Forge;

namespace IgdrasilEngine.Engine.Rendering;

/// <summary>Ordered effect registrations. Existing Add(pipeline) calls remain supported.</summary>
public sealed class ScenePostEffectCollection : Collection<ScenePostEffect>
{
    /// <summary>Registers a caller-owned pipeline with default enabled settings.</summary>
    /// <param name="pipeline">An independent effect pipeline.</param>
    public void Add(ForgeRenderPipeline pipeline) => Add(new ScenePostEffect(pipeline));
    /// <summary>Appends independent caller-owned pipelines in enumeration order.</summary>
    public void AddRange(IEnumerable<ForgeRenderPipeline> pipelines) { foreach (var pipeline in pipelines) Add(pipeline); }
    /// <summary>Reverses the configured effect execution order in place.</summary>
    public void Reverse()
    {
        for (var index = 0; index < Count/2; index++) (this[index],this[Count-1-index]) = (this[Count-1-index],this[index]);
    }
    /// <summary>Inserts a caller-owned pipeline at an explicit position.</summary>
    public void Insert(int index, ForgeRenderPipeline pipeline) => Insert(index,new ScenePostEffect(pipeline));
    /// <summary>Removes the first registration using this pipeline.</summary>
    public bool Remove(ForgeRenderPipeline pipeline)
    {
        var item = this.FirstOrDefault(effect => ReferenceEquals(effect.Pipeline,pipeline));
        return item is not null && Remove(item);
    }
}
