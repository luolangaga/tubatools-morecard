using MoreCard.Core.Media;
using System.Text.Json;

namespace MoreCard.Core.Tests;

public sealed class MediaLibraryStoreTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly byte[] Gif = [.. "GIF89a"u8.ToArray(), 1, 2, 3, 4, 5, 6];
    private static readonly byte[] Mp4 = [0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m', 9, 9];

    private static string SourceFile(TempDirectory dir, string name, byte[] bytes)
    {
        var path = dir.File("sources/" + name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task Import_copies_bytes_indexes_metadata_and_selects_the_new_card()
    {
        using var temp = new TempDirectory();
        var data = Path.Combine(temp.Path, "data");
        var store = new MediaLibraryStore(data);
        var sourceDir = new TempDirectory();
        try
        {
            var source = SourceFile(sourceDir, "晚霞.png", Png);
            var card = await store.ImportAsync(source, MediaKind.Image);
            Assert.Equal("晚霞", card.Title);
            Assert.Equal("PNG 图片", card.FormatLabel);
            Assert.False(card.IsAnimated);
            Assert.Equal(Png.Length, card.FileSizeBytes);
            Assert.Equal(card.Id, store.State.SelectedImageId);
            Assert.True(File.Exists(source));
            var copy = store.GetMediaPath(card);
            Assert.StartsWith(Path.Combine(data, "media"), copy, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(Png, await File.ReadAllBytesAsync(copy));
            Assert.True(File.Exists(Path.Combine(data, "library.json")));
        }
        finally { sourceDir.Dispose(); }
    }

    [Fact]
    public async Task Gif_is_marked_animated_and_reloaded_from_disk()
    {
        using var sourceDir = new TempDirectory();
        using var dataDir = new TempDirectory();
        var store = new MediaLibraryStore(dataDir.Path);
        var gif = await store.ImportAsync(SourceFile(sourceDir, "跳跳.gif", Gif), MediaKind.Image);
        Assert.True(gif.IsAnimated);
        Assert.Equal("GIF 动图", gif.FormatLabel);
        var mp4 = await store.ImportAsync(SourceFile(sourceDir, "片段.mp4", Mp4), MediaKind.Video);
        Assert.Equal(MediaKind.Video, mp4.Kind);
        Assert.Equal(mp4.Id, store.State.SelectedVideoId);
        Assert.Equal(gif.Id, store.State.SelectedImageId);

        var reloaded = await new MediaLibraryStore(dataDir.Path).LoadAsync();
        Assert.Equal(2, reloaded.Items.Count);
        Assert.Equal(gif.Id, reloaded.SelectedImageId);
        Assert.Equal(mp4.Id, reloaded.SelectedVideoId);
        Assert.Contains(reloaded.Items, i => i.Kind == MediaKind.Image && i.IsAnimated);
    }

    [Fact]
    public async Task Import_rejects_wrong_kind_and_spoofed_extensions()
    {
        using var temp = new TempDirectory();
        using var sourceDir = new TempDirectory();
        var store = new MediaLibraryStore(Path.Combine(temp.Path, "data"));
        var mp4 = SourceFile(sourceDir, "clip.mp4", Mp4);
        var ex = await Assert.ThrowsAsync<MediaStoreException>(() => store.ImportAsync(mp4, MediaKind.Image));
        Assert.Contains("视频", ex.Message);
        var fakeVideo = SourceFile(sourceDir, "spoof.mp4", Png);
        var ex2 = await Assert.ThrowsAsync<MediaStoreException>(() => store.ImportAsync(fakeVideo, MediaKind.Video));
        Assert.Contains("不匹配", ex2.Message);
        Assert.Empty(store.State.Items);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "data", "media")) && Directory.EnumerateFiles(Path.Combine(temp.Path, "data", "media")).Any());
    }

    [Fact]
    public async Task Select_and_delete_change_only_the_plugin_copy()
    {
        using var temp = new TempDirectory();
        using var sourceDir = new TempDirectory();
        var store = new MediaLibraryStore(Path.Combine(temp.Path, "data"));
        var a = await store.ImportAsync(SourceFile(sourceDir, "a.png", Png), MediaKind.Image);
        var b = await store.ImportAsync(SourceFile(sourceDir, "b.png", Png), MediaKind.Image);
        Assert.Equal(b.Id, store.State.SelectedImageId);
        await store.SelectAsync(MediaKind.Image, a.Id);
        Assert.Equal(a.Id, store.State.SelectedImageId);

        var bCopy = store.GetMediaPath(b);
        var bSource = Path.Combine(sourceDir.Path, "sources", "b.png");
        await store.DeleteAsync(a.Id);
        Assert.DoesNotContain(store.State.Items, i => i.Id == a.Id);
        Assert.False(File.Exists(store.GetMediaPath(a)));
        Assert.Equal(b.Id, store.State.SelectedImageId);
        Assert.True(File.Exists(bCopy));
        Assert.True(File.Exists(bSource));
        Assert.True(File.Exists(Path.Combine(sourceDir.Path, "sources", "a.png")));
    }

    [Fact]
    public async Task Corrupt_index_is_quarantined_while_media_files_remain()
    {
        using var data = new TempDirectory();
        var dataRoot = Path.Combine(data.Path, "data");
        Directory.CreateDirectory(Path.Combine(dataRoot, "media"));
        await File.WriteAllTextAsync(Path.Combine(dataRoot, "library.json"), "{bad");
        await File.WriteAllBytesAsync(Path.Combine(dataRoot, "media", "kept.png"), Png);
        var store = new MediaLibraryStore(dataRoot);
        var state = await store.LoadAsync();
        Assert.Empty(state.Items);
        Assert.Contains("损坏", store.LoadWarning);
        Assert.Single(Directory.GetFiles(dataRoot, "library.corrupt-*.json"));
        Assert.True(File.Exists(Path.Combine(dataRoot, "media", "kept.png")));
    }

    [Fact]
    public async Task Index_entries_cannot_escape_the_media_directory()
    {
        using var data = new TempDirectory();
        var dataRoot = Path.Combine(data.Path, "data");
        Directory.CreateDirectory(Path.Combine(dataRoot, "media"));
        var outside = data.File("outside.png");
        await File.WriteAllBytesAsync(outside, Png);
        var state = new MediaLibraryState
        {
            Items =
            [
                new MediaCard
                {
                    Id = "evil", Kind = MediaKind.Image, Title = "evil", StoredFileName = "../outside.png",
                    Extension = ".png", FormatLabel = "PNG 图片", FileSizeBytes = Png.Length
                }
            ]
        };
        await File.WriteAllTextAsync(Path.Combine(dataRoot, "library.json"), JsonSerializer.Serialize(state, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var store = new MediaLibraryStore(dataRoot);
        var loaded = await store.LoadAsync();
        Assert.Empty(loaded.Items);
        Assert.Null(loaded.SelectedImageId);
        Assert.Throws<MediaStoreException>(() => store.GetMediaPath(state.Items[0]));
    }

    [Fact]
    public async Task Slide_interval_defaults_persists_validates_and_is_sanitized_on_load()
    {
        using var data = new TempDirectory();
        var store = new MediaLibraryStore(data.Path);
        var loaded = await store.LoadAsync();
        Assert.Equal(MediaLibraryStore.DefaultImageSlideSeconds, loaded.ImageSlideSeconds);

        await store.SetImageSlideSecondsAsync(2.5);
        Assert.Equal(2.5, store.State.ImageSlideSeconds);
        var reloaded = await new MediaLibraryStore(data.Path).LoadAsync();
        Assert.Equal(2.5, reloaded.ImageSlideSeconds);

        await Assert.ThrowsAsync<MediaStoreException>(() => store.SetImageSlideSecondsAsync(0.2));
        await Assert.ThrowsAsync<MediaStoreException>(() => store.SetImageSlideSecondsAsync(double.NaN));
        Assert.Equal(2.5, store.State.ImageSlideSeconds);

        await File.WriteAllTextAsync(Path.Combine(data.Path, "library.json"), "{\"imageSlideSeconds\":999}");
        var clampedHigh = await new MediaLibraryStore(data.Path).LoadAsync();
        Assert.Equal(MediaLibraryStore.MaxImageSlideSeconds, clampedHigh.ImageSlideSeconds);

        await File.WriteAllTextAsync(Path.Combine(data.Path, "library.json"), "{\"imageSlideSeconds\":-3}");
        var clampedLow = await new MediaLibraryStore(data.Path).LoadAsync();
        Assert.Equal(MediaLibraryStore.MinImageSlideSeconds, clampedLow.ImageSlideSeconds);
    }
}
