using System.Globalization;
using System.Text;
using Huddlefield.Core;

namespace Huddlefield.Reports;

/// <summary>
/// Renders a session's turn-taking metrics, and any lens results, as a Markdown report for the coach.
/// Uses display labels (real names), so the output is for the local machine only. Evidence is cited as
/// timestamps; utterance ids never appear.
/// </summary>
public static class MarkdownReport
{
    public static string Render(Session session, TurnTakingResult metrics, string team) =>
        RenderTurnTaking(session, metrics, team).ToString().ReplaceLineEndings("\n");

    /// <summary>The turn-taking report followed by one section per lens and, if any lens used a model, a usage footer.</summary>
    /// <param name="session">The validated session.</param>
    /// <param name="analysis">A valid result from the analysis pipeline: findings re-identified, and citing only
    /// utterances of <paramref name="session"/> (the pipeline drops any others).</param>
    /// <param name="lenses">The lenses that ran, for headings and code columns.</param>
    /// <param name="team">Team name for the title.</param>
    public static string Render(Session session, AnalysisResult analysis, IReadOnlyList<LensDefinition> lenses, string team)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(lenses);
        if (!analysis.IsValid || analysis.TurnTaking is null)
        {
            throw new ArgumentException("Only a valid analysis can be rendered.", nameof(analysis));
        }

        var report = RenderTurnTaking(session, analysis.TurnTaking, team);
        var lookup = Lookup.Of(session);
        if (analysis.Synthesis is { } summary)
        {
            RenderSummary(report, lookup, summary);
        }

        var definitions = lenses.ToDictionary(l => l.Id, StringComparer.Ordinal);
        foreach (var result in analysis.Lenses)
        {
            RenderLens(report, session, lookup, result, definitions[result.LensId]);
        }

        RenderUsage(report, analysis.Lenses, analysis.Synthesis);
        return report.ToString().ReplaceLineEndings("\n");
    }

    // The model's summary over the lens sections below (ADR 0010), labelled as such. Each point names its people and
    // cites its moments as timestamps; the pipeline kept only points citing what it was sent.
    private static void RenderSummary(StringBuilder report, Lookup lookup, SynthesisResult summary)
    {
        report.AppendLine();
        report.AppendLine("## Summary");
        report.AppendLine();
        if (summary.Status != LensStatus.Completed)
        {
            report.AppendLine(Invariant($"Summary not available ({summary.Status.ToString().ToLowerInvariant()}): {OneLine(summary.Reason ?? "no reason given")}"));
            return;
        }

        report.AppendLine("Written by the model from the lens results below; every point cites the moments it rests on. It describes what happened, not what anyone is like.");
        report.AppendLine();
        if (summary.Observations.Count == 0)
        {
            report.AppendLine("No point passed the checks.");
        }

        foreach (var point in summary.Observations)
        {
            var notes = new List<string>();
            if (point.Participants.Count > 0)
            {
                notes.Add(string.Join(", ", point.Participants.Select(id => OneLine(lookup.Labels[id]))));
            }

            notes.Add("at " + string.Join(", ", point.Evidence.Select(id => Timestamp(lookup.Starts[id]))));
            if (point.Pattern is { } pattern)
            {
                notes.Add("pattern: " + (PatternDetectors.Find(pattern)?.Name ?? pattern));
            }

            report.AppendLine(Invariant($"- {OneLine(point.Text)} ({string.Join("; ", notes)})"));
        }

        if (summary.Dropped > 0)
        {
            report.AppendLine();
            report.AppendLine(Invariant($"{summary.Dropped} point(s) dropped for citing what the summary wasn't given, or for their wording."));
        }
    }

    /// <summary>
    /// The intended purpose, stated wherever a user meets the tool (M8 Step 4): the report footer, <c>--help</c>, the
    /// README and the coach guide.
    /// </summary>
    public const string IntendedUse =
        "Intended use: a coach's own team-development work with the team's agreement; not for hiring, promotion, pay, "
        + "discipline, performance rating or any decision about a person.";

    /// <summary>
    /// The footer that says what consent the analysis relied on, one line per person (rule 5). Coach-attested consent
    /// is labelled the weakest evidence, with its source (ADR 0008).
    /// </summary>
    public static string RenderConsent(IReadOnlyList<ConsentBasis> basis)
    {
        ArgumentNullException.ThrowIfNull(basis);
        var footer = new StringBuilder("\n---\n\n").Append(IntendedUse).Append("\n\nConsent: checked per person before analysis.\n");
        foreach (var (person, record) in basis)
        {
            var given = record.GivenOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var method = record.Method switch
            {
                ConsentMethod.SignedForm => $"signed form {record.TemplateVersion}",
                ConsentMethod.Verbal => "verbal (weaker evidence)",
                ConsentMethod.CoachAttested => $"coach-attested (weakest evidence) under \"{OneLine(record.Statement ?? "")}\"",
                _ => throw new ArgumentException($"{person}'s consent is a {record.Method}; a run never relies on that.", nameof(basis)),
            };
            var scopes = string.Join(", ", record.Scopes.Order().Select(ConsentNames.Of));
            footer.Append(Invariant($"- {person}: {method}, given {given} ({scopes})\n"));
        }

        return footer.ToString();
    }

    /// <summary>
    /// The "Across sessions" section: each person's pattern and emerging lines from stored sessions (M3 Step 7). People
    /// whose consent doesn't cover role_profile get no personal trend and are only named as left out.
    /// </summary>
    /// <param name="people">People with role_profile consent, in session order.</param>
    /// <param name="leftOut">Names of people in the session without role_profile consent.</param>
    public static string RenderAcrossSessions(IReadOnlyList<PersonTrend> people, IReadOnlyList<string> leftOut)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(leftOut);
        var section = new StringBuilder("\n## Across sessions\n\n");
        section.Append(Invariant($"A pattern held in each of the person's latest {TrendRules.PatternSessions} or more stored sessions; "))
            .Append("an emerging one only in the latest 1–2. Computed from stored numbers, not by a model.\n");
        foreach (var person in people)
        {
            section.Append(Invariant($"\n### {person.Person} ({person.Sessions} {(person.Sessions == 1 ? "session" : "sessions")})\n\n"));
            if (person.Lines.Count == 0)
            {
                section.Append("- Nothing stands out yet.\n");
            }

            foreach (var line in person.Lines)
            {
                section.Append(Invariant($"- {(line.Strength == TrendStrength.Pattern ? "Pattern" : "Emerging")}: {line.Description}\n"));
            }
        }

        if (leftOut.Count > 0)
        {
            section.Append(Invariant($"\nNo personal trend without role_profile consent: {string.Join(", ", leftOut)}.\n"));
        }

        return section.ToString();
    }

    /// <summary>
    /// The coach-only "Suggestions" section (M5 Step 7, ADR 0012): this run's suggestions, earlier suggestions' checks and
    /// the matches without a suggestion. Empty when there is nothing to show. Nothing here goes to participants.
    /// </summary>
    /// <param name="session">This meeting, for the evidence timestamps.</param>
    /// <param name="made">Suggestions kept this run.</param>
    /// <param name="checks">Earlier suggestions' checks.</param>
    /// <param name="hidden">Earlier suggestions left out because their person's consent doesn't cover them (rule 5).</param>
    /// <param name="notSuggested">Matches with no suggestion this run.</param>
    public static string RenderSuggestions(
        Session session, IReadOnlyList<SuggestionShown> made, IReadOnlyList<CheckShown> checks, int hidden, IReadOnlyList<NotSuggested> notSuggested)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(checks);
        ArgumentNullException.ThrowIfNull(notSuggested);
        if (made.Count == 0 && checks.Count == 0 && hidden == 0 && notSuggested.Count == 0)
        {
            return "";
        }

        var section = new StringBuilder("\n## Suggestions\n\n");
        section.Append("For the coach only: not shared with participants. Remedies come from the reviewed playbook; ")
            .Append("checks are computed from stored numbers, not by a model.\n");
        if (made.Count > 0)
        {
            var starts = Lookup.Of(session).Starts;
            section.Append("\n### New this run\n");
            foreach (var suggestion in made)
            {
                var entry = suggestion.Entry;
                var subject = OneLine(suggestion.Subject);
                section.Append(Invariant($"\n**{OneLine(entry.Name)}: {subject}** ({entry.Id} v{entry.Version})\n\n"));
                foreach (var id in suggestion.RemedyIds)
                {
                    var remedy = entry.Remedies.FirstOrDefault(r => r.Id == id);
                    var audience = remedy?.Audience switch
                    {
                        RemedyAudience.Facilitator => "facilitator",
                        RemedyAudience.Team => "team",
                        RemedyAudience.Person => subject,
                        _ => "coach",
                    };
                    section.Append(Invariant($"- Try ({audience}): {OneLine(remedy?.Action ?? id)} ({id})\n"));
                }

                var at = string.Join(", ", suggestion.Evidence.Select(id => Timestamp(starts.GetValueOrDefault(id))));
                section.Append(Invariant($"- Why: {OneLine(suggestion.Explanation)} (at {at})\n"))
                    .Append(Invariant($"- Check next session: {CheckInWords(entry.SuccessCheck, subject)}.\n"));
            }
        }

        if (checks.Count > 0 || hidden > 0)
        {
            section.Append("\n### Last time's checks\n\n");
            foreach (var check in checks)
            {
                section.Append(Invariant($"- {check.EntryId} ({OneLine(check.Subject)}), suggested {Date(check.SuggestedOn)}: {DescribeCheck(check)}.\n"));
            }

            if (hidden > 0)
            {
                section.Append(Invariant(
                    $"- {hidden} earlier {(hidden == 1 ? "suggestion is" : "suggestions are")} not shown: consent doesn't cover suggestions_about_me and role_profile for the person, or they are no longer in the workspace.\n"));
            }
        }

        if (notSuggested.Count > 0)
        {
            section.Append("\n### Matched, not suggested\n\n");
            foreach (var match in notSuggested)
            {
                section.Append(Invariant($"- {match.EntryId} ({OneLine(match.Subject)}): {OneLine(match.Reason)}.\n"));
            }
        }

        return section.ToString();
    }

    private static string DescribeCheck(CheckShown check) => check switch
    {
        { Status: SuggestionStatus.Open } => "open: no later stored session can be checked yet",
        { Status: SuggestionStatus.Closed } => "closed: its playbook entry or lens changed, so it can't be checked like for like",
        { Outcome: { CheckedOn: { } on, Baseline: { } baseline, Value: { } value } outcome } => Invariant(
            $"{StatusName(check.Status)} on {Date(on)} ({(outcome.BaselineIsLowerBound ? "at least " : "")}{Number(baseline)} → {Number(value)}")
            + (check.Target is { } target ? Invariant($", target {Number(target)})") : ")"),
        _ => $"{StatusName(check.Status)} (checked earlier)",
    };

    private static string CheckInWords(SuccessCheck check, string subject)
    {
        var measure = check switch
        {
            { Metric: { } metric } => $"{subject}'s " + metric switch
            {
                TriggerMetric.SpeakingShareVsEven => "speaking share against an even share",
                TriggerMetric.InterruptionsGiven => "interruptions given",
                TriggerMetric.InterruptionsReceived => "interruptions received",
                TriggerMetric.Questions => "questions",
                _ => "turns",
            },
            { Lens: { } lens, Code: { } code } => $"the share of {subject}'s {lens} acts coded '{code}'",
            { Pattern: { } pattern } => $"the {PatternDetectors.Find(pattern)?.Name ?? pattern} patterns in the meeting",
            _ => "the measure",
        };
        return Invariant($"{measure} {(check.Direction == CheckDirection.Increase ? "at least" : "at most")} {Number(check.Target)}");
    }

    private static string StatusName(SuggestionStatus status) => status.ToString().ToLowerInvariant();

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static StringBuilder RenderTurnTaking(Session session, TurnTakingResult metrics, string team)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(metrics);

        var labels = session.Participants.ToDictionary(p => p.Id, p => p.DisplayLabel, StringComparer.Ordinal);
        var report = new StringBuilder();

        report.AppendLine(Invariant($"# Conversation report: {team}"));
        report.AppendLine();
        report.AppendLine(Invariant($"- Source: {Path.GetFileName(session.Source)}"));
        report.AppendLine(Invariant(
            $"- Speaking time: {metrics.TotalSpeakingSeconds:0.0} s · Words: {metrics.TotalWords} · Participants: {session.Participants.Count}"));
        report.AppendLine();

        report.AppendLine("## Turn-taking");
        report.AppendLine();
        report.AppendLine("| Participant | Talk share (time) | Talk share (words) | Turns | Interrupted others | Was interrupted | Questions |");
        report.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        foreach (var p in metrics.Participants)
        {
            report.AppendLine(Invariant(
                $"| {Cell(labels[p.ParticipantId])} | {Percent(p.SpeakingShare)} | {Percent(p.WordShare)} | {p.Turns} | {p.InterruptionsGiven} | {p.InterruptionsReceived} | {p.Questions} |"));
        }

        report.AppendLine();
        report.AppendLine("## Interruptions");
        report.AppendLine();
        if (metrics.Interruptions.Count == 0)
        {
            report.AppendLine("None.");
        }

        foreach (var i in metrics.Interruptions)
        {
            report.AppendLine(Invariant(
                $"- {Timestamp(i.AtSeconds)} — {labels[i.InterrupterId]} interrupted {labels[i.InterruptedId]}"));
        }

        if (session.AdapterWarnings.Count > 0)
        {
            report.AppendLine();
            report.AppendLine("## Warnings");
            report.AppendLine();
            foreach (var warning in session.AdapterWarnings)
            {
                report.AppendLine(Invariant($"- {warning}"));
            }
        }

        return report;
    }

    private static void RenderLens(StringBuilder report, Session session, Lookup lookup, LensResult result, LensDefinition lens)
    {
        report.AppendLine();
        report.AppendLine(Invariant($"## Lens: {lens.Framework}"));
        report.AppendLine();
        if (result.Status != LensStatus.Completed)
        {
            report.AppendLine(Invariant($"{result.Status}: {OneLine(result.Reason ?? "no reason given")}"));
            return;
        }

        // Each view once, in lens.json order (ADR 0009), separated by a blank line; the default is code table, findings.
        // Without findings only the reply view's open questions still say something. The drop counts follow either way,
        // so "nothing found" and "everything dropped" never look the same.
        var codes = lens.Codes.Concat(result.Findings.Select(f => f.Code)).Distinct(StringComparer.Ordinal).ToList();
        var acts = ActSequence.Order([.. session.Utterances.Select(u => u.Id)], result.Findings);
        if (result.Findings.Count == 0)
        {
            report.AppendLine("No findings.");
            if (lens.Shape == FindingShape.Replies && lens.Views.Contains(LensView.ReplyMatrix))
            {
                report.AppendLine();
                RenderUnanswered(report, session, lookup, acts);
            }
        }

        for (var i = 0; i < (result.Findings.Count == 0 ? 0 : lens.Views.Count); i++)
        {
            if (i > 0)
            {
                report.AppendLine();
            }

            switch (lens.Views[i])
            {
                case LensView.CodeTable:
                    RenderCodeTable(report, session, result, lens, codes);
                    break;
                case LensView.FindingList:
                    RenderFindingList(report, lookup, acts);
                    break;
                case LensView.SequencePatterns:
                    RenderSequences(report, lookup, result, lens, codes, acts);
                    break;
                case LensView.PositionPlot:
                    RenderPositions(report, session, result, lens);
                    break;
                // The loader stops this combination; a hand-built definition still gets a report, not a crash.
                case LensView.ReplyMatrix when lens.Shape != FindingShape.Replies:
                    report.AppendLine("No reply view: this lens's findings are not replies.");
                    break;
                case LensView.ReplyMatrix:
                    RenderReplies(report, session, lookup, codes, acts);
                    break;
                default:
                    throw new ArgumentException($"Lens {lens.Id} declares view {lens.Views[i]}, which the report can't render.", nameof(lens));
            }
        }

        if (result.DroppedFindings > 0)
        {
            report.AppendLine();
            report.AppendLine(lens.Shape == FindingShape.Replies
                ? Invariant($"{result.DroppedFindings} finding(s) dropped for citing unknown utterances or participants, or a target that isn't an earlier utterance by someone else.")
                : Invariant($"{result.DroppedFindings} finding(s) dropped for citing unknown utterances or participants."));
        }

        if (result.DroppedForWording > 0)
        {
            report.AppendLine();
            report.AppendLine(Invariant($"{result.DroppedForWording} finding(s) dropped for personality or diagnosis wording."));
        }
    }

    // Participants were re-identified to participant ids; labels come from the session.
    private static void RenderCodeTable(StringBuilder report, Session session, LensResult result, LensDefinition lens, IReadOnlyList<string> codes)
    {
        var credited = FindingCredit.Of(lens.Shape, result.Findings);
        report.AppendLine("| Participant | " + string.Join(" | ", codes) + " | Coded |");
        report.AppendLine("|---|" + string.Concat(codes.Select(_ => "---:|")) + "---:|");
        foreach (var participant in session.Participants)
        {
            var mine = credited.Where(f => f.Participants.Contains(participant.Id)).ToList();
            var cells = codes.Select(code =>
            {
                var count = mine.Count(f => f.Code == code);
                return count == 0 ? "0" : Invariant($"{count} ({Percent((double)count / mine.Count)})");
            });
            report.AppendLine(Invariant($"| {Cell(participant.DisplayLabel)} | {string.Join(" | ", cells)} | {mine.Count} |"));
        }
    }

    // Acts in transcript order; validation already dropped findings citing unknown utterances, so none is lost here.
    private static void RenderFindingList(StringBuilder report, Lookup lookup, IReadOnlyList<LensFinding> acts)
    {
        var starts = lookup.Starts;
        var labels = lookup.Labels;
        foreach (var finding in acts)
        {
            var notes = new List<string>();
            if (finding.Evidence.Count > 1)
            {
                notes.Add("to " + string.Join(", ", finding.Evidence.Skip(1).Select(id => Timestamp(starts[id]))));
            }

            if (finding.Confidence != FindingConfidence.High)
            {
                notes.Add(finding.Confidence.ToString().ToLowerInvariant() + " confidence");
            }

            var code = notes.Count == 0 ? finding.Code : Invariant($"{finding.Code} ({string.Join(", ", notes)})");
            report.AppendLine(Invariant(
                $"- {Timestamp(starts[finding.Evidence[0]])} — {string.Join(", ", finding.Participants.Select(id => labels[id]))} — {code} — {OneLine(finding.Rationale)}"));
        }
    }

    // What act follows what, then the stuck patterns the lens's detectors found in code (ADR 0009). Each line says
    // what the sequence was, never what the people are like (rule 4).
    private static void RenderSequences(
        StringBuilder report, Lookup lookup, LensResult result, LensDefinition lens, IReadOnlyList<string> codes, IReadOnlyList<LensFinding> acts)
    {
        report.AppendLine("Act sequences: how often each act was directly followed by each act.");
        report.AppendLine();
        var transitions = ActSequence.Transitions(acts);
        report.AppendLine("| Act | then " + string.Join(" | then ", codes) + " |");
        report.AppendLine("|---|" + string.Concat(codes.Select(_ => "---:|")));
        foreach (var from in codes)
        {
            report.AppendLine(Invariant($"| {from} | {string.Join(" | ", codes.Select(to => transitions.GetValueOrDefault((from, to))))} |"));
        }

        if (lens.Patterns.Count == 0)
        {
            return;
        }

        report.AppendLine();
        if (result.Patterns.Count == 0)
        {
            report.AppendLine("Stuck patterns (found in code from the coded acts): none.");
            return;
        }

        report.AppendLine("Stuck patterns (found in code from the coded acts):");
        var starts = lookup.Starts;
        var labels = lookup.Labels;
        foreach (var pattern in result.Patterns)
        {
            var detector = PatternDetectors.Find(pattern.Detector)
                ?? throw new ArgumentException($"Lens {lens.Id} reports pattern {pattern.Detector}, which has no detector.", nameof(result));
            var span = Invariant($"{Timestamp(starts[pattern.Utterances[0]])}–{Timestamp(starts[pattern.Utterances[^1]])}");
            report.AppendLine(Invariant(
                $"- {detector.Name}, {span} — speaking: {string.Join(", ", pattern.Participants.Select(id => labels[id]))} — {detector.Describe(pattern)}"));
        }
    }

    // Positions computed in code from the coded acts (M4 Step 4b). The table holds every number; the Mermaid chart
    // repeats including and on task for the positions that are not tentative, where a viewer can draw it.
    private static void RenderPositions(StringBuilder report, Session session, LensResult result, LensDefinition lens)
    {
        var positions = InteractionField.Positions(FindingCredit.Of(lens.Shape, result.Findings));
        report.AppendLine(Invariant(
            $"Position per person from the coded acts in this session: on each dimension, the share of acts towards one pole minus the share towards the other. It describes acts, not people; under {InteractionField.FewestActs} acts it is tentative."));
        report.AppendLine();
        report.AppendLine("| Participant | Acts | Takes (+) / yields (−) the floor | Including (+) / excluding (−) | On task (+) / away from it (−) |");
        report.AppendLine("|---|---:|---:|---:|---:|");
        foreach (var participant in session.Participants)
        {
            var label = Cell(participant.DisplayLabel);
            if (positions.GetValueOrDefault(participant.Id) is not { } p)
            {
                report.AppendLine(Invariant($"| {label} | 0 | – | – | – |"));
                continue;
            }

            var acts = p.IsTentative ? Invariant($"{p.Acts} (tentative)") : Invariant($"{p.Acts}");
            report.AppendLine(Invariant(
                $"| {label} | {acts} | {Score(p, p.Floor, "U", "D")} | {Score(p, p.Inclusion, "P", "N")} | {Score(p, p.Task, "F", "B")} |"));
        }

        report.AppendLine();
        var withActs = session.Participants
            .Select(participant => (participant, Position: positions.GetValueOrDefault(participant.Id)))
            .Where(x => x.Position is not null)
            .ToList();
        var shown = withActs.Where(x => !x.Position!.IsTentative).ToList();
        if (shown.Count == 0)
        {
            report.AppendLine(Invariant($"No chart: every position is tentative (fewer than {InteractionField.FewestActs} acts)."));
            return;
        }

        report.AppendLine("The chart repeats including and on task; it draws where Markdown supports Mermaid.");
        report.AppendLine();
        report.AppendLine("```mermaid");
        report.AppendLine("quadrantChart");
        report.AppendLine("    x-axis Excluding --> Including");
        report.AppendLine("    y-axis Away from task --> On task");
        // Mermaid keys points by name, so a second "Alex" becomes "Alex (2)" rather than replacing the first.
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (participant, position) in shown)
        {
            var p = position!;
            var name = ChartLabel(participant.DisplayLabel);
            seen[name] = seen.GetValueOrDefault(name) + 1;
            var point = seen[name] == 1 ? name : Invariant($"{name} ({seen[name]})");
            report.AppendLine(Invariant(
                $"    \"{point} (floor {Signed(p.Net(p.Floor))})\": [{Axis(p.Net(p.Inclusion)):0.00}, {Axis(p.Net(p.Task)):0.00}]"));
        }

        report.AppendLine("```");
        var tentative = withActs.Where(x => x.Position!.IsTentative).Select(x => OneLine(x.participant.DisplayLabel)).ToList();
        if (tentative.Count > 0)
        {
            report.AppendLine();
            report.AppendLine(Invariant($"Not in the chart (tentative, fewer than {InteractionField.FewestActs} acts): {string.Join(", ", tentative)}."));
        }
    }

    // Who replied to whom, from reply findings the pipeline checked (M4 Step 5): one row per ordered pair, in order of
    // the pair's first reply, then the questions no coded reply took up.
    private static void RenderReplies(StringBuilder report, Session session, Lookup lookup, IReadOnlyList<string> codes, IReadOnlyList<LensFinding> replies)
    {
        var labels = lookup.Labels.ToDictionary(n => n.Key, n => Cell(OneLine(n.Value)), StringComparer.Ordinal);
        report.AppendLine("Replies: who responded to whom, counted from the coded replies; each one cites the utterance it responds to.");
        report.AppendLine();
        report.AppendLine("| From | To | " + string.Join(" | ", codes) + " | Replies |");
        report.AppendLine("|---|---|" + string.Concat(codes.Select(_ => "---:|")) + "---:|");
        foreach (var pair in ReplyRelations.Pairs(replies))
        {
            report.AppendLine(Invariant(
                $"| {labels[pair.From]} | {labels[pair.To]} | {string.Join(" | ", codes.Select(c => pair.Codes.GetValueOrDefault(c)))} | {pair.Replies} |"));
        }

        report.AppendLine();
        RenderUnanswered(report, session, lookup, replies);
    }

    private static void RenderUnanswered(StringBuilder report, Session session, Lookup lookup, IReadOnlyList<LensFinding> replies)
    {
        var unanswered = ReplyRelations.UnansweredQuestions(session, replies);
        if (unanswered.Count == 0)
        {
            report.AppendLine("Questions no coded reply took up: none.");
            return;
        }

        report.AppendLine("Questions no coded reply took up (a reply coded ignores doesn't take one up):");
        foreach (var question in unanswered)
        {
            report.AppendLine(Invariant($"- {Timestamp(question.StartSeconds)} — {OneLine(lookup.Labels[question.ParticipantId])}"));
        }
    }

    // Utterance start times and participant labels, built once per report rather than once per section.
    private sealed record Lookup(Dictionary<string, double?> Starts, Dictionary<string, string> Labels)
    {
        internal static Lookup Of(Session session) => new(
            session.Utterances.ToDictionary(u => u.Id, u => u.StartSeconds, StringComparer.Ordinal),
            session.Participants.ToDictionary(p => p.Id, p => p.DisplayLabel, StringComparer.Ordinal));
    }

    private static string Score(FieldPosition position, FieldScore score, string toward, string away) =>
        Invariant($"{Signed(position.Net(score))} ({toward} {score.Toward}, {away} {score.Away})");

    // Whole percentages with a sign; a real minus sign, and no "−0 %" after rounding.
    private static string Signed(double net)
    {
        var percent = (int)Math.Round(net * 100, MidpointRounding.AwayFromZero);
        return percent switch
        {
            > 0 => Invariant($"+{percent} %"),
            < 0 => Invariant($"−{-percent} %"),
            _ => "0 %",
        };
    }

    // −1…+1 onto the chart's 0…1 axis.
    private static double Axis(double net) => (net + 1) / 2;

    // A quoted Mermaid label ends at a double quote or a line break; everything else is allowed inside the quotes.
    private static string ChartLabel(string label) => OneLine(label).Replace('"', '\'');

    private static void RenderUsage(StringBuilder report, IReadOnlyList<LensResult> results, SynthesisResult? summary)
    {
        var used = results.Where(r => r.Usage is not null)
            .Select(r => (Name: r.LensId, r.Model, Usage: r.Usage!, r.AnsweredModel))
            .Concat(summary?.Usage is { } usage ? [(Name: $"summary v{summary.Version}", (string?)summary.Model, usage, summary.AnsweredModel)] : [])
            .ToList();
        if (used.Count == 0)
        {
            return;
        }

        report.AppendLine();
        report.AppendLine("## Model usage");
        report.AppendLine();
        foreach (var (name, asked, u, answered) in used)
        {
            var model = asked is null ? "" : $" ({asked})";
            report.AppendLine(Invariant(
                $"- {name}{model}: {u.InputTokens:N0} input tokens ({u.CacheReadTokens:N0} from cache, {u.CacheWriteTokens:N0} written to cache), {u.OutputTokens:N0} output tokens{AnsweredBy(asked, answered)}"));
        }
    }

    // A refusal fallback re-serves the call with another model; the coach should know whose answer the section shows.
    private static string AnsweredBy(string? asked, string? answered) =>
        answered is not null && asked is not null && !string.Equals(answered, asked, StringComparison.Ordinal)
            ? $"; answered by {answered} (refusal fallback)"
            : "";

    // Model text could contain line breaks, which would break the Markdown list.
    private static string OneLine(string text) => string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string Percent(double? share) =>
        share is { } value ? (value * 100).ToString("0.0", CultureInfo.InvariantCulture) + " %" : "–";

    private static string Timestamp(double? seconds)
    {
        if (seconds is not { } value)
        {
            return "--:--";
        }

        var time = TimeSpan.FromSeconds(value);
        var format = time.TotalHours >= 1 ? @"h\:mm\:ss\.f" : @"mm\:ss\.f";
        return time.ToString(format, CultureInfo.InvariantCulture);
    }

    // A '|' in a name would break the table row.
    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal);
}
