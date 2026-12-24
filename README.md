# Huddlefield

Theory-grounded analysis of team conversations for coaches and facilitators. It shows who speaks, how people respond
to each other, and which conversational roles they play (after Kantor, and an interaction field after Bales & Cohen).
It shows how that changes over time, and what to try next. It works on text only, pseudonymises before anything
reaches a model, and checks consent per person.

**Intended use:** a coach's own team-development work with the team's agreement. Huddlefield is not for hiring,
promotion, pay, discipline, performance rating or any decision about a person.

> Status: preparing the first public release (milestone 8), so there are no downloads yet; to try it now, build it
> from source ([developer guide](docs/guide/developer-guide.md)). Not for use on real people's data yet.

## Documentation

- [Get started](docs/guide/get-started.md): a free 15-minute run on a synthetic meeting.
- [Install](docs/guide/install.md): downloads for Windows, macOS and Linux, checking `SHA256SUMS`, first-run warnings.
- [Coach guide](docs/guide/coach-guide.md): the workflow, consent, lenses, trends, and your data-protection duties.
- [Developer guide](docs/guide/developer-guide.md): building, testing and finding your way around.
- [Contributing](CONTRIBUTING.md): what a pull request needs, including the sign-off.
- [Security](SECURITY.md): reporting a vulnerability or a privacy problem privately.
- [Using Huddlefield from Claude apps](docs/mcp-clients.md): the read-only MCP server.

## How it works, briefly

Huddlefield runs on your computer and keeps its store there. Turn-taking numbers are computed in code. Optional
lenses send redacted, pseudonymised text to Claude, by Anthropic, using your own API key, and each lens run costs
money. Every finding must cite the transcript, and nothing labels personality or makes diagnoses. The consent forms
in `consent-templates/` are samples to adapt and have checked for your jurisdiction.

Huddlefield uses Claude, by Anthropic. It is not affiliated with or endorsed by Anthropic. It was formerly called
ConvoLens (renamed before the public release, ADR 0015) and is not affiliated with other products of that name. Much
of the code was written with Claude Code.

## License
[Apache-2.0](LICENSE), copyright 2026 The Huddlefield Authors ([`AUTHORS`](AUTHORS)). Dependencies keep their own
licenses: [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
