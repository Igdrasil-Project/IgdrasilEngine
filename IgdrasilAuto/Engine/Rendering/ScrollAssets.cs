using IgdrasilEngine.Engine.Bifrost.Forge;
using IgdrasilEngine.Engine.Bifrost.Primitives.Shaders;
using IgdrasilEngine.Engine.Bifrost.Scroll;
using IgdrasilEngine.Engine.IO.Assets;
using IgdrasilEngine.Engine.Runtime.ResourceManagement;

namespace IgdrasilEngine.Engine.Rendering;

/// <summary>Scroll integration with the existing engine asset manager and Forge GPU cache.</summary>
public static class ScrollAssets
{
    /// <summary>Requests a Scroll and its transitive dependencies through the configured asset loader.</summary>
    /// <remarks>The loader retains ordinary asset ownership. Cancellation stops waiting, not an already queued loader request.</remarks>
    public static Task<ResolvedScroll> LoadScrollAsync(this IAssetManager assets, string identity, CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource<ResolvedScroll>(TaskCreationOptions.RunContinuationsAsynchronously);
        var chain = new HashSet<string>(StringComparer.Ordinal);
        void Guard(Action action)
        {
            if (completion.Task.IsCompleted) return;
            if (cancellationToken.IsCancellationRequested) { completion.TrySetCanceled(cancellationToken); return; }
            try { action(); } catch (Exception error) { completion.TrySetException(error); }
        }
        // Resolve on the asset loader's callback thread. Only the consumer's continuation is
        // asynchronous: ForgeAssetManager itself deliberately has no background-thread registry.
        void Request(string key, Action<object> callback) => Guard(() => assets.RequestAsset<object>(key, value => Guard(() => callback(value))));
        void Ancestors(string key, Action done)
        {
            Guard(() =>
            {
                if (chain.Count >= 128 || !chain.Add(key)) throw ScrollSerializerError(key);
                Request(key, value =>
                {
                    if (value is not ScrollAsset asset) throw new ScrollException([new("SCROLL2001", $"'{key}' is not a Scroll asset.", new(key))]);
                    var document = asset.Parse();
                    void Shader() { if (document.ShaderReference is { } shader) Request(shader, _ => done()); else done(); }
                    if (document.ParentReference is { } parent) Ancestors(parent, Shader); else Shader();
                });
            });
        }
        void ResolveTextures()
        {
            object? Lookup(string key) => assets.TryGetAsset<object>(key, out var value) ? value : null;
            var textures = new HashSet<string>(StringComparer.Ordinal);
            _ = new ScrollResolver(Lookup, (key, _) => { if (!ScrollResolver.IsDefaultTextureReference(key)) textures.Add(key); }).Resolve(identity);
            var keys = textures.ToArray();
            void Next(int index)
            {
                if (index == keys.Length) { completion.TrySetResult(assets.GetScroll(identity)); return; }
                Request(keys[index], _ => Next(index + 1));
            }
            Next(0);
        }
        Ancestors(identity, ResolveTextures);
        return completion.Task.WaitAsync(cancellationToken);
    }
    private static ScrollException ScrollSerializerError(string key) => new([new("SCROLL2000", $"Scroll inheritance cycle at '{key}'.", new(key))]);

    /// <summary>Resolves a canonical asset key without graphics initialization. A fresh operation sees updated assets.</summary>
    public static ResolvedScroll GetScroll(this IAssetManager assets, string identity)
    {
        object? Lookup(string key) => assets.TryGetAsset<object>(key, out var value) ? value : null;
        return new ScrollResolver(Lookup, (key, property) => ValidateTexture(key, property, Lookup(key))).Resolve(identity);
    }

    /// <summary>Checks existing image/GPU assets against Rune resource metadata without loading another registry.</summary>
    public static void ValidateTexture(string key, ShaderPropertyDefinition property, object? asset)
    {
        var defaults = ScrollResolver.IsDefaultTextureReference(key);
        if (!defaults && asset is not (ImageAsset or ForgeTexture)) throw new KeyNotFoundException($"Texture asset '{key}' was not found or is not an image.");
        if (asset is ForgeTexture texture)
        {
            var integer = texture.ColorFormat is ForgeRenderTargetColorFormat.R32Uint or ForgeRenderTargetColorFormat.Rg32Uint or ForgeRenderTargetColorFormat.Rgba32Uint;
            if (integer != (property.Type == ShaderPropertyType.UIntTexture2D)) throw new ArgumentException($"'{key}' numeric texture category does not match {property.Type}.");
            property.Metadata.ValidateTexture(texture.ColorFormat, texture.MipLevels);
            return;
        }
        if (property.Type == ShaderPropertyType.UIntTexture2D) throw new NotSupportedException($"'{key}' is a normalized image/default, not an integer texture. Register a compatible ForgeTexture for UIntTexture2D.");
        property.Metadata.ValidateTexture(!defaults && property.Metadata.Has("SRGB") ? ForgeRenderTargetColorFormat.Rgba8Srgb : ForgeRenderTargetColorFormat.Rgba8, 1);
    }

    /// <summary>Creates an independent caller-owned pipeline. Uploaded images remain owned by the supplied GPU cache.</summary>
    public static ForgeRenderPipeline CreateScrollPipeline(this ForgeAssetCache cache, IAssetManager assets, string identity, ForgeContext context, ForgeMaterialCompiler compiler)
    {
        var scroll = assets.GetScroll(identity);
        ForgeTexture Texture(string key, ShaderPropertyDefinition property)
        {
            var cacheKey = key + (property.Metadata.Has("SRGB") ? "#scroll-srgb" : "#scroll-linear");
            if (cache.GetTexture(key) is { } registered) return registered;
            if (cache.GetTexture(cacheKey) is { } existing) return existing;
            if (!assets.TryGetAsset<ImageAsset>(key, out var image)) throw new KeyNotFoundException($"Missing packaged texture '{key}'.");
            var raw = image.Decode();
            var uploaded = context.CreateTexture(raw.Width, raw.Height, raw.Data, property.Metadata.Has("SRGB"));
            try { cache.RegisterTexture(cacheKey, uploaded); return uploaded; }
            catch { uploaded.Dispose(); throw; }
        }
        return context.CreateRenderPipeline(scroll, compiler, Texture);
    }

    /// <summary>Creates and registers an owned geometry pipeline under the key used by MeshRenderer.RenderPipelineAsset.</summary>
    public static ForgeRenderPipeline RegisterScrollPipeline(this ForgeAssetCache cache, IAssetManager assets, string identity, ForgeContext context, ForgeMaterialCompiler compiler)
    {
        var pipeline = cache.CreateScrollPipeline(assets, identity, context, compiler);
        try { cache.RegisterRenderPipeline(identity, pipeline); return pipeline; }
        catch { pipeline.Dispose(); throw; }
    }
}


