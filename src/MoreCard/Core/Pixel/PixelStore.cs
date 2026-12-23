using MoreCard.Core.Storage;

namespace MoreCard.Core.Pixel;

/// <summary>Persists the 16×16 canvas to pixel.json; unreadable rows fall back to the starter artwork.</summary>
public sealed class PixelStore
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; }

    public PixelStore(string dataDirectory)
    {
        FilePath = Path.Combine(Path.GetFullPath(dataDirectory), "pixel.json");
    }

    public async Task<PixelState> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var stored = await AtomicJsonFile.ReadAsync<PixelState>(FilePath, ct).ConfigureAwait(false);
            return Normalize(stored);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(char[,] grid, CancellationToken ct = default)
    {
        var state = PixelArt.StateFromGrid(grid);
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

    public static PixelState Normalize(PixelState? stored)
    {
        if (stored is null) return PixelArt.CreateDefault();
        if (stored.Size != PixelArt.Size || stored.Rows is null || stored.Rows.Count == 0)
            return PixelArt.CreateDefault();
        var grid = PixelArt.GridFromRows(stored.Rows);
        return PixelArt.StateFromGrid(grid);
    }
}