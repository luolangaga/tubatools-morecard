using MoreCard.Core.Storage;

namespace MoreCard.Core.Merit;

/// <summary>Persists the wooden fish counters to muyu.json. Missing or corrupt files fall back to a fresh start.</summary>
public sealed class MeritStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; }

    public MeritStore(string dataDirectory)
    {
        FilePath = Path.Combine(Path.GetFullPath(dataDirectory), "muyu.json");
    }

    public async Task<MeritState> LoadAsync(DateTimeOffset localNow, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var stored = await AtomicJsonFile.ReadAsync<MeritState>(FilePath, ct).ConfigureAwait(false);
            return MeritEngine.Normalize(stored, localNow);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(MeritState state, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await AtomicJsonFile.WriteAsync(FilePath, state, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}