using MoreCard.Core.Pets;

namespace MoreCard.Core.Tests;

public sealed class PetEngineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    private static PetState State(double health = 80, double satiety = 70, double mood = 70, int experience = 0, int care = 0) =>
        new()
        {
            SpeciesId = "mosaic-cat",
            Name = "马赛克",
            Health = health, Satiety = satiety, Mood = mood,
            Experience = experience, CareCount = care,
            CreatedUtc = T0, LastUpdatedUtc = T0
        };

    [Fact]
    public void Initial_state_starts_below_full_and_at_level_one()
    {
        var engine = PetEngine.Start(new MosaicCatSpecies(), T0);
        Assert.Equal("mosaic-cat", engine.State.SpeciesId);
        Assert.Equal("马赛克", engine.State.Name);
        Assert.Equal(86, engine.State.Health);
        Assert.Equal(82, engine.State.Satiety);
        Assert.Equal(76, engine.State.Mood);
        Assert.Equal(1, engine.Level);
        Assert.Equal(0, engine.ExperienceInLevel);
        Assert.Equal(40, engine.State.Coins);
        Assert.Equal(2, engine.State.SnackCount);
    }

    [Fact]
    public void One_hour_applies_species_decay_and_health_recovery_exactly_once()
    {
        var engine = new PetEngine(new MosaicCatSpecies(), State(health: 86, satiety: 82, mood: 76));
        Assert.True(engine.Advance(T0.AddHours(1)));
        Assert.Equal(87.5, engine.State.Health, 6);
        Assert.Equal(77, engine.State.Satiety, 6);
        Assert.Equal(73, engine.State.Mood, 6);
        Assert.Equal(T0.AddHours(1), engine.State.LastUpdatedUtc);
        Assert.False(engine.Advance(T0.AddHours(1)));
    }

    [Fact]
    public void A_clock_moved_backwards_does_not_reward_or_penalise()
    {
        var original = State(health: 70, satiety: 60, mood: 50);
        var engine = new PetEngine(new MosaicCatSpecies(), original);
        Assert.False(engine.Advance(T0.AddHours(-3)));
        Assert.Same(original, engine.State);
    }

    [Fact]
    public void Long_absence_is_capped_at_twelve_hours()
    {
        var twelve = new PetEngine(new MosaicCatSpecies(), State(health: 86, satiety: 82, mood: 76));
        var twoDays = new PetEngine(new MosaicCatSpecies(), State(health: 86, satiety: 82, mood: 76));
        twelve.Advance(T0.AddHours(12));
        twoDays.Advance(T0.AddHours(48));
        Assert.Equal(twelve.State.Satiety, twoDays.State.Satiety, 6);
        Assert.Equal(twelve.State.Mood, twoDays.State.Mood, 6);
        Assert.Equal(twelve.State.Health, twoDays.State.Health, 6);
        Assert.Equal(22, twoDays.State.Satiety, 6);
        Assert.Equal(40, twoDays.State.Mood, 6);
        Assert.Equal(T0.AddHours(48), twoDays.State.LastUpdatedUtc);
    }

    [Fact]
    public void Sustained_hunger_reduces_health_after_threshold_is_crossed()
    {
        var engine = new PetEngine(new MosaicCatSpecies(), State(health: 80, satiety: 30, mood: 70));
        engine.Advance(T0.AddHours(6));
        Assert.Equal(0, engine.State.Satiety, 6);
        Assert.Equal(52, engine.State.Mood, 6);
        Assert.Equal(64, engine.State.Health, 6);
    }

    [Fact]
    public void Feeding_clamps_stats_and_grants_experience()
    {
        var engine = new PetEngine(new MosaicCatSpecies(), State(health: 50, satiety: 90, mood: 70));
        var outcome = engine.Perform("feed", T0);
        Assert.True(outcome.Applied);
        Assert.Equal(52, outcome.State.Health, 6);
        Assert.Equal(100, outcome.State.Satiety, 6);
        Assert.Equal(75, outcome.State.Mood, 6);
        Assert.Equal(6, outcome.ExperienceGained);
        Assert.Equal(6, outcome.State.Experience);
        Assert.Equal(1, outcome.State.CareCount);
        Assert.Equal(new PetStatDelta(2, 10, 5), outcome.AppliedDelta);
        Assert.False(outcome.LeveledUp);
        Assert.Contains("小鱼干", outcome.Message);
    }

    [Fact]
    public void Feeding_at_full_satiety_is_refused_without_experience_or_mutation()
    {
        var state = State(health: 80, satiety: 100, mood: 70);
        var engine = new PetEngine(new MosaicCatSpecies(), state);
        var outcome = engine.Perform("feed", T0);
        Assert.False(outcome.Applied);
        Assert.Equal(0, outcome.ExperienceGained);
        Assert.True(outcome.AppliedDelta.IsZero);
        Assert.Same(state, engine.State);
        Assert.Contains("饱", outcome.Message);
    }

    [Fact]
    public void Playing_costs_satiety_and_a_little_health_but_raises_mood()
    {
        var engine = new PetEngine(new MosaicCatSpecies(), State(health: 60, satiety: 50, mood: 50));
        var outcome = engine.Perform("play", T0);
        Assert.True(outcome.Applied);
        Assert.Equal(59, outcome.State.Health, 6);
        Assert.Equal(40, outcome.State.Satiety, 6);
        Assert.Equal(72, outcome.State.Mood, 6);
        Assert.Equal(9, outcome.ExperienceGained);
        Assert.Contains("毛线球", outcome.Message);
    }

    [Theory]
    [InlineData(60, 10, 60)]
    [InlineData(10, 60, 60)]
    [InlineData(60, 60, 100)]
    public void Playing_is_refused_when_hungry_weak_or_already_ecstatic(double health, double satiety, double mood)
    {
        var state = State(health, satiety, mood);
        var engine = new PetEngine(new MosaicCatSpecies(), state);
        var outcome = engine.Perform("play", T0);
        Assert.False(outcome.Applied);
        Assert.Equal(0, outcome.ExperienceGained);
        Assert.Same(state, engine.State);
    }

    [Fact]
    public void Petting_and_napping_have_their_own_effects_and_gates()
    {
        var pet = new PetEngine(new MosaicCatSpecies(), State(health: 70, satiety: 70, mood: 50));
        var petOutcome = pet.Perform("pet", T0);
        Assert.True(petOutcome.Applied);
        Assert.Equal(71, petOutcome.State.Health, 6);
        Assert.Equal(57, petOutcome.State.Mood, 6);
        Assert.Equal(4, petOutcome.ExperienceGained);

        var nap = new PetEngine(new MosaicCatSpecies(), State(health: 40, satiety: 60, mood: 40));
        var napOutcome = nap.Perform("nap", T0);
        Assert.True(napOutcome.Applied);
        Assert.Equal(56, napOutcome.State.Health, 6);
        Assert.Equal(54, napOutcome.State.Satiety, 6);
        Assert.Equal(44, napOutcome.State.Mood, 6);
        Assert.Equal(7, napOutcome.ExperienceGained);

        var hungryNap = new PetEngine(new MosaicCatSpecies(), State(health: 40, satiety: 10, mood: 40));
        Assert.False(hungryNap.Perform("nap", T0).Applied);
        var fullOfEnergy = new PetEngine(new MosaicCatSpecies(), State(health: 100, satiety: 80, mood: 96));
        Assert.False(fullOfEnergy.Perform("nap", T0).Applied);
        var happyFull = new PetEngine(new MosaicCatSpecies(), State(health: 70, satiety: 70, mood: 100));
        Assert.False(happyFull.Perform("pet", T0).Applied);
    }

    [Fact]
    public void Fifty_experience_levels_up_and_changes_title()
    {
        var engine = new PetEngine(new MosaicCatSpecies(), State(health: 60, satiety: 60, mood: 60, experience: 44));
        var outcome = engine.Perform("feed", T0);
        Assert.True(outcome.Applied);
        Assert.True(outcome.LeveledUp);
        Assert.Equal(2, outcome.NewLevel);
        Assert.Equal(2, engine.Level);
        Assert.Equal(0, engine.ExperienceInLevel);
        Assert.Equal(50, engine.ExperienceToNextLevel);
        Assert.Equal("小跟班", engine.Species.GetLevelTitle(engine.Level));
    }

    [Fact]
    public void Unknown_action_is_refused_and_wrong_species_state_is_rejected()
    {
        var engine = new PetEngine(new MosaicCatSpecies(), State());
        var outcome = engine.Perform("unknown-action", T0);
        Assert.False(outcome.Applied);
        Assert.Equal("马赛克", engine.State.Name);

        var wrong = State() with { SpeciesId = "another-pet" };
        Assert.Throws<ArgumentException>(() => new PetEngine(new MosaicCatSpecies(), wrong));
    }

    [Fact]
    public void Feeding_consumes_a_snack_and_running_out_refuses_without_gaining_experience()
    {
        var engine = new PetEngine(new MosaicCatSpecies(), State(health: 60, satiety: 50, mood: 60));
        var fed = engine.Perform("feed", T0);
        Assert.True(fed.Applied);
        Assert.Equal(1, fed.State.SnackCount);
        Assert.Equal(6, fed.ExperienceGained);

        var empty = engine.State with { SnackCount = 0 };
        engine = new PetEngine(new MosaicCatSpecies(), empty);
        var refused = engine.Perform("feed", T0);
        Assert.False(refused.Applied);
        Assert.Equal(0, refused.ExperienceGained);
        Assert.Equal(0, engine.State.SnackCount);
        Assert.Contains("金币", refused.Message);
    }

    [Fact]
    public void Talent_show_earns_eight_coins_and_buying_a_snack_spends_five()
    {
        var engine = new PetEngine(new MosaicCatSpecies(), State(health: 70, satiety: 70, mood: 70));
        var show = engine.Perform("work", T0);
        Assert.True(show.Applied);
        Assert.Equal(48, show.State.Coins);
        Assert.Equal(68, show.State.Health, 6);
        Assert.Equal(64, show.State.Satiety, 6);
        Assert.Equal(68, show.State.Mood, 6);
        Assert.Equal(5, show.ExperienceGained);

        var bought = engine.BuySnack(T0);
        Assert.True(bought.Applied);
        Assert.Equal(43, bought.State.Coins);
        Assert.Equal(3, bought.State.SnackCount);
        Assert.Equal("buy-snack", bought.ActionId);
        Assert.True(bought.State.LastUpdatedUtc >= T0);
    }

    [Fact]
    public void Talent_show_is_refused_when_hungry_tired_or_sad_and_purchase_requires_coins()
    {
        var hungry = new PetEngine(new MosaicCatSpecies(), State(health: 70, satiety: 19, mood: 70));
        Assert.False(hungry.Perform("work", T0).Applied);
        var tired = new PetEngine(new MosaicCatSpecies(), State(health: 19, satiety: 60, mood: 60));
        Assert.False(tired.Perform("work", T0).Applied);
        var sad = new PetEngine(new MosaicCatSpecies(), State(health: 70, satiety: 60, mood: 19));
        Assert.False(sad.Perform("work", T0).Applied);

        var broke = new PetEngine(new MosaicCatSpecies(), State() with { Coins = 4 });
        var outcome = broke.BuySnack(T0);
        Assert.False(outcome.Applied);
        Assert.Equal(4, broke.State.Coins);
        Assert.Equal(2, broke.State.SnackCount);
        Assert.Contains("还差 1", outcome.Message);
    }
}
