namespace Huddlefield.Core;

/// <summary>Why a meeting isn't in the team averages (ADR 0020).</summary>
public enum LeftOutReason
{
    /// <summary>Fewer than <see cref="TeamTotals.MinimumPeople"/> people spoke.</summary>
    TooFewPeople,

    /// <summary>Someone counted in it is no longer stored, so the others' numbers would show theirs.</summary>
    SomeoneRemoved,

    /// <summary>Its length isn't stored: it was analysed before lengths were, or its transcript has no timing.</summary>
    NoLength,

    /// <summary>Someone in it hasn't agreed to share team averages.</summary>
    NoConsent,
}
