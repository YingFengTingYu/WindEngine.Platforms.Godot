using Godot;

namespace WindEngine.Platforms.Godot;

internal sealed class GodotMicrophone : IMicrophoneCapture
{
    private readonly string busName = "WindEngine Mic " + Guid.NewGuid().ToString("N");
    private readonly AudioEffectCapture capture;
    private readonly AudioStreamPlayer player;
    private bool disposed;
    public int SampleRate { get; }
    internal GodotMicrophone(Node parent)
    {
        if (!ProjectSettings.GetSetting("audio/driver/enable_input").AsBool())
            throw new InvalidOperationException("Enable audio/driver/enable_input in the Godot project.");
        SampleRate = (int)AudioServer.GetMixRate();
        capture = new AudioEffectCapture { BufferLength = 1f };
        player = new AudioStreamPlayer { Stream = new AudioStreamMicrophone() };
        int bus = AudioServer.BusCount;
        AudioServer.AddBus();
        try
        {
            AudioServer.SetBusName(bus, busName);
            AudioServer.SetBusMute(bus, true);
            AudioServer.AddBusEffect(bus, capture);
            player.Bus = busName;
            parent.AddChild(player);
            player.Play();
        }
        catch { Dispose(); throw; }
    }

    public int Read(Span<short> destination)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        int count = Math.Min(destination.Length, capture.GetFramesAvailable());
        if (count == 0) return 0;
        var frames = capture.GetBuffer(count);
        for (int i = 0; i < frames.Length; i++)
            destination[i] = (short)Math.Clamp((frames[i].X + frames[i].Y) * 16384f, -32768f, 32767f);
        return frames.Length;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        player.Stop();
        player.Free();
        int bus = AudioServer.GetBusIndex(busName);
        if (bus >= 0) AudioServer.RemoveBus(bus);
        capture.Dispose();
    }
}
