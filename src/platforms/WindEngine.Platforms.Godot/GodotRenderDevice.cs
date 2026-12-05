using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Godot;
using GColor = Godot.Color;
using RS = Godot.RenderingServer;

namespace WindEngine.Platforms.Godot;

internal sealed class GodotRenderDevice(GodotGraphicsDriver driver) : TriangleBatchRenderDevice, IDisposable
{
    private readonly List<int> indices = new();
    private readonly List<global::Godot.Vector2> positions = new(), uvs = new();
    private readonly List<GColor> colors = new();
    private readonly ConditionalWeakTable<RenderEffectPass, Shader> effects = new();
    private readonly Dictionary<(Shader, int), ShaderMaterial> baseMaterials = new();
    private readonly Dictionary<string, Shader> effectAssets = new();
    private readonly HashSet<Shader> multiOutput = new();
    private Shader activeShader;
    private IReadOnlyDictionary<string, Image> namedTextures;
    private RenderEffectParameterSnapshot parameters;
    private Texture2D texture;
    private int mode;
    public override bool Get3D() => true;
    public override bool SupportsRenderEffects => true;
    public override string RenderEffectBackend => "godot";
    private static string ReadEmbedded(string name)
    {
        var assembly = typeof(GodotRenderDevice).Assembly;
        using var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + ".Shaders." + name.Replace('/', '.') + ".gdshader");
        if (stream == null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    internal static string Embedded(string name) => ReadEmbedded(name) ?? throw new FileNotFoundException(name);
    internal override RenderEffectPass CompileRenderEffectPass(RenderEffectDefinition definition, WindFxTechnique technique, WindFxPass pass)
    {
        if (pass.Shaders.Count == 0) return base.CompileRenderEffectPass(definition, technique, pass);
        string key = $"{definition.WindFx.Name}/{technique.Name}/{pass.Name}";
        string path = $"res://WindEngine/Effects/{key}.gdshader";
        if (!effectAssets.TryGetValue(key, out var shader))
        {
            if (ResourceLoader.Exists(path)) shader = GD.Load<Shader>(path);
            else if (ReadEmbedded("Effects/" + key) is string code) shader = new Shader { Code = code };
            if (shader == null)
            {
                GD.PushWarning($"Missing Godot shader for WindFX {definition.WindFx.Name}: {path}");
                return new UnsupportedRenderEffectPass(pass, null, null);
            }
            if (shader.GetShaderUniformList().Any(entry => entry.AsGodotDictionary()["name"].AsString() == "wind_output"))
                multiOutput.Add(shader);
            effectAssets.Add(key, shader);
        }
        var compiled = new DeviceRenderEffectPass(pass, null, null);
        effects.Add(compiled, shader);
        return compiled;
    }
    protected override void OnRenderEffectStateChanged(RenderEffectPass pass, RenderEffectParameterSnapshot snapshot, HRenderContext context)
    {
        Flush();
        activeShader = pass != null && effects.TryGetValue(pass, out var s) ? s : null;
        parameters = snapshot;
        namedTextures = pass?.NamedTextures;
    }
    public override void SetCurrentContext(HRenderContext context)
    {
        if (context == GetCurrentContext()) return;
        Flush();
        base.SetCurrentContext(context);
    }
    public override void Clear(Color color)
    {
        Flush();
        var mat = MaterialFor(null, Replace);
        var context = GetCurrentContext();
        for (int slot = 0; slot < context.TargetCount; slot++)
        {
            var target = Surface(context, slot);
            driver.CanvasDrawn(target);
            var item = target.Next(driver.Frame, mat, null);
            RS.CanvasItemAddRect(item, new Rect2(0, 0, driver.ViewportWidth, driver.ViewportHeight), Premultiply(color.ToInt(), false));
        }
    }
    private CanvasSurface Surface(HRenderContext context, int slot) =>
        context.IsScreen ? driver.Screen : GodotGraphicsDriver.AsImage(context.GetTarget(slot)).Surface
            ?? throw new InvalidOperationException("A Godot render target is required.");

    private static GColor Premultiply(uint rgba, bool add)
    {
        float a = (rgba >> 24) / 255f;
        return new GColor(((rgba >> 16) & 255) * (a / 255f), ((rgba >> 8) & 255) * (a / 255f), (rgba & 255) * (a / 255f), add ? 0 : a);
    }
    private void Select(Image image, int drawMode, int vertices)
    {
        var next = image == null ? null : GodotGraphicsDriver.AsImage(image).Texture;
        if (GetCurrentContext().ContainsTarget(image)) throw new InvalidOperationException("A target cannot sample itself.");
        if (next != texture || mode != drawMode || ReadsDestination(drawMode) || positions.Count + vertices > 32760) Flush();
        texture = next;
        mode = drawMode;
    }
    private void Add(TriVertex vertex, uint tint, float dx, float dy)
    {
        var p = new Vector2(vertex.X + dx, vertex.Y + dy);
        if (Context.TransformStack.TryPeek(out var transform)) p = transform.Transform(p);
        if (CurrentImage == null)
        {
            var scale = Context.ScreenScales;
            p.X = scale.TransX + p.X * scale.ScaleRatioX;
            p.Y = scale.TransY + p.Y * scale.ScaleRatioY;
        }
        positions.Add(new(p.X, p.Y));
        uvs.Add(new(vertex.U, vertex.V));
        colors.Add(Premultiply(vertex.Color == 0 ? tint : vertex.Color, mode == (int)DrawMode.Additive));
    }
    protected override void SubmitTriangles(Image image, Span<InlineArray3<TriVertex>> vertices, int count, Color color, int drawMode, float dx, float dy, bool blend)
    {
        if (image != null) Image.AdjustTriangleTextureCoordinates(image, vertices, count);
        for (int i = 0; i < count; i++)
        {
            Select(image, drawMode, 3);
            for (int j = 0; j < 3; j++) { indices.Add(positions.Count); Add(vertices[i][j], color.ToInt(), dx, dy); }
        }
    }
    protected override void SubmitTexturedQuad(Image image, Span<TriVertex> vertices, Color color, int drawMode, float dx, float dy, bool blend)
    {
        if (image != null) Image.AdjustTextureCoordinates(image, vertices[..4]);
        Select(image, drawMode, 4);
        int b = positions.Count;
        for (int i = 0; i < 4; i++) Add(vertices[i], color.ToInt(), dx, dy);
        indices.Add(b); indices.Add(b+1); indices.Add(b+2);
        indices.Add(b+1); indices.Add(b+3); indices.Add(b+2);
    }
    private ShaderMaterial MaterialFor(Shader effect, int drawMode)
    {
        if (baseMaterials.TryGetValue((effect, drawMode), out var material)) return material;
        var shader = effect;
        if (shader == null || drawMode == Replace || ReadsDestination(drawMode))
        {
            string code = effect?.Code ?? Embedded("Batch");
            if (drawMode == Replace || ReadsDestination(drawMode))
                code = code.Replace("blend_premul_alpha", "blend_disabled");
            if (ReadsDestination(drawMode))
            {
                const string marker = "// WIND_COMPOSITE";
                if (!code.Contains(marker)) throw new NotSupportedException($"Godot shader '{effect?.ResourcePath}' requires {marker} at the end of fragment() for {((DrawMode)drawMode)}.");
                const string declaration = "uniform sampler2D wind_screen : hint_screen_texture, repeat_disable, filter_nearest;";
                code = code.Insert(code.IndexOf("void fragment", StringComparison.Ordinal), declaration + "\n");
                string equation = drawMode switch
                {
                    (int)DrawMode.Multiply => "COLOR.rgb * dst.rgb + dst.rgb * (1.0 - COLOR.a)",
                    (int)DrawMode.Screen => "COLOR.rgb + dst.rgb * (1.0 - COLOR.rgb)",
                    _ => "COLOR.rgb + dst.rgb * dst.a"
                };
                string alpha = drawMode == (int)DrawMode.SourceAlphaDestinationAlpha ? "COLOR.a * COLOR.a + dst.a * dst.a" : "COLOR.a + dst.a * (1.0 - COLOR.a)";
                code = code.Replace(marker, $"vec4 dst = texture(wind_screen, SCREEN_UV); COLOR = vec4({equation}, {alpha});");
            }
            shader = new Shader { Code = code };
        }
        material = new ShaderMaterial { Shader = shader };
        baseMaterials.Add((effect, drawMode), material);
        return material;
    }
    private static bool ReadsDestination(int mode) => mode is (int)DrawMode.Multiply or (int)DrawMode.Screen or (int)DrawMode.SourceAlphaDestinationAlpha;
    internal ShaderMaterial CompositeMaterial => MaterialFor(null, (int)DrawMode.Normal);
    internal void Flush()
    {
        if (indices.Count == 0) return;
        var material = MaterialFor(mode == Replace ? null : activeShader, mode);
        var context = GetCurrentContext();
        global::Godot.Vector4[] values = null;
        if (activeShader != null && mode != Replace)
        {
            values = new global::Godot.Vector4[RenderEffectParameterSnapshot.Capacity / 4];
            for (int i = 0; i < values.Length; i++) values[i] = new(parameters[4*i], parameters[4*i+1], parameters[4*i+2], parameters[4*i+3]);
        }
        if (values != null && namedTextures != null)
            foreach (var image in namedTextures.Values)
                if (context.ContainsTarget(image))
                    throw new InvalidOperationException("Cannot sample an active render target.");
        bool selectsOutput = activeShader != null && mode != Replace && multiOutput.Contains(activeShader);
        int count = selectsOutput ? context.TargetCount : 1;
        for (int slot = 0; slot < count; slot++)
        {
            var target = Surface(context, slot);
            driver.CanvasDrawn(target);
            if (ReadsDestination(mode))
                RS.CanvasItemSetCopyToBackbuffer(target.Next(driver.Frame, material, null), true, default);
            var item = target.Next(driver.Frame, material, texture, values, namedTextures, selectsOutput ? slot : -1);
            RS.CanvasItemAddTriangleArray(item, CollectionsMarshal.AsSpan(indices), CollectionsMarshal.AsSpan(positions),
                CollectionsMarshal.AsSpan(colors), CollectionsMarshal.AsSpan(uvs), ReadOnlySpan<int>.Empty, ReadOnlySpan<float>.Empty, texture?.GetRid() ?? default, -1);
        }
        indices.Clear(); positions.Clear(); colors.Clear(); uvs.Clear();
    }
    public void Dispose()
    {
        foreach (var material in baseMaterials.Values) material.Dispose();
        baseMaterials.Clear(); effectAssets.Clear();
    }
}
