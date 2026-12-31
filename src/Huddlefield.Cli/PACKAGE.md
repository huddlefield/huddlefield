# Huddlefield

Theory-grounded analysis of team conversations for coaches and facilitators: who speaks, how people respond to each
other, which conversational roles they play, how that changes over time, and what to try next.

**Intended use:** a coach's own team-development work with the team's agreement. Huddlefield is not for hiring,
promotion, pay, discipline, performance rating or any decision about a person.

## Install

With the .NET 10 SDK:

```
dotnet tool install --global Huddlefield
huddlefield --help
```

Without .NET, use a self-contained download from the
[release page](https://github.com/huddlefield/huddlefield/releases). On Linux, both need the ICU library.

## Start here

- [Get started](https://github.com/huddlefield/huddlefield/blob/main/docs/guide/get-started.md): a free 15-minute run on a
  synthetic meeting.
- [Coach guide](https://github.com/huddlefield/huddlefield/blob/main/docs/guide/coach-guide.md): the workflow, consent and
  your data-protection duties.
- [Report a security or privacy problem](https://github.com/huddlefield/huddlefield/blob/main/SECURITY.md) privately.

Huddlefield runs on your computer and keeps its store there. Turn-taking numbers are computed in code, for free.

Lenses, `--suggest` and `huddlefield ask` are optional. They call Claude, by Anthropic, with your own API key, and cost
money. Lenses send the transcript text, with the names Huddlefield recognises replaced by codes, and email addresses and
phone numbers removed; it still contains what people said. Every lens finding must cite the transcript, and lenses code
behaviour, not personality. `ask` sends your question and stored numbers and codes, not transcript text; check its answers
against your reports.

Huddlefield is not affiliated with or endorsed by Anthropic. Licensed under Apache-2.0; dependencies keep their own
licenses, listed in `THIRD-PARTY-NOTICES.md` inside the package.
