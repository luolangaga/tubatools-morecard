using System.Security.Cryptography;
using System.Text;
using MoreCard.Core.Storage;

namespace MoreCard.Core.DaysCountdown;

internal sealed record DaysCountdownState
{
    public string Title { get; init; } = "";
    public DateOnly? TargetDate { get; init; }

    internal int? DaysUntil(DateOnly today) => TargetDate is { } target
        ? target.DayNumber - today.DayNumber
        : null;
}

internal sealed class DaysCountdownStore
{
    internal const int TitleLimit = 36;
    private readonly string _file;

    internal DaysCountdownStore(string directory, string instance)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instance)));
        _file = Path.Combine(Path.GetFullPath(directory), "days-countdown", key + ".json");
    }

    internal long Stamp
    {
        get
        {
            try { return File.Exists(_file) ? File.GetLastWriteTimeUtc(_file).Ticks : 0; }
            catch (IOException) { return 0; }
            catch (UnauthorizedAccessException) { return 0; }
        }
    }

    internal async Task<DaysCountdownState> LoadAsync() =>
        await AtomicJsonFile.ReadAsync<DaysCountdownState>(_file).ConfigureAwait(false) ?? new();

    internal Task SaveAsync(DaysCountdownState state) => AtomicJsonFile.WriteAsync(_file, state);
}