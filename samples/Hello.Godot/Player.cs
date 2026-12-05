using Godot;
using WindEngine.Platforms.Godot;

public partial class Player : Node2D
{
    private GodotGameHost host;
    private int frames;
    private bool verify;
    public override void _Ready()
    {
        verify = OS.GetCmdlineUserArgs().Contains("--verify");
        try { host = new GodotGameHost(this, 960, 540, services => new SampleGame(services)); }
        catch (Exception error) { Fail(error); }
    }
    public override void _Input(InputEvent e) => host?.HandleInput(e);
    public override void _Notification(int what) => host?.Notify(what);
    public override void _Process(double delta)
    {
        if (host == null) return;
        try
        {
            host.Tick(delta);
            if (verify && ++frames == 12)
            {
                using var screen = GetViewport().GetTexture().GetImage();
                var output = System.Environment.GetEnvironmentVariable("WIND_GODOT_SCREENSHOT");
                if (!string.IsNullOrEmpty(output)) screen.SavePng(output);
                void Expect(int x, int y, Color expected)
                {
                    var got = screen.GetPixel(x, y);
                    if (Math.Abs(got.R-expected.R) + Math.Abs(got.G-expected.G) + Math.Abs(got.B-expected.B) > .08f)
                        throw new InvalidOperationException($"Pixel ({x},{y}) = {got}, expected {expected}.");
                }
                Expect(96,498,Colors.Cyan); Expect(112,498,Colors.Lime); Expect(128,498,Colors.Cyan);
                Expect(24,494,Colors.Black); Expect(44,494,Colors.White);
                Expect(25,25,Color.Color8(24,36,54));
                Expect(110,255,Colors.Red); Expect(110,360,Colors.Black); Expect(300,310,Colors.Lime);
                Expect(520,245,Colors.Red); Expect(810,245,Colors.Blue);
                Expect(505,322,Colors.Yellow);
                Expect(75,450,Color.Color8(64,32,16));
                Expect(117,450,Color.Color8(192,160,144));
                Expect(159,450,Color.Color8(255,192,160));
                int glyphs = 0;
                for (int y=65; y<120; y+=2) for (int x=60; x<410; x+=2) if (screen.GetPixel(x,y).R>.85f) glyphs++;
                if (glyphs < 25) throw new InvalidOperationException("Missing glyphs.");
                GD.Print($"PASS WindEngine Godot Windows GPU ({RenderingServer.GetVideoAdapterName()})");
                GetTree().Quit();
            }
        }
        catch (Exception error) { Fail(error); }
    }
    private void Fail(Exception error) { GD.PushError(error.ToString()); SetProcess(false); GetTree().Quit(1); }
    public override void _ExitTree() { host?.Dispose(); host = null; }
}
