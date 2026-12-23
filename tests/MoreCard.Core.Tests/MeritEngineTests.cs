using MoreCard.Core.Merit;

namespace MoreCard.Core.Tests;

public sealed class MeritEngineTests
{
    private static readonly DateTimeOffset Local = new(2026, 12, 18, 21, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset Utc = Local.ToUniversalTime();

    [Fact]
    public void Initial_state_starts_at_zero_with_todays_date()
    {
        var state = MeritEngine.CreateInitial(Local);
        Assert.Equal(0, state.TotalKnocks);
        Assert.Equal(0, state.TodayKnocks);
        Assert.Equal("2026-12-18", state.TodayDate);
        Assert.Equal(0, state.BestCombo);
        Assert.Equal("初入禅门", MeritEngine.GetTitle(0));
    }

    [Fact]
    public void Legacy_state_starts_audible_and_knocking_preserves_muted_preference()
    {
        var legacy = System.Text.Json.JsonSerializer.Deserialize<MeritState>("""{"TotalKnocks":499}""")!;
        Assert.True(legacy.SoundEnabled);
        var muted = legacy with { SoundEnabled = false };
        var crossed = MeritEngine.Knock(muted, Utc, Local).State;
        Assert.Equal(500, crossed.TotalKnocks);
        Assert.False(crossed.SoundEnabled);
        Assert.NotEqual(MeritEngine.GetTitle(muted.TotalKnocks), MeritEngine.GetTitle(crossed.TotalKnocks));
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<MeritState>(
            System.Text.Json.JsonSerializer.Serialize(crossed))!;
        Assert.False(roundTrip.SoundEnabled);
        Assert.Equal(500, roundTrip.TotalKnocks);
    }

    [Fact]
    public void Knocks_accumulate_today_and_total()
    {
        var state = MeritEngine.CreateInitial(Local);
        var first = MeritEngine.Knock(state, Utc, Local);
        var second = MeritEngine.Knock(first.State, Utc.AddSeconds(5), Local);
        Assert.Equal(1, first.Combo);
        Assert.True(first.NewBestCombo);
        Assert.Equal(2, second.State.TotalKnocks);
        Assert.Equal(2, second.State.TodayKnocks);
        Assert.Equal(1, second.Combo);
        Assert.Equal(1, second.State.BestCombo);
        Assert.False(second.NewBestCombo);
    }

    [Fact]
    public void Rapid_knocks_build_a_combo_and_a_later_knock_resets_it()
    {
        var state = MeritEngine.CreateInitial(Local);
        var t = Utc;
        for (var i = 0; i < 5; i++)
        {
            var result = MeritEngine.Knock(state, t, Local);
            state = result.State;
            t = t.AddMilliseconds(700);
        }
        Assert.Equal(5, state.Combo);
        Assert.Equal(5, state.BestCombo);
        Assert.Equal(5, state.TodayKnocks);

        var afterGap = MeritEngine.Knock(state, t.AddSeconds(MeritEngine.ComboWindowSeconds + 0.2), Local);
        Assert.Equal(1, afterGap.Combo);
        Assert.False(afterGap.NewBestCombo);
        Assert.Equal(5, afterGap.State.BestCombo);
        Assert.Equal(6, afterGap.State.TotalKnocks);
    }

    [Fact]
    public void Knocks_at_exactly_the_window_edge_continue_the_combo()
    {
        var state = MeritEngine.CreateInitial(Local);
        var first = MeritEngine.Knock(state, Utc, Local);
        var edge = MeritEngine.Knock(first.State, Utc.AddSeconds(MeritEngine.ComboWindowSeconds), Local);
        Assert.Equal(2, edge.Combo);
    }

    [Fact]
    public void A_new_day_resets_only_todays_counter()
    {
        var state = MeritEngine.CreateInitial(Local);
        for (var i = 0; i < 3; i++) state = MeritEngine.Knock(state, Utc.AddSeconds(i), Local).State;
        var nextDayLocal = Local.AddDays(1);
        var result = MeritEngine.Knock(state, Utc.AddDays(1), nextDayLocal);
        Assert.True(result.DayRolled);
        Assert.Equal(4, result.State.TotalKnocks);
        Assert.Equal(1, result.State.TodayKnocks);
        Assert.Equal("2026-12-19", result.State.TodayDate);
        Assert.Equal(1, result.Combo);
        Assert.Equal(3, result.State.BestCombo);
    }

    [Fact]
    public void A_clock_moved_backwards_never_keeps_a_fake_combo()
    {
        var state = MeritEngine.Knock(MeritEngine.CreateInitial(Local), Utc, Local).State;
        var backwards = MeritEngine.Knock(state, Utc.AddSeconds(-30), Local);
        Assert.Equal(1, backwards.Combo);
        Assert.Equal(Utc, backwards.State.LastKnockUtc);
        Assert.Equal(2, backwards.State.TotalKnocks);
    }

    [Theory]
    [InlineData(0, "初入禅门")]
    [InlineData(99, "初入禅门")]
    [InlineData(100, "小沙弥")]
    [InlineData(499, "小沙弥")]
    [InlineData(500, "扫地僧")]
    [InlineData(1999, "扫地僧")]
    [InlineData(2000, "木鱼大师")]
    [InlineData(9999, "木鱼大师")]
    [InlineData(10000, "功德无量")]
    public void Title_thresholds_match_the_tiers(long knocks, string title)
    {
        Assert.Equal(title, MeritEngine.GetTitle(knocks));
    }

    [Fact]
    public void Title_progress_reports_the_next_tier_and_remaining_knocks()
    {
        var (current, next, remaining, progress) = MeritEngine.GetTitleProgress(150);
        Assert.Equal("小沙弥", current);
        Assert.Equal("扫地僧", next);
        Assert.Equal(350, remaining);
        Assert.Equal(0.125, progress, 6);

        var top = MeritEngine.GetTitleProgress(12000);
        Assert.Equal("功德无量", top.Current);
        Assert.Equal(0, top.Remaining);
        Assert.Equal(1, top.Progress, 6);
    }

    [Fact]
    public void Normalize_clamps_corrupt_values_and_stale_days()
    {
        var corrupt = new MeritState
        {
            TotalKnocks = -20,
            TodayKnocks = 999,
            TodayDate = "2020-01-01",
            Combo = -3,
            BestCombo = -9
        };
        var normalized = MeritEngine.Normalize(corrupt, Local);
        Assert.Equal(0, normalized.TotalKnocks);
        Assert.Equal(0, normalized.TodayKnocks);
        Assert.Equal("2026-12-18", normalized.TodayDate);
        Assert.Equal(0, normalized.Combo);
        Assert.Equal(0, normalized.BestCombo);

        var fresh = MeritEngine.Normalize(null, Local);
        Assert.Equal("2026-12-18", fresh.TodayDate);
    }

    [Fact]
    public async Task Store_round_trips_and_quarantines_broken_files()
    {
        using var dir = new TempDirectory();
        var store = new MeritStore(dir.Path);
        var state = MeritEngine.Knock(MeritEngine.CreateInitial(Local), Utc, Local).State;
        await store.SaveAsync(state);

        var loaded = await new MeritStore(dir.Path).LoadAsync(Local);
        Assert.Equal(1, loaded.TotalKnocks);
        Assert.Equal(1, loaded.TodayKnocks);
        Assert.Equal("2026-12-18", loaded.TodayDate);

        await File.WriteAllTextAsync(store.FilePath, "{ not json");
        var recovered = await store.LoadAsync(Local);
        Assert.Equal(0, recovered.TotalKnocks);
        Assert.False(File.Exists(store.FilePath));
        Assert.Single(Directory.GetFiles(dir.Path, "muyu.corrupt-*.json"));
    }
}