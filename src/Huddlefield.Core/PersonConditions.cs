namespace Huddlefield.Core;

/// <summary>A person trigger's conditions, all of which must hold; at least one is given.</summary>
/// <param name="Metrics">Conditions on the person's turn-taking numbers.</param>
/// <param name="LensCodes">Conditions on the share of the person's coded acts.</param>
public sealed record PersonConditions(IReadOnlyList<MetricCondition> Metrics, IReadOnlyList<LensCodeCondition> LensCodes);
