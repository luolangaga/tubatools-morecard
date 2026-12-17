namespace MoreCard.Core.Media;

public enum MediaKind
{
    Image,
    Video
}

/// <summary>One card in the local library. StoredFileName is always a bare filename inside the plugin data directory.</summary>
public sealed record MediaCard
{
    public string Id { get; init; } = "";
    public MediaKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string StoredFileName { get; init; } = "";
    public string OriginalFileName { get; init; } = "";
    public string Extension { get; init; } = "";
    public string FormatLabel { get; init; } = "";
    public long FileSizeBytes { get; init; }
    public bool IsAnimated { get; init; }
    public DateTimeOffset ImportedUtc { get; init; }
}

/// <summary>Serializable library index; media bytes live next to it in media/.</summary>
public sealed class MediaLibraryState
{
    public int Version { get; set; } = 1;
    public List<MediaCard> Items { get; set; } = [];
    public string? SelectedImageId { get; set; }
    public string? SelectedVideoId { get; set; }
    /// <summary>Seconds between automatic image slideshow switches.</summary>
    public double ImageSlideSeconds { get; set; } = 4.5;

    public string? SelectedId(MediaKind kind) => kind == MediaKind.Image ? SelectedImageId : SelectedVideoId;

    public void SetSelectedId(MediaKind kind, string? id)
    {
        if (kind == MediaKind.Image) SelectedImageId = id;
        else SelectedVideoId = id;
    }
}

public sealed record MediaProbe(MediaKind Kind, string Extension, string FormatLabel, bool IsAnimated);

/// <summary>An import/playback precondition failed; Message is ready to show to the user.</summary>
public sealed class MediaStoreException : Exception
{
    public MediaStoreException(string message, Exception? inner = null) : base(message, inner) { }
}
