using Huddlefield.Core;

namespace Huddlefield.Reports;

/// <summary>
/// One person's lines in the report's "Across sessions" section.
/// </summary>
/// <param name="Person">The person's name.</param>
/// <param name="Sessions">How many stored sessions they were in, this one included.</param>
/// <param name="Lines">Their pattern and emerging lines from <see cref="TrendRules"/>.</param>
public sealed record PersonTrend(string Person, int Sessions, IReadOnlyList<TrendLine> Lines);
