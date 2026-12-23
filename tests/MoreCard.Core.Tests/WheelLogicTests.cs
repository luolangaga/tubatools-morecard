using MoreCard.Core.Wheel;

namespace MoreCard.Core.Tests;

public sealed class WheelLogicTests
{
    [Fact]
    public void Default_state_has_a_valid_question_and_options()
    {
        var state = WheelLogic.CreateDefault();
        Assert.Equal("今天吃什么？", state.Question);
        Assert.Equal(8, state.Options.Count);
        Assert.True(WheelLogic.TryNormalizeOptions(state.Options, out var normalized, out var error));
        Assert.Equal("", error);
        Assert.Equal(state.Options, normalized);
        Assert.Equal("", state.LastResult);
    }

    [Fact]
    public void Options_are_trimmed_truncated_deduped_and_keep_order()
    {
        var raw = new[] { "  火锅 ", "", "火锅", "一个特别特别特别长的选项名字超出长度", "  ", "烧烤", "BBQ" };
        Assert.True(WheelLogic.TryNormalizeOptions(raw, out var options, out var error));
        Assert.Equal("", error);
        Assert.Equal(["火锅", "一个特别特别特别长的选项", "烧烤", "BBQ"], options);
    }

    [Theory]
    [InlineData(new string[0], "至少")]
    [InlineData(new[] { "只有一个" }, "至少")]
    [InlineData(new[] { "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K" }, "最多")]
    public void Invalid_option_counts_are_rejected_with_a_reason(string[] raw, string expected)
    {
        Assert.False(WheelLogic.TryNormalizeOptions(raw, out var options, out var error));
        Assert.Empty(options);
        Assert.Contains(expected, error);
    }

    [Fact]
    public void Null_option_list_is_rejected()
    {
        Assert.False(WheelLogic.TryNormalizeOptions(null, out _, out var error));
        Assert.Contains("至少", error);
    }

    [Fact]
    public void Parse_and_format_options_round_trip_lines()
    {
        var parsed = WheelLogic.ParseOptions("  火锅 \r\n\r\n 烧烤\n麻辣烫\n  ");
        Assert.Equal(["火锅", "烧烤", "麻辣烫"], parsed);
        Assert.Equal("火锅\n烧烤\n麻辣烫", WheelLogic.FormatOptions(parsed));
        Assert.Empty(WheelLogic.ParseOptions("   \n  "));
    }

    [Fact]
    public void Question_is_trimmed_limited_and_defaulted()
    {
        Assert.Equal("今天吃什么？", WheelLogic.NormalizeQuestion(null));
        Assert.Equal("今天吃什么？", WheelLogic.NormalizeQuestion("   "));
        Assert.Equal("周末去哪玩", WheelLogic.NormalizeQuestion("  周末去哪玩  "));
        var longQuestion = new string('问', 40);
        Assert.Equal(24, WheelLogic.NormalizeQuestion(longQuestion).Length);
    }

    [Fact]
    public void Winner_index_zero_rotation_returns_first_segment_and_handles_wrap()
    {
        Assert.Equal(0, WheelLogic.WinnerIndex(0, 8));
        Assert.Equal(0, WheelLogic.WinnerIndex(360, 8));
        Assert.Equal(0, WheelLogic.WinnerIndex(-360, 8));
        Assert.Equal(7, WheelLogic.WinnerIndex(-22.5, 8));
        Assert.Equal(7, WheelLogic.WinnerIndex(337.5, 8));
        Assert.Equal(3, WheelLogic.WinnerIndex(135, 8));
    }

    [Theory]
    [InlineData(8, 0, 0.0)]
    [InlineData(8, 1, 0.3)]
    [InlineData(8, 4, -0.3)]
    [InlineData(8, 7, 0.34)]
    [InlineData(3, 2, -0.2)]
    [InlineData(10, 9, 0.1)]
    public void Target_rotation_lands_on_the_requested_winner(int count, int winner, double jitter)
    {
        var target = WheelLogic.TargetRotation(0, winner, count, 4, jitter);
        Assert.True(target >= 4 * 360 - 1e-6);
        Assert.Equal(winner, WheelLogic.WinnerIndex(target, count));
    }

    [Fact]
    public void Target_rotation_always_moves_forward_from_any_current_angle()
    {
        double[] currents = [-40, 0, 100, 359.9, 360, 1000, 12345.6];
        foreach (var current in currents)
        {
            for (var winner = 0; winner < 8; winner++)
            {
                var target = WheelLogic.TargetRotation(current, winner, 8, 3, 0.25);
                Assert.True(target - current >= 3 * 360 - 1e-6, $"current={current} target={target}");
                Assert.Equal(winner, WheelLogic.WinnerIndex(target, 8));
            }
        }
    }

    [Fact]
    public void Target_rotation_clamps_jitter_and_winner_indices()
    {
        var low = WheelLogic.TargetRotation(0, -5, 8, 2, -9);
        Assert.Equal(0, WheelLogic.WinnerIndex(low, 8));
        var high = WheelLogic.TargetRotation(0, 99, 8, 2, 9);
        Assert.Equal(7, WheelLogic.WinnerIndex(high, 8));
    }

    [Fact]
    public void Recording_results_prepends_and_caps_history()
    {
        var state = WheelLogic.CreateDefault();
        var t = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 12; i++)
            state = WheelLogic.RecordResult(state, $"选项{i}", t.AddMinutes(i));
        Assert.Equal("选项11", state.LastResult);
        Assert.Equal(8, state.History.Count);
        Assert.Equal("选项11", state.History[0].Option);
        Assert.Equal("选项4", state.History[^1].Option);
    }

    [Fact]
    public void Sanitize_falls_back_to_default_options_and_clears_stale_result()
    {
        var broken = new WheelState
        {
            Question = "  ",
            Options = ["只有一个"],
            LastResult = "火锅"
        };
        var fixedState = WheelLogic.Sanitize(broken);
        Assert.Equal("今天吃什么？", fixedState.Question);
        Assert.Equal(8, fixedState.Options.Count);
        Assert.Equal("", fixedState.LastResult);

        var stale = new WheelState { Options = ["A", "B"], LastResult = "C" };
        Assert.Equal("", WheelLogic.Sanitize(stale).LastResult);

        var kept = new WheelState { Options = ["A", "B"], LastResult = "B" };
        Assert.Equal("B", WheelLogic.Sanitize(kept).LastResult);
    }

    [Fact]
    public async Task Store_round_trips_and_quarantines_broken_files()
    {
        using var dir = new TempDirectory();
        var store = new WheelStore(dir.Path);
        var state = WheelLogic.RecordResult(
            WheelLogic.CreateDefault() with { Question = "今晚看什么？", Options = ["电影", "纪录片", "动漫"] },
            "纪录片", new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        await store.SaveAsync(state);

        var loaded = await new WheelStore(dir.Path).LoadAsync();
        Assert.Equal("今晚看什么？", loaded.Question);
        Assert.Equal(["电影", "纪录片", "动漫"], loaded.Options);
        Assert.Equal("纪录片", loaded.LastResult);
        Assert.Single(loaded.History);

        await File.WriteAllTextAsync(store.FilePath, "not json at all");
        var recovered = await store.LoadAsync();
        Assert.Equal("今天吃什么？", recovered.Question);
        Assert.Equal(8, recovered.Options.Count);
        Assert.False(File.Exists(store.FilePath));
        Assert.Single(Directory.GetFiles(dir.Path, "wheel.corrupt-*.json"));
    }
}