# Huddlefield — Architecture Sketch

Exported from the shared doc on 2026-10-10. This file is the copy Claude Code reads; edit it here
going forward and keep the shared doc for discussion only.
Diagrams are Mermaid (GitHub renders them; Claude Code reads them as text).

## Overview

Huddlefield (working name) turns a conversation transcript into a theory-grounded report on how the group interacted. It does this through pluggable psychology and sociology "lenses". v1 targets coaches and facilitators who review sessions they ran, with the participants' consent. Across sessions it tracks how each person and each pair interact, suggests specific changes, and checks next time whether they worked.

**Shape:**

- A .NET 10 core that runs as a fixed pipeline.
- One Python module built on the Claude Agent SDK for open-ended questions across sessions.
- An MCP server so any Claude client can use the lenses.
- Open core on GitHub. The hosted tier and Teams connector run on Azure.

**Design principles:**

- **Workflow before agent.** The analysis is a deterministic pipeline: ingest, normalize, run lenses, aggregate, report. Code controls the order. Claude is called for bounded, schema-checked judgments. An agent loop appears only where the task is genuinely open-ended.
- **Text only, no biometrics.** Audio becomes a transcript before analysis. Prosody, tone of voice and facial cues are never used. This keeps the product out of the EU AI Act's workplace emotion-recognition ban.
- **Roles, not personalities.** Lenses describe the roles people play in conversation (action modes, interaction-field positions) and the patterns between them. A label describes behaviour over a set of sessions. It is never a fixed personality type and never a diagnosis.
- **Evidence or it didn't happen.** Every finding cites utterance IDs. Findings without valid citations are dropped in code.
- **Claude-first, pluggable.** Claude is the default model, behind `IChatClient`. A local model can stand in for privacy-sensitive users, with lower quality expected.
- **Local-first data.** The CLI never sends anything except the redacted lens prompts to the model provider.

## Inputs

Every input is turned into one normalized transcript before any lens sees it. Lenses never parse raw files.

| Input | Source | Adapter | Notes |
| --- | --- | --- | --- |
| WebVTT (.vtt) | Teams, Zoom, Meet exports | `VttAdapter` | Speaker in `<v Name>` tags; timestamps per cue |
| SRT (.srt) | Generic captioning | `SrtAdapter` | Speaker often missing → per-speaker lenses degrade |
| DOCX transcript | Teams "Download as .docx" | `DocxAdapter` (OpenXML SDK) | Name + time header per turn |
| Plain text / Markdown | Pasted notes, Otter, Fireflies | `TextAdapter` | `Name: text` or `[Name]` prefixes |
| JSON | Otter/Fireflies/AssemblyAI exports | `JsonAdapter` | Mapping profile per vendor |
| Audio (.wav, .m4a, .mp3) | Local recording | `WhisperAdapter` | Local whisper.cpp + diarization → text, audio discarded |
| Microsoft Graph | Teams meeting transcripts (hosted tier) | `GraphTranscriptConnector` | App permissions, tenant admin consent, Entra ID auth |
| Chat logs | Teams/Slack channel export | `ChatAdapter` (v2) | Asynchronous: no timing lenses |

**Normalized schema (`Session`):**

- `session`: id, title, start time, source, language, consent flag, facilitator id.
- `participants[]`: pseudonym (`P1`, `P2`…), conversation role (facilitator, member, observer), org position entered by the coach (team lead, peer, new hire), and an optional self-reported profile (e.g. DISC) entered by the participant. A person keeps the same pseudonym across every session of a team. Real names live only in a local mapping table.
- `utterances[]`: id (`u0042`), participant, start/end seconds (nullable), text, and an `overlap` flag when timing shows interruption.
- `meta`: duration, word counts, and adapter warnings (e.g. "no speaker labels").

The consent flag is required. The CLI refuses to analyze a session without it, and the report header records it.

## Application architecture

The core is a seven-step .NET 10 pipeline. Claude is called at two points only, the lens calls and the synthesis, and both see only redacted text.

```mermaid
flowchart TB
  subgraph local["Your machine or tenant (.NET 10 core)"]
    A["Inputs: VTT, SRT, DOCX, text, JSON, audio, Teams via Graph"] --> B["Ingest adapters: everything becomes one Session"]
    B --> C["Redact and pseudonymize: names become P1..Pn; reverse map never leaves"]
    C --> D["Lens engine: C# metrics, then one Claude call per lens, in parallel"]
    D --> E["Validate: schema and evidence-ID checks; one retry, then inconclusive"]
    E --> F["Synthesize and report: real names restored here"]
    F --> G[("Store and MCP server: SQLite or Azure SQL")]
  end
  subgraph provider["Model provider (outside your boundary)"]
    CL["Claude API: Haiku, Sonnet or Opus 5.5"]
    LM["Local model (optional, same IChatClient)"]
  end
  D -- "redacted text" --> CL
  CL -- "findings" --> D
  F -- "lens outputs" --> CL
```

Everything inside the local boundary runs on the coach's machine or in the customer's tenant. The Python assistant, Claude Desktop and Claude Code reach stored results only through the MCP server, never by reading the store directly (their setup denies the store's folder to their file tools; ADR 0013). `huddlefield ask` does the same inside the CLI's own process, and reads people and consent from the store for the coach's screen only (ADR 0019). The Python assistant also calls the CLI's `people list` and `consent list`, only to change names to pseudonyms and back locally and to notice a consent change between questions. Each step maps to one project under `src/` (see Repo layout).

**Component interactions**

```mermaid
flowchart LR
  CLI["huddlefield CLI"] --> CORE
  API["Huddlefield.Api (upload, hosted UI)"] --> CORE
  MCP["Huddlefield.Mcp (tools for Claude apps)"] --> CORE
  PY["Python assistant (Agent SDK)"] -- "MCP only" --> MCP
  ASK["huddlefield ask (.NET)"] -- "MCP in process" --> MCP
  subgraph CORE["Pipeline: Huddlefield.Core orchestrates"]
    I[Ingest] --> P[Privacy] --> L[Lens engine] --> V[Validation] --> PR[Profile service] --> PB[Playbook engine] --> R[Reports]
  end
  L --> LLM["Huddlefield.Llm: IChatClient, caching, batches, retries"]
  PB --> LLM
  ASK --> LLM
  LLM --> CL["Claude API or local model"]
  PR --> S[("Store")]
  R --> S
  MCP -. "reads trends" .-> S
```

The CLI, API and MCP server all hand work to the same orchestrator. The Python assistant never touches the pipeline directly; it goes through MCP. Three components need Claude: the Lens engine, the Playbook engine and `huddlefield ask`. All go through Huddlefield.Llm, which is the single place where caching, batching, retries and provider switching live.

## Lens modules

A lens is a folder, not a code change. It has a manifest, a prompt, an output schema and test fixtures. Each one splits into a deterministic part (computed in C#) and a judgment part (asked of Claude).

**Folder layout:**

```
lenses/turn-taking/
  lens.json         # id, version, theory + citation, inputs needed, model tier, chunking
  metrics.cs        # planned: per-lens deterministic metrics (not supported yet, ADR 0005)
  prompt.md         # system prompt: role, framework definitions, rules, few-shot examples
  schema.json       # JSON Schema for the structured output
  fixtures/         # sample transcripts + expected labels for evals
```

**Contract (ADR 0005): a lens is a `LensDefinition`, run by one generic runner.** M4 extended it: report views and pattern detectors (ADR 0009), `"findings": "replies"` (two participants and a code-checked target), per-lens `chunking` with an all-or-nothing merge, and parallel calls; ADR 0005 itself predates these, and an ADR recording them is M5 Step 0.

- `LensDefinition` (Core): id, model, effort, system prompt, output schema and `LensRequirements` (needs timestamps, minimum duration), loaded from the lens folder. Lenses that can't run are skipped with a reason.
- `ILensRunner` (Core interface, implemented by `LensRunner` in Huddlefield.Llm): builds the request from the lens and the `RedactedSession`, forces structured output, validates the schema in code, retries once, and returns typed `LensFinding`s or "inconclusive". An API call that still fails after the SDK's retries (429, 5xx including 529, connection errors and timeouts; `ChatClientFactory.MaxRetries`) returns "failed" with the HTTP status only, never the error body, and says whether a later run can help (an overload, rate limit, outage or timeout) or something must be fixed first (a rejected key, an unknown model, a refused request); a cancellation stops the run. Each attempt has a 10-minute limit, which `DefaultMaxOutputTokens` (16k) is sized for.
- `AnalysisPipeline` (Core): runs the fixed order, makes the lens calls in parallel (at most `MaxParallelLensCalls`, 4, at once; one runner for all; results keep the lens order), drops findings that cite unknown utterance IDs or pseudonyms, and re-identifies the rest through `IReidentifier` (implemented by Privacy's `PseudonymMap`).
- Deterministic metrics (talk share, turns, overlaps, questions) are computed once by the pipeline for every session; per-lens metrics and sending metrics to the model come when a lens needs them.

**Structured output:** each lens call requests structured output (`output_config.format`) with the lens's schema.json, so the whole response must match it (ADR 0004; forced `tool_choice` is rejected by Sonnet 5.5 and Opus 5.5). Constraints the API can't enforce (`maxLength`, `minimum`…) are moved into field descriptions by the SDK before sending and checked in code by `LensRunner`'s own validator, which accepts only the keyword subset in the lens-authoring skill (ADR 0004 update). The output mode lives only in `LensRunner`. Each finding carries a code from the framework, the utterance IDs as evidence, a short rationale, and a confidence level (low/medium/high). A validation failure triggers one retry that includes the specific error. A second failure marks the lens "inconclusive"; the run does not loop forever.

**Starter lenses for coaches and facilitators:**

| Lens | Framework | Deterministic part | Claude's part |
| --- | --- | --- | --- |
| Turn-taking and airtime | Conversation analysis | Talk share, turns, overlaps, gaps | Who gets cut off, who yields the floor |
| Interaction process | Bales IPA (12 categories) | Category counts per person | Classify each utterance into a category |
| Questioning | Open/closed, coaching question types | Question count per person | Question type, follow-up quality |
| Psychological safety signals | Edmondson's construct (observable behaviours only) | — | Admitting mistakes, asking for help, dissent and how it's received |
| Conflict handling | Thomas–Kilmann modes (as observed) | — | Mode per disagreement episode |
| Facilitator moves | Group facilitation practice | Facilitator share of talk | Summarizing, inviting quieter voices, redirecting |
| Conversation roles | Action modes (move, follow, oppose, bystand), after Kantor (2012; not affiliated with The Kantor Institute; ADR 0017) | Act shares per person, sequences between people, stuck patterns (named detectors, ADR 0009) | Code each utterance's act; in synthesis, describe the detected stuck patterns |
| Group position | Interaction field, after Bales & Cohen's SYMLOG (1979; not affiliated with SYMLOG Consulting Group): taking or yielding the floor (U–D), including or excluding (P–N), towards or away from the task (F–B) | Position per person from coded acts | Code each utterance's direction on the three dimensions (27 codes, AVE for neutral) |
| Reply relations | Informed by adjacency pairs (Schegloff & Sacks 1973; Schegloff 2007) and Mercer's exploratory talk (1995); the codes are Huddlefield's own | Replies per ordered pair, unanswered questions | Code each reply (builds on, agrees, challenges, dismisses, ignores) and the earlier utterance it responds to |

The orchestrator runs lenses in parallel because they are independent. A synthesis step then reads only the lens outputs, not the transcript, and writes a short cited summary (ADR 0010: 1–5 observations, not a narrative).

**Report views and patterns (ADR 0009):** each lens's report section is built from views it declares in `lens.json` (`code_table`, `finding_list`, `sequence_patterns`, `position_plot`, `reply_matrix`); without any, it gets the code table and finding list. Stuck patterns are found by named detectors in code that a lens opts into; the model never detects a pattern, and synthesis only describes the ones found, tied to their evidence.

- **Act order:** detectors and the `sequence_patterns` view read the kept findings in transcript order of the utterance each one codes. Uncoded utterances (bare acknowledgements) are not acts, so they don't break a sequence.
- **Action-mode detectors (M4 Step 3), thresholds as constants in `ActionModePatterns`:**
  - *Untested agreement:* at least 6 acts in a row that are only moves and follows, with at least 2 of each.
  - *Proposal-objection loop:* at least 4 acts in a row alternating move and oppose.
  - *Unanswered proposals:* at least 3 moves in a row that no act follows or opposes (no finding cites them).
  - *Passed-over observation:* a bystand no act cites, with the same stuck shape (moves and follows, or alternating moves and opposes) for at least 3 acts on each side.
  - Each pattern needs at least 2 people speaking in it. Patterns may overlap: a passed-over observation usually sits inside the untested-agreement or proposal-objection runs around it, and the report lists each.
  - Covert opposition is left out: it mostly happens off the record, and the name implies hidden intent (rule 4).
- **Where they show:** patterns are computed in `AnalysisPipeline` after the evidence and wording checks and shown in the report. They are stored with their lens run (`detected_pattern`, migration 0006; M5 Step 2): detector id, utterance ids and who spoke in it, no text. `lens_run.patterns_complete` tells "none found" (1) from "not all stored" (0, left out by consent or deleted by a withdrawal) and "never looked" (NULL), since runs stored before 0006 aren't re-detected (stored findings don't keep the full act order). Group trends over them are a later step.
- **Interaction-field positions (M4 Step 4b, `position_plot`):** computed in code (`InteractionField`) from the kept findings. Per person and dimension, the net share is (acts towards U, P or F − acts towards D, N or B) / the person's coded acts, from −100 % to +100 %; AVE and neutral dimensions count as acts with no lean. Every kept act counts once, whatever its confidence, as in Bales & Cohen's act-by-act scoring, where strength shows as frequency.
  - Under 5 acts (`InteractionField.FewestActs`) a position is shown as *tentative* and left out of the chart; a person with no coded acts gets no position. Silence is not scored as yielding the floor: talk share stays in the turn-taking table.
  - The report shows a table with the counts behind each number, then a Mermaid `quadrantChart` of including and on task (the floor in each label), which draws where Markdown supports Mermaid.
  - Positions are not stored: trends recompute them from stored findings, which also lets a later trend pool a quiet person's acts across sessions.
- **Reply relations (M4 Step 5a, `reply_matrix`):** the lens declares `"findings": "replies"`, so the pipeline keeps a finding only if its second evidence is an earlier utterance by someone else and its participants are exactly [replier, target's speaker]; who replied to whom comes from code, not from the model (rule 3).
  - `ignores` cites the bid (question, proposal or request) right before it that it does not take up; after a bid an answer is due, so its absence counts (conditional relevance).
  - The view shows replies per ordered pair and code (`ReplyRelations`), then the questions (text with '?', as in turn-taking) that no reply took up; an ignored question stays unanswered.
  - The lens needs `pairs` consent from every speaker: one person without it skips the lens for the whole session, while turn-taking and other lenses still run.
  - Stored findings keep their participants' order (`finding_participant.participant_index`, migration 0005; Step 5b): 0 is the replier, 1 the target. Reply counts per ordered pair and code are read from them, so the codes stay lens data and a withdrawal or merge needs no extra step; findings stored before 0005 have no order and aren't counted. Person trends count only findings about one person, so a reply is never the act of the person replied to.

## People, pairs and trends

Huddlefield types the role a person plays in conversation, then explains it with their position and suggests what to do. It never infers personality.

Three reasons drive this:

- Personality inferred from a few transcripts is unreliable, because people behave differently by topic and audience.
- Labelling coworkers' traits is profiling. In the EU, AI that evaluates workers' behaviour or traits is a high-risk category.
- Role-based frameworks come with their own remedies, which is what the coach actually needs.

**How a person's profile is built:**

| Layer | Source | Example |
| --- | --- | --- |
| Conversation role | Action-modes lens, coded per utterance | 61% move, 3% bystand over 4 sessions |
| Group position | Interaction-field lens | Mostly takes the floor, including, strongly on task |
| Org position | Entered by the coach | Team lead; manager of P2 and P3 |
| Self-reported profile | Entered by the participant, optional | DISC: high D (context only, never inferred) |
| Behaviour metrics | Code (no LLM) | Talk share, interruptions given/received, questions asked |

**Pair model:** every ordered pair (P1→P3) accumulates the following per session:

- Interruptions
- Replies, classified as builds-on, agrees, challenges, dismisses or ignores
- Unanswered turns
- Action-mode sequences between the two (e.g. P3 opposes, then P1 moves again without acknowledging)

The session's interaction network is drawn as people connected by arrows. Thickness shows frequency and colour shows reply type.

**Trends:**

- The store keeps one row per person per session and one per pair per session. Trends come from those stored numbers, read in SQL and evaluated by rules in code; never by Claude.
- **Trend rules (M3 Step 7):** a condition (talk share well above or below an even share, interrupting or being interrupted often, most coded acts of one code) is checked per stored session. It is a *pattern* when it held in each of the person's latest 3 or more consecutive sessions and *emerging* in the latest 1–2, so a pattern ends as soon as the behaviour changes. Act mixes compare only runs of the person's latest lens version and the model that answered it (M4 Step 2), over the sessions coded that way ("coded sessions in a row"); the line names both. Runs stored before migration 0004 count under the requested model. Personal trends need `role_profile` consent. The even share is 1 / the session's head count (`session.people`, migration 0008: the transcript's speakers when it was analysed), so a later withdrawal doesn't change it; sessions stored before 0008 keep the count they had at the upgrade.
- A label only appears when the pattern holds across a minimum number of sessions (default 3). Until then it is shown as "emerging".
- Cross-session synthesis reads stored findings and metrics, never old transcripts. That keeps context small and means old transcripts can be deleted after analysis.

**Model change:** a new `Profile` service in `Huddlefield.Core` and two tables (`person_session`, `pair_session`). The MCP server may later gain `get_person_trend` and `get_pair_trend` tools; in M6 `compare_sessions` covers a person's trend, and a pair tool waits for the `pairs` consent decision (ADR 0013).

## Suggestions playbook

Claude selects remedies from a curated playbook, never from its own imagination. Each suggestion comes with a measurable check for the next session.

**Playbook entries** live in `playbook/<entry-id>.json`, checked against `playbook/entry.schema.json` at load, versioned and reviewed like a lens (ADR 0012). Each entry has:

- `id` and `version`, stored with every suggestion made from it.
- `trigger`: a machine-checkable condition over what code already computes, with thresholds and a minimum session count. It has exactly one subject, which is the entry's scope: `person` (turn-taking metrics such as `speaking_share_vs_even`, and lens code shares) or `group` (detected patterns, at least a count per session). All conditions must hold in each of the latest `sessions` sessions where all of them can be evaluated; a session where one can't (no timing, the lens not run at its latest version and model, patterns never looked for) is skipped. Example: `action-modes.untested_agreement` at least once per session in the latest 2 sessions. Two-subject triggers ("move share for the person with formal authority, plus follow share for everyone else") are not expressible yet.
- `name` and framework source, e.g. "Untested agreement" (action modes, after Kantor).
- `remedies[]`: concrete actions with a stable id and an audience. Examples: hold the proposal until two others have spoken; rotate a named bystander; ask "What would make this fail?" before deciding.
- `success_check`: one of the trigger's own conditions (a metric or lens code for a person entry, a pattern count for a group entry), a direction away from it and a target strictly past its threshold, met inclusively. The next session is checked only where that condition is evaluable, with its minimum coded acts; a pattern check needs the session's patterns complete, since a partial count is only a lower bound.

The remedy-selection call is configured like the synthesis, in `playbook/selection/` (prompt, schema, model tier, version).

**How it runs:**

1. Code matches trends against playbook triggers (`PlaybookMatcher`, after the session is stored). This step is deterministic, so the same data always flags the same patterns. The session just analysed must be one of the matched sessions, with lens evidence only from lenses that completed in this run, so a suggestion is always about today's meeting and a run without the lens doesn't re-flag an old streak. A pattern count from a lens run whose patterns weren't all stored is a lower bound: it can show "at least n" but not "fewer". All matches go to step 2, which applies the cap.
2. Only with `analyze --suggest` (the call is paid), for at most two matches per run in matcher order (entry id, then person; a match with nothing to cite is skipped without using a place, and the rest are listed as not suggested this run), Claude receives the playbook entry and the bounded, pseudonymized evidence that triggered it (`RemedySelection.BuildInput`). It picks the best one or two remedies for this team and explains why in plain language, with cited utterance IDs, as forced structured output (one retry, then "inconclusive"); the call's schema lists the entry's remedy ids and the sent line ids, so a wrong id is retried with the error. The evidence is how many sessions matched, this meeting's values (never earlier sessions' numbers: rule 2) and redacted lines of the meeting just analysed (earlier transcripts aren't stored): for a metric, up to 20 of the person's utterances, evenly spaced, each with the line before it only when a lens completed this run (then everyone granted that lens's scope; otherwise only the person's own words go out, rule 5); for a lens code, the evidence of up to 10 of the person's findings with that code from this run; for a group pattern, up to 3 of this run's patterns of the detector, 6 lines each. Findings' rationale is never sent. Without lines to cite there is no call. A match whose entry already has an open suggestion for the same subject (or the group) from another meeting, any entry version, is not suggested again and uses no place (`SuggestionStore.FindOpenAsync`); once step 4 has checked it, the entry can be suggested again.
3. Validation checks that one or two distinct remedy IDs all exist in the entry, every evidence ID was in the input, every pseudonym in the text is in the meeting or in a cited line (an absent workspace person is mentioned, as in the synthesis), and the text passes the wording check (rule 4); any other answer is dropped whole (`RemedySelection.KeepSupported`). The explanation is shown with names restored but never stored. A kept answer is stored as ids only (`SuggestionStore.SaveAsync`, migration 0007): entry id and version, remedy ids, evidence ids, the target person (none for a group entry), selection version and models, status `open`; it names the target and the speakers of the cited lines, so a withdrawal by any of them deletes it and a merge moves it. Before storing, the save checks consent again in its transaction: nothing is stored if someone it names withdrew or the target no longer grants `suggestions_about_me` and `role_profile`. A `--suggest` re-run of the same file replaces that meeting's open suggestion for the same entry and subject only when the new answer is kept; one already checked is kept as it is. A failed, dropped or skipped suggestion is a note, stores nothing and never fails the run.
4. Every `analyze` with a workspace (no `--suggest` needed, no model, free) evaluates each stored suggestion that is not closed, before matching, so a checked one no longer blocks a new one (M5 Step 6, `SuggestionCheck` in Core, `CheckStep` in the CLI):
   - The baseline is the check's measure in the suggestion's own session, read again from the stored data. The check session is the first later stored session where the measure can be evaluated like for like: for a lens code, a run of the baseline run's lens version and model with the trigger's minimum acts; for a pattern, a run of the baseline's lens, version and model with its full count (patterns complete, none left out by consent). A pattern baseline may itself be a lower bound, as the matcher allows; then worse is decided only where the bound proves it. A group suggestion is checked on the lens the matcher counted its pattern from (stored with it, migration 0009); if that lens isn't loaded, nothing is decided. A suggestion stored before 0009 tries each lens that looked for the pattern in the baseline session in id order, and the first with a check session decides.
   - Improved: the target is met (inclusive). Worse: strictly further the wrong way than the baseline. Unchanged: anything else.
   - Closed (ended without a result): the entry is gone or at another version (the check comes from the entry version), or the lens's latest run has another version or model than the baseline's, so no later session can be compared. Closed is final: it is not evaluated again, and a re-run of that meeting with `--suggest` may store a new suggestion in its place. A changed entry closes a person's suggestion even without their consent, since that reads no data. Without a check session it stays open.
   - Consent (rule 5), as for matching: a person check reads the target's trend only while they grant `suggestions_about_me` and `role_profile`, and a pattern counts only when all its people grant `group`. When consent or deleted data leaves the baseline without a value, the status is left as it is.
   - It is evaluated again on every run, so a re-run or deleted check session changes the outcome (back to open when no check session is left). Only a changed status is stored; nothing else is stored.
5. The report's coach-only **Suggestions** section (M5 Step 7, `MarkdownReport.RenderSuggestions`) sits above the consent footer, so the playbook steps run before the report is written. It has up to three parts: *New this run* (each kept suggestion: entry name and version, the subject, the chosen remedies' actions from the entry, the explanation with names restored, the cited lines as timestamps, and the entry's success check in words); *Last time's checks* (each check that changed this run, and the latest suggestion per entry for each person in this meeting or the team, made in an earlier meeting, with its status and baseline → value against the target); *Matched, not suggested* (each other match with its reason: no `--suggest`, the per-run cap, one still open, nothing to cite, or a failure noted on stderr). A person's check is shown only while their consent grants `suggestions_about_me` and `role_profile`; others are only counted ("1 earlier suggestion is not shown"), never named. There is no section when all three are empty. Failures and store problems stay notes on stderr.

**Who sees what (v1 default):**

- Suggestions go to the coach only, in the report's Suggestions section, which says so. The coach decides what to share.
- An entry that names one person runs only if that person's newest consent grants `suggestions_about_me` and `role_profile` (the trigger reads their trend across sessions); a group entry counts a stored pattern only if everyone in it currently grants `group`, and a session with a pattern left out that way has a partial count.
- A participant view (own suggestions plus the group picture) is a v2 option. It is gated on per-person consent.

**Wording rules (enforced in the prompt and checked in evals):**

- Describe behaviour, never character.
- Address the situation ("before decisions, invite opposition"), not blame ("Sarah suppresses dissent").

## Example output

This is an illustrative excerpt of a coach's report after a team's fourth session. Names, numbers and quotes are invented for the example.

**Person: Sarah (team lead)**

- **Role in conversation:** mostly *move* (61%), rarely *bystand* (3%), over 4 sessions. Position: mostly takes the floor, including, strongly on task.
- **Why it plays out this way:** as the manager of most of the room, her proposals tend to end discussion. Others mainly *follow* (Mark 70%). The report calls this "untested agreement": agreement on the surface, with doubts left unspoken.
- **Evidence:** 12:40, 23:15, 31:02 (Priya's objections not taken up), 34:10 (decision made with no opposing view raised).
- **Suggested:**
  1. Hold your proposal until two others have spoken.
  2. Before deciding, ask "What would make this fail?"
- **Check next session:** Sarah's move share below 45%, and at least one *oppose* acknowledged.

**Pair: Sarah → Priya**

| Session | Interruptions | Replies that build on Priya | Priya's points ignored |
| --- | --- | --- | --- |
| 1 | 4 | 0 | 3 |
| 2 | 3 | 1 | 2 |
| 3 | 1 | 3 | 1 |
| 4 | 1 | 3 | 1 |

- **Status of last suggestion** ("facilitator summarizes Priya's point before others respond"): improved, with interruptions down from 4 to 1.
- **Next:** keep the summary habit and invite Priya first on budget topics, where her objections cluster.

**Group:** the pattern is shifting from untested agreement toward open debate. Recommended focus for session 5 is rotating the bystander role.

Each report also ships as JSON (`report.json`) with every finding, evidence ID, remedy ID and check, so the coach's dashboard and the MCP tools read the same data.

The Markdown report is for people: it cites evidence as timestamps and never shows utterance IDs (`u0042`); those live only in `report.json`. Planned: short quotes for interruptions, showing the cut-off ending and the interrupting opening, e.g. `00:20.4 — Dana interrupted Priya ("…and that could—" → "Let's take that offline.")`.

## End-to-end use case

**Scenario:** a coach captured a team meeting transcript and wants a report on the conversation, with suggestions.

```mermaid
flowchart TB
  S1["1. Pick the team: huddlefield analyze standup.vtt --team 'Acme Product'"] --> S2["2. Match speakers: transcript labels to known people via saved aliases"]
  S2 --> S3["3. Check consent: every person, every scope the lenses need"]
  S3 --> S4["4. Analyze the session: redact, metrics, lens calls, validation"]
  S4 --> S5["5. Save results: findings, per-person and per-pair metrics"]
  S5 --> S6["6. Look back: did open suggestions' target metrics move?"]
  S6 --> S7["7. Suggest: trends matched to playbook; Claude picks and explains"]
  S7 --> S8["8. Report: coach reviews, flags wrong findings, chooses what to share"]
  S2 -. "close or unknown match" .-> C1{{"Coach confirms"}}
  S3 -. "consent missing" .-> C2{{"Stop or exclude"}}
  S4 <-- "redacted text only" --> CL["Claude API"]
  S7 <--> CL
```

1. **Pick the team.** The coach runs the CLI or uploads to the hosted app and chooses the workspace. Each coached team is a separate workspace.
2. **Match speakers.** Transcript labels are resolved to known people (see Data storage and identity). Close or unknown matches stop for the coach to confirm.
3. **Check consent.** Each person's consent is checked against the scopes each lens needs. Missing consent stops the run, or the person is excluded if the coach has enabled that.
4. **Analyze the session.** Redaction, deterministic metrics, lens calls to Claude and validation, as described in Data flow to the LLM.
5. **Save results.** Findings and the `person_session` and `pair_session` rows are written to the store.
6. **Look back.** Each stored suggestion that is not closed has its `success_check` evaluated against the stored sessions and is marked improved, unchanged or worse (or stays open, or closes); see "How it runs", step 4.
7. **Suggest.** Code matches trends to playbook triggers. Claude picks the best remedies for this team and explains them.
8. **Report.** The report covers this session, trends, last time's suggestions and their outcomes, and new suggestions. The coach can flag wrong findings, which feeds the evaluation set.

## Data storage and identity

History is kept as numbers and findings, not raw conversations. Full transcripts are deleted after a retention window; the trend data stays.

**Decisions:** the local store is a `Huddlefield.Store` project on Microsoft.Data.Sqlite with plain SQL (ADR 0006); pseudonyms are stable per workspace and identity is resolved in code plus coach confirmation (ADR 0007).

**Where it lives:**

- **v1, local:** one folder per coach (`~/.huddlefield/`) with `huddlefield.db` (SQLite) and a `transcripts/` folder.
- **Hosted:** Azure Canada Central, with Azure SQL for the tables and Blob Storage for transcripts and reports, separated per tenant.

**Retention:**

| Data | Kept | Why |
| --- | --- | --- |
| Workspace (team), people, aliases | Until deleted | Links people across sessions |
| Consent records and proof | Life of the workspace + audit period | Shows analysis was permitted |
| Per-person and per-pair metrics per session | Long term | Small numbers that power trends |
| Findings, suggestions, check results | Long term | History of what was tried and what worked |
| Short evidence quotes (one or two lines) | Planned (M4 or later); not stored today: findings keep utterance ids only | Old findings stay checkable |
| Full transcript | 30 days by default, configurable, then deleted | Most sensitive; only needed for reruns |

**Data model (core tables):**

| Table | Key fields | Notes |
| --- | --- | --- |
| `workspace` | id, name, next_pseudonym, coach_id, retention_days | One per coached team; the privacy boundary. Name unique ignoring case; `next_pseudonym` only grows, so a `P<n>` is never reused |
| `person` | id (GUID), workspace_id, display_name, pseudonym_number, org_position, self_profile | Pseudonym (`P1`, stored as 1) is fixed for the life of the workspace |
| `person_alias` | workspace_id, person_id, raw_label, source, entra_object_id | Every label the person has appeared under; one label names one person per workspace |
| `consent` | id, workspace_id, person_id, method, given_on, recorded_at, recorded_by, template_version, file_sha256, file_name, statement | Append-only; the newest record per person is current (see Consent, ADR 0008) |
| `consent_scope` | consent_id, scope | The scopes one record grants, one row each |
| `session` | id, workspace_id, transcript_sha256, source, held_on, totals, people, length_seconds, transcript_ref, deleted_at | Keyed by the transcript file's hash, so a re-run is the same session; the totals are anonymous team totals. `length_seconds` (migration 0012) includes pauses; NULL is unknown. `transcript_ref`/`deleted_at` come when transcripts are stored |
| `session_participant` | session_id, person_id, conversation_role | Who was in the room; until roles are recorded, `person_session` stands in for it |
| `person_session` | session_id, person_id, talk share, words, turns, interruptions, questions, … | One row per person per session; the action-mode mix and the interaction-field position are computed from `finding` |
| `pair_session` | session_id, from_person, to_person, interruptions | Ordered pairs (A→B differs from B→A); stored only when both consented to `pairs`. Reply counts per pair come from reply findings, not from this table |
| `lens_run` | session_id, lens_id, lens_version, model, answered_model, status, attempts, dropped counts, token usage, patterns_complete | One per lens per session, so trends stay comparable after a prompt or model change; no reason text (it can name people). `patterns_complete`: for a completed run with detectors, 1 when every pattern found is stored, 0 when some are missing; otherwise NULL |
| `finding` | id, session_id, lens_id, code, evidence_ids, confidence, participants (`finding_participant`, with each one's `participant_index`: a reply's replier 0, target 1), coach_flag (planned) | No rationale or quote text is stored; `code` is always one of the lens's enum codes |
| `detected_pattern` | id, session_id, lens_id, detector, utterance ids, participants (`detected_pattern_participant`, in order of first act) | Belongs to its lens run, so a re-run replaces it. Stored under the same consent filter as findings; a withdrawal deletes every pattern naming the person, a merge moves them. Readers check `group` consent (ADR 0012) |
| `suggestion` | id, workspace_id, session_id, person_id (target; NULL for a group entry), entry_id, entry_version, remedies, evidence, selection_version, model, answered_model, status, created_at | Status: open, improved, unchanged, worse, closed; the success check comes from the entry version; no explanation text is stored (ADR 0012, migration 0007) |
| `suggestion_participant` | suggestion_id, workspace_id, person_id | Everyone a suggestion names: the target and the speakers of the cited lines; withdrawal deletes every suggestion naming the person, merge moves the rows |

**How people are linked across sessions:** identity is resolved in code and confirmed by the coach. Claude never decides who someone is.

1. **Exact alias match** on a label seen before links automatically.
2. **Microsoft Graph source:** the Entra object ID matches exactly, even if the display name changes.
3. **Close match** ("S. Chen", "Chen, Sarah") is proposed to the coach for confirmation.
4. **Unknown label or "Speaker 2"** asks the coach to pick an existing person or create a new one. The answer is saved as a new alias.

**Rules:**

- People exist only inside one workspace. The same human coached in two client teams is two unrelated records.
- Duplicates can be merged. Their history combines and the older pseudonym is kept. A merge is refused while either person's newest consent is a withdrawal (the newest record would otherwise decide for them), or when both appear in the same stored session.
- Deleting a person removes their metrics, findings, aliases and consent proof. In past reports they become "former participant".

## Consent

Consent is per person, per workspace and per kind of analysis. It is recorded with proof and checked in code before every run.

**Scopes a person can agree to (granular, each yes or no):**

- `group`: counted in group-level patterns and metrics.
- `role_profile`: their own action-modes and interaction-field profile and trends.
- `pairs`: pair analysis with other participants.
- `suggestions_about_me`: suggestions that name them specifically.
- `transcript_retention`: their words kept for the retention window rather than deleted immediately.
- `share_totals`: their meetings included in team averages the coach gives to others, such as management. Only on form v4 or later, which names who gets them (ADR 0020). `huddlefield totals` (`TeamTotals` in Core) leaves out a meeting unless at least 5 people spoke, all are still stored, its length is known and each person agreed themselves; it needs 3 such meetings on different days, because a changed transcript file is stored as another meeting.

**How it's collected:**

- **Local v1:**
  - The coach runs `huddlefield consent new --person "Sarah Chen"`, which generates a plain-language consent form (PDF) from a versioned template.
  - The signed form is attached with `huddlefield consent record --file signed.pdf`.
  - The file's hash and the template version are stored.
- **Verbal consent:** the coach records an attestation (who, when, which scopes, what was said). It is weaker evidence and is labelled as such.
- **Coach attestation for a team (decided 2026-10-19, built in M3):** when consent was given outside Huddlefield, for example in a signed coaching agreement, the coach runs `huddlefield consent attest --team <name> --scopes <list> --source "<agreement and date>"`.
  - It creates one `coach-attested` consent record per named team member (who attested, when, which scopes, the source reference, and the file hash if a file is attached), so the per-person check and withdrawal work unchanged.
  - It covers named members only: an unknown speaker still stops the run. It grants only the scopes the coach ticks.
  - Unlike verbal consent (one person, recorded at the time), it covers several people at once on the strength of an outside document, so the people covered never confirm anything in Huddlefield. The coach must tell each member that Huddlefield analyses them under that agreement and how to withdraw; withdrawal works per person as for any other consent.
  - The report footer says consent was coach-attested and from which source. It is the weakest evidence level and is flagged for the privacy-lawyer review (ADR 0008).
  - A person's own choice always wins: attestation applies only to people with no consent record or an earlier coach-attested one, never over their own form, verbal consent or withdrawal (ADR 0008).
- **Hosted tier:** each participant gets a personal link. They read the form, tick scopes, and confirm by email verification or a Microsoft sign-in. Timestamp, IP and form version go to an audit log. They can return to the same link to change or withdraw consent.

**Since M3 Step 5:** `huddlefield analyze` checks the per-person records below before every run and needs the team's workspace; the `--consent-confirmed` stopgap (2026-10-20) is gone. The report footer lists the consent each person's analysis relied on.

**How it's enforced (in code, step 3 of the flow):**

- Every speaker needs `group` consent, because turn-taking counts everyone. An unknown or non-consenting speaker (no record, a withdrawal, or speech without a speaker label) stops the run.
- Each lens declares which scope it needs (`consent_scope`). If any speaker lacks it, that lens is skipped for the session, with nothing sent to the model for it, and the report says for whom.
- **Exclusion is deferred (decided 2026-10-24):** running a lens, or the whole analysis, for the others with a non-consenting speaker's turns replaced by "[non-participant]" is a possible later feature, not built. Pseudonymised text is still that person's speech, so it can't simply be sent; and with their turns blanked out the analysis of everyone else is less accurate (an "agreed with [non-participant]" can't be coded reliably). Until coaches need it, a meeting with such a speaker is not analysed.
- **Withdrawal:**
  - Future analysis of that person stops immediately. Consent is read once, at the start of each run, and checked again when its results are stored: a withdrawal recorded while a run is in progress (seconds to a minute) doesn't stop that run's report, which may still show the person, but nothing about them is stored from it. A withdrawal governs every later run and all stored history; it can't recall a report already printed.
  - Their stored history is deleted at once, in the same step as the withdrawal (M3 Step 6): their per-session numbers, pair rows with them, and every finding and detected pattern that names them, even one that also names someone else. Session totals stay as anonymous team totals.
- **Changed wording:** when the consent template changes materially, existing consents are marked for re-confirmation.
  Signed, verbal and attested records store the template whose wording was signed, read out or referred to
  (`--template`, required: no default, so an old form or agreement can't pick up newer wording). Template v2 (M7 Step 0) adds the coach's Claude app: the MCP server grants nothing for a record before v2,
  while `analyze` still honours it (ADR 0013). Template v4 (M8 Step 6c, ADR 0020) says who sees results and describes `huddlefield ask`, which shows only what people agreed to on v4 or later.

Alberta's PIPA, federal PIPEDA and GDPR in the EU all expect meaningful, informed consent. The exact wording and process should be reviewed by a privacy lawyer before any paid launch.

## Data flow to the LLM

Only pseudonymized, redacted transcript text and lens prompts cross the trust boundary to the model. Names, the pseudonym map, audio and metrics history stay local. The one exception is what the coach asks through the MCP server, from their own Claude app or with the assistant (`huddlefield ask`, or the Python one): stored numbers and codes, pseudonymized, each call checked against current consent (ADR 0013, 0019). They never enter a lens, synthesis or selection call. In the hosted tier, they stay in the customer's tenant store.

1. **Redact (local, no LLM).** Participant names become `P1…Pn`. Names and aliases of the workspace's other people, who didn't speak, become their own workspace pseudonym too (a name part shared with a speaker stays the speaker's; generic labels like "Speaker 4" are left alone); they are never participants. Regex and a local NER pass (Microsoft Presidio or similar) mask emails, phone numbers, organizations and places. The reverse map is kept in memory or in the local store and is never sent.
2. **Chunk (local, M4 Step 7).** A short session goes in whole. A long one is split per lens by `SessionChunks` on utterance boundaries: a chunk ends at lens.json `chunking.max_utterances` or at `max_tokens` (estimated, characters ÷ 4), whichever comes first. Every lens writes about one finding per utterance, so the output limit binds long before the context window does: a one-hour meeting (roughly 600–1,200 utterances, 15–20k input tokens) needs 40–80k output tokens per lens, so 150 utterances a chunk (about 10k output tokens, within the 16k limit) gives 4–8 chunks per lens. The `overlap_utterances` before a chunk stay inside `<transcript>` (where the prompts allow citing ids), each line marked `(context)`, with a fixed note in the user turn (not prompt.md, so caching and the lens version stay): read them and cite them as reply targets, but don't code them. In code, a finding that codes a context utterance is left out (expected overlap, not counted as a drop), and one citing any id its chunk wasn't sent is dropped and counted (rule 3). `ChunkResults` merges a lens's chunks all or nothing: any failed chunk fails the lens (worth a retry only if no chunk was inconclusive), otherwise any inconclusive one makes it inconclusive, naming the chunk ("Chunk 2 of 4 (u0151–u0300)") and counting the others, so stored results always cover the whole meeting; the answering model is the one that answered most chunks. Evidence, reply targets and patterns are then checked against the whole session. Every chunk of every lens goes through the one cap of 4 calls; each lens's first chunk goes first (later chunks read its prompt cache once it has answered; chunks running alongside it can't), and once a chunk stops, that lens's chunks not yet sent are skipped. A running "session so far" summary is not used yet (later: it would need chunks to run in order and an extra call each).
3. **Lens calls (Claude).** One Messages API call per lens per chunk:
   - The system prompt holds the lens definitions and few-shot examples. It is stable, so it is marked for **prompt caching**.
   - The user turn holds the transcript chunk in `<transcript>` tags plus the precomputed metrics.
   - Output is constrained to the lens schema with structured output (ADR 0004).
4. **Validate (local).** Schema check, evidence-ID check, retry once with the error. A lens whose API call failed (M4 Step 6) is reported as failed, isn't stored, so an earlier stored run of it stays; the other lenses still report and store. `analyze` exits with 2 when a later run can help and with 1 when something must be fixed first. A call that throws for any other reason cancels the calls still in flight.
5. **Synthesize (Claude, M4 Step 8, ADR 0010).** One call over the validated lens outputs only, when two or more lenses completed; it keeps context small and stops the summary inventing evidence. Code builds the input while results still carry pseudonyms: turn-taking numbers, each lens's code counts per person and in total (in full), positions as net shares with named poles, reply pairs (one row per pair of people), how many patterns each detector found, the first 10 of them, and a sample of findings with rationales (the first 6 acts of the first 3 patterns per detector, plus up to 3 per lens, person and code). Bounded by team size and these caps, however long the meeting; no call when nothing is citable. An act counts for everyone it names, a reply for its replier only; a lens whose consent scope is not `role_profile` or `pairs` contributes totals and pattern counts only, nothing per person. Lenses that gave no result go in as `not_completed` (id and status, no reason text) so the summary infers nothing from their absence. The model writes 1–5 observations (text ≤ 300 characters, people, cited utterance ids, an optional detected pattern) under `synthesis/schema.json`; code keeps only those citing ids it was sent, session pseudonyms and detected patterns, with allowed wording (rules 3 and 4), and counts the rest. Names come back for the lenses and the summary together, after it. The prompt, schema, model tier and version live in `synthesis/`; `--model` applies to it too. The summary is shown at the top of the report, labelled as model-written, and is never stored (model prose); a summary that fails is a note, not an exit code.
6. **Re-identify (local).** Pseudonyms are swapped back to names only in the rendered report, on the user's machine or tenant.

**Model tiers (configurable per lens in `lens.json`):** model ids live only in `lenses/models.json` (name, provider, id; M4 Step 2), so a new model is a reviewed data change. A lens's `model_tier` names a catalog entry; `analyze --model <name>` runs every lens of that run on another catalog entry, and only catalog names are accepted. The catalog's provider is limited to `anthropic`: the consent form names Claude, run by Anthropic, so another provider needs a new consent template and a privacy review first. Each stored lens run keeps the requested model and the model that answered (`lens_run.answered_model`, which differs when the server-side refusal fallback re-served the call); the report's usage line names both when they differ.

- Haiku 5.5: cheap classification lenses (Bales coding of each utterance) (running summaries of earlier chunks are a possible later step; M4 uses an overlap instead).
- Sonnet 5.5: the default for judgment lenses.
- Opus 5.5: optional for synthesis and hard lenses such as conflict episodes.

**Cost and throughput levers:**

- **Prompt caching** on lens system prompts reused across chunks and sessions. Measured on 2026-10-20 (action-modes lens, Sonnet 5.5, effort medium, 11-utterance fixture): of 2,680 input tokens, 2,317 were cached. Call 1 wrote them (about $0.013); call 2, seconds later, read them (about $0.008, roughly 40% cheaper). Output was about 640 tokens per call. The cached prefix is larger than prompt.md alone (about 1,100 tokens by size), so it likely also covers the output schema; that is an inference from the counts, not something checked.
- **Message Batches API** for non-urgent bulk runs, such as a coach re-analyzing a semester of sessions.
- **Parallel lens calls** (M4 Step 6): at most 4 at once in `AnalysisPipeline`; 429 and 529 responses are retried by the Anthropic SDK with exponential backoff (3 retries, 10 minutes per attempt).

**Provider abstraction:** the core talks to `Microsoft.Extensions.AI.IChatClient`. Implementations:

- The Anthropic C# SDK (`AsIChatClient`, default)
- Claude via Azure AI Foundry or Amazon Bedrock, for enterprises that need a specific cloud
- A local model through an OpenAI-compatible endpoint (Ollama), for the fully offline mode

Claude-only features (caching, forced tool use, batches) sit behind capability flags, so the engine degrades cleanly on other providers.

**Hosted tier extras:**

- Keys in Azure Key Vault and managed identity everywhere.
- Per-tenant storage containers and a configurable retention period, with deletion by default after the report is produced.
- An audit log of every model call, recording lens, model, token counts and hash of the payload. The audit log never stores the text.

## Agentic assistant and MCP server

The lenses are exposed once, as an MCP server. `huddlefield ask`, the Python assistant and any external Claude client reuse that server.

**MCP server (`Huddlefield.Mcp`, C#, official MCP C# SDK)**

Every MCP client is a Claude app, so everything a tool returns goes to a model; rule 2 covers tool results and rule 5 covers every call (ADR 0013).

- **Transports:** stdio only for now (Claude Desktop, Claude Code), started as `huddlefield mcp --team <name> [--db <path>]`. One server process serves one workspace, so no tool takes a team argument. Streamable HTTP for the hosted tier, behind Entra ID / OAuth, needs its own ADR first.
- **References:** Core and Store only, never Llm, Privacy or Ingest, so the server cant call a model or read a transcript. The SDK is `ModelContextProtocol.Core` (no generic host, so no console logger can write to stdout); logging goes to a null logger because SDK logs could carry arguments.
- **Read-only:** the server opens the store read-only (`Mode=ReadOnly`, `PRAGMA query_only`). People, consent, links and merges stay in the CLI, so a model never records consent or resolves identity (rules 5, 6).
- **Tools (few, sharply described, typed inputs; all free):**
  - `list_sessions`: filter by date. Returns ids, dates and the lenses that completed (ids only: a skipped lens can mean someone declined its scope); no head count. Newest first, at most 100, with `total` and `not_shown` (M6 Step 2).
  - `get_session_metrics`: the deterministic metrics only, per pseudonym, with the head count and totals; no pair interruptions (the `pairs` decision is open). The whole session is withheld (`consent`) unless everyone counted still grants `group` and the stored rows are
    complete (`SessionMetrics.Complete`: the head count matches and the rows add up to the totals). Only people who grant `role_profile` appear by pseudonym; the rest are `anon-1`, `anon-2`… for that result only, so meetings can't be lined up into their series (M6 Step 3).
  - `get_findings`: stored findings and detected patterns by session and/or person, optionally by lens and dates, newest meeting first. Returns stored fields only (lens, code, confidence, participants' pseudonyms or per-meeting labels, evidence ids; a pattern's detector, people and utterance ids), no text; at most 300 items with `not_shown_consent` and `not_shown_limit` (M6 Step 3b). A finding needs its lens's scope from everyone it names, a pattern `group` and that scope; lens scopes come from the shipped `lens.json` files at startup, and an unknown lens's findings are withheld.
  - `compare_sessions`: one metric for one person (pseudonym) over their stored sessions, optionally between two dates, oldest first; at most 100 points, the newest, with `not_shown_consent` and `not_shown_limit` counts (M6 Step 3).
  - `run_lens` is not offered: it is paid, and the transcript would skip the CLI's identity and consent steps. Adding it needs an ADR 0013 amendment.
- **What a result may hold:** people as workspace pseudonyms only (P3), and arguments accept pseudonyms only. The format is checked before any lookup, so a name gets `invalid_input` without being echoed. An unknown pseudonym and one whose consent doesn't cover the call get the same `not_found`, so a caller can't tell whether someone exists or what they chose. Sessions appear as an opaque id, `held_on` and counts. A result never holds the source file name, transcript hash, display names, aliases, org positions, consent source text, utterance text or the pseudonym map. The store keeps no utterance text, so a text opt-in waits until transcripts are retained.
- **Consent per call:** each call reads every person's newest consent.
  - Every tool treats a person as granting nothing unless their newest consent is on template v2 or later (M7 Step 0), or v4 or later when the client is `huddlefield ask` (ADR 0020).
  - A session's metrics are returned only when every person counted in it is still stored and grants `group`. Otherwise the whole session is withheld with category `consent`, because a hidden share is 100 % minus the others.
  - A finding is returned only when every one of its participants grants the lens's `consent_scope`, both the one its run was stored under (`lens_run.consent_scope`, migration 0009) and today's `lens.json` value, so a scope change never widens what is shown. A run stored before 0009 is checked on today's value alone (M7 Step 0b).
  - Patterns need `group` from everyone in them.
  - A person filter on `get_findings`, and `compare_sessions`, also need that person's `role_profile`. A query over one session doesn't need it, but there only people who grant `role_profile` appear by pseudonym; the rest get per-result labels (ADR 0013, amended in M6 Step 3a).
  - Anything left out is counted ("1 finding not shown"), never named.
- **Outside the server's reach:** the store file itself. Claude Desktop and Claude Code have file tools that could read the SQLite file, so their setup denies the store's folder to them: `.mcp.json` and deny rules in `.claude/settings.json` for Claude Code, a documented folder rule for Claude Desktop (`docs/mcp-clients.md`, M6 Step 5). Claude Code's shell can still read a file a pattern rule doesn't name; that residue is documented there. Only the Python assistant has the `PreToolUse` hook.
- **Resources (static data, no store read, no consent check; M6 Step 4):** `lens://<id>` per shipped lens: metadata from lens.json and the codes section of prompt.md (the first heading after `# Role`), never the model instructions, so the model can read what a code means. `playbook://<id>` per playbook entry: trigger in words, remedies with audience, success check; a reference for explaining a suggestion the CLI made, never for suggesting remedies about a person (only `huddlefield analyze` does that, with its consent checks; ADR 0012). The CLI loads both through the Llm loaders and passes them in, so Mcp never references Llm.
- **Instructions (sent at initialize; static, M6 Step 5):** the user is the coach; people are pseudonyms or per-result labels, and a name is asked back as a pseudonym the coach looks up with `huddlefield people list`; no text; left-out items are counted, never inferred; behaviour, not personality. Added after the try-out showed models taking the user for a team member.
- **Prompts:** `debrief(session_id)`: a fixed template (no store read) that walks `get_session_metrics`, `get_findings`, the lens resources and, for a notable change, `compare_sessions`; it repeats the rules (behaviour not personality, pseudonyms only, withheld items as counts, no remedies for a person). An unknown URI, an unknown prompt or a bad argument is a protocol error with a fixed message (ADR 0013, amended in M6 Step 4).
- **Errors:** tool results with `isError` and `{category, retryable, message}`, never bare exceptions. The categories are `invalid_input`, `not_found`, `consent`, `unavailable` (store missing, locked or older schema) and `internal`. A message never echoes arguments, names or exception text. Tool descriptions say when *not* to use each tool, which keeps tool selection reliable.

**`huddlefield ask` (.NET, ADR 0019)**

- Answers the same open questions as the Python assistant below, without Python. `Huddlefield.Cli` runs the MCP server in
  process (`SessionTools`, over in-memory pipes) and refuses to start unless it offers exactly the four tools; every call goes
  through the server's own consent checks.
- `QuestionRunner` in `Huddlefield.Llm` holds the loop behind `IChatClient` and gets the tools as a list, so Llm knows nothing
  of MCP or the store. A researcher may call only those tools, at most 12 rounds, the last one without lookups; then a writer
  with no tools sees the question and the researcher's summary. Both get today's date, which no tool returns. A tool that wasn't given is never run.
- Limits: before each call, what the question has cost so far plus the most the call could cost (every new byte as a token
  written to the cache, and a full 8,000-token answer) must stay within $1.00.
  The writer's call is reserved from the start, and the researcher has to sum up once another round wouldn't fit. Prices are in `ModelPrices`, shared with the evals;
  a model without one is refused, and a test pins the model ids they were checked for. No refusal fallback here. Not
  counted: a call that failed or timed out, which the SDK may retry up to three times.
- Names, confirmation and follow-ups work as in the Python assistant, but people and consent are read straight from the store
  (`AskPeople`), before the coded question is shown and again after Enter. If anything changed, the earlier exchanges are
  forgotten and the question is coded and shown again. History is in memory only (`AskHistory`).
- The answer goes to stdout, everything else to stderr. `--check-only` is free and needs no key. Exit codes: 0 done, 1 the
  last question failed, 2 a problem to fix first, 130 stopped.

**Session assistant (`assistant/`, Python, Claude Agent SDK)**

- Answers open questions across many sessions. Examples: "How has P3's participation changed since March?" or "Which sessions had unresolved conflict?"
- Connects to the MCP server and is allowed only the Huddlefield tools. Five layers, each tested (M6 Steps 6 and 7):
  1. `tools=["Agent"]` removes every built-in tool (files, shell, web) except the one that starts subagents.
  2. One stdio server, `huddlefield mcp --team … [--db …]`, with `strict_mcp_config` (no `.mcp.json` or user MCP config)
     and `setting_sources=[]` (no user or project settings, hooks or `CLAUDE.md`).
     Claude Code's auto memory and `CLAUDE.md` files are switched off in the run's environment.
  3. `allowed_tools` is exactly `Agent` and the four `mcp__huddlefield__…` tools, with `permission_mode="dontAsk"`:
     anything else is denied, never prompted.
  4. A hook (`PreToolUse`, failing closed) decides per calling agent and denies every other call with a fixed reason:
     the coordinator may only start the `researcher` or the `writer`; the researcher may call only the four tools; the
     writer may call nothing; any other agent type or a partial agent context is denied. Nothing can return raw
     transcript text (ADR 0013). That rule is enforced in code, not left to the prompt. A text
     opt-in, once transcripts are retained, needs an ADR amendment first. MCP resources (`lens://`, `playbook://`) are
     not allowed yet.
  5. Before any model call, a free startup check lists the server's tools and refuses to start if one is added or
     missing, so a new server tool (a paid `run_lens`, say) needs the allowlist and ADR 0013 changed together.
- The model is picked by name from `lenses/models.json` (default `sonnet`); the key comes from
  `HUDDLEFIELD_ANTHROPIC_API_KEY` and is set as `ANTHROPIC_API_KEY` for the SDK's subprocess; other Claude logins,
  endpoints and providers (and the Huddlefield variable itself) are cleared there. That subprocess and the server still
  inherit the rest of the coach's environment. Each question is one paid Agent SDK run, capped at 20 turns and $1.00.
- Subagents (M6 Step 7): the coordinator starts a "researcher", which pulls sessions, metrics, findings and trends
  with the tools and returns a pseudonym-only summary with session ids, then a "writer", which has no tools and
  drafts the debrief from that summary alone. Each runs in its own context; only the summary and the draft reach the
  coordinator. All three use the coach's `--model` (`inherit`). The 20-turn cap counts the coordinator's turns; the
  researcher stops at 12 and the writer at 3 each time it is started, and the $1.00 cap covers the whole run.
  The hook allows a spawn only in the foreground with a task and nothing else (no `model`, `isolation` or `cwd`).
  Tests replay one recorded run on the synthetic try-out store (system messages dropped, model ids replaced by names).
- Names (M8): the assistant reads `huddlefield people list` and, on the coach's machine, replaces each name in the
  question with its pseudonym before sending and each pseudonym in the answer with the name (`--codes` leaves the answer
  as Claude wrote it). The coach sees the coded question and presses Enter before every send; `--yes` skips that for
  scripts. Nothing is sent if the names can't be read or one fits two people. A name code can't recognize (misspelled,
  or not in the workspace) stays as typed, which is why the coach looks first. `anon-N` labels are never resolved.
- Follow-ups (M8): each is a new run with its own caps that carries the earlier coded exchanges, held in memory only.
  They are cleared when `people list` or `consent list` changes or can't be read, checked before the coded question is
  shown and again before it is sent. The SDK's CLI saves no transcript of a run.
- Not in releases (ADR 0019): `huddlefield ask` replaces it there. It stays in the repo with its tests, for safety and
  correctness fixes only. The core product never depends on it.

## Repo layout and tooling

The project uses two GitHub repos under one org. The public repo `huddlefield/huddlefield` holds the open core. The private repo `huddlefield/huddlefield-cloud` holds the hosted tier and Teams connector. The split is decided now, so there is never a licensing untangle later.

**Public monorepo (Apache-2.0):**

```
huddlefield/
  CLAUDE.md                     # project memory: architecture rules, conventions, how to run evals
  .claude/
    settings.json               # shared permissions (allowed bash, denied paths), hooks
    hooks/                      # guard-secrets, check-llm-boundary
    agents/                     # subagents: architecture-reviewer
    skills/                     # scaffold-solution, lens-authoring, new-lens, adr
  src/
    Huddlefield.Core/             # Session model, pipeline orchestrator, lens contract (ADR 0005), validation
    Huddlefield.Ingest/           # adapters: VTT, SRT, DOCX, text, JSON, Whisper
    Huddlefield.Privacy/          # redaction, pseudonym map
    Huddlefield.Llm/              # IChatClient wiring, caching/batch helpers, cost tracking
    Huddlefield.Store/            # SQLite store: plain SQL, numbered migrations (ADR 0006)
    Huddlefield.Reports/          # Markdown/HTML/JSON report renderers
    Huddlefield.Cli/              # `huddlefield` dotnet tool
    Huddlefield.Mcp/              # MCP server (stdio; HTTP later, ADR 0013)
    Huddlefield.Api/              # minimal ASP.NET Core API (self-host + base for cloud)
  lenses/                       # one folder per lens (see Lens modules)
  playbook/                     # remedy entries as JSON, plus selection/ (M5, ADR 0012)
  assistant/                    # Python Agent SDK package
  evals/                        # gold-labelled fixtures, runners, baseline scores
  tests/                        # xUnit unit + integration tests
  deploy/                       # Dockerfile, docker-compose, Bicep for self-host on Azure
  docs/                         # architecture, implementation plan, ADRs, lens catalogue
```

**Tooling:**

| Area | Choice |
| --- | --- |
| Language and runtime | .NET 10 LTS (.NET 8 support ends November 2026), Python 3.12 or later for `assistant/` (CI tests 3.12 and 3.14) |
| LLM access | `Anthropic` NuGet (official C# SDK) via `Microsoft.Extensions.AI` |
| MCP | Official MCP C# SDK; Claude Agent SDK (Python) for the assistant |
| Speech to text | whisper.cpp via Whisper.net bindings, local |
| Storage | SQLite locally; Azure SQL or Cosmos DB plus Blob Storage in cloud |
| Testing | xUnit, Verify (snapshot tests of reports), pytest |
| Quality | Roslyn analyzers, `dotnet format`, ruff, Dependabot, CodeQL |
| Supply chain | SBOM (Syft) per release, signed containers |
| Dev workflow | Claude Code locally, guided by CLAUDE.md, skills and hooks |

The SBOM line reuses work you already know from the Syft cataloger.

## Installation paths

Four ways in, from a single coach's laptop to an organization's tenant. All of them run the same core and lenses.

| Path | Install | Who | Data location | Paid? |
| --- | --- | --- | --- | --- |
| CLI | `dotnet tool install -g huddlefield` then `huddlefield analyze session.vtt --consent` | Individual coach, developer | Local disk; model calls only | Free |
| MCP server | `huddlefield mcp` (stdio), added to Claude Desktop or Claude Code config | Coach already using Claude | Local disk | Free |
| Self-host | `docker compose up` or `deploy/` Bicep to their own Azure | Consultancies, privacy-strict orgs | Their infrastructure | Free; paid support |
| Hosted (Huddlefield Cloud) | Sign up; upload or connect Teams | Coaching firms, teams | Azure (Canada Central default), per-tenant | Paid |

**Configuration:** one `huddlefield.yaml` controls which lenses are enabled, model per lens, provider, redaction level and output format. Secrets are never stored in it:

- `HUDDLEFIELD_ANTHROPIC_API_KEY` from a user environment variable or OS keychain locally (kept separate from `ANTHROPIC_API_KEY` so Claude Code stays on the developer's subscription); CI holds no stored key: the PR review authenticates by OIDC federation in a capped Console workspace (ADR 0014, `docs/ci-secrets.md`)
- Key Vault in Azure

Users bring their own API key on free paths. The hosted tier includes model usage in its price.

**Deployment**

```mermaid
flowchart TB
  GHA["GitHub Actions: build, test, sign, SBOM"] --> REG["NuGet, GHCR: dotnet tool, images"]
  REG --> LOCAL
  REG --> SELF
  REG -- "OIDC deploy" --> CLOUD
  subgraph LOCAL["Coach's machine"]
    L1["huddlefield CLI (dotnet tool)"]
    L2["MCP server (stdio) for Claude Desktop and Code"]
    L3[("SQLite + local files: sessions, name map")]
  end
  subgraph SELF["Self-host (their infra)"]
    S1["Docker or Bicep: API (MCP over HTTP needs its own ADR)"]
    S2[("Their SQL Server or Azure SQL")]
    S3["Their secrets: own Claude API key"]
  end
  subgraph CLOUD["Huddlefield Cloud (Azure)"]
    C1["Container Apps: API, MCP, lens workers"]
    C2["Entra ID: sign-in, Teams consent"]
    C3["Key Vault: keys, managed identity"]
    C4[("Azure SQL + Blob: per-tenant, with retention")]
  end
  LOCAL -- "HTTPS, redacted text only" --> CLAUDE["Claude API (Anthropic); Bedrock or Azure AI Foundry also possible"]
  SELF -- HTTPS --> CLAUDE
  CLOUD -- HTTPS --> CLAUDE
  GRAPH["Microsoft Graph API: Teams meetings"] --> CLOUD
```

GitHub Actions publishes one set of artifacts to the registries. Coaches install the dotnet tool, self-hosters pull the container image, and the private cloud repo deploys the same image to Azure Container Apps through OIDC. Every mode calls Claude directly over HTTPS. Only Huddlefield Cloud talks to Microsoft Graph for Teams transcripts.

## CI/CD

GitHub Actions runs everything. Claude Code takes part in CI only in headless mode (`claude -p` from a pinned npm version, JSON output), with a scoped read-only tool allowlist and no MCP servers (ADR 0014). It never runs interactively in a pipeline.

| Workflow | Trigger | What it does | Claude involved? |
| --- | --- | --- | --- |
| `ci.yml` | Every PR and push | Build, unit tests, format, analyzers, CodeQL | No |
| `lens-contract.yml` (planned; today `ci.yml` runs the lens contract tests) | PR touching `lenses/` | Validate lens.json + schema.json, run fixtures against a **recorded** model response (no live calls) | No |
| `claude-review.yml` | PR from this repo opened or ready for review, or labelled `claude-review` (never forks, never `pull_request_target`) | Claude Code reviews the diff against CLAUDE.md rules in a `review` job (`contents: read`, `id-token: write`: OIDC federation, no stored key); a separate `post` job (no API access, `pull-requests: write`) posts or updates one advisory comment. It cannot push. Its rules come from the base commit. Dormant until the federation rule's ids are set (it skips with a notice). | Yes: `-p --restricted`, only Read, Grep and Glob, $1.00 cap per run |
| Eval gate (local today: `scripts/eval-gate.ps1`; a CI workflow is a todo) | Before a release tag and after prompt changes, run by the developer (paid, ask first) | Live lens tests, then the selection eval compared metric by metric with `evals/selection/baseline.json` (a drop below mean − max(ci95, 0.02) fails); writes the committed `evals/gate/last.json` with a hash of the lens, playbook, synthesis and eval files. `.githooks/pre-push` refuses a `v*` tag unless the free `gate-check` passes (ADR 0014, Step 3 amendment) | Yes: the product's own calls |
| `release.yml` | Tag `vX.Y.Z` on `main` (`workflow_dispatch`: dry run, no release) | Refuses unless `gate-check` passes; build, recorded tests, pack the dotnet tool with the tag's version and check the installed package; a `downloads` job builds six self-contained single-file downloads (win, linux, osx; x64 and arm64), each OS its own, and runs the host one (`scripts/test-download.ps1`); a GitHub Release with the `.nupkg`, downloads, `SHA256SUMS` and notes from the milestone's `docs/plan.md` section and learning-log entry. The tool and every download carry `THIRD-PARTY-NOTICES.md` and `third-party/` (`scripts/third-party-notices.ps1 -Check`) (ADR 0016). The Python assistant is not released (ADR 0019). A read-only `build` job runs the repo's code; a `release` job with `contents: write` runs none of it (ADR 0014, Step 4 amendment). Planned: nuget.org once the repo is public (M8 Step 6), code signing and notarization, Docker image to GHCR, SBOM + provenance, Claude-drafted notes | No (Claude-drafted notes planned) |
| `cloud-deploy.yml` (private repo) | Merge to `main` | Bicep what-if, deploy to staging Container Apps, smoke test, manual approval to production | No |

**Rules that keep CI safe and cheap:**

- PR checks use recorded responses, so they are deterministic and free. Live evals run locally, by the developer, until the CI todo.
- CI stores no secret. Claude's review authenticates by Claude API workload identity federation: GitHub's OIDC token for
  the `claude-review` environment is exchanged for a short-lived token in a Console workspace with its own monthly spend
  limit, separate from the development key (an `evals` rule follows once the gate runs in CI). Forks never run it.
  Every credential and scope is in `docs/ci-secrets.md`.
- The job that reaches the API never holds a write token: Claude's review job has `contents: read` (plus `id-token:
  write` for its own OIDC token); only the posting job has `pull-requests: write`. Every workflow starts from
  `permissions: {}` and uses GitHub-owned actions pinned by SHA. Turn, timeout, model and permission limits are checked
  by CI scripts (`check-claude-review.ps1`, `check-workflows.ps1`).
- The review is advisory. A failed eval blocks a release tag, never a merge (ADR 0014).
- Cloud deployment uses OIDC federation to Azure, so no long-lived credentials exist anywhere.

## Evaluation and quality

A lens is only credible if its labels agree with trained humans. Every lens ships with a measured agreement score, and the report states it.

- **Gold sets:** synthetic and consented real transcripts, labelled by two coders. Inter-rater agreement (Cohen's kappa) between humans sets the ceiling for what the model can be expected to reach.
- **Metrics per lens:**
  - Agreement with gold labels (kappa or F1 per category)
  - Evidence validity rate (cited IDs exist and support the claim)
  - Run-to-run stability (same input, repeated runs)
  - Cost and latency per session
- **Remedy selection** (`evals/selection/`, run by `evals/Huddlefield.Evals`): hand-written synthetic cases (pseudonyms only) with coach-labelled gold. The cases go through the real `SelectionRunner` and `KeepSupported`. Code grades fit (first pick is a best remedy), kept, pair ok, grounded (cites a key line) with evidence precision, and numbers exact. An Opus judge, which is never the model under test, grades behaviour only (rule 4 wording beyond the word list) and supported (every fact is in a cited line or a given number). Both judge reasons are written before the verdicts. The judge is trusted only after it agrees with every hand-written check in `judge/checks.json`. If the judge fails, the rep goes to `errors.jsonl` and is never scored 0. Intervals are clustered by case. The baseline is `evals/selection/baseline.json`.
- **Regression gate:** the local eval gate (`scripts/eval-gate.ps1`, ADR 0014) runs the live lens tests and compares the selection eval with the stored baseline; a `v*` tag needs its passing record (`evals/gate/last.json`) for the current prompt files.
- **Human review loop:** coaches can mark a finding "wrong". These marks feed a review queue that becomes new gold examples, after consent.
- **Guardrails in code:** findings without evidence are dropped, and confidence below a threshold is shown as "tentative". No lens may output diagnoses or personality types; the schema simply has no field for them.
- **Role coding:** The action-modes and interaction-field lenses are checked against human coders trained in those frameworks, the same way as the other lenses. Suggestion quality is reviewed by coaches, who rate each one useful, not useful or wrong.

## Certification mapping and learning path

Building Huddlefield in this order gives hands-on time in all five Claude Certified Architect – Foundations domains. The exam is aimed at people with about six months of building with Claude. It is currently gated to the partner network, and broader access has been announced. ([exam overview](https://www.cloudthat.com/resources/?p=78732), [domain weights](https://digitalstrategy-ai.com/claude-certified-architect-guide))

| Domain (weight) | Where you practise it in Huddlefield |
| --- | --- |
| Agentic architecture (27%) | Workflow-vs-agent split; parallel lenses; synthesis over lens outputs; Agent SDK assistant with subagents and hooks |
| Claude Code configuration (20%) | CLAUDE.md hierarchy, `.claude/settings.json` permissions, skills, subagents, hooks, plan mode, headless `-p` in GitHub Actions |
| Prompt engineering and structured output (20%) | Lens prompts with framework definitions and few-shot examples, XML-tagged transcript, forced tool use with JSON Schema, validation-retry loop |
| Tool design and MCP (18%) | Huddlefield.Mcp: tool naming and descriptions, typed inputs, structured errors, resources vs tools vs prompts, stdio vs HTTP transport |
| Context management (15%) | Chunking with an overlap (running summaries later), synthesis from outputs not transcripts, prompt caching, subagent context isolation, Batches API |

The milestone order is in `docs/implementation-plan.md`. Write a short ADR in `docs/adr/` for each decision (`/adr`). These are the trade-offs the scenario questions probe, and writing them down is the best revision you can do.

## Open decisions and next steps

- [ ] Final product name, plus a check that the GitHub org and package names are free
- [x] License: Apache-2.0 for everything in the public repo, with a DCO (ADR 0018)
- [ ] Consent workflow: how a coach records and proves participant consent
- [ ] Gold-set source: who labels the first sessions, and where consented transcripts come from
- [ ] Speaker diarization quality for local audio, which decides whether the audio path is in v1 or deferred
- [ ] Participant view of suggestions (v2): consent model and what each person may see
- [ ] Playbook authorship: who curates the first action-modes and interaction-field remedies, and how sources are cited
- [ ] Minimum sessions before a role label appears (default 3)

## Sources

- [Claude C# SDK docs](https://platform.claude.com/docs/en/api/sdks/csharp)
- [Claude Agent SDK overview](https://code.claude.com/docs/en/agent-sdk/overview)
- [EU AI Act workplace emotion-recognition guidance (HCAMag)](https://hcamag.com/au/specialisation/employment-law/eus-new-ai-act-restricts-emotion-recognition-systems-in-workplaces/524294)
- [Emotion AI vs sentiment analysis (UC Today)](https://www.uctoday.com/workplace-management/eu-ai-act-shock-emotion-recognition-is-now-illegal-at-work-so-why-is-your-vendor-still-selling-it/)
- [CCA Foundations exam overview (CloudThat)](https://www.cloudthat.com/resources/?p=78732)
