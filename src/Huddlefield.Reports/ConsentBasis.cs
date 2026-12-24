using Huddlefield.Core;

namespace Huddlefield.Reports;

/// <summary>
/// One line of the report's consent footer: whose consent the analysis relied on, and what it was.
/// </summary>
/// <param name="Person">The person's name, as the coach entered it.</param>
/// <param name="Record">Their newest consent record when the run started.</param>
public sealed record ConsentBasis(string Person, ConsentRecord Record);
