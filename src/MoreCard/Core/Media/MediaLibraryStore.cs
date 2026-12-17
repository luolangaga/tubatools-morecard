using System.Text.Json;

namespace MoreCard.Core.Media;

/// <summary>
/// Owns the plugin's imported-media copies and its JSON index. Imported files are always copied:
/// deleting a card only removes the copy inside MoreCard and never touches the user's original file.
/// </summary>
public sealed class MediaLibraryStore
{
    public const int MaxItemsPerKind = 80;
    public const double DefaultImageSlideSeconds = 4.5;
    public const double MinImageSlideSeconds = 1.5;
    public const double MaxImageSlideSeconds = 300;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _dataDirectory;
    private readonly string _libraryPath;
    private readonly string _mediaDirectory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _loaded;

    public MediaLibraryState State { get; private set; } = new();
    public string? LoadWarning { get; private set; }
    public string MediaDirectory => _mediaDirectory;

    public MediaLibraryStore(string dataDirectory)
    {
        _dataDirectory = Path.GetFullPath(dataDirectory);
        _libraryPath = Path.Combine(_dataDirectory, "library.json");
        _mediaDirectory = Path.Combine(_dataDirectory, "media");
    }

    public async Task<MediaLibraryState> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_loaded) return State;
            Directory.CreateDirectory(_dataDirectory);
            Directory.CreateDirectory(_mediaDirectory);
            if (!File.Exists(_libraryPath))
            {
                State = new MediaLibraryState();
                _loaded = true;
                return State;
            }

            try
            {
                await using var stream = new FileStream(_libraryPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    32768, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var loaded = await JsonSerializer.DeserializeAsync<MediaLibraryState>(stream, JsonOptions, ct).ConfigureAwait(false)
                             ?? new MediaLibraryState();
                loaded.Items = Sanitize(loaded.Items);
                loaded.SelectedImageId = PickSelected(loaded, MediaKind.Image);
                loaded.SelectedVideoId = PickSelected(loaded, MediaKind.Video);
                loaded.ImageSlideSeconds = SanitizeSlideSeconds(loaded.ImageSlideSeconds);
                State = loaded;
                _loaded = true;
                return State;
            }
            catch (JsonException)
            {
                await QuarantineAsync().ConfigureAwait(false);
                State = new MediaLibraryState();
                _loaded = true;
                return State;
            }
            catch (NotSupportedException)
            {
                await QuarantineAsync().ConfigureAwait(false);
                State = new MediaLibraryState();
                _loaded = true;
                return State;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task QuarantineAsync()
    {
        var backup = Path.Combine(_dataDirectory, $"library.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        try
        {
            if (!File.Exists(backup)) File.Move(_libraryPath, backup);
            else File.Move(_libraryPath, Path.Combine(_dataDirectory,
                $"library.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.json"));
            LoadWarning = $"卡片索引损坏，原文件已另存为 {Path.GetFileName(backup)}；媒体原文件仍保留在 media 目录。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadWarning = "卡片索引损坏且暂时无法备份，请先保留数据目录里的 library.json 和 media 目录。";
        }
        await Task.CompletedTask;
    }

    private List<MediaCard> Sanitize(IEnumerable<MediaCard>? source)
    {
        if (source is null) return [];
        var result = new List<MediaCard>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in source)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id)) continue;
            if (!SafeStoredName(item.StoredFileName)) continue;
            if (!MediaInspector.IsKnownExtension(item.Extension)) continue;
            var file = Path.Combine(_mediaDirectory, item.StoredFileName);
            if (!File.Exists(file)) continue;
            if (result.Count(c => c.Kind == item.Kind) >= MaxItemsPerKind) continue;
            var length = new FileInfo(file).Length;
            var title = string.IsNullOrWhiteSpace(item.Title) ? Path.GetFileNameWithoutExtension(item.StoredFileName) : item.Title.Trim();
            result.Add(item with
            {
                Title = title.Length > 120 ? title[..120] : title,
                FileSizeBytes = length,
                OriginalFileName = string.IsNullOrWhiteSpace(item.OriginalFileName) ? item.StoredFileName : item.OriginalFileName
            });
        }
        return result;
    }

    private static string? PickSelected(MediaLibraryState state, MediaKind kind)
    {
        var candidate = state.SelectedId(kind);
        if (state.Items.Any(item => item.Kind == kind && string.Equals(item.Id, candidate, StringComparison.OrdinalIgnoreCase)))
            return candidate;
        return state.Items.FirstOrDefault(item => item.Kind == kind)?.Id;
    }

    private static bool SafeStoredName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name == Path.GetFileName(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && !Path.IsPathRooted(name)
        && !name.Contains("..", StringComparison.Ordinal);

    private static double SanitizeSlideSeconds(double value) =>
        double.IsFinite(value)
            ? Math.Clamp(value, MinImageSlideSeconds, MaxImageSlideSeconds)
            : DefaultImageSlideSeconds;

    public string GetMediaPath(MediaCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (!SafeStoredName(card.StoredFileName))
            throw new MediaStoreException("卡片记录中的文件路径不安全，已拒绝读取。");
        var full = Path.GetFullPath(Path.Combine(_mediaDirectory, card.StoredFileName));
        var prefix = _mediaDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new MediaStoreException("卡片记录中的文件路径越出了媒体目录，已拒绝读取。");
        return full;
    }

    public async Task<MediaCard> ImportAsync(string sourcePath, MediaKind expectedKind, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) throw new MediaStoreException("没有选择文件。");
        if (!File.Exists(sourcePath)) throw new MediaStoreException("选中的文件已经不存在，请重新选择。");

        var source = Path.GetFullPath(sourcePath);
        var originalName = Path.GetFileName(source);
        if (!MediaInspector.TryInspect(source, out var probe, out var probeError) || probe is null)
            throw new MediaStoreException(probeError);
        if (probe.Kind != expectedKind)
        {
            throw new MediaStoreException(probe.Kind == MediaKind.Image
                ? "你选的是图片或 GIF。请切换到「图片与动图」再导入。"
                : "你选的是视频。请切换到「视频」再导入。");
        }

        var info = new FileInfo(source);
        var limit = expectedKind == MediaKind.Image ? MediaInspector.MaxImageBytes : MediaInspector.MaxVideoBytes;
        if (info.Length <= 0) throw new MediaStoreException("文件是空的。");
        if (info.Length > limit)
        {
            var kindName = expectedKind == MediaKind.Image ? "图片 / GIF" : "视频";
            throw new MediaStoreException($"{kindName}不能超过 {MediaInspector.FormatBytes(limit)}（当前 {MediaInspector.FormatBytes(info.Length)}）。");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        string? temp = null;
        string? destination = null;
        try
        {
            if (!_loaded) await LoadCoreAsync(ct).ConfigureAwait(false);
            if (State.Items.Count(item => item.Kind == expectedKind) >= MaxItemsPerKind)
                throw new MediaStoreException($"这种卡片最多保存 {MaxItemsPerKind} 张，请先移除不想要的卡片。");

            Directory.CreateDirectory(_mediaDirectory);
            var id = Guid.NewGuid().ToString("N");
            var storedName = id + probe.Extension;
            destination = Path.Combine(_mediaDirectory, storedName);
            temp = Path.Combine(_mediaDirectory, "." + id + ".importing");
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
                             131072, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             131072, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await input.CopyToAsync(output, ct).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, destination, overwrite: false);
            temp = null;

            var title = Path.GetFileNameWithoutExtension(originalName).Trim();
            if (title.Length == 0) title = expectedKind == MediaKind.Image ? "未命名图片卡片" : "未命名视频卡片";
            if (title.Length > 120) title = title[..120];
            var card = new MediaCard
            {
                Id = id,
                Kind = expectedKind,
                Title = title,
                StoredFileName = storedName,
                OriginalFileName = originalName,
                Extension = probe.Extension,
                FormatLabel = probe.FormatLabel,
                FileSizeBytes = info.Length,
                IsAnimated = probe.IsAnimated,
                ImportedUtc = DateTimeOffset.UtcNow
            };

            var beforeItems = State.Items.ToList();
            var beforeSelection = State.SelectedId(expectedKind);
            State.Items.Insert(0, card);
            State.SetSelectedId(expectedKind, card.Id);
            try
            {
                await SaveLibraryLockedAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                State.Items = beforeItems;
                State.SetSelectedId(expectedKind, beforeSelection);
                throw;
            }
            destination = null;
            return card;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MediaStoreException("保存导入副本失败：" + ex.Message, ex);
        }
        finally
        {
            foreach (var path in new[] { temp, destination })
            {
                if (string.IsNullOrEmpty(path)) continue;
                try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
            }
            _gate.Release();
        }
    }

    private async Task LoadCoreAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_dataDirectory);
        Directory.CreateDirectory(_mediaDirectory);
        if (File.Exists(_libraryPath))
        {
            try
            {
                await using var stream = new FileStream(_libraryPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    32768, FileOptions.Asynchronous | FileOptions.SequentialScan);
                var loaded = await JsonSerializer.DeserializeAsync<MediaLibraryState>(stream, JsonOptions, ct).ConfigureAwait(false)
                             ?? new MediaLibraryState();
                loaded.Items = Sanitize(loaded.Items);
                loaded.SelectedImageId = PickSelected(loaded, MediaKind.Image);
                loaded.SelectedVideoId = PickSelected(loaded, MediaKind.Video);
                loaded.ImageSlideSeconds = SanitizeSlideSeconds(loaded.ImageSlideSeconds);
                State = loaded;
            }
            catch (JsonException)
            {
                await QuarantineAsync().ConfigureAwait(false);
                State = new MediaLibraryState();
            }
            catch (NotSupportedException)
            {
                await QuarantineAsync().ConfigureAwait(false);
                State = new MediaLibraryState();
            }
        }
        _loaded = true;
    }

    public async Task SelectAsync(MediaKind kind, string id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_loaded) await LoadCoreAsync(ct).ConfigureAwait(false);
            if (!State.Items.Any(item => item.Kind == kind && item.Id == id))
                throw new MediaStoreException("这张卡片已经不在库里了。");
            if (State.SelectedId(kind) == id) return;
            State.SetSelectedId(kind, id);
            try
            {
                await SaveLibraryLockedAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new MediaStoreException("没能保存卡片选择：" + ex.Message, ex);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Sets the interval (seconds) used to advance the image slideshow.</summary>
    public async Task SetImageSlideSecondsAsync(double seconds, CancellationToken ct = default)
    {
        if (!double.IsFinite(seconds) || seconds < MinImageSlideSeconds || seconds > MaxImageSlideSeconds)
            throw new MediaStoreException($"轮播间隔需要在 {MinImageSlideSeconds:0.#} 到 {MaxImageSlideSeconds:0.#} 秒之间。");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_loaded) await LoadCoreAsync(ct).ConfigureAwait(false);
            if (Math.Abs(State.ImageSlideSeconds - seconds) < 0.0001) return;
            var before = State.ImageSlideSeconds;
            State.ImageSlideSeconds = seconds;
            try
            {
                await SaveLibraryLockedAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                State.ImageSlideSeconds = before;
                throw new MediaStoreException("没能保存轮播间隔：" + ex.Message, ex);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Removes the library entry and its imported copy. The original file is never touched.</summary>
    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_loaded) await LoadCoreAsync(ct).ConfigureAwait(false);
            var card = State.Items.FirstOrDefault(item => item.Id == id);
            if (card is null) return;
            var path = GetMediaPath(card);
            var beforeItems = State.Items.ToList();
            var beforeImage = State.SelectedImageId;
            var beforeVideo = State.SelectedVideoId;
            State.Items.RemoveAll(item => item.Id == id);
            if (State.SelectedId(card.Kind) == id)
                State.SetSelectedId(card.Kind, State.Items.FirstOrDefault(item => item.Kind == card.Kind)?.Id);
            try
            {
                await SaveLibraryLockedAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                State.Items = beforeItems;
                State.SelectedImageId = beforeImage;
                State.SelectedVideoId = beforeVideo;
                throw new MediaStoreException("没能更新卡片索引，卡片仍然保留：" + ex.Message, ex);
            }
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { /* Orphan copy can be cleaned next time; the card itself is gone. */ }
            catch (UnauthorizedAccessException) { /* Same as above. */ }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveLibraryLockedAsync(CancellationToken ct)
    {
        Directory.CreateDirectory(_dataDirectory);
        var temp = Path.Combine(_dataDirectory, $"library.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             32768, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, State, JsonOptions, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temp, _libraryPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* best-effort */ }
        }
    }
}
