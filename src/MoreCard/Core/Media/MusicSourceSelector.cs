namespace MoreCard.Core.Media;

internal readonly record struct MediaSourceChoice(string Key, bool Playing, bool Paused);

internal static class MusicSourceSelector
{
    // The caller excludes video and sessions that cannot safely provide media properties.
    public static string? Pick(IReadOnlyList<MediaSourceChoice> eligible, string? manual, string? previous, string? windowsCurrent)
    {
        if (manual is not null && eligible.Any(s => s.Key == manual)) return manual;
        var playing = eligible.Where(s => s.Playing).ToArray();
        if (playing.Length > 0)
        {
            if (previous is not null && playing.Any(s => s.Key == previous)) return previous;
            if (windowsCurrent is not null && playing.Any(s => s.Key == windowsCurrent)) return windowsCurrent;
            return First(playing);
        }
        var paused = eligible.Where(s => s.Paused).ToArray();
        if (paused.Length > 0)
        {
            if (previous is not null && paused.Any(s => s.Key == previous)) return previous;
            if (windowsCurrent is not null && paused.Any(s => s.Key == windowsCurrent)) return windowsCurrent;
            return First(paused);
        }
        if (previous is not null && eligible.Any(s => s.Key == previous)) return previous;
        if (windowsCurrent is not null && eligible.Any(s => s.Key == windowsCurrent)) return windowsCurrent;
        return First(eligible);
    }

    private static string? First(IEnumerable<MediaSourceChoice> candidates) =>
        candidates.Select(x => x.Key).Order(StringComparer.Ordinal).FirstOrDefault();
}
