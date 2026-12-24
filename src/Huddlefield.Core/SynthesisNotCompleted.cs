namespace Huddlefield.Core;

/// <summary>
/// A lens that was asked for but gave no result, in a synthesis input (ADR 0010). Only its id and status go to the
/// model, never the reason text, so the summary can't read anything into why.
/// </summary>
/// <param name="Lens">The lens id.</param>
/// <param name="Status">"skipped", "failed" or "inconclusive".</param>
public sealed record SynthesisNotCompleted(string Lens, string Status);
