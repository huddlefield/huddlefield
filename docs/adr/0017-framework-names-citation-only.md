# 0017 — Framework names only in citations

**Status:** Accepted (2026-12-23)

**Context:** M8 makes the project public. The `kantor` lens used an author's name as its id, in its report heading and
in its pattern ids, and the pattern and playbook names ("courteous compliance", "disabled bystander", …) were that
author's terms. Huddlefield is independent of the author and of The Kantor Institute, and its own names should make
that plain: a citation credits the source, while a lens id or heading names a feature of this tool. The SYMLOG
lens was already renamed to `interaction-field` for the same reason.

**Decision:** Kantor's name appears in shipped data only in the `framework` and `citation` fields, as "after Kantor
(2012)" with a "not affiliated with" note. The lens is `action-modes` (version 3). The patterns are
`action-modes.untested_agreement`, `.proposal_objection_loop`, `.unanswered_proposals` and `.passed_over_observation`;
the two playbook entries take the matching names (version 2). Detection rules, thresholds, code definitions and remedies
don't change. `FrameworkNamesTests` fails if an old name returns to `lenses/`, `playbook/`, `synthesis/` or a detector.
Older ADRs, the learning log and finished plan items keep the old names.

**Alternatives considered:**

| Choice | Option | Gain | Cost |
| --- | --- | --- | --- |
| Names | Keep them, add a disclaimer | No code change | The tool's own features keep another author's terms |
| Stored ids | No migration | No code for data nobody is known to have | Old `kantor` runs stay as their own trend series that no new run replaces; the MCP server withholds their findings and counts them in `not_shown_consent`; suggestions from the two renamed entries, open or already checked, are closed for good at the next `analyze` |
| Stored ids | **Migration 0010 that renames ids (chosen)** | The first version 3 run replaces the old trend series, and the MCP server shows the old findings | A permanent migration; the entries' new version still closes their suggestions, so an earlier improved, unchanged or worse outcome is lost |
| Stored ids | Alias in code | No store change | Two names for one lens in every reader |
| Act codes | **Keep move, follow, oppose, bystand (chosen)** | Fixtures, trends and the eval baseline stay valid | Someone may still recognise the model by its four verbs |
| Act codes | Rename them too | Furthest from the source | New prompt, fixtures and paid recordings; the plain verbs are hard to better |
| Assistant recording | **Replace the lens name in it (chosen)** | Free; the replay test keeps working | No longer word for word what the model said; the README says so |
| Assistant recording | Record again | Verbatim | Paid; a new answer to review |

**Consequences:** Migration 0010 renames the stored lens and detector ids the first time a CLI command opens the store; until
then the MCP server reports an older schema. Old runs keep their version (2), so the first version 3 run starts a new
trend series that replaces theirs. Suggestions keep the old entry id, and the next `analyze` closes them, open or already checked (an improved, unchanged or worse outcome becomes closed). The lens prompt, playbook and synthesis text change, so the eval gate's input hash changes and one paid
gate run is needed before the next tag. `--lens kantor` is now an unknown lens, and the error lists the available ones.
Matches are ordered by entry id, and `--suggest` covers the first two, so `low-speaking-share` now comes before both
pattern entries (`courteous-compliance` used to come first), and a pattern match is left out when two people match it. The synthesis goes to version 4. The selection prompt stays
at version 1, an exception to "bump on any prompt change": only the entry id in its example changed, and the gate can
compare with the committed baseline only at the same version, so a bump would need a new paid baseline. The gate run
checks the changed prompt. A plain selection eval resumes by version, so give it a new `--variant`: the existing
`baseline` results folder holds answers to the old prompt. A new lens or playbook entry follows the same rule: neutral ids and names, the source in the
citation.

**Exam link:** Prompt engineering and evaluation — a rename in a prompt is a prompt change: bump the version and run the
evals again, even when the definitions stay the same.
