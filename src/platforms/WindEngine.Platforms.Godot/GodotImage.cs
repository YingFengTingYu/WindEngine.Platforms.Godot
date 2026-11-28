using Godot;

namespace WindEngine.Platforms.Godot;

internal sealed class GodotImage : DeviceImage
{
    private readonly bool ownsTexture;
    internal Texture2D Texture { get; private set; }
    internal CanvasSurface Surface { get; }
    internal GodotImage(GodotGraphicsDriver driver, Texture2D texture, int x, int y, int width, int height,
        bool ownsTexture, CanvasSurface surface = null) : base(width, height)
    {
        GraphicsDriver = driver;
        Texture = texture;
        this.ownsTexture = ownsTexture;
        Surface = surface;
        S = x; T = y;
        ActualWidth = texture.GetWidth(); ActualHeight = texture.GetHeight();
        MaxS = Math.Min(x + width, ActualWidth); MaxT = Math.Min(y + height, ActualHeight);
        SetNativeData(texture, !ownsTexture);
    }
    public override int TextureWidth => ActualWidth;
    public override int TextureHeight => ActualHeight;
    public override bool IsDisposed => Texture == null;
    public override void Dispose()
    {
        if (IsDisposed) return;
        Surface?.Dispose();
        if (ownsTexture) Texture.Dispose();
        Texture = null;
        base.Dispose();
    }
}
