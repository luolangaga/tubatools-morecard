using System.Globalization;

namespace MoreCard.Core.Merit;

/// <summary>Persistent state of the cyber wooden fish. All counters are monotonic except the daily rollover.</summary>
public sealed record MeritState
{
    public int Version { get; init; } = 1;
    /// <summary>New cards and older saves without this setting both start with sound on.</summary>
    public bool SoundEnabled { get; init; } = true;
    public long TotalKnocks { get; init; }
    public int TodayKnocks { get; init; }
    /// <summary>Local calendar day (yyyy-MM-dd) that TodayKnocks belongs to.</summary>
    public string TodayDate { get; init; } = "";
    public int Combo { get; init; }
    public int BestCombo { get; init; }
    public DateTimeOffset LastKnockUtc { get; init; }
}

public sealed record MeritKnockResult(MeritState State, int Combo, bool NewBestCombo, bool DayRolled);

/// <summary>Pure rules for the wooden fish: combo window, daily reset, titles and clamping.</summary>
public static class MeritEngine
{
    /// <summary>Knocks closer than this stay in the same combo chain.</summary>
    public const double ComboWindowSeconds = 1.4;

    public static string DateKey(DateTimeOffset localNow) =>
        localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static MeritState CreateInitial(DateTimeOffset localNow) => new()
    {
        TodayDate = DateKey(localNow)
    };

    public static MeritState Normalize(MeritState? state, DateTimeOffset localNow)
    {
        var today = DateKey(localNow);
        if (state is null) return CreateInitial(localNow);
        return state with
        {
            TotalKnocks = Math.Max(0, state.TotalKnocks),
            TodayKnocks = state.TodayDate == today ? Math.Max(0, Math.Min(int.MaxValue, state.TodayKnocks)) : 0,
            TodayDate = today,
            Combo = Math.Max(0, state.Combo),
            BestCombo = Math.Max(0, state.BestCombo)
        };
    }

    public static MeritKnockResult Knock(MeritState state, DateTimeOffset nowUtc, DateTimeOffset localNow)
    {
        var today = DateKey(localNow);
        var rolled = !string.Equals(state.TodayDate, today, StringComparison.Ordinal);
        var day = rolled ? state with { TodayDate = today, TodayKnocks = 0, Combo = 0 } : state;

        var withinWindow = day.LastKnockUtc != default
                           && nowUtc >= day.LastKnockUtc
                           && (nowUtc - day.LastKnockUtc).TotalSeconds <= ComboWindowSeconds;
        var combo = withinWindow ? day.Combo + 1 : 1;
        var best = Math.Max(day.BestCombo, combo);
        var next = day with
        {
            TotalKnocks = day.TotalKnocks + 1,
            TodayKnocks = day.TodayKnocks + 1,
            Combo = combo,
            BestCombo = best,
            LastKnockUtc = nowUtc > day.LastKnockUtc ? nowUtc : day.LastKnockUtc
        };
        return new MeritKnockResult(next, combo, combo > day.BestCombo, rolled);
    }

    public static string GetTitle(long totalKnocks) => totalKnocks switch
    {
        < 0 => "初入禅门",
        < 100 => "初入禅门",
        < 500 => "小沙弥",
        < 2000 => "扫地僧",
        < 10000 => "木鱼大师",
        _ => "功德无量"
    };

    /// <summary>Progress toward the next title in 0..1, and how many knocks remain.</summary>
    public static (string Current, string Next, long Remaining, double Progress) GetTitleProgress(long totalKnocks)
    {
        totalKnocks = Math.Max(0, totalKnocks);
        (long Floor, string Name)[] tiers =
        [
            (0, "初入禅门"),
            (100, "小沙弥"),
            (500, "扫地僧"),
            (2000, "木鱼大师"),
            (10000, "功德无量")
        ];
        var index = 0;
        for (var i = 0; i < tiers.Length; i++)
            if (totalKnocks >= tiers[i].Floor) index = i;
        if (index == tiers.Length - 1)
            return (tiers[index].Name, tiers[index].Name, 0, 1);
        var start = tiers[index].Floor;
        var end = tiers[index + 1].Floor;
        var progress = Math.Clamp((double)(totalKnocks - start) / (end - start), 0, 1);
        return (tiers[index].Name, tiers[index + 1].Name, end - totalKnocks, progress);
    }

    public static string QuoteForCombo(int combo) => (combo % 12) switch
    {
        0 => "功德 +1，心静自然凉。",
        1 => "咚——烦恼都敲散了。",
        2 => "功德 +1，好事将近。",
        3 => "咚咚咚，手速再快一点。",
        4 => "今日宜静心，忌内耗。",
        5 => "一敲一菩提，一响一欢喜。",
        6 => "功德 +1，老板看不见。",
        7 => "木鱼一响，黄金万两。",
        8 => "稳住节奏，功德翻倍。",
        9 => "施主，您的功德到账了。",
        10 => "别停，键盘都要冒烟了。",
        _ => "慈悲为怀，继续敲。"
    };
}