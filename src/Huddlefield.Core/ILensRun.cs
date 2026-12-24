namespace Huddlefield.Core;

/// <summary>A stored lens run's identity for comparing runs across sessions (<see cref="ComparableRuns"/>).</summary>
internal interface ILensRun
{
    string LensId { get; }

    int LensVersion { get; }

    string? Model { get; }

    /// <summary>The model the run asked for; null when unknown (then <see cref="Model"/> stands in).</summary>
    string? RequestedModel { get; }
}
