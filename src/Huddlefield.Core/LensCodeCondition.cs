namespace Huddlefield.Core;

/// <summary>A threshold on the share of a person's coded acts in a session that carry one code.</summary>
/// <param name="Lens">The lens id.</param>
/// <param name="Code">One of the lens's codes.</param>
/// <param name="Op">At least or at most.</param>
/// <param name="Share">The threshold (0–1), inclusive.</param>
/// <param name="MinActs">Fewest coded acts in a session for the share to count; a session with fewer can't be
/// evaluated.</param>
public sealed record LensCodeCondition(string Lens, string Code, ConditionOp Op, double Share, int MinActs);
