# Lens catalogue

| Lens id | Framework | Consent scope | Needs timestamps | Status |
| --- | --- | --- | --- | --- |
| turn-taking | Conversation analysis | group | yes | M1 (metrics only) |
| action-modes | Action modes: move, follow, oppose, bystand, after Kantor (2012); not affiliated with The Kantor Institute | role_profile | no (min 2 minutes) | M2 (CLI `--lens action-modes`; fixture recorded live, 100% agreement) |
| interaction-field | Interaction field, after Bales & Cohen (1979): U–D, P–N, F–B direction per act (27 codes); not affiliated with SYMLOG Consulting Group | role_profile | no (min 2 minutes) | M4 Step 4 (CLI `--lens interaction-field`; fixture recorded live, 90% agreement per dimension; positions per person in `position_plot`) |
| reply-relations | Reply relations: builds_on, agrees, challenges, dismisses, ignores per reply, with its target (informed by adjacency pairs and Mercer's exploratory talk; the codes are Huddlefield's own) | pairs | no (min 2 minutes) | M4 Step 5a (CLI `--lens reply-relations`; `reply_matrix` view, report only; fixture recorded live, 94% agreement with targets) |

Summary (ADR 0010): when two or more lenses complete, `analyze` adds one cited summary call over their checked results (`synthesis/`, report only, never stored).
