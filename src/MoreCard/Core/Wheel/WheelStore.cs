using MoreCard.Core.Storage;

namespace MoreCard.Core.Wheel;

/// <summary>Persists the wheel question, options and history to wheel.json.</summary>
public sealed class WheelStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; }

    public WheelStore(string dataDirectory)
    {
        FilePath = Path.Combine(Path.GetFullPath(dataDirectory), "wheel.json");
    }

    public async Task<WheelState> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var stored = await AtomicJsonFile.ReadAsync<WheelState>(FilePath, ct).ConfigureAwait(false);
            return WheelLogic.Sanitize(stored);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(WheelState state, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await AtomicJsonFile.WriteAsync(FilePath, WheelLogic.Sanitize(state), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}