namespace MoreCard.Core.Pets;

/// <summary>Time-aware caretaker for one pet. All mutations go through Advance or Perform.</summary>
public sealed class PetEngine
{
    public IPetSpecies Species { get; }
    public PetState State { get; private set; }

    public PetEngine(IPetSpecies species, PetState state)
    {
        Species = species ?? throw new ArgumentNullException(nameof(species));
        ArgumentNullException.ThrowIfNull(state);
        if (!string.Equals(state.SpeciesId, species.Id, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The saved pet belongs to a different species.", nameof(state));
        State = state;
    }

    public static PetEngine Start(IPetSpecies species, DateTimeOffset now, string? name = null) =>
        new(species, species.CreateInitialState(name, now));

    public int ExperiencePerLevel => Math.Max(1, Species.Rules.ExperiencePerLevel);
    public int Level => 1 + Math.Max(0, State.Experience) / ExperiencePerLevel;
    public int ExperienceInLevel => Math.Max(0, State.Experience) % ExperiencePerLevel;
    public int ExperienceToNextLevel => ExperiencePerLevel - ExperienceInLevel;

    /// <summary>
    /// Advances the pet to <paramref name="now"/>. A long absence is capped by species rules;
    /// a clock moved backwards never rewards or penalises the pet.
    /// </summary>
    public bool Advance(DateTimeOffset now)
    {
        var elapsed = now - State.LastUpdatedUtc;
        if (elapsed <= TimeSpan.Zero) return false;

        var cap = Species.Rules.OfflineCap;
        var effective = cap > TimeSpan.Zero && elapsed > cap ? cap : elapsed;
        var next = Species.Advance(State, effective) with { LastUpdatedUtc = now };
        State = next;
        return true;
    }

    public PetActionOutcome Perform(string actionId, DateTimeOffset now)
    {
        Advance(now);
        var outcome = Species.ApplyAction(State, actionId, now);
        if (outcome.Applied) State = outcome.State;
        return outcome;
    }

    /// <summary>Buys one dried-fish snack with coins. Refuses without mutating state when coins are short.</summary>
    public PetActionOutcome BuySnack(DateTimeOffset now)
    {
        Advance(now);
        var price = Math.Max(1, Species.Rules.SnackPrice);
        if (State.Coins < price)
            return new PetActionOutcome(false, "buy-snack",
                $"金币不够，还差 {price - State.Coins} 枚。让小猫做一次才艺表演吧。",
                new PetStatDelta(), 0, false, Level, State);
        if (State.SnackCount >= 99)
            return new PetActionOutcome(false, "buy-snack",
                "小鱼干已经堆成小山啦，先吃完再补货吧。",
                new PetStatDelta(), 0, false, Level, State);
        State = State with
        {
            Coins = State.Coins - price,
            SnackCount = State.SnackCount + 1
        };
        return new PetActionOutcome(true, "buy-snack",
            $"买了一包小鱼干（花掉 {price} 金币，库存 {State.SnackCount} 条）。",
            new PetStatDelta(), 0, false, Level, State);
    }
}
