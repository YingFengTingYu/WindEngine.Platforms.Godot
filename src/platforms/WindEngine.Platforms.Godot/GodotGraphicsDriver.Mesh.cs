using System.Numerics;
using System.Runtime.InteropServices;
using Godot;
using GImage = Godot.Image;
using GVec = Godot.Vector4;
using RS = Godot.RenderingServer;
using Mat4 = System.Numerics.Matrix4x4;

namespace WindEngine.Platforms.Godot;

internal sealed partial class GodotGraphicsDriver : IDynamicMeshDevice, ISkinnedMeshDevice
{
    private sealed class Geometry(GodotGraphicsDriver owner, ArrayMesh mesh, uint[] indices, int joints) : IStaticMesh
    {
        public readonly GodotGraphicsDriver Owner = owner;
        public ArrayMesh Mesh = mesh;
        public readonly uint[] Indices = indices;
        public readonly int Joints = joints;
        public void Dispose() => Mesh = null; // Queued instances retain the previous mesh until rendered.
    }
    private sealed class Layer
    {
        public SubViewport View;
        public readonly List<MeshInstance3D> Instances = new();
        public int Used;
    }
    private readonly List<Layer> layers = new();
    private int usedLayers;
    private Layer currentLayer;
    private CanvasSurface layerTarget;
    private Shader meshShader;
    private float clearDepth = 1f;
    public int MaxSkinJoints => 256;
    private static ArrayMesh Upload(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<MeshSkinWeights> weights)
    {
        var pos = new global::Godot.Vector3[vertices.Length];
        var uv = new global::Godot.Vector2[vertices.Length];
        var color = new global::Godot.Color[vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            pos[i] = new(v.Position.X,v.Position.Y,v.Position.Z);
            uv[i] = new(v.TexCoord.X,v.TexCoord.Y);
            color[i] = new(v.Color.X,v.Color.Y,v.Color.Z,v.Color.W);
        }
        using var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos; arrays[(int)Mesh.ArrayType.TexUV] = uv;
        arrays[(int)Mesh.ArrayType.Color] = color;
        arrays[(int)Mesh.ArrayType.Index] = MemoryMarshal.Cast<uint,int>(indices).ToArray();
        Mesh.ArrayFormat flags = 0;
        if (!weights.IsEmpty)
        {
            var joints = new float[4 * vertices.Length];
            var amounts = new float[joints.Length];
            for (int i = 0; i < weights.Length; i++)
            {
                var w = weights[i]; int o = 4*i;
                joints[o]=w.A; joints[o+1]=w.B; joints[o+2]=w.C; joints[o+3]=w.D;
                amounts[o]=w.Weights.X; amounts[o+1]=w.Weights.Y; amounts[o+2]=w.Weights.Z; amounts[o+3]=w.Weights.W;
            }
            arrays[(int)Mesh.ArrayType.Custom0] = joints; arrays[(int)Mesh.ArrayType.Custom1] = amounts;
            flags = (Mesh.ArrayFormat)(((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift) |
                ((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom1Shift));
        }
        var result = new ArrayMesh();
        result.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, flags: flags);
        return result;
    }
    public IStaticMesh CreateMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        MeshVertex3D.Validate(vertices, indices);
        return new Geometry(this, Upload(vertices, indices, default), null, 0);
    }
    public IStaticMesh CreateDynamicMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        MeshVertex3D.Validate(vertices, indices);
        return new Geometry(this, Upload(vertices, indices, default), indices.ToArray(), 0);
    }
    private Geometry Owned(IStaticMesh mesh) => mesh is Geometry g && g.Owner == this && g.Mesh != null ? g :
        throw new ArgumentException("Expected a live Godot mesh belonging to this driver.", nameof(mesh));
    public void UpdateMeshVertices(IStaticMesh mesh, ReadOnlySpan<MeshVertex3D> vertices)
    {
        var g = Owned(mesh);
        if (g.Indices == null || g.Mesh.SurfaceGetArrayLen(0) != vertices.Length) throw new ArgumentException("Expected a fixed-size dynamic mesh.");
        g.Mesh = Upload(vertices, g.Indices, default);
    }
    public IStaticMesh CreateSkinnedMesh(ReadOnlySpan<MeshVertex3D> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<MeshSkinWeights> weights, int jointCount)
    {
        MeshSkinWeights.Validate(vertices,indices,weights,jointCount,MaxSkinJoints);
        return new Geometry(this, Upload(vertices,indices,weights), null, jointCount);
    }
    private void BeginMeshFrame()
    {
        layers.RemoveAll(layer => !GodotObject.IsInstanceValid(layer.View) || layer.View.IsQueuedForDeletion());
        foreach (var l in layers)
        {
            for (int i = 0; i < l.Used; i++) { l.Instances[i].Visible = false; l.Instances[i].Mesh = null; }
            l.Used = 0;
        }
        currentLayer = null; usedLayers = 0; clearDepth = 1;
    }
    internal void CanvasDrawn(CanvasSurface target)
    {
        if (layerTarget == target) currentLayer = null;
    }
    public void ClearDepth(float depth = 1)
    {
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        Device.Flush(); currentLayer = null; clearDepth = depth;
    }
    private Layer GetLayer()
    {
        if (currentLayer != null && layerTarget == Target) return currentLayer;
        var owner = Target.View as Node ?? Host;
        if (usedLayers == layers.Count)
        {
            var view = new SubViewport { TransparentBg = true, OwnWorld3D = true, World2D = new World2D(),
                RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
            owner.AddChild(view);
            view.AddChild(new Camera3D { Current = true });
            layers.Add(new Layer { View = view });
        }
        var layer = layers[usedLayers++];
        if (layer.View.GetParent() != owner) layer.View.Reparent(owner, false);
        layer.View.Size = new(ViewportWidth, ViewportHeight);
        layer.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        var tex = layer.View.GetTexture();
        var item = Target.Next(Frame, Device.CompositeMaterial, tex);
        RS.CanvasItemAddTextureRect(item,new Rect2(0,0,ViewportWidth,ViewportHeight),tex.GetRid());
        layerTarget = Target;
        return currentLayer = layer;
    }
    public void DrawMesh(IStaticMesh mesh, in Mat4 wvp, Image texture, System.Numerics.Vector4 tint, float alphaCutoff = 0)
        => DrawGeometry(Owned(mesh), default, wvp, texture, tint, alphaCutoff);
    public void DrawSkinnedMesh(IStaticMesh mesh, ReadOnlySpan<Mat4> palette, in Mat4 wvp, Image texture, System.Numerics.Vector4 tint, float alphaCutoff = 0)
        => DrawGeometry(Owned(mesh), palette, wvp, texture, tint, alphaCutoff);
    private void DrawGeometry(Geometry g, ReadOnlySpan<Mat4> palette, in Mat4 m, Image texture, System.Numerics.Vector4 tint, float cutoff)
    {
        MeshSkinWeights.ValidatePalette(palette, g.Joints);
        Device.Flush();
        var l = GetLayer();
        if (l.Used == l.Instances.Count)
        {
            meshShader ??= new Shader { Code = GodotRenderDevice.Embedded("Mesh") };
            var instance = new MeshInstance3D { MaterialOverride = new ShaderMaterial { Shader = meshShader },
                CustomAabb = new Aabb(new(-500000,-500000,-500000), new(1000000,1000000,1000000)),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            l.View.AddChild(instance); l.Instances.Add(instance);
        }
        var draw = l.Instances[l.Used++];
        var mat = (ShaderMaterial)draw.MaterialOverride;
        draw.Mesh = g.Mesh; draw.Visible = true;
        mat.SetShaderParameter("wind_wvp", new Projection(new(m.M11,m.M12,m.M13,m.M14), new(m.M21,m.M22,m.M23,m.M24),
            new(m.M31,m.M32,m.M33,m.M34), new(m.M41,m.M42,m.M43,m.M44)));
        mat.SetShaderParameter("wind_tint", new GVec(tint.X,tint.Y,tint.Z,tint.W));
        mat.SetShaderParameter("wind_clear_depth", clearDepth);
        mat.SetShaderParameter("wind_cutoff",cutoff);
        mat.SetShaderParameter("wind_skinned",g.Joints != 0);
        if (g.Joints != 0)
        {
            using var image = GImage.CreateFromData(4,g.Joints,false,GImage.Format.Rgbaf, MemoryMarshal.AsBytes(palette));
            var old = mat.GetShaderParameter("wind_bones").AsGodotObject() as ImageTexture;
            if (old != null && old.GetHeight() == g.Joints) old.Update(image);
            else mat.SetShaderParameter("wind_bones", ImageTexture.CreateFromImage(image));
        }
        mat.SetShaderParameter("wind_texture",texture == null ? default(Variant) : AsImage(texture).Texture);
        bool atlas = texture != null && (texture.Width != texture.TextureWidth || texture.Height != texture.TextureHeight);
        mat.SetShaderParameter("wind_atlas",atlas);
        if (atlas)
        {
            var tx = texture; int x = 0, y = 0;
            while (tx != null) { x += tx.S; y += tx.T; tx = tx.ParentImage; }
            mat.SetShaderParameter("wind_uv",new GVec((float)x/texture.TextureWidth,(float)y/texture.TextureHeight,
                (float)texture.Width/texture.TextureWidth,(float)texture.Height/texture.TextureHeight));
        }
    }
    private void DisposeMeshes()
    {
        foreach (var l in layers)
            if (GodotObject.IsInstanceValid(l.View) && !l.View.IsQueuedForDeletion()) l.View.QueueFree();
        layers.Clear(); meshShader?.Dispose();
    }
}
