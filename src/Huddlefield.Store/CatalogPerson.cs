namespace Huddlefield.Store;

/// <summary>Someone a stored finding or pattern names: their person id (for consent checks) and pseudonym number only.</summary>
public sealed record CatalogPerson(Guid PersonId, int PseudonymNumber);
