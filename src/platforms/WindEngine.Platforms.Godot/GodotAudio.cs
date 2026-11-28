using Godot;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.Godot;

// WindEngine decodes and mixes into a stereo PCM stream consumed by Godot's audio server.
internal sealed class GodotAudio : IAudioDevice, IDisposable
{
    private readonly List<IPcmSource> sources = new();
    private readonly AudioStreamPlayer player;
    private readonly AudioStreamGeneratorPlayback playback;
    private readonly AudioOutputLimiter limiter;
    private readonly float[] samples = new float[1024];
    public AudioFormat MixFormat { get; }
    internal GodotAudio(Node parent)
    {
        int rate = (int)AudioServer.GetMixRate();
        MixFormat = new AudioFormat(rate, 2);
        limiter = new AudioOutputLimiter(rate);
        player = new AudioStreamPlayer { Stream = new AudioStreamGenerator { MixRate = rate, BufferLength = .12f } };
        parent.AddChild(player);
        player.Play();
        playback = (AudioStreamGeneratorPlayback)player.GetStreamPlayback();
    }
    public void PumpAudio()
    {
        lock (sources)
        {
            int remaining = playback.GetFramesAvailable();
            while (remaining > 0)
            {
                int frames = Math.Min(remaining, samples.Length / 2);
                Array.Clear(samples, 0, frames * 2);
                foreach (var source in sources) if (source.IsActive) source.MixInto(samples, frames);
                limiter.ProcessFloat32(samples, frames);
                playback.PushBuffer(MemoryMarshal.Cast<float, global::Godot.Vector2>(samples.AsSpan(0, 2 * frames)));
                remaining -= frames;
            }
        }
    }
    public void RegisterSource(IPcmSource source, AudioBus bus) { lock (sources) sources.Add(source); }
    public void UnregisterSource(IPcmSource source, AudioBus bus) { lock (sources) sources.Remove(source); }
    public void WithAudioLock(AudioBus bus, Action action) { lock (sources) action(); }
    public bool TryWithAudioLock(AudioBus bus, Action action)
    {
        if (!Monitor.TryEnter(sources)) return false;
        try { action(); return true; } finally { Monitor.Exit(sources); }
    }
    public void DiscardBufferedAudio(AudioBus bus) { }
    public void FlushAudio() { }
    public void Dispose() { player.Stop(); player.QueueFree(); lock (sources) sources.Clear(); }
}
