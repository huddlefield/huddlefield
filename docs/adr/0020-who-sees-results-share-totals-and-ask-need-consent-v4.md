# 0020 — Who sees results: team averages need their own consent, and `ask` needs form v4

**Status:** Accepted (2026-12-27). Amends ADR 0013 and 0019 (which consent form a client of the MCP server needs).

**Context:** Whoever pays for coaching asks what it shows. Until now nothing could be shared safely: every report names people,
and consent form v3 doesn't say who sees results. Totals are not harmless by themselves: in a small meeting, someone who
was there can subtract their own part. Form v3 also speaks only of a Claude app whose conversations the coach can
delete, while `huddlefield ask` sends the same numbers through the API and leaves no conversation to delete.

**Decision:** Consent form v4 says who sees results: those that name a person stay with the coach, and a report of team
averages may go to the people the form names. The report needs a new scope, `share_totals`, from everyone who spoke
in a meeting, accepted only on form v4 or later (the CLI refuses it on an earlier one). A coach
can't attest it (ADR 0008): the form says each person agreed, and an outside agreement is often with the very people who would get the report. It covers only meetings with at least
5 people, all still stored, and a period with at least 3 such meetings; it holds averages only, with no names,
pseudonyms, shares, highest or lowest values, lens results or meeting dates. Meetings left out are told to the coach on screen, never in the report.
`ask` shows only what people agreed to on form v4 or later, and names the people not covered before anything is sent.
Claude apps keep accepting v2, which describes them. `ConsentFormVersion` (Core) holds the first form that covers each use.

**Alternatives considered:**

| Option | Gain | Cost |
| --- | --- | --- |
| **Own scope, `share_totals` (chosen)** | A person can refuse without stopping the coach's analysis | A migration; one refusal leaves out every meeting that person spoke in |
| Sharing as part of `group` | No new scope | Every speaker needs `group`, so refusing would stop the whole analysis: hardly a free choice |
| `ask` keeps accepting v2 and v3 | Nobody agrees again | The form's promise that the coach can delete the conversations doesn't hold for `ask` |
| A minimum of 4 people | Smaller teams get a report | Fewer people to hide among |
| One row per meeting | Shows change over time | A date tells a manager who was there |

**Consequences:** Everyone needs a new record on v4 before their meetings count in the report or their numbers reach `ask`,
including people under a coach attestation, who for `share_totals` must agree themselves. `analyze` and `trend` still accept older forms. The minimums are in the form's
text, so lowering one needs a new form. Limits that stay: a report already handed over can't be recalled, and two reports
compared can show that a meeting dropped out. The Python assistant is a client of `huddlefield mcp`, which can't tell it
from a Claude app, so it still accepts v2; it isn't released (ADR 0019). The v4 text is a sample until a privacy lawyer has checked it.

**Exam link:** none; this is a privacy and consent decision, not a Claude-specific one.
