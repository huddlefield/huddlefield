# Contributing to Huddlefield

Thank you for helping. The [developer guide](docs/guide/developer-guide.md) covers setup, tests, the code layout and
the rules that don't bend. For anything larger than a fix, open an issue first, so we can agree on the approach.

## Never post real conversations

Issues, pull requests, tests and samples hold **synthetic data only**. Don't post a real transcript, report, name,
pseudonym map or store file (`.huddlefield/`), not even a redacted one. Reproduce the problem with invented people.

Found a security or privacy problem? Report it privately: [`SECURITY.md`](SECURITY.md).

## Sign your commits off (DCO)

Huddlefield is licensed under [Apache-2.0](LICENSE), and contributions come in under the same license. There is no
contributor agreement to sign. Instead, every commit in a pull request carries a sign-off:

```
Signed-off-by: Your Name <you@example.com>
```

`git commit -s` adds it, and `git rebase --signoff origin/main` adds it to commits you already made. The `dco` check in CI
fails while a commit has none with its author's email (a clean merge of `main` needs none). With it you certify the
[Developer Certificate of Origin 1.1](https://developercertificate.org/): in short, that you wrote the change or
otherwise have the right to submit it under this license.

- The name and email become public and stay in the history. GitHub's `noreply` address is fine.
- You may use Claude Code or another tool, and much of this project was written that way. The sign-off is still yours:
  a person reads the change, understands it and signs. A tool can't.

## Pull requests

- Work on a branch or fork. `main` changes only through a pull request with green CI.
- Before you push: `dotnet build -warnaserror`, `dotnet test`, `dotnet format --verify-no-changes`.
- You don't need an API key. Tests replay recorded answers. A new or changed lens prompt or fixture needs a new
  recording, which is a paid run: leave it out, say so in the pull request, and the maintainer records it and runs
  the paid evals. Until then its contract test fails, which is expected.
- Keep it small, and explain why as well as what. A new decision needs an ADR in `docs/adr/`.
