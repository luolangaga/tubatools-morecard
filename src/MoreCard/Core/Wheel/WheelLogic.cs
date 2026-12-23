using System.Globalization;
using System.Text;

namespace MoreCard.Core.Wheel;

public sealed record WheelSpinRecord
{
    public string Option { get; init; } = "";
    public DateTimeOffset AtUtc { get; init; }
}

/// <summary>Persistent state of the decision wheel: question, options and recent results.</summary>
public sealed record WheelState
{
    public int Version { get; init; } = 1;
    public string Question { get; init; } = WheelLogic.DefaultQuestion;
    public List<string> Options { get; init; } = [.. WheelLogic.DefaultOptions];
    public string LastResult { get; init; } = "";
    public List<WheelSpinRecord> History { get; init; } = [];
}

/// <summary>Pure rules for the wheel: option validation, angle math and result history.</summary>
public static class WheelLogic
{
    public const int MinOptions = 2;
    public const int MaxOptions = 10;
    public const int MaxOptionLength = 12;
    public const int MaxQuestionLength = 24;
    public const int MaxHistory = 8;

    public const string DefaultQuestion = "今天吃什么？";

    public static readonly IReadOnlyList<string> DefaultOptions =
    [
        "火锅", "烧烤", "麻辣烫", "日料", "汉堡", "面条", "食堂", "随便吧"
    ];

    public static WheelState CreateDefault() => new();

    public static string NormalizeQuestion(string? question)
    {
        var trimmed = (question ?? "").Trim();
        if (trimmed.Length == 0) return DefaultQuestion;
        return Truncate(trimmed, MaxQuestionLength);
    }

    public static List<string> ParseOptions(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0) result.Add(trimmed);
        }
        return result;
    }

    public static string FormatOptions(IEnumerable<string> options) => string.Join("\n", options);

    public static bool TryNormalizeOptions(IEnumerable<string>? raw, out List<string> options, out string error)
    {
        options = [];
        error = "";
        if (raw is null)
        {
            error = $"至少要保留 {MinOptions} 个选项。";
            return false;
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in raw)
        {
            var trimmed = Truncate((item ?? "").Trim(), MaxOptionLength);
            if (trimmed.Length == 0) continue;
            if (seen.Add(trimmed)) options.Add(trimmed);
        }
        if (options.Count < MinOptions)
        {
            error = $"至少要保留 {MinOptions} 个选项。";
            options = [];
            return false;
        }
        if (options.Count > MaxOptions)
        {
            error = $"最多只能放 {MaxOptions} 个选项（现在有 {options.Count} 个）。";
            options = [];
            return false;
        }
        return true;
    }

    public static WheelState Sanitize(WheelState? state)
    {
        if (state is null) return CreateDefault();
        var question = NormalizeQuestion(state.Question);
        var options = TryNormalizeOptions(state.Options, out var valid, out _)
            ? valid
            : [.. DefaultOptions];
        var last = options.Contains(state.LastResult, StringComparer.OrdinalIgnoreCase) ? state.LastResult : "";
        var history = (state.History ?? [])
            .Where(h => h is not null && !string.IsNullOrWhiteSpace(h.Option))
            .Take(MaxHistory)
            .ToList();
        return new WheelState
        {
            Version = 1,
            Question = question,
            Options = options,
            LastResult = last,
            History = history
        };
    }

    /// <summary>
    /// Segment index currently under the fixed top pointer. Segment 0 begins at 12 o'clock
    /// and options run clockwise; a positive rotation turns the wheel clockwise.
    /// </summary>
    public static int WinnerIndex(double rotationDegrees, int optionCount)
    {
        if (optionCount <= 0) throw new ArgumentOutOfRangeException(nameof(optionCount));
        var segment = 360.0 / optionCount;
        var normalized = ((rotationDegrees % 360.0) + 360.0) % 360.0;
        var pointerAngle = (360.0 - normalized) % 360.0;
        return Math.Clamp((int)Math.Floor(pointerAngle / segment), 0, optionCount - 1);
    }

    /// <summary>
    /// Absolute rotation that brings the winner's center under the pointer after spinning
    /// forward at least <paramref name="fullTurns"/> turns. <paramref name="jitterFraction"/>
    /// (clamped to ±0.34 of one segment) keeps the pointer from always landing dead-center.
    /// </summary>
    public static double TargetRotation(double currentRotation, int winnerIndex, int optionCount,
        int fullTurns, double jitterFraction)
    {
        if (optionCount <= 0) throw new ArgumentOutOfRangeException(nameof(optionCount));
        var winner = Math.Clamp(winnerIndex, 0, optionCount - 1);
        var turns = Math.Max(1, fullTurns);
        var segment = 360.0 / optionCount;
        var jitter = Math.Clamp(jitterFraction, -0.34, 0.34);
        var align = (360.0 - (winner + 0.5) * segment + jitter * segment + 720.0) % 360.0;
        var baseRotation = Math.Floor(currentRotation / 360.0) * 360.0;
        var candidate = baseRotation + turns * 360.0 + align;
        while (candidate - currentRotation < turns * 360.0 - 1e-6) candidate += 360.0;
        return candidate;
    }

    public static WheelState RecordResult(WheelState state, string option, DateTimeOffset nowUtc)
    {
        var history = new List<WheelSpinRecord> { new() { Option = option, AtUtc = nowUtc } };
        history.AddRange(state.History.Take(MaxHistory - 1));
        return state with { LastResult = option, History = history };
    }

    private static string Truncate(string text, int maxElements)
    {
        if (text.Length <= maxElements) return text;
        var builder = new StringBuilder();
        var count = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (count >= maxElements) break;
            builder.Append(rune.ToString());
            count++;
        }
        return builder.ToString();
    }
}