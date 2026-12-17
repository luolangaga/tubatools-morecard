namespace MoreCard.Core.Pets;

/// <summary>Common care rules. A species can replace any rate without changing the engine or UI.</summary>
public sealed record PetRules
{
    public double BaseHealth { get; init; } = 86;
    public double BaseSatiety { get; init; } = 82;
    public double BaseMood { get; init; } = 76;

    public double SatietyDecayPerHour { get; init; } = 5.0;
    public double MoodDecayPerHour { get; init; } = 3.0;

    public double HungryBelow { get; init; } = 20;
    public double LonelyBelow { get; init; } = 15;
    public double ThrivingSatiety { get; init; } = 45;
    public double ThrivingMood { get; init; } = 40;

    public double HealthRecoveryPerHour { get; init; } = 1.5;
    public double HungerHealthLossPerHour { get; init; } = 4.0;
    public double LonelyHealthLossPerHour { get; init; } = 1.5;

    public TimeSpan OfflineCap { get; init; } = TimeSpan.FromHours(12);
    public int ExperiencePerLevel { get; init; } = 50;
    public int InitialCoins { get; init; } = 40;
    public int InitialSnacks { get; init; } = 2;
    public int SnackPrice { get; init; } = 5;
}

public enum PetCondition
{
    Thriving,
    Fine,
    Hungry,
    Lonely,
    Tired,
    Critical
}

public static class PetConditionText
{
    public static string Label(this PetCondition condition) => condition switch
    {
        PetCondition.Thriving => "状态超好",
        PetCondition.Fine => "还不错",
        PetCondition.Hungry => "肚子饿了",
        PetCondition.Lonely => "想要陪伴",
        PetCondition.Tired => "有点累了",
        PetCondition.Critical => "需要照顾",
        _ => "还不错"
    };
}

/// <summary>A delta expressed in the three common stats. Values may be negative.</summary>
public sealed record PetStatDelta(int Health = 0, int Satiety = 0, int Mood = 0)
{
    public bool IsZero => Health == 0 && Satiety == 0 && Mood == 0;

    public static PetStatDelta Between(PetState before, PetState after) => new(
        (int)Math.Round(after.Health - before.Health, MidpointRounding.AwayFromZero),
        (int)Math.Round(after.Satiety - before.Satiety, MidpointRounding.AwayFromZero),
        (int)Math.Round(after.Mood - before.Mood, MidpointRounding.AwayFromZero));
}

/// <summary>A species-owned care action shown as a button by the shared UI.</summary>
public sealed record PetActionDefinition(
    string Id,
    string Label,
    string Hint,
    string Icon,
    PetStatDelta Effects,
    int Experience = 0)
{
    /// <summary>Coins granted by this action (negative values would cost coins).</summary>
    public int CoinDelta { get; init; }
    /// <summary>Change to the dried-fish snack inventory; feeding uses -1.</summary>
    public int SnackDelta { get; init; }
}

/// <summary>Everything that persists for one pet. Time is UTC; UI converts for display only.</summary>
public sealed record PetState
{
    public int Version { get; init; } = 1;
    public string SpeciesId { get; init; } = "";
    public string Name { get; init; } = "";
    public double Health { get; init; } = 100;
    public double Satiety { get; init; } = 100;
    public double Mood { get; init; } = 100;
    public int Experience { get; init; }
    public int CareCount { get; init; }
    public int Coins { get; init; } = 40;
    public int SnackCount { get; init; } = 2;
    public DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset LastUpdatedUtc { get; init; }
}

/// <summary>Result of one care attempt. Refusals keep the same state and never grant experience.</summary>
public sealed record PetActionOutcome(
    bool Applied,
    string ActionId,
    string Message,
    PetStatDelta AppliedDelta,
    int ExperienceGained,
    bool LeveledUp,
    int NewLevel,
    PetState State);
