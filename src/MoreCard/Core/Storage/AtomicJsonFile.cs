using System.Text.Json;

namespace MoreCard.Core.Storage;

/// <summary>
/// Small atomic JSON helper shared by the toy cards. Writes go to a temp file and are
/// moved over the target; unreadable files are moved aside instead of being overwritten.
/// </summary>
public static class AtomicJsonFile
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static Task<T?> ReadAsync<T>(string path, CancellationToken ct = default) where T : class
        => SynchronizationContext.Current is null ? ReadCoreAsync<T>(path,ct)
           : Task.Run(() => ReadCoreAsync<T>(path,ct),ct);

    // File metadata checks and opening even an async stream can block (e.g. cloud
    // or antivirus-backed data folders). Do not run those operations on WinUI.
    private static async Task<T?> ReadCoreAsync<T>(string path,CancellationToken ct) where T : class
    {
        if (!File.Exists(path)) return null;
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            Quarantine(path);
            return null;
        }
        catch (NotSupportedException)
        {
            Quarantine(path);
            return null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static async Task WriteAsync<T>(string path, T value, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        var directory = Path.GetDirectoryName(path) ?? ".";
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             16384, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, value, JsonOptions, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                try { File.Delete(temporary); } catch { /* best-effort temp cleanup */ }
            }
        }
    }

    private static void Quarantine(string path)
    {
        try
        {
            var directory = Path.GetDirectoryName(path) ?? ".";
            var backup = Path.Combine(directory,
                $"{Path.GetFileNameWithoutExtension(path)}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json");
            File.Move(path, backup, overwrite: false);
        }
        catch
        {
            // If the file is locked we simply leave it untouched; the caller falls back to defaults.
        }
    }
}