# 0008 — Coach attestation of team consent

**Status:** Accepted (2026-10-24)

**Context:** Some teams agree to coaching analysis outside Huddlefield, for example in a signed coaching agreement
between the coach and the organisation. Asking each member to sign Huddlefield's own form again then adds friction
without adding information. Rule 5 still requires consent per person and per scope, checked in code.
architecture.md (Consent, decided 2026-10-19) calls coach attestation the weakest evidence level and asks for its
own ADR. Consent records are append-only, and the newest one counts (M3 Step 4a).

**Decision:** `huddlefield consent attest --team <t> --scopes <list> --source "<agreement and date>" --person <p>…
--members-informed [--file <agreement>] [--date]` adds one `coach_attested` record per named person. The record
holds who attested, when, the scopes, the source text (in `statement`, so no migration is needed), and the
agreement file's hash and copy when one is given. The coach names every person covered; there is no "all"
switch. A person's own choice always wins: attestation is recorded only for a person with no consent record yet,
or whose newest record is itself coach-attested. Anyone whose newest record is their own signed form, verbal
consent or withdrawal is skipped and listed. `--members-informed` is required: by passing it, the coach confirms
they have told each member that Huddlefield analyses them under that agreement, and how to withdraw. Unknown
speakers are never covered. Withdrawal works per person as for any other consent. Wherever coach-attested
consent is shown, it is labelled as the weakest evidence, together with its source: in `consent list` now, and in
the report footer from Step 5. It is flagged for the privacy-lawyer review.

**Alternatives considered:**
- Attest everyone in the workspace (`--all`): easy to cover someone the agreement doesn't (a new hire, a guest).
- Let attestation override any record ("newest wins"): a coach could silently undo a member's own withdrawal or
  narrower choice.
- Skip only withdrawals: a member's narrower signed choice could still be widened by the coach.
- A printed reminder, or an interactive prompt, instead of `--members-informed`: nothing would show the coach
  informed anyone, and prompts are hard to test and script (as in ADR 0007).
- A new `source` column (migration 0003): a clearer schema, but a migration for one text field.
- Require each member's own form or verbal consent: strongest, but ignores agreements that already exist.

**Consequences:** Teams under an existing agreement can be analysed after one command, and the per-person check
and withdrawal in Step 5 work unchanged. The evidence is weak: the people covered confirm nothing in Huddlefield,
so the coach's `--members-informed` confirmation and the source text are the only proof. `statement` now means
three things by method (verbal: what was said; withdrawal: the coach's note; coach-attested: the source), which
the shipped 0002 header does not say. The skip check and the writes share one transaction, so a withdrawal
recorded meanwhile wins. If everyone named is skipped, nothing is recorded and the command still succeeds; an
agreement file copied before that decision stays, named by its hash, because it may also be an earlier record's
proof. Watch: a later agreement can re-attest only coach-attested people; anyone
who made their own choice must change it themselves. The legal sufficiency of this path must be reviewed before
any paid use.

**Exam link:** Agentic architecture — a decision that affects several people stays with an accountable human, is
recorded per person with its provenance, and never overrides a person's own choice.
