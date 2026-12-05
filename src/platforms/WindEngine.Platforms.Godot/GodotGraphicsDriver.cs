using System.Runtime.InteropServices;
using Godot;
using WindEngine.Assets;
using GImage = Godot.Image;

namespace WindEngine.Platforms.Godot;

internal sealed partial class GodotGraphicsDriver : IGraphicsDriver, IAssetTextureDriver
{
    internal readonly Node2D Host;
    internal readonly CanvasSurface Screen;
    internal readonly GodotRenderDevice Device;
    private bool disposed;
    internal int Frame { get; private set; }
    internal CanvasSurface Target => Device.GetCurrentContext().IsScreen ? Screen :
        AsImage(Device.GetCurrentContext().Image).Surface ?? throw new InvalidOperationException("A Godot render target is required.");
    public GodotGraphicsDriver(Node2D host)
    {
        Host = host;
        Screen = new(host);
        Device = new(this);
        SetPreferredBackBufferSize(BackBufferWidth, BackBufferHeight);
    }
    public RenderDevice RenderDevice => Device;
    public object NativeSpriteBatch => null;
    public object NativeGraphicsDevice => RenderingServer.Singleton;
    public int BackBufferWidth => Math.Max(1, (int)Host.GetViewportRect().Size.X);
    public int BackBufferHeight => Math.Max(1, (int)Host.GetViewportRect().Size.Y);
    public int DisplayWidth => DisplayServer.ScreenGetSize().X;
    public int DisplayHeight => DisplayServer.ScreenGetSize().Y;
    public int ViewportWidth => Target.View?.Size.X ?? BackBufferWidth;
    public int ViewportHeight => Target.View?.Size.Y ?? BackBufferHeight;
    public int PreferredBackBufferWidth { get; private set; }
    public int PreferredBackBufferHeight { get; private set; }
    public bool IsFullScreen => Host.GetWindow().Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen;
    public bool SupportsRenderEffects => true;
    public int MaxColorTargets => 4;
    public void SetPreferredBackBufferSize(int w, int h) => (PreferredBackBufferWidth, PreferredBackBufferHeight) = (w, h);
    public void ApplyScreenChanges() => Host.GetWindow().Size = new(PreferredBackBufferWidth, PreferredBackBufferHeight);
    public void SetFullScreen(bool value) => Host.GetWindow().Mode = value ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
    public void ToggleFullScreen() => SetFullScreen(!IsFullScreen);
    public void SetSupportedOrientations(RenderDisplayOrientation value) { }
    public void SetHardwareModeSwitch(bool value) { }
    public void SetupPrimitiveMatrices() { }
    public void SetupPrimitiveMatrices(int width, int height) { }
    public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
    {
        Device.Flush();
        Frame++;
        Screen.Begin(Frame);
        BeginMeshFrame();
        Device.SetCurrentContext(HRenderContext.Screen);
    }
    public void EndFrame() => Device.Flush();
    public void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch) => Device.Flush();
    internal static GodotImage AsImage(Image image) => (GodotImage)image.GetRenderSource();
    private GodotImage Wrap(Texture2D texture) => new(this, texture, 0, 0, texture.GetWidth(), texture.GetHeight(), true);
    public DeviceImage CreateImage(int width, int height)
    {
        using var image = GImage.CreateEmpty(width, height, false, GImage.Format.Rgba8);
        return Wrap(ImageTexture.CreateFromImage(image));
    }
    public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
    {
        var rgba = AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
        using var image = GImage.CreateFromData(width, height, false, GImage.Format.Rgba8, rgba);
        return Wrap(ImageTexture.CreateFromImage(image));
    }
    public DeviceImage CreateRenderTarget(int width, int height)
    {
        var surface = new CanvasSurface(Host, width, height);
        return new GodotImage(this, surface.View.GetTexture(), 0, 0, width, height, false, surface);
    }
    public Image CreateImage(Image parent, int x, int y, int width, int height) => new Image(parent, x, y, width, height);
    public DeviceImage CreateImageFromNativeTexture(object texture, int x, int y, int width, int height) =>
        new GodotImage(this, (Texture2D)texture, x, y, width, height, false);
    public DeviceImage CreateImageFromNativeRenderTarget(object target)
    {
        var view = (SubViewport)target;
        return new GodotImage(this, view.GetTexture(), 0, 0, view.Size.X, view.Size.Y, false, new CanvasSurface(view));
    }
    public DeviceImage CreateImageCopy(Image source)
    {
        if (AssetImage.TryCopy(this, source, out var copy)) return copy;
        using var pixels = Read(source);
        return Wrap(ImageTexture.CreateFromImage(pixels));
    }
    private GImage Read(Image source)
    {
        Device.Flush();
        var image = AsImage(source);
        if (image.Surface != null) RenderingServer.ForceDraw(false);
        return image.Texture.GetImage();
    }
    public void GetImageData(Image image, int[] data)
    {
        if (AssetImage.Read(this, image, data)) return;
        using var pixels = Read(image);
        pixels.Convert(GImage.Format.Rgba8);
        var src = MemoryMarshal.Cast<byte,int>(pixels.GetData());
        src[..Math.Min(src.Length, data.Length)].CopyTo(data);
    }
    public void SetImageData(Image image, int[] data) => SetImageData(image, null, data);
    public void SetImageData(Image image, Rect? destination, Array data)
    {
        if (AssetImage.Write(this, image, destination, data)) return;
        Device.Flush();
        var native = AsImage(image);
        var rect = destination ?? new Rect(0, 0, native.TextureWidth, native.TextureHeight);
        ReadOnlySpan<byte> bytes = data switch {
            byte[] b => b, int[] i => MemoryMarshal.AsBytes(i.AsSpan()), uint[] u => MemoryMarshal.AsBytes(u.AsSpan()),
            _ => throw new ArgumentException("Expected RGBA pixels.", nameof(data)) };
        if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0 ||
            rect.X + rect.Width > native.TextureWidth || rect.Y + rect.Height > native.TextureHeight)
            throw new ArgumentOutOfRangeException(nameof(destination));
        if (rect.Width == 0 || rect.Height == 0) return;
        using var update = GImage.CreateFromData(rect.Width, rect.Height, false, GImage.Format.Rgba8,
            bytes[..checked(rect.Width * rect.Height * 4)]);
        var texture = (ImageTexture)native.Texture;
        if (rect.X == 0 && rect.Y == 0 && rect.Width == native.TextureWidth && rect.Height == native.TextureHeight) texture.Update(update);
        else
        {
            using var pixels = texture.GetImage();
            pixels.BlitRect(update, new Rect2I(0, 0, rect.Width, rect.Height), new Vector2I(rect.X, rect.Y));
            texture.Update(pixels);
        }
    }
    public bool ConsumesUploadBeforeReturn => true;
    public bool NeedsAssetPixelSource(string encoding) => true;
    public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips) =>
        mips.Count > 0 && encoding is "rgba8888" or "bgra8888";
    public DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
    {
        if (!SupportsAssetTexture(encoding,mips)) throw new NotSupportedException(encoding);
        var first = mips[0];
        // Godot Image accepts either level zero or a complete mip chain.
        int levels = mips[^1].Width == 1 && mips[^1].Height == 1 ? mips.Count : 1;
        int length = 0;
        for (int i = 0; i < levels; i++) length += checked(mips[i].Width * mips[i].Height * 4);
        var bytes = new byte[length];
        int offset = 0;
        for (int i = 0; i < levels; i++)
        {
            var mip = mips[i];
            var src = data.Span.Slice(checked((int)mip.Offset), mip.Length);
            int pitch = checked(mip.Width * 4);
            for (int row = 0; row < mip.Height; row++, offset += pitch)
                src.Slice(row * mip.RowPitch, pitch).CopyTo(bytes.AsSpan(offset, pitch));
        }
        if (encoding == "bgra8888") AssetTextureUpload.SwapRedBlue(bytes);
        using var pixels = GImage.CreateFromData(first.Width, first.Height, levels > 1, GImage.Format.Rgba8, bytes);
        return Wrap(ImageTexture.CreateFromImage(pixels));
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Screen.Dispose();
        DisposeMeshes();
        Device.Dispose();
    }
}
