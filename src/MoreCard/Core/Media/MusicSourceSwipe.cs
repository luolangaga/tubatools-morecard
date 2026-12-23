namespace MoreCard.Core.Media;

internal static class MusicSourceSwipe
{
    public static double Threshold(double width) => Math.Clamp(width * .18, 42, 90);

    public static double Resist(double raw, double width)
    {
        var travel = Math.Max(1, width);
        var limit = Math.Max(42, travel * .42);
        var distance = Math.Abs(raw);
        var resisted = distance <= limit ? distance : limit + (distance - limit) * .32;
        return Math.CopySign(Math.Min(travel, resisted), raw);
    }

    public static T? Step<T>(IReadOnlyList<T> items, T? current, int direction) where T : class
    {
        if (items.Count < 2 || direction == 0) return null;
        var index = Index(items, current);
        if (index < 0) return direction > 0 ? items[0] : items[^1];
        return items[(index + (direction > 0 ? 1 : -1) + items.Count) % items.Count];
    }

    public static int Direction<T>(IReadOnlyList<T> items, T? current, T target) where T : class
    {
        var from = Index(items, current);
        var to = Index(items, target);
        if (from < 0 || to < 0 || from == to) return 1;
        var forward = (to - from + items.Count) % items.Count;
        return forward <= items.Count - forward ? 1 : -1;
    }

    private static int Index<T>(IReadOnlyList<T> items, T? target) where T : class
    {
        for (var i = 0; i < items.Count; i++)
            if (EqualityComparer<T>.Default.Equals(items[i], target)) return i;
        return -1;
    }
}
