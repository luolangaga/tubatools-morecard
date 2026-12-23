using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace MoreCard.Ui;

/// <summary>Three lightweight, in-memory wooden strike voices. No file or global media controls.</summary>
internal sealed class WoodenFishSound : IDisposable
{
    private static readonly Lazy<byte[][]> Samples = new(() =>
        [CreateWave(0), CreateWave(1), CreateWave(2)]);
    private readonly List<Voice> _voices = [];
    private bool _preparing;
    private bool _disposed;
    private bool _prepareFailed;
    private long _pendingAt;
    private int _next;

    public async Task PrepareAsync()
    {
        if (_disposed || _preparing || _prepareFailed || _voices.Count != 0) return;
        _preparing = true;
        try
        {
            var waves = await Task.Run(() => Samples.Value);
            foreach (var wave in waves)
            {
                if (_disposed) return;
                var stream = new InMemoryRandomAccessStream();
                var voice = new Voice(stream, new MediaPlayer { AutoPlay = false, Volume = .62 });
                _voices.Add(voice); // Make partial initialization disposable too.
                using (var writer = new DataWriter(stream))
                {
                    try
                    {
                        writer.WriteBytes(wave);
                        await writer.StoreAsync();
                    }
                    finally { writer.DetachStream(); }
                }
                if (_disposed) return;
                stream.Seek(0);
                voice.Player.AudioCategory = MediaPlayerAudioCategory.SoundEffects;
                voice.Player.CommandManager.IsEnabled = false;
                voice.Source = MediaSource.CreateFromStream(stream, "audio/wav");
                voice.Player.Source = voice.Source;
            }
        }
        catch
        {
            // Audio devices/Media Foundation may be unavailable. Knock counting still works.
            _prepareFailed = true;
            ReleaseVoices();
        }
        finally
        {
            var playPending = _pendingAt != 0 && Environment.TickCount64 - _pendingAt < 180;
            _pendingAt = 0;
            _preparing = false;
            if (playPending) Play();
        }
    }

    public void Play()
    {
        if (_disposed || _prepareFailed) return;
        if (_preparing || _voices.Count == 0)
        {
            _pendingAt = Environment.TickCount64;
            _ = PrepareAsync();
            return;
        }
        var player = _voices[_next].Player;
        _next = (_next + 1) % _voices.Count;
        try
        {
            player.PlaybackSession.Position = TimeSpan.Zero;
            player.Play();
        }
        catch { /* Output may have changed during the click. */ }
    }

    public void Stop()
    {
        _pendingAt = 0;
        foreach (var voice in _voices)
            try { voice.Player.Pause(); }
            catch { /* Player can be in the process of opening a source. */ }
    }

    public void Dispose()
    {
        _disposed = true;
        _pendingAt = 0;
        ReleaseVoices();
    }

    private void ReleaseVoices()
    {
        foreach (var voice in _voices)
        {
            voice.Player.Dispose();
            voice.Source?.Dispose();
            voice.Stream.Dispose();
        }
        _voices.Clear();
    }

    private sealed class Voice(InMemoryRandomAccessStream stream, MediaPlayer player)
    {
        public InMemoryRandomAccessStream Stream { get; } = stream;
        public MediaPlayer Player { get; } = player;
        public MediaSource? Source { get; set; }
    }

    // Excite a few damped, inharmonic cavity modes with a short broadband strike.
    // All three takes are generated deterministically and use a small pitch variation.
    private static byte[] CreateWave(int take)
    {
        const int rate = 44100;
        const int frames = 12348; // 280ms, PCM16 mono
        using var stream = new MemoryStream(44 + frames * 2);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + frames * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(frames * 2);

        var modes = new (double Hz, double Amplitude, double Decay)[]
        {
            (226, .14, 37), (514, .38, 33), (719, .32, 43),
            (1081, .20, 53), (1712, .14, 76), (2819, .085, 145),
        };
        var pitch = 1 + (take - 1) * .023;
        var previousNoise = 0d;
        var random = new Random(718 + take);
        for (var i = 0; i < frames; i++)
        {
            var t = (double)i / rate;
            var body = 0d;
            foreach (var (hertz, amplitude, decay) in modes)
                body += amplitude * Math.Sin(2 * Math.PI * hertz * t * pitch) * Math.Exp(-decay * t);
            var noise = random.NextDouble() * 2 - 1;
            var strike = .14 * (noise - previousNoise * .73) * Math.Exp(-360 * t);
            previousNoise = noise;
            var attack = Math.Min(1, t * 3900);
            var ending = Math.Clamp((frames - 1 - i) / 130d, 0, 1);
            var signal = Math.Clamp((body + strike) * attack * ending * .72, -.95, .95);
            writer.Write((short)Math.Round(signal * short.MaxValue));
        }
        writer.Flush();
        return stream.ToArray();
    }
}