namespace Huddlefield.Store;

/// <summary>
/// What <see cref="ResultStore.SaveAsync"/> did.
/// </summary>
/// <param name="SessionId">The stored session.</param>
/// <param name="Replaced">True when the transcript was stored before and its results were replaced.</param>
/// <param name="HeldOn">The meeting date the session is stored under.</param>
/// <param name="KeptLensRuns">Lenses that failed or were inconclusive this time whose earlier completed run stays; empty
/// when none had one.</param>
public sealed record SaveOutcome(Guid SessionId, bool Replaced, DateOnly HeldOn, IReadOnlySet<string> KeptLensRuns);
