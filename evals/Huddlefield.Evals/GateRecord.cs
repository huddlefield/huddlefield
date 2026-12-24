namespace Huddlefield.Evals;

/// <summary>What <c>evals/gate/last.json</c> holds after an eval gate run (<see cref="Gate.WriteRecord"/>).</summary>
/// <param name="LensLiveTests">"passed" when scripts/eval-gate.ps1 ran the live lens tests first and they passed, else "not run".</param>
internal sealed record GateRecord(
    string Date,
    string Commit,
    string InputsSha256,
    string Model,
    int Reps,
    string LensLiveTests,
    bool Passed,
    IReadOnlyList<MetricVerdict> Metrics,
    double? EstimatedCostUsd);
