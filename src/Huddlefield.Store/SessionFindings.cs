namespace Huddlefield.Store;

/// <summary>One stored session's findings and patterns from completed lens runs, by its opaque id and date only.</summary>
public sealed record SessionFindings(
    Guid Id, DateOnly HeldOn, IReadOnlyList<CatalogFinding> Findings, IReadOnlyList<CatalogPattern> Patterns);
