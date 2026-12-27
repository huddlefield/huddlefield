using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Huddlefield.Core;

namespace Huddlefield.Privacy;

/// <summary>
/// Names in a coach's typed question become pseudonyms before anything is sent, and pseudonyms in the answer become names
/// on the coach's screen (rule 2, ADR 0013 and 0019). Only the text <see cref="WithCodes"/> returns may reach a model.
/// </summary>
/// <remarks>
/// <para>This is not <see cref="Redactor"/>: a transcript spells names as its labels do, but a question is typed by hand, so
/// matching here ignores case and accents and knows titles, companies, nicknames and names in unspaced scripts. A misspelled
/// name, or someone outside the workspace, stays as typed, which is why the coach sees the coded question before it is
/// sent.</para>
/// <para>The Python assistant's <c>names.py</c> holds the same rules (ADR 0019): change both.</para>
/// </remarks>
public sealed partial class QuestionNames
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    // Names that are also words: matched only with a capital, so "how long will it" stays (see LeftAsWords).
    private static readonly FrozenSet<string> OrdinaryWords = Words(
        "an art bill chance chase day dawn drew faith frank grace grant hope hunter joy king lane long mark may miles page "
        + "park price rich rose short sky so summer sunny will young");

    // Words in a name or label that don't stand for the person: "Dr. Dana Lee Jr.", "Speaker 6".
    private static readonly FrozenSet<string> NotNames = Words(
        "dr mr mrs ms mx miss prof professor sir jr sr ii iii iv phd md "
        + "speaker guest participant attendee user host caller unknown room meeting team the and");

    // Small words inside a surname. Only in lower case: Le and Van are also names.
    private static readonly FrozenSet<string> Particles = Words("al bin da de del della den der di du el la le of ten ter van von y");

    // Thai, Korean, Japanese and Chinese: other words are written right up against a name.
    private const string Unspaced = @"\u0e00-\u0e7f\u1100-\u11ff\u3040-\u30ff\u3130-\u318f\u3400-\u9fff\uac00-\ud7a3";

    // A letter that, next to a match, means it is part of a longer word.
    private const string Letter = @"[\w-[" + Unspaced + "]]";

    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _terms = new(StringComparer.Ordinal);
    private readonly Regex? _pattern;

    /// <param name="people">Everyone in the workspace. People who share a name are shown with their pseudonym, "Alex (P1)".</param>
    /// <exception cref="InvalidOperationException">Accents can't be removed on this system
    /// (<see cref="AccentFolding.IsAvailable"/>), so a name could be missed.</exception>
    public QuestionNames(IReadOnlyList<Person> people)
    {
        ArgumentNullException.ThrowIfNull(people);
        if (!AccentFolding.IsAvailable)
        {
            throw new InvalidOperationException(
                "Accents can't be removed on this system (no ICU), so accented names can't be matched.");
        }

        var shared = people.CountBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var person in people)
        {
            _names[person.Pseudonym] = shared[person.DisplayName] > 1
                ? $"{person.DisplayName} ({person.Pseudonym})"
                : person.DisplayName;
            foreach (var term in person.Aliases.Prepend(person.DisplayName).SelectMany(Terms))
            {
                if (!_terms.TryGetValue(term, out var codes))
                {
                    _terms[term] = codes = new HashSet<string>(StringComparer.Ordinal);
                }

                codes.Add(person.Pseudonym);
            }
        }

        _pattern = BuildPattern(_terms.Keys);
    }

    /// <summary>
    /// The question with every known name replaced by its pseudonym; the longest match wins ("Dana Lee" over "Dana").
    /// </summary>
    /// <exception cref="AmbiguousNameException">A name fits more than one person; nothing may be sent.</exception>
    public string WithCodes(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        var text = question.Normalize(NormalizationForm.FormC);
        var result = new StringBuilder();
        var end = 0;
        foreach (var (start, stop, codes) in Runs(text))
        {
            if (codes.Count > 1)
            {
                var choices = codes
                    .OrderBy(c => int.Parse(c.AsSpan(1), CultureInfo.InvariantCulture))
                    .Select(c => _names[c].EndsWith($"({c})", StringComparison.Ordinal) ? _names[c] : $"{_names[c]} ({c})");
                throw new AmbiguousNameException(
                    $"\"{text[start..stop]}\" can mean {string.Join(", ", choices)}. Use the full name or the code.");
            }

            result.Append(text, end, start - end).Append(codes.Single());
            end = stop;
        }

        return result.Append(text, end, text.Length - end).ToString();
    }

    /// <summary>
    /// Uncapitalized words that are also someone's name ("will", "mark"), which <see cref="WithCodes"/> leaves as they are.
    /// </summary>
    public IReadOnlyList<string> LeftAsWords(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        var text = question.Normalize(NormalizationForm.FormC);
        return [.. Matches(text).Where(m => IsWord(m.Value, text[m.Index])).Select(m => m.Value).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The answer with each known pseudonym replaced by its name; one the workspace doesn't have stays, and so do per-result
    /// labels (anon-1): those people agreed to group patterns only. For the coach's screen, never for a model.
    /// </summary>
    public string WithNames(string answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return string.Join('\n', answer.Split('\n').Select(line =>
        {
            var inTable = line.TrimStart().StartsWith('|');
            return PseudonymText.Pattern().Replace(line, m => _names.TryGetValue(m.Value, out var name)
                ? inTable ? name.Replace("|", @"\|", StringComparison.Ordinal) : name
                : m.Value);
        }));
    }

    // Never print the contents: a logged or interpolated instance would leak every name.
    public override string ToString() => $"{nameof(QuestionNames)} ({_names.Count} people)";

    /// <summary>
    /// Lower case without accents, one character for each one in <paramref name="text"/>, so a match's position holds in both.
    /// </summary>
    private static string Fold(string text) => string.Create(text.Length, text, static (folded, source) =>
    {
        for (var i = 0; i < folded.Length; i++)
        {
            folded[i] = Fold(source[i]);
        }
    });

    private static char Fold(char letter)
    {
        // Only letters with a case: the first part of a Korean syllable or a Japanese kana is another letter.
        var cased = char.GetUnicodeCategory(letter)
            is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter;
        var lower = char.ToLowerInvariant(cased ? letter.ToString().Normalize(NormalizationForm.FormD)[0] : letter);

        // Letters Unicode doesn't split into a base letter and an accent, and the typographic apostrophe and hyphens.
        return lower switch
        {
            'ł' => 'l',
            'ø' => 'o',
            'đ' => 'd',
            'ı' => 'i',
            'æ' => 'a',
            'œ' => 'o',
            '\u2019' => '\'',
            '\u2010' or '\u2011' => '-',
            _ => lower,
        };
    }

    // The name as written, without its title or company, and each word of it that can stand for the person.
    private static HashSet<string> Terms(string known)
    {
        var whole = OneSpaced(known.Normalize(NormalizationForm.FormC));

        // A company or pronouns come last, "Dana Lee (Acme)"; a nickname stands in the middle, "William (Bill) Young".
        var bare = Company().Replace(whole, "").Trim() is { Length: > 0 } person ? person : whole;
        var ordered = bare.Split(", ") is [var last, var first] ? $"{first} {last}" : bare;
        var words = NameSeparators().Split(ordered)
            .Select(part => part.Trim('(', ')', '[', ']', '"', '\'', '\u201c', '\u201d'))
            .Where(word => word.Length > 0 && !NotNames.Contains(Fold(word)) && !Particles.Contains(word))
            .ToList();
        var singles = words
            .SelectMany(word => word.Split('-').Prepend(word))
            .Where(piece => piece.EnumerateRunes().Count(Rune.IsLetter) > 1)
            .ToList();

        List<string> terms = [whole, bare, .. singles];
        var named = singles.Count > 0 ? string.Join(' ', words) : whole;
        if (UnspacedLetter().IsMatch(named))
        {
            terms.Add(named.Replace(" ", "", StringComparison.Ordinal));
        }

        // "Speaker 6" without "Speaker" is only "6", which would match every 6 in a question.
        if (singles.Count > 0)
        {
            terms.Add(named);
        }

        // A label that looks like a code must not turn a typed code into someone else's.
        return [.. terms.Select(Fold).Where(term => term.Length > 0 && !CodeLike().IsMatch(term))];
    }

    // Where names stand and who each can be. Name words side by side are one person if they have one in common.
    private List<(int Start, int End, IReadOnlySet<string> Codes)> Runs(string text)
    {
        var runs = new List<(int Start, int End, IReadOnlySet<string> Codes)>();
        foreach (var match in Matches(text).Where(m => !IsWord(m.Value, text[m.Index])))
        {
            var codes = _terms[OneSpaced(match.Value)];
            var end = match.Index + match.Length;
            if (runs.Count > 0 && match.Index > runs[^1].End && string.IsNullOrWhiteSpace(text[runs[^1].End..match.Index]))
            {
                var both = runs[^1].Codes.Intersect(codes).ToHashSet(StringComparer.Ordinal);
                if (both.Count > 0)
                {
                    runs[^1] = (runs[^1].Start, end, both);
                    continue;
                }
            }

            runs.Add((match.Index, end, codes));
        }

        return runs;
    }

    private IEnumerable<Match> Matches(string text) => _pattern?.Matches(Fold(text)) ?? Enumerable.Empty<Match>();

    // Longest first, so "dana lee" wins over "dana".
    private static Regex? BuildPattern(IEnumerable<string> terms)
    {
        var alternatives = terms
            .OrderByDescending(term => term.Length)
            .Select(term => string.Join(@"\s+", term.Split(' ').Select(Regex.Escape)))
            .ToList();
        return alternatives.Count == 0
            ? null
            : new Regex($"(?<!{Letter})(?:{string.Join('|', alternatives)})(?!{Letter})", RegexOptions.CultureInvariant, MatchTimeout);
    }

    private static bool IsWord(string folded, char typedFirst) =>
        char.IsLower(typedFirst) && OneSpaced(folded).Split(' ').All(OrdinaryWords.Contains);

    private static string OneSpaced(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static FrozenSet<string> Words(string list) => list.Split(' ').ToFrozenSet(StringComparer.Ordinal);

    [GeneratedRegex(@"[\s_.,/]+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NameSeparators();

    // What follows a name in a meeting label: "Dana Lee (Acme)", "Dana Lee | Acme", "dana.lee@example.com".
    [GeneratedRegex(@"(?:\s*[(\[][^()\[\]]*[)\]]|\s+[|\u2013\u2014-]\s.*|@\S+)+$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Company();

    [GeneratedRegex(@"^(?:p[1-9][0-9]*|anon-[0-9]+)$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CodeLike();

    [GeneratedRegex("[" + Unspaced + "]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex UnspacedLetter();
}
