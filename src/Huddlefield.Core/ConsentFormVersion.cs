using System.Globalization;

namespace Huddlefield.Core;

/// <summary>
/// What a consent form version told people. A use that a form didn't mention needs a record on a later form, so each
/// such use names the first form that covers it.
/// </summary>
public static class ConsentFormVersion
{
    /// <summary>The first form saying that stored numbers and codes reach the coach's Claude app (M7 Step 0, ADR 0013).</summary>
    public const int FirstCoveringClaudeApp = 2;

    /// <summary>The first form that describes <c>huddlefield ask</c> (ADR 0020).</summary>
    public const int FirstCoveringAsk = 4;

    /// <summary>The first form with the <see cref="ConsentScope.ShareTotals"/> tick box (ADR 0020).</summary>
    public const int FirstCoveringSharedTotals = 4;

    /// <summary>
    /// Whether <paramref name="version"/> ("v2", "v3"…) is form <paramref name="first"/> or later. Strictly the shape the
    /// CLI writes (no leading zero), so no version or a hand-edited "v02" covers nothing.
    /// </summary>
    public static bool Covers(string? version, int first) =>
        version is ['v', >= '1' and <= '9', ..]
        && int.TryParse(version.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && number >= first;
}
