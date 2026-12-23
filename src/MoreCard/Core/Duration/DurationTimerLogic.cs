using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Concurrent;
using MoreCard.Core.Storage;

namespace MoreCard.Core.Duration;

internal enum DurationTimerPhase
{
    Ready,
    Running,
    Paused,
    Finished
}

internal sealed record DurationTimerState(
    int TotalSeconds = DurationTimerLogic.DefaultSeconds,
    DurationTimerPhase Phase = DurationTimerPhase.Ready,
    DateTimeOffset? DeadlineUtc = null,
    long PausedTicks = 0);

internal static class DurationTimerLogic
{
    public const int DefaultSeconds = 300;
    public const int MaximumSeconds = 23 * 3600 + 59 * 60 + 59;

    public static DurationTimerState Snapshot(DurationTimerState? state, DateTimeOffset nowUtc)
    {
        state ??= new DurationTimerState();
        var total = Math.Clamp(state.TotalSeconds, 1, MaximumSeconds);
        var available = TimeSpan.FromSeconds(total).Ticks;
        return state.Phase switch
        {
            DurationTimerPhase.Running when state.DeadlineUtc is { } deadline && deadline > nowUtc =>
                state with { TotalSeconds = total, PausedTicks = 0 },
            DurationTimerPhase.Running when state.DeadlineUtc.HasValue => new(total, DurationTimerPhase.Finished),
            DurationTimerPhase.Paused when state.PausedTicks > 0 =>
                new(total, DurationTimerPhase.Paused, PausedTicks: Math.Min(state.PausedTicks, available)),
            DurationTimerPhase.Paused or DurationTimerPhase.Finished => new(total, DurationTimerPhase.Finished),
            _ => new(total)
        };
    }

    public static TimeSpan Remaining(DurationTimerState state, DateTimeOffset nowUtc)
    {
        var current = Snapshot(state, nowUtc);
        var total = TimeSpan.FromSeconds(current.TotalSeconds);
        return current.Phase switch
        {
            DurationTimerPhase.Running => TimeSpan.FromTicks(Math.Clamp((current.DeadlineUtc!.Value - nowUtc).Ticks, 0, total.Ticks)),
            DurationTimerPhase.Paused => TimeSpan.FromTicks(current.PausedTicks),
            DurationTimerPhase.Finished => TimeSpan.Zero,
            _ => total
        };
    }

    public static DurationTimerState Primary(DurationTimerState state, DateTimeOffset nowUtc)
    {
        var current = Snapshot(state, nowUtc);
        return current.Phase switch
        {
            DurationTimerPhase.Running =>
                new(current.TotalSeconds, DurationTimerPhase.Paused, PausedTicks: Remaining(current, nowUtc).Ticks),
            DurationTimerPhase.Paused =>
                new(current.TotalSeconds, DurationTimerPhase.Running, nowUtc + Remaining(current, nowUtc)),
            _ => new(current.TotalSeconds, DurationTimerPhase.Running, nowUtc.AddSeconds(current.TotalSeconds))
        };
    }

    public static DurationTimerState Reset(DurationTimerState state, DateTimeOffset nowUtc) =>
        new(Snapshot(state, nowUtc).TotalSeconds);

    public static DurationTimerState SetDuration(DurationTimerState state, DateTimeOffset nowUtc, int seconds)
    {
        var current = Snapshot(state, nowUtc);
        return current.Phase is DurationTimerPhase.Running or DurationTimerPhase.Paused
            ? current
            : new(Math.Clamp(seconds, 1, MaximumSeconds));
    }

    public static string Format(TimeSpan remaining)
    {
        // Round up to keep 00:00 reserved for completion; there is no premature
        // zero during the final fractional second.
        var seconds = Math.Clamp((int)Math.Ceiling(remaining.TotalSeconds), 0, MaximumSeconds);
        return seconds >= 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:00}:{seconds % 60:00}");
    }
}

internal sealed class DurationTimerSession
{
    private static readonly ConcurrentDictionary<string, DurationTimerSession> Sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1);
    private readonly string _file;
    private readonly TimeProvider _clock;
    private DurationTimerState? _current;

    internal DurationTimerSession(string file, TimeProvider clock)
    {
        _file = file;
        _clock = clock;
    }

    public static DurationTimerSession ForWidget(string directory, string instanceId)
    {
        // Instance IDs can contain host-owned separators. Hash only to choose a
        // safe filename; two independent cards must not control one timer.
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instanceId ?? "")));
        var file = Path.Combine(Path.GetFullPath(directory), "duration-timers", $"{id}.json");
        return Sessions.GetOrAdd(file, static name => new(name, TimeProvider.System));
    }

    public DurationTimerState? Current => Volatile.Read(ref _current);

    public async Task<DurationTimerState> LoadAsync()
    {
        if (Current is { } current) return current;
        await _gate.WaitAsync().ConfigureAwait(false);
        try { return await LoadUnderGateAsync().ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    public async Task ChangeAsync(Func<DurationTimerState, DateTimeOffset, DurationTimerState> transition)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var existing = await LoadUnderGateAsync().ConfigureAwait(false);
            var next = transition(existing, _clock.GetUtcNow());
            if (next == existing) return;
            // Publish the state only after the deadline/playback change is durable.
            await AtomicJsonFile.WriteAsync(_file, next).ConfigureAwait(false);
            Volatile.Write(ref _current, next);
        }
        finally { _gate.Release(); }
    }

    private async Task<DurationTimerState> LoadUnderGateAsync()
    {
        if (Current is { } old) return old;
        var stored = await AtomicJsonFile.ReadAsync<DurationTimerState>(_file).ConfigureAwait(false);
        var loaded = DurationTimerLogic.Snapshot(stored, _clock.GetUtcNow());
        Volatile.Write(ref _current, loaded);
        return loaded;
    }
}
