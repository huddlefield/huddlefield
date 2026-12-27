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
        "art bill chance chase day dawn drew faith frank grace grant hope hunter joy king lane long mark may mil"
        + "es page park price rich rose short sky summer sunny will young best black brown gray green love white");

    // Also names or parts of one (Do, He, In-ho), but in nearly every question: in lower case they stay without a word.
    private static readonly FrozenSet<string> FunctionWords = Words(
        "a an and any are as at be but by can do for from go had has he her him his how i if in is it me my no no"
        + "t of on or our see she so that the their them they this to up us was we who why you your");

    // Words in a name or label that don't stand for the person: "Dr. Dana Lee Jr.", "Speaker 6", "Dana's iPhone".
    private static readonly FrozenSet<string> NotNames = Words(
        "dr mr mrs ms mx miss prof professor sir jr sr ii iii iv phd md "
        + "speaker guest participant attendee user host caller unknown room meeting team the and "
        + "iphone ipad android phone tablet laptop macbook desktop pc");

    // Small words inside a surname. Only in lower case: Le and Van are also names.
    private static readonly FrozenSet<string> Particles = Words("al bin da de del della den der di du el la le of ten ter van von y");

    // Thai, Korean, Japanese and Chinese: other words are written right up against a name.
    private const string Unspaced = @"\u0e00-\u0e7f\u1100-\u11ff\u3040-\u30ff\u3130-\u318f\u3400-\u9fff\uac00-\ud7a3";

    // A letter that, next to a match, means it is part of a longer word. Not \w: it also holds the underscore ("_Dana_"), and
    // in .NET combining marks too, so a vowel sign or variation selector after a name would hide it.
    private const string Letter = @"[\p{L}\p{N}-[" + Unspaced + "]]";

    // What follows a name in a meeting label: "Dana Lee (Acme)", "Dana Lee | Acme", "dana.lee@example.com". Labels come from
    // other people's display names, so a crafted one mustn't be able to stall the match: no backtracking.
    private static readonly Regex Company = new(
        @"(?:\s*[(\[][^()\[\]]*[)\]]|@[^\s@()\[\]]*)*(?:\s*[(\[][^()\[\]]*[)\]]|\s+[|\u2013\u2014-]\s.*|@\S*)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        MatchTimeout);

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
        var text = Compose(question);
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
    /// Words that are also someone's name and that <see cref="WithCodes"/> leaves as they are: uncapitalized ("mark"), or first
    /// in a sentence and used as a word ("Will Dana…"). The coach decides whether one was meant as the person.
    /// </summary>
    public IReadOnlyList<string> LeftAsWords(string question)
    {
        ArgumentNullException.ThrowIfNull(question);
        return [.. Matches(Compose(question)).Where(m => m.Use == Use.Word).Select(m => m.Term).Distinct(StringComparer.Ordinal)];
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

    // How a match is used: as a name, as a word the coach is told about, or as a word too common to mention.
    private enum Use
    {
        Name,
        Word,
        CommonWord,
    }

    private readonly record struct Found(int Start, int End, string Term, Use Use);

    private static string Fold(string text) => FoldWithPositions(text).Folded;

    /// <summary>
    /// Lower case without accents, and where each folded character stood in <paramref name="text"/> (one more position, the
    /// end, closes the list).
    /// </summary>
    private static (string Folded, List<int> Positions) FoldWithPositions(string text)
    {
        var folded = new StringBuilder(text.Length);
        var positions = new List<int>(text.Length + 1);
        var position = 0;
        var afterCased = false;
        foreach (var rune in text.EnumerateRunes())
        {
            // An accent that has no composed form with its letter ("ọ̀") is dropped like any other. Marks in scripts without
            // case (Arabic, Hindi) are vowels, not accents, and stay.
            var category = Rune.GetUnicodeCategory(rune);
            if (category != UnicodeCategory.NonSpacingMark || !afterCased)
            {
                afterCased = category
                    is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter;
                var one = FoldOne(rune, afterCased);
                folded.Append(one);
                positions.AddRange(Enumerable.Range(position, one.Length));
            }

            position += rune.Utf16SequenceLength;
        }

        positions.Add(position);
        return (folded.ToString(), positions);
    }

    // Composed accents, and half a surrogate pair (a broken paste) as U+FFFD: Normalize refuses those.
    private static string Compose(string text) =>
        string.Concat(text.EnumerateRunes().Select(rune => rune.ToString())).Normalize(NormalizationForm.FormC);

    // Same length as the rune. Only letters with a case lose their accent: the first part of a Korean syllable or a Japanese
    // kana is another letter.
    private static string FoldOne(Rune rune, bool cased)
    {
        var bare = cased && rune.IsBmp
            ? rune.ToString().Normalize(NormalizationForm.FormD).EnumerateRunes().First()
            : rune;
        var lower = Rune.ToLowerInvariant(bare);
        return (lower.Utf16SequenceLength == rune.Utf16SequenceLength ? lower : rune).ToString() switch
        {
            // Letters Unicode doesn't split into a base letter and an accent, the sigma that ends a Greek word, and the
            // typographic apostrophe and hyphens.
            "ł" => "l",
            "ø" => "o",
            "đ" => "d",
            "ı" => "i",
            "æ" => "a",
            "œ" => "o",
            "ς" => "σ",
            "\u2019" => "'",
            "\u2010" or "\u2011" => "-",
            var letter => letter,
        };
    }

    // How people without the letter on their keyboard type it: Kjaer for Kjær, Strauss for Strauß, Mueller for Müller.
    private static IEnumerable<string> Spellings(string term)
    {
        var expanded = term
            .Replace("æ", "ae", StringComparison.Ordinal).Replace("Æ", "Ae", StringComparison.Ordinal)
            .Replace("œ", "oe", StringComparison.Ordinal).Replace("Œ", "Oe", StringComparison.Ordinal)
            .Replace("ß", "ss", StringComparison.Ordinal).Replace("ẞ", "ss", StringComparison.Ordinal);
        var all = expanded
            .Replace("ø", "oe", StringComparison.Ordinal).Replace("Ø", "Oe", StringComparison.Ordinal)
            .Replace("ö", "oe", StringComparison.Ordinal).Replace("Ö", "Oe", StringComparison.Ordinal)
            .Replace("ü", "ue", StringComparison.Ordinal).Replace("Ü", "Ue", StringComparison.Ordinal)
            .Replace("ä", "ae", StringComparison.Ordinal).Replace("Ä", "Ae", StringComparison.Ordinal)
            .Replace("å", "aa", StringComparison.Ordinal).Replace("Å", "Aa", StringComparison.Ordinal);
        return [term, expanded, all];
    }

    // The words of a label that can stand for the person, and each part of a hyphenated one.
    private static (List<string> Words, List<string> Singles) NameWords(string label)
    {
        var words = NameSeparators().Split(label)
            .Select(part => Possessive().Replace(part.Trim('(', ')', '[', ']', '"', '\'', '\u201c', '\u201d'), ""))
            .Where(word => word.Length > 0 && !NotNames.Contains(Fold(word)) && !Particles.Contains(word))
            .ToList();
        var singles = words
            .SelectMany(word => word.Split('-').Prepend(word))
            .Where(piece => piece.EnumerateRunes().Count(Rune.IsLetter) > 1)
            .ToList();
        return (words, singles);
    }

    // The name as written, without its title or company, and each word of it that can stand for the person.
    private static HashSet<string> Terms(string known)
    {
        var whole = OneSpaced(Compose(known));

        // A company or pronouns come last, "Dana Lee (Acme)"; a nickname stands in the middle, "William (Bill) Young".
        var bare = Company.Replace(whole, "").Trim() is { Length: > 0 } person ? person : whole;
        var ordered = bare.Split(", ") is [var last, var first] ? $"{first} {last}" : bare;
        var (words, singles) = NameWords(ordered);
        if (singles.Count == 0)
        {
            // "Guest (Dana Lee)", "Room 4 | Dana Lee": the name is in the part that was cut off.
            (words, singles) = NameWords(whole);
        }

        // Not a lone letter, number or word like "Guest": it would match ordinary words in a question.
        var terms = new[] { whole, bare }
            .Where(t => t.Contains(' ', StringComparison.Ordinal) || UnspacedLetter().IsMatch(t) || NameWords(t).Singles.Count > 0)
            .Concat(singles)
            .ToList();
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

        return [.. terms.SelectMany(Spellings).Select(Fold).Where(term => term.Length > 0 && !IsCode(term))];
    }

    // A label that is only a code ("P2", "(P2)", "P2's") must not turn a typed code into someone else's.
    private static bool IsCode(string term) =>
        Code().IsMatch(term) && Code().Replace(term, "").EnumerateRunes().Count(Rune.IsLetter) < 2;

    // Where names stand and who each can be. Name words side by side are one person if they have one in common.
    private List<(int Start, int End, IReadOnlySet<string> Codes)> Runs(string text)
    {
        var runs = new List<(int Start, int End, IReadOnlySet<string> Codes)>();
        foreach (var match in Matches(text).Where(m => m.Use == Use.Name))
        {
            IReadOnlySet<string> codes = _terms[match.Term];
            if (runs.Count > 0 && match.Start > runs[^1].End && string.IsNullOrWhiteSpace(text[runs[^1].End..match.Start]))
            {
                var both = runs[^1].Codes.Intersect(codes).ToHashSet(StringComparer.Ordinal);
                if (both.Count > 0)
                {
                    runs[^1] = (runs[^1].Start, match.End, both);
                    continue;
                }
            }

            runs.Add((match.Start, match.End, codes));
        }

        // "Dana Lee (P1)", as an answer shows people who share a name: the code settles who it is.
        return [.. runs.Select(run => CodeAfterName().Match(text, run.End) is { Success: true } after && run.Codes.Contains(after.Groups[1].Value)
            ? (run.Start, after.Index + after.Length, new HashSet<string>(StringComparer.Ordinal) { after.Groups[1].Value })
            : run)];
    }

    private List<Found> Matches(string text)
    {
        if (_pattern is null)
        {
            return [];
        }

        try
        {
            var (folded, positions) = FoldWithPositions(text);
            var found = _pattern.Matches(folded)
                .Select(m => new Found(positions[m.Index], positions[m.Index + m.Length], OneSpaced(m.Value), Use.Name))
                .ToList();
            return [.. found.Select((match, i) => match with { Use = UseOf(text, match, i + 1 < found.Count ? found[i + 1] : null) })];
        }
        catch (RegexMatchTimeoutException)
        {
            // Not passed on, not even as the inner exception: it carries the pattern, which holds every name.
            throw new InvalidOperationException("Looking for names in the question took too long.");
        }
    }

    private Use UseOf(string text, Found match, Found? next)
    {
        var words = match.Term.Split(' ');
        if (IsLowerCase(text, match))
        {
            return words.All(FunctionWords.Contains) ? Use.CommonWord
                : words.All(IsAlsoAWord) ? Use.Word
                : Use.Name;
        }

        // A capital that only starts the sentence: "Will Dana speak more?", "Do they agree?". "Will spoke most" is the name.
        return words.Length == 1 && IsAlsoAWord(match.Term) && StartsSentence(text, match.Start)
            && (FunctionWords.Contains(match.Term) || SubjectFollows(text, match, next))
                ? Use.Word
                : Use.Name;
    }

    private bool SubjectFollows(string text, Found match, Found? next) =>
        Subject().IsMatch(text, match.End)
        || (next is { } person
            && person.Start > match.End
            && string.IsNullOrWhiteSpace(text[match.End..person.Start])
            && !(IsLowerCase(text, person) && person.Term.Split(' ').All(IsAlsoAWord))
            && !_terms[person.Term].Overlaps(_terms[match.Term]));

    private static bool StartsSentence(string text, int start)
    {
        for (var i = start - 1; i >= 0; i--)
        {
            if (text[i] is '.' or '!' or '?' or ':' or ';' or '\n')
            {
                return true;
            }

            if (!char.IsWhiteSpace(text[i]) && text[i] is not ('"' or '\'' or '(' or '\u201c' or '\u2018'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAlsoAWord(string word) => OrdinaryWords.Contains(word) || FunctionWords.Contains(word);

    private static bool IsLowerCase(string text, Found match) =>
        OneSpaced(text[match.Start..match.End]).Split(' ').All(word => char.IsLower(word[0]));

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

    private static string OneSpaced(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static FrozenSet<string> Words(string list) => list.Split(' ').ToFrozenSet(StringComparer.Ordinal);

    [GeneratedRegex(@"[\s_.,/]+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NameSeparators();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:p[1-9][0-9]*|anon-[0-9]+)(?![\p{L}\p{N}])", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Code();

    [GeneratedRegex(@"['\u2019][sS]$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Possessive();

    [GeneratedRegex(@"\G\s*\((P[1-9][0-9]*)\)", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CodeAfterName();

    // What makes the word before it a verb: "Will the team…", "May P2…".
    [GeneratedRegex(
        @"\G\s+(?:P[1-9][0-9]*|(?i:the|a|an|this|that|these|those|they|he|she|it|we|you|i|there|his|her|their|our|my|you"
        + @"r|everyone|everybody|anyone|anybody|someone|somebody|people|each|every|all|any|both))(?![\p{L}\p{N}])",
        RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Subject();

    [GeneratedRegex("[" + Unspaced + "]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex UnspacedLetter();
}
