using Godot;
using WindEngine.Assets;

namespace WindEngine.Platforms.Godot;

/// <summary>Connect a node's process, input and lifecycle callbacks to an existing WindEngine App.</summary>
public sealed class GodotGameHost : IDisposable
{
    private readonly Node2D node;
    private readonly int logicalWidth, logicalHeight;
    private readonly GodotGraphicsDriver graphics;
    private readonly GodotInput input;
    private readonly GodotAudio audio;
    private readonly ContentArchive archive;
    private int width, height;
    private ImageTexture cursor;
    public App Game { get; }
    public GodotGameHost(Node2D node, int logicalWidth, int logicalHeight, Func<AppHostServices, App> createGame,
        string contentPath = null, string savePath = null)
    {
        this.node = node;
        this.logicalWidth = logicalWidth; this.logicalHeight = logicalHeight;
        try
        {
            contentPath ??= global::Godot.OS.HasFeature("editor") ? ProjectSettings.GlobalizePath("res://BuildData/Game.content")
                : Path.Combine(Path.GetDirectoryName(global::Godot.OS.GetExecutablePath()), "Game.content");
            archive = new ContentArchive(contentPath);
            var storage = GameStorage.InDirectory(savePath ?? ProjectSettings.GlobalizePath("user://"));
            graphics = new(node); input = new(node); audio = new(node);
            Game = createGame(new AppHostServices(graphics, input, new UserDataRegistry(storage.UserData), SetCursor, input, audio)
            {
                OpenMicrophoneAsync = () => Task.FromResult<IMicrophoneCapture>(new GodotMicrophone(node)),
                InstalledAssets = archive, Storage = storage, SystemLanguageProvider = () => global::Godot.OS.GetLocale().Replace('_','-')
            });
            Resize();
            Game.Initialize();
        }
        catch (Exception error) { throw DisposalBatch.Preserve(error, Dispose); }
    }
    private void Resize()
    {
        width = graphics.BackBufferWidth; height = graphics.BackBufferHeight;
        Game.Resize(width, height, logicalWidth, logicalHeight);
    }
    private void SetCursor(CursorRequest request)
    {
        ImageTexture next = null;
        if (!request.Png.IsEmpty)
        {
            using var image = new global::Godot.Image();
            if (image.LoadPngFromBuffer(request.Png.ToArray()) != Error.Ok) throw new InvalidDataException("Invalid cursor PNG.");
            next = ImageTexture.CreateFromImage(image);
        }
        global::Godot.Input.SetCustomMouseCursor(next, global::Godot.Input.CursorShape.Arrow, new global::Godot.Vector2(request.HotSpotX, request.HotSpotY));
        cursor?.Dispose(); cursor = next;
    }
    public void Tick(double seconds)
    {
        if (width != graphics.BackBufferWidth || height != graphics.BackBufferHeight) Resize();
        Game.Tick(TimeSpan.FromSeconds(seconds));
        audio.PumpAudio();
        if (Game.ExitRequested) node.GetTree().Quit();
    }
    public void HandleInput(global::Godot.InputEvent e) => input.Handle(e);
    public void Notify(int what)
    {
        if (what == Node.NotificationApplicationFocusOut) { input.LostFocus(); Game.SetActive(false); }
        if (what == Node.NotificationApplicationFocusIn) Game.SetActive(true);
        if (what == MainLoop.NotificationOsImeUpdate) input.UpdateComposition();
    }
    public void Dispose()
    {
        var batch = new DisposalBatch();
        batch.Dispose(Game); batch.Dispose(graphics); batch.Dispose(audio); batch.Dispose(archive);
        if (cursor != null) { global::Godot.Input.SetCustomMouseCursor(null); batch.Dispose(cursor); cursor = null; }
        batch.ThrowIfFailed();
    }
}
