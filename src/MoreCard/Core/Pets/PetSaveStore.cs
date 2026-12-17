using System.Text.Json;

namespace MoreCard.Core.Pets;

public sealed record PetLoadResult(PetState? State, string? Warning);

/// <summary>Atomic JSON persistence for the selected pet. Older or broken saves never crash the page.</summary>
public sealed class PetSaveStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _directory;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; }

    public PetSaveStore(string dataDirectory)
    {
        _directory = Path.GetFullPath(dataDirectory);
        FilePath = Path.Combine(_directory, "pet.json");
    }

    public async Task<PetLoadResult> LoadAsync(PetSpeciesRegistry registry, DateTimeOffset now, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(FilePath)) return new PetLoadResult(null, null);

            try
            {
                PetState? state;
                await using (var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                                 16384, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    state = await JsonSerializer.DeserializeAsync<PetState>(stream, JsonOptions, ct).ConfigureAwait(false);
                }

                // The read stream must be closed before quarantine moves the same file on Windows.
                if (state is null)
                    return await QuarantineAsync("存档内容为空。", ct).ConfigureAwait(false);
                if (!registry.TryGet(state.SpeciesId, out var species))
                    return await QuarantineAsync($"存档里的宠物物种「{state.SpeciesId}」尚未安装。", ct).ConfigureAwait(false);

                var rules = species.Rules;
                var validated = state with
                {
                    Name = string.IsNullOrWhiteSpace(state.Name) ? species.DefaultPetName : state.Name.Trim(),
                    Health = double.IsFinite(state.Health) ? Math.Clamp(state.Health, 0, 100) : rules.BaseHealth,
                    Satiety = double.IsFinite(state.Satiety) ? Math.Clamp(state.Satiety, 0, 100) : rules.BaseSatiety,
                    Mood = double.IsFinite(state.Mood) ? Math.Clamp(state.Mood, 0, 100) : rules.BaseMood,
                    Experience = Math.Max(0, state.Experience),
                    CareCount = Math.Max(0, state.CareCount),
                    Coins = Math.Clamp(state.Coins, 0, 999999),
                    SnackCount = Math.Clamp(state.SnackCount, 0, 99),
                    CreatedUtc = state.CreatedUtc == default ? now : state.CreatedUtc,
                    LastUpdatedUtc = state.LastUpdatedUtc == default ? now : state.LastUpdatedUtc
                };
                return new PetLoadResult(validated, null);
            }
            catch (JsonException)
            {
                return await QuarantineAsync("存档格式异常。", ct).ConfigureAwait(false);
            }
            catch (NotSupportedException)
            {
                return await QuarantineAsync("存档内容无法识别。", ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                return new PetLoadResult(null, "暂时读不到小猫的存档，本次先以全新状态开始。");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<PetLoadResult> QuarantineAsync(string reason, CancellationToken ct)
    {
        var backup = Path.Combine(_directory, $"pet.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        try
        {
            File.Move(FilePath, backup, overwrite: false);
            return new PetLoadResult(null, $"{reason} 原存档已另存为 {Path.GetFileName(backup)}，没有静默丢弃。");
        }
        catch (IOException)
        {
            // Try a second unique name before giving up.
            try
            {
                backup = Path.Combine(_directory, $"pet.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
                File.Move(FilePath, backup, overwrite: false);
                return new PetLoadResult(null, $"{reason} 原存档已另存为 {Path.GetFileName(backup)}。");
            }
            catch (IOException)
            {
                return new PetLoadResult(null, $"{reason} 暂时无法备份原存档，请先保留数据目录里的 pet.json。");
            }
        }
        catch (UnauthorizedAccessException)
        {
            return new PetLoadResult(null, $"{reason} 暂时无法备份原存档，请先保留数据目录里的 pet.json。");
        }
    }

    public async Task SaveAsync(PetState state, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        var temporary = Path.Combine(_directory, $"pet.{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(_directory);
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             16384, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, state, JsonOptions, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); } catch { /* best-effort temp cleanup */ }
            }
            _gate.Release();
        }
    }
}
