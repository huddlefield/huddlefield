using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Huddlefield.Core;
using Huddlefield.Store;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp;

/// <summary>
/// <c>get_findings</c> (ADR 0013, M6 Step 3b): stored lens findings and detected patterns, as codes, pseudonyms and
/// utterance ids, never text. A finding is shown only when everyone it names grants its lens's consent scope, both the
/// one its run was checked under and the lens's current one (M7 Step 0); a pattern only when everyone in it also grants
/// <c>group</c>. A person filter needs the person's <c>role_profile</c>.
/// Only people who grant <c>role_profile</c> appear by pseudonym; the rest get labels that hold for one meeting only.
/// </summary>
internal static class GetFindingsTool
{
    public const string Name = "get_findings";

    /// <summary>More findings and patterns than this are counted in <c>not_shown_limit</c>; the newest meetings are kept.</summary>
    public const int MaxItems = 300;

    public const string PersonNotFoundMessage =
        "There is no one with that pseudonym whose consent covers showing their findings. "
        + "The coach can check people and consent in the huddlefield CLI.";

    public const string NoFilterMessage =
        "get_findings needs session_id, person or both; call list_sessions for the ids.";

    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { "session_id", "person", "lens", "from", "to" };

    // Utterance ids are a letter and a zero-padded number (u0001); a longer id is a later one (u10000 after u9999).
    private static readonly Comparer<string> UtteranceOrder = Comparer<string>.Create(
        (a, b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b));

    /// <param name="lensIds">The lenses whose consent scope the server knows; findings of any other lens are never shown.</param>
    public static Tool Definition(IReadOnlyCollection<string> lensIds)
    {
        var lens = new JsonObject { ["type"] = "string", ["description"] = "Only this lens's findings and patterns." };
        if (lensIds.Count > 0)
        {
            lens["enum"] = new JsonArray([.. lensIds.Order(StringComparer.Ordinal).Select(l => (JsonNode)JsonValue.Create(l))]);
        }

        return new()
        {
            Name = Name,
            Title = "Lens findings for meetings or a person",
            Description =
                "Needs session_id, person or both. Returns stored lens findings, codes a lens gave to utterances (for example the action modes move, follow, oppose, "
                + "bystand, or reply-relations' builds_on and dismisses), each with its lens, code, confidence, the people "
                + "it is about and the evidence utterance ids; plus stuck patterns found in code (detector id, people, "
                + "utterance ids). No utterance text: ids only. Give session_id (from list_sessions) for one meeting, "
                + "person (a pseudonym such as P3) for the findings about one person across their meetings, or both; "
                + "narrow with lens, from and to. Meetings newest first; at most " + MaxItems.ToString(CultureInfo.InvariantCulture)
                + " findings and patterns in all, the rest counted in not_shown_limit; meetings past the limit are left out "
                + "of the list, so narrow with from and to to see older ones. People who haven't agreed to be followed across meetings are labelled "
                + "anon-1, anon-2… in order of first appearance (earliest utterance id); those labels hold only within one meeting of this result "
                + "and don't match get_session_metrics's labels. Findings or patterns naming someone whose consent no "
                + "longer covers them are left out and counted in not_shown_consent. "
                + "When not to use it: for turn-taking numbers (use get_session_metrics or compare_sessions); for what a "
                + "code means (see the lens's definition); to learn who a pseudonym is (no tool says; the user, the coach, looks it up with huddlefield people list); "
                + "for transcript text, which no tool returns; or to judge a person: codes describe acts in one "
                + "meeting, not personality or ability.",
            InputSchema = ToolSchemas.Input(
                new JsonObject
                {
                    ["session_id"] = ToolSchemas.SessionId("One meeting's id from list_sessions."),
                    ["person"] = ToolSchemas.Pseudonym("Only findings and patterns about this person, by workspace pseudonym, e.g. P3."),
                    ["lens"] = lens,
                    ["from"] = ToolSchemas.Date("Earliest meeting date to include (yyyy-mm-dd). Leave out for no lower bound."),
                    ["to"] = ToolSchemas.Date("Latest meeting date to include (yyyy-mm-dd). Leave out for no upper bound."),
                }),
            Annotations = ToolSchemas.ReadOnly,
        };
    }

    /// <param name="lensScopes">Each known lens's consent scope (lens.json <c>consent_scope</c>), read at startup.</param>
    public static async Task<CallToolResult> CallAsync(
        WorkspaceReader reader, IReadOnlyDictionary<string, ConsentScope> lensScopes,
        IDictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        var known = Arguments.Only(arguments, Allowed, "get_findings takes only the arguments session_id, person, lens, from and to.");
        Guid? sessionId = Arguments.Given(known, "session_id") ? Arguments.SessionId(known, "session_id") : null;
        int? number = Arguments.Given(known, "person") ? Arguments.Pseudonym(known, "person") : null;
        var lensId = Arguments.Given(known, "lens") ? Arguments.Choice(known, "lens", [.. lensScopes.Keys.Order(StringComparer.Ordinal)]) : null;
        var from = Arguments.Date(known, "from");
        var to = Arguments.Date(known, "to");
        Arguments.DateOrder(from, to);
        if (sessionId is null && number is null)
        {
            throw ToolFailure.InvalidInput(NoFilterMessage);
        }

        var (read, consents) = await reader.ReadAsync(
            async (database, workspace) => (
                await FindingCatalog.ReadAsync(database, workspace, sessionId, number, lensId, from, to, cancellationToken).ConfigureAwait(false),
                await Consents.ReadAsync(database, workspace, reader.FirstForm, cancellationToken).ConfigureAwait(false)),
            cancellationToken).ConfigureAwait(false);

        // Unknown and not consenting are one answer, checked before the session so it says nothing about either.
        if (number is not null && (read?.PersonId is not { } personId || !consents.Grants(personId, ConsentScope.RoleProfile)))
        {
            throw new ToolFailure(new ToolError(ToolCategory.NotFound, false, PersonNotFoundMessage));
        }

        if (read is null || !read.SessionFound)
        {
            throw new ToolFailure(new ToolError(ToolCategory.NotFound, false, GetSessionMetricsTool.NotFoundMessage));
        }

        // An unknown lens (its folder missing or broken at startup) or a finding naming nobody can't be checked: withheld.
        // Both scopes are needed, so a lens.json scope change in either direction never widens what is shown; a run stored
        // before migration 0009 has no stored scope and is checked on the current one alone.
        bool Allows(string lens, ConsentScope? runScope, IReadOnlyList<CatalogPerson> people, bool isPattern) =>
            lensScopes.TryGetValue(lens, out var scope)
            && people.Count > 0
            && people.All(p => consents.Grants(p.PersonId, scope)
                && (runScope is not { } stored || consents.Grants(p.PersonId, stored))
                && (!isPattern || consents.Grants(p.PersonId, ConsentScope.Group)));

        var notShownConsent = 0;
        var notShownLimit = 0;
        var left = MaxItems;
        var sessions = new JsonArray();
        foreach (var session in read.Sessions)
        {
            var findings = session.Findings.Where(f => Allows(f.LensId, f.RunScope, f.People, isPattern: false)).ToList();
            var patterns = session.Patterns.Where(p => Allows(p.LensId, p.RunScope, p.People, isPattern: true)).ToList();
            notShownConsent += session.Findings.Count - findings.Count + session.Patterns.Count - patterns.Count;
            if (left == 0)
            {
                notShownLimit += findings.Count + patterns.Count;
                continue;
            }

            var keptFindings = findings.Take(left).ToList();
            left -= keptFindings.Count;
            var keptPatterns = patterns.Take(left).ToList();
            left -= keptPatterns.Count;
            notShownLimit += findings.Count - keptFindings.Count + patterns.Count - keptPatterns.Count;

            var label = Labels(session.Id, keptFindings, keptPatterns, consents);
            sessions.Add(new JsonObject
            {
                ["session_id"] = session.Id.ToString("D"),
                ["held_on"] = session.HeldOn.ToString(Arguments.DateFormat, CultureInfo.InvariantCulture),
                ["findings"] = new JsonArray([.. keptFindings.Select(f => (JsonNode)new JsonObject
                {
                    ["lens"] = f.LensId,
                    ["code"] = f.Code,
                    ["confidence"] = f.Confidence.ToString().ToLowerInvariant(),
                    ["participants"] = Strings(f.People.Select(p => label[p.PersonId])),
                    ["evidence"] = Strings(f.Evidence),
                })]),
                ["patterns"] = new JsonArray([.. keptPatterns.Select(p => (JsonNode)new JsonObject
                {
                    ["lens"] = p.LensId,
                    ["detector"] = p.Detector,
                    ["participants"] = Strings(p.People.Select(q => label[q.PersonId])),
                    ["utterances"] = Strings(p.Utterances),
                })]),
            });
        }

        var payload = new JsonObject();
        if (number is { } shown)
        {
            payload["person"] = PseudonymText.Of(shown);
        }

        payload["sessions"] = sessions;
        payload["not_shown_consent"] = notShownConsent;
        payload["not_shown_limit"] = notShownLimit;
        return ToolResults.Success(payload);
    }

    // A pseudonym for people who grant role_profile; for everyone else a label for this meeting only, in order of first
    // appearance (the earliest utterance id of any shown finding or pattern naming them), never by pseudonym, so the
    // order can't link them either. Ties fall back to a per-meeting key (AnonymousOrder): the person id alone would
    // order two tied people the same way in every meeting.
    private static Dictionary<Guid, string> Labels(
        Guid sessionId, IReadOnlyList<CatalogFinding> findings, IReadOnlyList<CatalogPattern> patterns, Consents consents)
    {
        var first = new Dictionary<Guid, (CatalogPerson Person, string Utterance)>();
        void Note(IReadOnlyList<CatalogPerson> people, IReadOnlyList<string> utterances)
        {
            var earliest = utterances.Order(UtteranceOrder).FirstOrDefault() ?? string.Empty;
            foreach (var person in people)
            {
                if (!first.TryGetValue(person.PersonId, out var seen) || UtteranceOrder.Compare(earliest, seen.Utterance) < 0)
                {
                    first[person.PersonId] = (person, earliest);
                }
            }
        }

        foreach (var finding in findings)
        {
            Note(finding.People, finding.Evidence);
        }

        foreach (var pattern in patterns)
        {
            Note(pattern.People, pattern.Utterances);
        }

        var labels = new Dictionary<Guid, string>();
        var anonymous = 0;
        foreach (var (person, _) in first.Values.OrderBy(v => v.Utterance, UtteranceOrder).ThenBy(v => AnonymousOrder.Key(sessionId, v.Person.PersonId), StringComparer.Ordinal))
        {
            labels[person.PersonId] = consents.Grants(person.PersonId, ConsentScope.RoleProfile)
                ? PseudonymText.Of(person.PseudonymNumber)
                : GetSessionMetricsTool.AnonymousPrefix + (++anonymous).ToString(CultureInfo.InvariantCulture);
        }

        return labels;
    }

    private static JsonArray Strings(IEnumerable<string> values) => new([.. values.Select(v => (JsonNode)JsonValue.Create(v))]);
}
