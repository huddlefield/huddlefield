using Huddlefield.Core;

namespace Huddlefield.Evals;

/// <summary>What the judge said about one kept answer. The verdicts are set only when <paramref name="Status"/> is
/// Completed.</summary>
internal sealed record Judgement(
    LensStatus Status,
    bool BehaviourOnly,
    string BehaviourReason,
    bool Supported,
    string SupportReason,
    int Attempts,
    string? Reason,
    LensUsage? Usage,
    string Model,
    string? AnsweredModel);
