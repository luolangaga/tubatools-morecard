using MoreCard.Core.Media;

namespace MoreCard.Core.Tests;

public sealed class MediaInspectorTests
{
    public static TheoryData<string, byte[], MediaKind, string, bool> ValidSignatures => new()
    {
        { ".png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], MediaKind.Image, "PNG 图片", false },
        { ".jpg", [0xFF, 0xD8, 0xFF, 0xE0], MediaKind.Image, "JPG 图片", false },
        { ".jpeg", [0xFF, 0xD8, 0xFF, 0xE1], MediaKind.Image, "JPG 图片", false },
        { ".bmp", [0x42, 0x4D, 0x00, 0x00], MediaKind.Image, "BMP 图片", false },
        { ".gif", "GIF89a"u8.ToArray(), MediaKind.Image, "GIF 动图", true },
        { ".gif", "GIF87a"u8.ToArray(), MediaKind.Image, "GIF 动图", true },
        { ".mp4", [0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'i', (byte)'s', (byte)'o', (byte)'m'], MediaKind.Video, "MP4 视频", true },
        { ".mov", [0, 0, 0, 20, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'q', (byte)'t', (byte)' ', (byte)' '], MediaKind.Video, "MOV 视频", true },
        { ".avi", "RIFF\0\0\0\0AVI "u8.ToArray(), MediaKind.Video, "AVI 视频", true },
        { ".webm", [0x1A, 0x45, 0xDF, 0xA3, 0x93], MediaKind.Video, "WebM 视频", true }
    };

    [Theory]
    [MemberData(nameof(ValidSignatures))]
    public void Recognises_signature_and_extension_pairs(string ext, byte[] header, MediaKind kind, string label, bool animated)
    {
        Assert.True(MediaInspector.TryInspect(header, ext, out var probe, out var error));
        Assert.Equal("", error);
        Assert.NotNull(probe);
        Assert.Equal(kind, probe!.Kind);
        Assert.Equal(label, probe.FormatLabel);
        Assert.Equal(animated, probe.IsAnimated);
    }

    [Fact]
    public void Rejects_content_that_does_not_match_the_extension()
    {
        Assert.False(MediaInspector.TryInspect("GIF89a"u8.ToArray(), ".png", out _, out var error));
        Assert.Contains("不匹配", error);
        Assert.False(MediaInspector.TryInspect("not a video"u8.ToArray(), ".mp4", out _, out _));
        Assert.False(MediaInspector.TryInspect([], ".gif", out _, out _));
        Assert.False(MediaInspector.TryInspect([0x42, 0x4D], ".exe", out _, out _));
    }

    [Fact]
    public void Formats_sizes_readably()
    {
        Assert.Equal("0 B", MediaInspector.FormatBytes(0));
        Assert.Equal("1 KB", MediaInspector.FormatBytes(1024));
        Assert.Equal("1.5 MB", MediaInspector.FormatBytes(1536 * 1024));
    }
}
