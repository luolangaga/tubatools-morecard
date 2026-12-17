using MoreCard.Core.Pets;

namespace MoreCard.Core.Tests;

public sealed class PetSpeciesRegistryTests
{
    private sealed class SampleOwlSpecies : PetSpeciesBase
    {
        private static readonly IReadOnlyList<PetActionDefinition> OwlActions =
        [
            new("feed", "喂浆果", "饱食 +20", "🫐", new PetStatDelta(Satiety: 20), 6),
            new("hoot", "一起咕咕", "心情 +10", "🎵", new PetStatDelta(Mood: 10), 5)
        ];

        public override string Id => "sample-owl";
        public override string DisplayName => "测试猫头鹰";
        public override string Tagline => "用来证明接口可以注册猫以外的物种。";
        public override IReadOnlyList<PetActionDefinition> Actions => OwlActions;
        protected override string SuccessMessage(PetActionDefinition action, PetState state) => "咕咕。";
        public override string GetStatusMessage(PetState state) => "我在看你。";
    }

    [Fact]
    public void Default_registry_contains_mosaic_cat_and_lookup_is_case_insensitive()
    {
        var registry = PetSpeciesRegistry.CreateDefault();
        Assert.Single(registry.All);
        Assert.True(registry.TryGet("MOSAIC-CAT", out var species));
        Assert.IsType<MosaicCatSpecies>(species);
        Assert.False(registry.TryGet("missing", out _));
    }

    [Fact]
    public void Duplicate_registration_is_rejected()
    {
        var registry = PetSpeciesRegistry.CreateDefault();
        Assert.Throws<InvalidOperationException>(() => registry.Register(new MosaicCatSpecies()));
    }

    [Fact]
    public void A_different_species_can_register_and_use_its_own_actions_without_ui_changes()
    {
        var registry = PetSpeciesRegistry.CreateDefault();
        registry.Register(new SampleOwlSpecies());
        Assert.Equal(2, registry.All.Count);
        var owl = registry.GetRequired("sample-owl");
        var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var engine = PetEngine.Start(owl, now);
        var outcome = engine.Perform("hoot", now);
        Assert.True(outcome.Applied);
        Assert.Equal(86, outcome.State.Mood, 6);
        Assert.Equal(5, outcome.State.Experience);
        Assert.Equal("一起咕咕", owl.Actions.Single(a => a.Id == "hoot").Label);
    }
}
