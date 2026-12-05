using Godot;
using RS = Godot.RenderingServer;

namespace WindEngine.Platforms.Godot;

// Canvas commands persist in Godot. Reuse their RIDs, and update offscreen targets
// only on frames where WindEngine actually submits drawing to them.
internal sealed class CanvasSurface : IDisposable
{
    private readonly Rid parent;
    private readonly List<Rid> items = new();
    private readonly List<ShaderMaterial> materials = new();
    private readonly List<IReadOnlyDictionary<string, Image>> previousTextures = new();
    private readonly List<Resource> retained = new();
    private int used;
    private int generation = -1;
    private readonly bool ownsView;
    internal SubViewport View { get; }
    internal CanvasSurface(Node2D host) => parent = host.GetCanvasItem();
    internal CanvasSurface(SubViewport view)
    {
        View = view;
        parent = view.FindWorld2D().Canvas;
    }
    internal CanvasSurface(Node2D host, int width, int height)
    {
        View = new SubViewport { Size = new Vector2I(width, height), TransparentBg = true,
            World2D = new World2D(), Disable3D = true, RenderTargetClearMode = SubViewport.ClearMode.Once,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        host.AddChild(View);
        ownsView = true;
        parent = View.World2D.Canvas;
    }
    internal void Begin(int frame)
    {
        if (generation == frame) return;
        generation = frame;
        for (int i = 0; i < used; i++)
        {
            RS.CanvasItemClear(items[i]);
            RS.CanvasItemSetCopyToBackbuffer(items[i], false, default);
            RS.CanvasItemSetMaterial(items[i], default);
        }
        used = 0;
        retained.Clear();
    }
    internal Rid Next(int frame, ShaderMaterial material, Texture2D texture, global::Godot.Vector4[] constants = null, IReadOnlyDictionary<string, Image> textures = null, int output = -1)
    {
        Begin(frame);
        if (used == items.Count)
        {
            var rid = RS.CanvasItemCreate();
            RS.CanvasItemSetParent(rid, parent);
            RS.CanvasItemSetDrawIndex(rid, used);
            RS.CanvasItemSetDefaultTextureFilter(rid, RS.CanvasItemTextureFilter.Linear);
            RS.CanvasItemSetDefaultTextureRepeat(rid, RS.CanvasItemTextureRepeat.Disabled);
            items.Add(rid);
            materials.Add(null);
            previousTextures.Add(null);
        }
        if (constants != null)
        {
            var local = materials[used] ??= new ShaderMaterial();
            if (previousTextures[used] is { } old)
                foreach (string name in old.Keys)
                    if (textures == null || !textures.ContainsKey(name)) local.SetShaderParameter(name, default);
            previousTextures[used] = textures;
            local.Shader = material.Shader;
            if (output >= 0) local.SetShaderParameter("wind_output", output);
            local.SetShaderParameter("wind_constants", constants);
            if (textures != null)
                foreach (var pair in textures)
                    local.SetShaderParameter(pair.Key, GodotGraphicsDriver.AsImage(pair.Value).Texture);
            material = local;
        }
        var item = items[used++];
        RS.CanvasItemSetMaterial(item, material.GetRid());
        retained.Add(material);
        if (texture != null) retained.Add(texture);
        if (View != null && (ownsView || View.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled))
            View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        return item;
    }
    public void Dispose()
    {
        foreach (var rid in items) RS.FreeRid(rid);
        foreach (var material in materials) material?.Dispose();
        items.Clear();
        retained.Clear();
        if (ownsView) View.QueueFree();
    }
}
