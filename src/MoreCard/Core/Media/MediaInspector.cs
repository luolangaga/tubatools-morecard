using System.Buffers.Binary;
using System.Text;

namespace MoreCard.Core.Media;

/// <summary>
/// Checks both the extension and the file signature. The host file picker cannot apply an extension
/// filter, so a rename such as video.mp4 containing PNG bytes is rejected here with a clear reason.
/// </summary>
public static class MediaInspector
{
    public const long MaxImageBytes = 30L * 1024 * 1024;
    public const long MaxVideoBytes = 1024L * 1024 * 1024;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm" };

    public static bool IsKnownExtension(string extension) =>
        ImageExtensions.Contains(extension) || VideoExtensions.Contains(extension);

    public static bool TryInspect(string path, out MediaProbe? probe, out string error)
    {
        probe = null;
        error = "";
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "没有选择文件。";
            return false;
        }
        var extension = Path.GetExtension(path);
        if (!IsKnownExtension(extension))
        {
            error = "只支持图片 PNG、JPG、BMP、GIF，以及视频 MP4、M4V、MOV、WMV、AVI、MKV、WebM。";
            return false;
        }

        try
        {
            Span<byte> header = stackalloc byte[32];
            int read;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                read = stream.Read(header);
            return TryInspect(header[..read], extension, out probe, out error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = "无法读取这个文件：" + ex.Message;
            return false;
        }
    }

    public static bool TryInspect(ReadOnlySpan<byte> header, string extension, out MediaProbe? probe, out string error)
    {
        probe = null;
        error = "";
        var ext = extension.ToLowerInvariant();
        if (ext == ".jpeg") ext = ".jpg";
        if (!IsKnownExtension(ext))
        {
            error = "不支持这种文件格式。";
            return false;
        }
        if (header.Length == 0)
        {
            error = "文件是空的。";
            return false;
        }

        static bool Ascii(ReadOnlySpan<byte> bytes, int offset, string text)
        {
            if (offset < 0 || offset + text.Length > bytes.Length) return false;
            for (var i = 0; i < text.Length; i++)
                if (bytes[offset + i] != (byte)text[i]) return false;
            return true;
        }

        MediaProbe? found = ext switch
        {
            ".png" when header.Length >= 8 && header[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
                => new(MediaKind.Image, ".png", "PNG 图片", false),
            ".jpg" when header.Length >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF
                => new(MediaKind.Image, ".jpg", "JPG 图片", false),
            ".bmp" when header.Length >= 2 && header[0] == (byte)'B' && header[1] == (byte)'M'
                => new(MediaKind.Image, ".bmp", "BMP 图片", false),
            ".gif" when Ascii(header, 0, "GIF87a") || Ascii(header, 0, "GIF89a")
                => new(MediaKind.Image, ".gif", "GIF 动图", true),
            ".mp4" when Ascii(header, 4, "ftyp") => new(MediaKind.Video, ".mp4", "MP4 视频", true),
            ".m4v" when Ascii(header, 4, "ftyp") => new(MediaKind.Video, ".m4v", "M4V 视频", true),
            ".mov" when Ascii(header, 4, "ftyp") || Ascii(header, 4, "moov") || Ascii(header, 4, "mdat") || Ascii(header, 4, "wide")
                => new(MediaKind.Video, ".mov", "MOV 视频", true),
            ".wmv" when header.Length >= 16 && header[..16].SequenceEqual(new byte[]
                { 0x30, 0x26, 0xB2, 0x75, 0x8E, 0x66, 0xCF, 0x11, 0xA6, 0xD9, 0x00, 0xAA, 0x00, 0x62, 0xCE, 0x6C })
                => new(MediaKind.Video, ".wmv", "WMV 视频", true),
            ".avi" when header.Length >= 12 && Ascii(header, 0, "RIFF") && Ascii(header, 8, "AVI ")
                => new(MediaKind.Video, ".avi", "AVI 视频", true),
            ".mkv" when header.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(header[..4]) == 0x1A45DFA3
                => new(MediaKind.Video, ".mkv", "MKV 视频", true),
            ".webm" when header.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(header[..4]) == 0x1A45DFA3
                => new(MediaKind.Video, ".webm", "WebM 视频", true),
            _ => null
        };
        if (found is null)
        {
            error = $"文件内容与 {ext} 扩展名不匹配，或文件已经损坏。";
            return false;
        }
        probe = found;
        return true;
    }

    /// <summary>Only used to make human-readable size labels without allocating or reading the whole file.</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return $"{bytes} B";
        double value = bytes / 1024d;
        string[] units = ["KB", "MB", "GB"];
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.##} {units[unit]}";
    }
}
