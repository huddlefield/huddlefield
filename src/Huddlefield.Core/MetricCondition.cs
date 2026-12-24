namespace Huddlefield.Core;

/// <summary>A threshold on one of a person's turn-taking numbers in a session.</summary>
/// <param name="Metric">Which number.</param>
/// <param name="Op">At least or at most.</param>
/// <param name="Value">The threshold, inclusive.</param>
public sealed record MetricCondition(TriggerMetric Metric, ConditionOp Op, double Value);
