using System.Text.RegularExpressions;

namespace Huddlefield.Core;

/// <summary>
/// Rule 4 in code: finds personality, trait-type and diagnosis words in a finding's rationale. Findings describe
/// what an utterance does, never what a person is. Whole words only, any case; behaviour words pass.
/// </summary>
public static partial class FindingWording
{
    /// <summary>The first disallowed word in <paramref name="text"/>, or null when there is none.</summary>
    public static string? FirstDisallowed(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var match = DisallowedPattern().Match(text);
        return match.Success ? match.Value : null;
    }

    // Personality labels, MBTI types, diagnoses and character judgements. Extend with care: behaviour verbs
    // ("challenges", "interrupts", "dominates the floor") describe acts and must stay allowed, and so do words with
    // an everyday behaviour sense ("a borderline interruption", "an insecure claim", "depressed the energy").
    [GeneratedRegex(
        @"(?<![\p{L}\p{N}-])(?:"
        + @"introvert(?:ed|s)?|extrovert(?:ed|s)?|extravert(?:ed|s)?|narcissis(?:t|tic|m)|psychopath(?:ic)?|sociopath(?:ic)?"
        + @"|personality|neurotic|passive-aggressive|toxic|lazy|arrogant|manipulative"
        + @"|[IE][NS][TF][JP]|type\s+[AB]\s+personality|enneagram"
        + @"|ADHD|autis(?:m|tic)|asperger'?s?|bipolar|depression|anxiety\s+disorder|OCD|PTSD|schizo\w*"
        + @")(?![\p{L}\p{N}-])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex DisallowedPattern();
}
