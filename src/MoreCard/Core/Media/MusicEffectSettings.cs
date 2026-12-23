using System.Collections.Concurrent;
using MoreCard.Core.Storage;

namespace MoreCard.Core.Media;

internal enum MusicEffectStyle { Ripple = 0, Bars = 1, Off = 2 }

internal sealed class MusicEffectSettings
{
    public const MusicEffectStyle DefaultStyle = MusicEffectStyle.Bars;

    private sealed record Persisted(MusicEffectStyle? Style);
    private static readonly ConcurrentDictionary<string, MusicEffectSettings> Stores = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _path;
    private readonly SemaphoreSlim _gate = new(1);
    private Persisted? _current;

    private MusicEffectSettings(string path) => _path = path;
    public static MusicEffectSettings ForDirectory(string path) =>
        Stores.GetOrAdd(Path.Combine(Path.GetFullPath(path), "music-effect.json"), static file => new(file));

    public MusicEffectStyle Current => Volatile.Read(ref _current)?.Style ?? DefaultStyle;
    public event Action? Changed;

    public async Task<MusicEffectStyle> LoadAsync()
    {
        if (Volatile.Read(ref _current)?.Style is { } current) return current;
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return (await ReadUnderGateAsync().ConfigureAwait(false)).Style ?? DefaultStyle; }
        finally { _gate.Release(); }
    }

    public async Task SetAsync(MusicEffectStyle value)
    {
        if (!Enum.IsDefined(value)) return;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if ((await ReadUnderGateAsync().ConfigureAwait(false)).Style == value) return;
            var next = new Persisted(value);
            await AtomicJsonFile.WriteAsync(_path, next).ConfigureAwait(false);
            Volatile.Write(ref _current, next);
        }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    private async Task<Persisted> ReadUnderGateAsync()
    {
        if (Volatile.Read(ref _current) is { } current) return current;
        var loaded = await AtomicJsonFile.ReadAsync<Persisted>(_path).ConfigureAwait(false);
        var result = loaded?.Style is { } style && Enum.IsDefined(style) ? loaded : new(DefaultStyle);
        Volatile.Write(ref _current, result);
        return result;
    }
}

internal readonly record struct RipplePose(double DiameterRatio, double Opacity)
{
    public const int LifetimeMilliseconds = 560;
    public static RipplePose At(double progress, double strength, double maxDiameterRatio)
    {
        var t = Math.Clamp(progress, 0, 1);
        // Quadratic time curve starts with some thrust and then slows gently;
        // the separate opacity curve does not linger near its farthest point.
        var position = t * (1.36 - .36 * t);
        return new RipplePose(.76 + (maxDiameterRatio - .76) * position,
            Math.Pow(1 - t, 1.28) * Math.Clamp(strength, 0, 1) * .96);
    }
}
