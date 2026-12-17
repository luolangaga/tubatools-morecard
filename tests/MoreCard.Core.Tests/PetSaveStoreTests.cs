using MoreCard.Core.Pets;
using System.Text.Json;

namespace MoreCard.Core.Tests;

public sealed class PetSaveStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Save_then_load_round_trips_the_pet()
    {
        using var dir = new TempDirectory();
        var store = new PetSaveStore(dir.Path);
        var registry = PetSpeciesRegistry.CreateDefault();
        var species = registry.GetRequired("mosaic-cat");
        var state = species.CreateInitialState("团子", T0) with { Satiety = 63.25, Experience = 17, CareCount = 4 };
        await store.SaveAsync(state);

        var loaded = await new PetSaveStore(dir.Path).LoadAsync(registry, T0.AddHours(2));
        Assert.Null(loaded.Warning);
        Assert.NotNull(loaded.State);
        Assert.Equal(state, loaded.State);
        var json = await File.ReadAllTextAsync(store.FilePath);
        Assert.Contains("\"name\"", json);
        Assert.Equal("团子", JsonDocument.Parse(json).RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Missing_save_starts_cleanly_without_warning()
    {
        using var dir = new TempDirectory();
        var loaded = await new PetSaveStore(dir.Path).LoadAsync(PetSpeciesRegistry.CreateDefault(), T0);
        Assert.Null(loaded.State);
        Assert.Null(loaded.Warning);
    }

    [Fact]
    public async Task Broken_save_is_quarantined_not_silently_overwritten()
    {
        using var dir = new TempDirectory();
        var store = new PetSaveStore(dir.Path);
        Directory.CreateDirectory(dir.Path);
        await File.WriteAllTextAsync(store.FilePath, "{ this is not json");

        var loaded = await store.LoadAsync(PetSpeciesRegistry.CreateDefault(), T0);
        Assert.Null(loaded.State);
        Assert.NotNull(loaded.Warning);
        Assert.False(File.Exists(store.FilePath));
        var backup = Assert.Single(Directory.GetFiles(dir.Path, "pet.corrupt-*.json"));
        Assert.Equal("{ this is not json", await File.ReadAllTextAsync(backup));

        var fresh = new MosaicCatSpecies().CreateInitialState(null, T0);
        await store.SaveAsync(fresh);
        Assert.True(File.Exists(store.FilePath));
        Assert.True(File.Exists(backup));
    }

    [Fact]
    public async Task Unknown_species_does_not_get_silently_loaded_as_cat()
    {
        using var dir = new TempDirectory();
        var store = new PetSaveStore(dir.Path);
        Directory.CreateDirectory(dir.Path);
        var state = new MosaicCatSpecies().CreateInitialState(null, T0) with { SpeciesId = "future-pet" };
        await File.WriteAllTextAsync(store.FilePath, JsonSerializer.Serialize(state,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)));

        var loaded = await store.LoadAsync(PetSpeciesRegistry.CreateDefault(), T0);
        Assert.Null(loaded.State);
        Assert.Contains("future-pet", loaded.Warning);
        Assert.Single(Directory.GetFiles(dir.Path, "pet.corrupt-*.json"));
    }

    [Fact]
    public async Task Out_of_range_numbers_are_clamped_on_load()
    {
        using var dir = new TempDirectory();
        var store = new PetSaveStore(dir.Path);
        Directory.CreateDirectory(dir.Path);
        await File.WriteAllTextAsync(store.FilePath, """
            {
              "version": 1,
              "speciesId": "mosaic-cat",
              "name": "马赛克",
              "health": 999,
              "satiety": -5,
              "mood": 1000,
              "experience": -20,
              "careCount": -3
            }
            """);
        var loaded = await store.LoadAsync(PetSpeciesRegistry.CreateDefault(), T0);
        Assert.NotNull(loaded.State);
        Assert.Equal(100, loaded.State!.Health);
        Assert.Equal(0, loaded.State.Satiety);
        Assert.Equal(100, loaded.State.Mood);
        Assert.Equal(0, loaded.State.Experience);
        Assert.Equal(0, loaded.State.CareCount);
        Assert.Equal(40, loaded.State.Coins);
        Assert.Equal(2, loaded.State.SnackCount);
    }

    [Fact]
    public async Task Coin_and_snack_inventory_round_trip_and_legacy_save_gets_defaults()
    {
        using var dir = new TempDirectory();
        var store = new PetSaveStore(dir.Path);
        var state = new MosaicCatSpecies().CreateInitialState(null, T0) with { Coins = 73, SnackCount = 5 };
        await store.SaveAsync(state);
        var loaded = await store.LoadAsync(PetSpeciesRegistry.CreateDefault(), T0);
        Assert.Equal(73, loaded.State!.Coins);
        Assert.Equal(5, loaded.State.SnackCount);

        Directory.CreateDirectory(dir.Path);
        await File.WriteAllTextAsync(store.FilePath, """
            {
              "version": 1, "speciesId": "mosaic-cat", "name": "马赛克",
              "health": 86, "satiety": 82, "mood": 76, "experience": 6, "careCount": 1
            }
            """);
        var legacy = await store.LoadAsync(PetSpeciesRegistry.CreateDefault(), T0);
        Assert.NotNull(legacy.State);
        Assert.Equal(40, legacy.State!.Coins);
        Assert.Equal(2, legacy.State.SnackCount);
    }
}
