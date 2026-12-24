# 0018 — Apache-2.0 for everything, contributions under a DCO

**Status:** Accepted (2026-12-23; the choice was made 2026-11-27)

**Context:** M8 makes the core public, and until now the repo had no license, so nobody could legally use it. All code
so far comes from one maintainer working with Claude Code. Every shipped dependency is MIT, Apache-2.0 or BSD. A hosted
tier is planned in a separate private repo, so the license also decides what others may host. This was settled in the
M8 legal review (not legal advice), which stays private; this ADR is its public outcome on licensing.

**Decision:** Everything in the public repo is Apache-2.0. The copyright line names "The Huddlefield Authors", listed in
`AUTHORS`. `LICENSE` and `NOTICE` ship in the dotnet tool, every download and the assistant's wheel and sdist, and the
packaging checks fail without them. Contributors sign off each commit under the Developer Certificate of Origin 1.1
(`CONTRIBUTING.md`); a person signs, also for code a tool wrote. CI's `dco` job (`scripts/check-dco.ps1`) checks that
each commit in a PR carries its author's sign-off, and the public repo's ruleset requires it.

**Alternatives considered:**

| Choice | Option | Gain | Cost |
| --- | --- | --- | --- |
| License | **Apache-2.0 (chosen)** | Matches the dependencies; a patent grant; easy for coaches' employers to accept | Anyone may host it commercially |
| License | AGPL-3.0 for server parts | A competitor hosting a changed server must publish the changes | Two licenses to explain; deters some companies; no server code exists yet |
| Contributions | **DCO (chosen)** | No legal text to write or sign | Relicensing outside contributions needs their authors' agreement |
| Contributions | CLA | Keeps relicensing open | Needs legal drafting; puts contributors off |
| Contributions | Neither | No friction | No record that a contributor had the right to submit |

**Consequences:** The edge of a paid tier must come from the hosted service, not from the license. A sign-off puts a name
and email in the public history for good. The license allowlist for dependencies (ADR 0016) keeps the packages
compatible with Apache-2.0.

**Exam link:** none; this is a licensing decision, not a Claude-specific one.
