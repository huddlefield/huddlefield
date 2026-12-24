namespace Huddlefield.Evals;

/// <summary>One metric in an eval gate run: the baseline mean, the floor it may not fall below, the run's mean (null when
/// the run didn't produce the metric) and whether it held.</summary>
internal sealed record MetricVerdict(string Id, double Baseline, double Floor, double? Run, bool Ok);
