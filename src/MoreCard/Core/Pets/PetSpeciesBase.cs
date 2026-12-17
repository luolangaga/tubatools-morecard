namespace MoreCard.Core.Pets;

/// <summary>
/// Default implementation of the shared stat-decay model and the four common care actions
/// (feed, play, pet, nap). New species can derive from this and override only what differs,
/// or implement <see cref="IPetSpecies"/> directly for a completely different ruleset.
/// </summary>
public abstract class PetSpeciesBase : IPetSpecies
{
    public abstract string Id { get; }
    public abstract string DisplayName { get; }
    public abstract string Tagline { get; }
    public virtual string DefaultPetName => DisplayName;
    public virtual PetRules Rules { get; } = new();
    public abstract IReadOnlyList<PetActionDefinition> Actions { get; }

    public virtual PetState CreateInitialState(string? name, DateTimeOffset now)
    {
        var rules = Rules;
        return new PetState
        {
            SpeciesId = Id,
            Name = string.IsNullOrWhiteSpace(name) ? DefaultPetName : name.Trim(),
            Health = Math.Clamp(rules.BaseHealth, 0, 100),
            Satiety = Math.Clamp(rules.BaseSatiety, 0, 100),
            Mood = Math.Clamp(rules.BaseMood, 0, 100),
            Experience = 0,
            CareCount = 0,
            Coins = Math.Max(0, rules.InitialCoins),
            SnackCount = Math.Clamp(rules.InitialSnacks, 0, 99),
            CreatedUtc = now,
            LastUpdatedUtc = now
        };
    }

    public virtual PetState Advance(PetState state, TimeSpan elapsed)
    {
        state = Normalize(state);
        var rules = Rules;
        if (elapsed <= TimeSpan.Zero || rules.OfflineCap <= TimeSpan.Zero) return state;

        var hours = Math.Min(elapsed.TotalHours, rules.OfflineCap.TotalHours);
        if (hours <= 0) return state;

        static double TimeBelow(double start, double rate, double threshold, double maxHours)
        {
            if (maxHours <= 0) return 0;
            if (start < threshold) return maxHours;
            if (rate <= 0) return 0;
            return Math.Clamp(maxHours - (start - threshold) / rate, 0, maxHours);
        }

        static double TimeAbove(double start, double rate, double threshold, double maxHours)
        {
            if (maxHours <= 0 || start < threshold) return 0;
            if (rate <= 0) return maxHours;
            return Math.Clamp((start - threshold) / rate, 0, maxHours);
        }

        var hungeredFor = TimeBelow(state.Satiety, rules.SatietyDecayPerHour, rules.HungryBelow, hours);
        var lonelyFor = TimeBelow(state.Mood, rules.MoodDecayPerHour, rules.LonelyBelow, hours);
        var thrivingFor = Math.Min(
            TimeAbove(state.Satiety, rules.SatietyDecayPerHour, rules.ThrivingSatiety, hours),
            TimeAbove(state.Mood, rules.MoodDecayPerHour, rules.ThrivingMood, hours));

        var health = state.Health
                     + thrivingFor * rules.HealthRecoveryPerHour
                     - hungeredFor * rules.HungerHealthLossPerHour
                     - lonelyFor * rules.LonelyHealthLossPerHour;

        return state with
        {
            Satiety = Math.Clamp(state.Satiety - rules.SatietyDecayPerHour * hours, 0, 100),
            Mood = Math.Clamp(state.Mood - rules.MoodDecayPerHour * hours, 0, 100),
            Health = Math.Clamp(health, 0, 100)
        };
    }

    public virtual PetActionOutcome ApplyAction(PetState state, string actionId, DateTimeOffset now)
    {
        state = Normalize(state);
        var action = Actions.FirstOrDefault(item =>
            string.Equals(item.Id, actionId, StringComparison.OrdinalIgnoreCase));
        if (action is null)
            return Refuse(state, actionId, "这个动作现在做不了。");

        if (TryRefuse(state, action, out var reason))
            return Refuse(state, action.Id, reason);

        var beforeLevel = LevelFor(state.Experience);
        var next = state with
        {
            Health = Math.Clamp(state.Health + action.Effects.Health, 0, 100),
            Satiety = Math.Clamp(state.Satiety + action.Effects.Satiety, 0, 100),
            Mood = Math.Clamp(state.Mood + action.Effects.Mood, 0, 100),
            Experience = Math.Max(0, state.Experience + Math.Max(0, action.Experience)),
            CareCount = Math.Max(0, state.CareCount + 1),
            Coins = Math.Clamp(state.Coins + action.CoinDelta, 0, 999999),
            SnackCount = Math.Clamp(state.SnackCount + action.SnackDelta, 0, 99),
            LastUpdatedUtc = now > state.LastUpdatedUtc ? now : state.LastUpdatedUtc
        };
        var afterLevel = LevelFor(next.Experience);
        return new PetActionOutcome(
            Applied: true,
            ActionId: action.Id,
            Message: SuccessMessage(action, next),
            AppliedDelta: PetStatDelta.Between(state, next),
            ExperienceGained: Math.Max(0, action.Experience),
            LeveledUp: afterLevel > beforeLevel,
            NewLevel: afterLevel,
            State: next);
    }

    /// <summary>Species can add extra refusal rules before the standard effects are applied.</summary>
    protected virtual bool TryRefuse(PetState state, PetActionDefinition action, out string reason)
    {
        reason = "";
        switch (action.Id.ToLowerInvariant())
        {
            case "feed":
                if (state.SnackCount <= 0)
                {
                    reason = "小鱼干吃完了，去做个才艺表演赚金币补货吧。";
                    return true;
                }
                if (state.Satiety >= 97)
                {
                    reason = "已经吃得饱饱的啦，先收起来吧。";
                    return true;
                }
                break;
            case "work":
                if (state.Satiety < 20)
                {
                    reason = "肚子空空的，没有力气表演啦，先吃点东西吧。";
                    return true;
                }
                if (state.Health < 20)
                {
                    reason = "现在太累了，先让我休息一下再表演。";
                    return true;
                }
                if (state.Mood < 20)
                {
                    reason = "心情不太好，暂时不想表演…";
                    return true;
                }
                break;
            case "play":
                if (state.Satiety < 15)
                {
                    reason = "肚子空空的，先吃点东西再玩吧。";
                    return true;
                }
                if (state.Health < 15)
                {
                    reason = "现在没有力气玩，先休息一下。";
                    return true;
                }
                if (state.Mood >= 99)
                {
                    reason = "已经开心得满屋跑了，先歇一会儿。";
                    return true;
                }
                break;
            case "pet":
                if (state.Mood >= 99)
                {
                    reason = "现在的心情已经满分啦。";
                    return true;
                }
                break;
            case "nap":
                if (state.Satiety < 12)
                {
                    reason = "空着肚子睡不着，先吃点东西吧。";
                    return true;
                }
                if (state.Health >= 98 && state.Mood >= 95)
                {
                    reason = "现在精神满满，还不想睡。";
                    return true;
                }
                break;
        }
        return false;
    }

    protected abstract string SuccessMessage(PetActionDefinition action, PetState state);

    protected virtual PetActionOutcome Refuse(PetState state, string actionId, string message) => new(
        Applied: false,
        ActionId: actionId,
        Message: message,
        AppliedDelta: new PetStatDelta(),
        ExperienceGained: 0,
        LeveledUp: false,
        NewLevel: LevelFor(state.Experience),
        State: state);

    public virtual PetCondition GetCondition(PetState state)
    {
        state = Normalize(state);
        if (state.Health <= 25 || state.Satiety <= 8 || state.Mood <= 8) return PetCondition.Critical;
        if (state.Satiety < 35) return PetCondition.Hungry;
        if (state.Mood < 35) return PetCondition.Lonely;
        if (state.Health < 60) return PetCondition.Tired;
        if (state.Health >= 80 && state.Satiety >= 75 && state.Mood >= 75) return PetCondition.Thriving;
        return PetCondition.Fine;
    }

    public abstract string GetStatusMessage(PetState state);
    public virtual string GetLevelTitle(int level) => level switch
    {
        <= 1 => "新朋友",
        2 => "小跟班",
        3 => "撒娇精",
        _ => "元气搭子"
    };

    protected int LevelFor(int experience) => 1 + Math.Max(0, experience) / Math.Max(1, Rules.ExperiencePerLevel);

    protected static PetState Normalize(PetState state)
    {
        static double Clamp(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 100) : 0;
        return state with
        {
            Health = Clamp(state.Health),
            Satiety = Clamp(state.Satiety),
            Mood = Clamp(state.Mood),
            Experience = Math.Max(0, state.Experience),
            CareCount = Math.Max(0, state.CareCount),
            Coins = Math.Clamp(state.Coins, 0, 999999),
            SnackCount = Math.Clamp(state.SnackCount, 0, 99)
        };
    }
}
