using System.Numerics;
using WindEngine;
using WindEngine.Assets;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;
using V4 = System.Numerics.Vector4;

internal sealed class SampleGame : App
{
    private Font title;
    private DeviceImage texture, canvas;
    private Graphics offscreen;
    private ResourceLease<RenderEffectDefinition> definition;
    private RenderEffect effect;
    private IStaticMesh near, far, skinned;
    private ISkinnedMeshDevice meshes;
    public SampleGame(AppHostServices services) : base(services) { SpineModule.Register(this); RunWhenInactive = true; }
    protected override void OnInitialize()
    {
        title = Fonts.Create(42);
        var graphics = Render.GraphicsDriver;
        texture = ((IAssetTextureDriver)graphics).CreateAssetTexture("rgba8888", [new AssetMip(1,2,0,8,4)],
            new byte[] {255,0,0,255, 0,0,0,255});
        canvas = graphics.CreateRenderTarget(140,160);
        offscreen = Render.CreateGraphics(canvas);
        definition = new SpineResources(Resources).TwoColor.Load();
        effect = Render.RenderDevice.GetEffect(definition.Value);
        effect.SetColor("DarkColor",new Color(0,255,0));
        meshes = (ISkinnedMeshDevice)graphics;
        static MeshVertex3D[] Triangle(float z) => new[] {
            new MeshVertex3D(new V3(-.23f,-.35f,z),V3.UnitZ,V2.Zero,V4.One),
            new MeshVertex3D(new V3(.23f,-.35f,z),V3.UnitZ,V2.Zero,V4.One),
            new MeshVertex3D(new V3(0,.35f,z),V3.UnitZ,V2.Zero,V4.One) };
        uint[] indices = [0,1,2];
        near = meshes.CreateMesh(Triangle(.15f),indices); far = meshes.CreateMesh(Triangle(.82f),indices);
        var weight = new MeshSkinWeights(0,0,0,0,new V4(1,0,0,0));
        skinned = meshes.CreateSkinnedMesh(Triangle(.35f),indices,[weight,weight,weight],1);
    }
    protected override void OnDraw(Graphics g, double alpha)
    {
        g.Clear(new Color(24,36,54));
        g.SetColor(Color.White); g.SetFont(title);
        g.DrawString("WindEngine · Godot",60,112); g.DrawString("Windows GPU · 中文",60,175);
        offscreen.Clear(Color.Black);
        offscreen.DrawImage(texture, new Rect(0,0,140,160),new Rect(0,0,1,2));
        g.DrawImage(canvas,60,240);
        using (var pass = new RenderEffectAutoState(g,effect))
        {
            if (pass.IsDone) throw new InvalidOperationException("Spine shader unavailable.");
            g.DrawImage(texture,new Rect(240,240,140,160),new Rect(0,1,1,1));
        }
        meshes.ClearDepth();
        var shift = Matrix4x4.CreateTranslation(.10f,0,0);
        meshes.DrawMesh(near,shift,null,new V4(1,0,0,1));
        meshes.DrawMesh(far,shift,null,new V4(0,1,0,1));
        meshes.DrawSkinnedMesh(skinned,[Matrix4x4.CreateTranslation(.68f,0,0)],Matrix4x4.Identity,null,new V4(0,0,1,1));
        g.SetColor(new Color(255,255,0)); g.FillRect(495,312,25,25);
        g.SetColor(new Color(128,64,32)); g.FillRect(60,438,116,26);
        g.SetColor(new Color(128,128,128));
        g.SetDrawMode(DrawMode.Multiply); g.FillRect(60,438,32,26);
        g.SetDrawMode(DrawMode.Screen); g.FillRect(102,438,32,26);
        g.SetDrawMode(DrawMode.SourceAlphaDestinationAlpha); g.FillRect(144,438,32,26);
        g.SetDrawMode(DrawMode.Normal);
    }
    protected override void OnDispose() { near?.Dispose(); far?.Dispose(); skinned?.Dispose(); canvas?.Dispose(); texture?.Dispose(); title?.Dispose(); definition?.Dispose(); }
}
