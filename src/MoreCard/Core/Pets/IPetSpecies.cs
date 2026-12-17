namespace MoreCard.Core.Pets;

/// <summary>
/// Extension point for electronic pets.
/// Register a new implementation in <see cref="PetSpeciesRegistry"/>; the pet view builds its
/// action buttons from <see cref="Actions"/> and does not depend on any cat-specific detail.
/// </summary>
public interface IPetSpecies
{
    /// <summary>Stable, lowercase id stored in save files. Never change it for an existing species.</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>Short introduction shown under the pet card.</summary>
    string Tagline { get; }

    string DefaultPetName { get; }

    PetRules Rules { get; }

    /// <summary>Actions returned here drive the care buttons in order.</summary>
    IReadOnlyList<PetActionDefinition> Actions { get; }

    PetState CreateInitialState(string? name, DateTimeOffset now);

    /// <summary>Applies only elapsed care time; callers clamp long absences before calling this.</summary>
    PetState Advance(PetState state, TimeSpan elapsed);

    PetActionOutcome ApplyAction(PetState state, string actionId, DateTimeOffset now);

    PetCondition GetCondition(PetState state);

    /// <summary>In-character status sentence shown in the speech bubble.</summary>
    string GetStatusMessage(PetState state);

    string GetLevelTitle(int level);
}
