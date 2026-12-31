# 0016 — Distribution: self-contained downloads, the dotnet tool and the assistant package

**Status:** Accepted (2026-11-27). M8 Step 3. Amended by ADR 0019 (2026-12-27): releases no longer carry the Python assistant. Amended 2026-12-31 (M8 Step 6d, end of file).

**Context:** Until now a release held only the framework-dependent dotnet tool, which needs the .NET SDK. Coaches on
Windows, macOS and Linux need something they can download and run. Apple Silicon kills an unsigned executable, and the
SDK signs a macOS app ad hoc only when it builds on a Mac. The Step 1 legal review requires a third-party notices file
in every package and download. It also forbids bundling the Agent SDK's Claude Code binary, which is under Anthropic's
terms. The installed assistant looked for `lenses/models.json` relative to the working folder, so it failed outside the
repo, yet that file must stay the only place model ids live. Pushing to nuget.org or PyPI can't be undone, so it waits
for the public repo (ADR 0014).

**Decision:**
- **Downloads.** `release.yml` builds six self-contained single-file downloads: `win-x64`, `win-arm64`, `linux-x64`,
  `linux-arm64`, `osx-x64` and `osx-arm64`.
  - Each OS builds its own two on its own runner and runs the one for the runner's architecture
    (`scripts/test-download.ps1`). Windows downloads are zips; the others are tar.gz, which keeps the executable bit.
  - There is no trimming, AOT or ReadyToRun. The data folders and the native SQLite library sit beside the executable,
    so no native code is unpacked to a temp folder.
  - The downloads job doesn't wait for the gate, so a dry run tries all three operating systems.
- **Notices.** `scripts/third-party-notices.ps1` generates `THIRD-PARTY-NOTICES.md` and `third-party/` from the CLI's
  restored packages and their nuspecs, and they are committed.
  - It refuses any license outside MIT, Apache-2.0 and BSD-2/3-Clause.
  - `-Check` fails CI when the committed files drift from the packages.
  - The tool and every download carry the files. `test-download.ps1` checks that the .NET runtime's own notices match
    one of the shipped files.
- **Assistant.** The assistant ships as a wheel and an sdist with a `huddlefield-assistant` command.
  - `assistant/scripts/build_dist.py` builds from a temp copy. It packs `lenses/models.json` as package data and
    replaces the committed `0.0.0.dev0` with the tag's version.
  - The build is refused if an archive holds anything but our source, data and metadata files, which keeps the Claude
    Code binary out. pip fetches that binary for the coach.
  - The assistant's own `THIRD-PARTY-NOTICES.md` names its pins, and a test keeps them in step.
- **Release.** The release attaches the nupkg, the wheel, the sdist, the six downloads and `SHA256SUMS`. Nothing goes
  to a registry yet.
- **Signing.** Nothing is code signed beyond the macOS ad hoc signature.

**Alternatives considered:**
- Plain publish folder (many DLLs): no unpacking, but hundreds of files and a messy PATH.
- Native AOT or trimming: smaller and faster, but the Anthropic and MCP SDKs and the JSON reflection would need trim
  work for little gain.
- Self-extracting native SQLite inside the single file: one less file, but native code unpacked to temp at first run.
- Cross-build all six on Ubuntu: cheaper, but `osx-arm64` is killed on launch and nothing is run on Windows or macOS.
- x64 only: fewer files, but Apple Silicon and ARM Linux are left out.
- Apple notarization and Windows Trusted Signing now: no first-run warnings, but yearly cost, a new credential and an
  ADR 0014 change before the repo is public.
- Hand-written or pack-time-only .NET notices: they go stale, or nobody reviews them when a dependency changes.
- A `huddlefield models` command, or a committed second `models.json`: the first couples the assistant to the CLI's
  version; the second breaks "the only place model ids live".
- A version bumped by hand in `pyproject.toml`: one more manual release step, and it can ship stale.
- Publish to PyPI now: can't be undone, comes from a private repo, and contradicts ADR 0014.

**Consequences:**
- **Easier.**
  - A coach without .NET downloads one archive and runs `huddlefield`.
  - `pipx install` works with the wheel.
  - A new dependency shows up as a reviewable notices diff, and a copyleft license fails CI.
- **Harder.** Each release needs a macOS runner.
  - The Arm64 Windows and Linux downloads and `osx-x64` are built but never run.
  - Windows SmartScreen and macOS quarantine warn on first run; the Step 4 docs explain them and `SHA256SUMS`.
- **Watch.**
  - A dependency change means re-running the notices script and committing its output.
  - The assistant's notices are kept by hand.
  - Trusted publishing to nuget.org and PyPI, and build provenance, come in Step 6.
  - Code signing and notarization stay open until their cost and credential are worth it.

**Exam link:** none — release engineering, not a Claude-specific decision.

**Amended (2026-12-31, M8 Step 6d):** From the first public tag, the tool is also on nuget.org, as `Huddlefield`, owned by the
organization `huddlefield`, and the `.nupkg` and the six downloads have build provenance (`gh attestation verify`). The GitHub release stays
the place for the self-contained downloads. nuget.org adds its own signature to each package, so its copy is not expected to
match the release's hash or provenance: check the release's `.nupkg` instead. PyPI is dropped with the Python assistant (ADR 0019).
