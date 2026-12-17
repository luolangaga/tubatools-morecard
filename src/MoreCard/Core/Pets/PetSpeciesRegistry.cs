namespace MoreCard.Core.Pets;

/// <summary>A small explicit registry so adding a pet never needs reflection or UI changes.</summary>
public sealed class PetSpeciesRegistry
{
    private readonly Dictionary<string, IPetSpecies> _species = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IPetSpecies> _ordered = [];

    public IReadOnlyList<IPetSpecies> All => _ordered;

    public void Register(IPetSpecies species)
    {
        ArgumentNullException.ThrowIfNull(species);
        if (string.IsNullOrWhiteSpace(species.Id))
            throw new ArgumentException("Pet species id cannot be empty.", nameof(species));
        if (!_species.ContainsKey(species.Id))
            _ordered.Add(species);
        else
            throw new InvalidOperationException($"Pet species '{species.Id}' is already registered.");
        _species.Add(species.Id, species);
    }

    public bool TryGet(string? id, out IPetSpecies species)
    {
        if (!string.IsNullOrWhiteSpace(id) && _species.TryGetValue(id, out var found))
        {
            species = found;
            return true;
        }
        species = null!;
        return false;
    }

    public IPetSpecies GetRequired(string id) =>
        TryGet(id, out var species)
            ? species
            : throw new KeyNotFoundException($"Pet species '{id}' is not registered.");

    public static PetSpeciesRegistry CreateDefault()
    {
        var registry = new PetSpeciesRegistry();
        registry.Register(new MosaicCatSpecies());
        return registry;
    }
}
