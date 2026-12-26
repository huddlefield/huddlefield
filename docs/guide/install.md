# Install

> There is no public release yet. Until the first one, build from source: [developer guide](developer-guide.md).

Each GitHub release has three ways to install Huddlefield. Pick one.

| You have | Install | Needs |
| --- | --- | --- |
| Windows, macOS or Linux, no .NET | A self-contained download (below) | Nothing else; on Linux, the ICU library |
| The .NET 10 SDK | The `huddlefield` dotnet tool from the `.nupkg` | .NET 10 SDK |
| Python 3.12 or later, and you want the optional assistant | The `huddlefield-assistant` wheel, next to one of the above | Python 3.12 or later, pipx |

Nothing is published to nuget.org or PyPI yet. Every file comes from the release page.

## Self-contained downloads

| Computer | File |
| --- | --- |
| Windows, Intel/AMD | `huddlefield-<version>-win-x64.zip` |
| Windows on Arm | `huddlefield-<version>-win-arm64.zip` |
| macOS, Apple Silicon | `huddlefield-<version>-osx-arm64.tar.gz` |
| macOS, Intel | `huddlefield-<version>-osx-x64.tar.gz` |
| Linux, x64 | `huddlefield-<version>-linux-x64.tar.gz` |
| Linux, Arm64 | `huddlefield-<version>-linux-arm64.tar.gz` |

Each archive holds one folder: the `huddlefield` executable, the native SQLite library, and the `lenses/`,
`synthesis/`, `playbook/` and `consent-templates/` folders. It also holds `LICENSE`, `NOTICE`, `THIRD-PARTY-NOTICES.md` and
`third-party/`. Keep the folder together; the executable reads its data from beside itself.

The Windows x64, Linux x64 and macOS Apple Silicon builds are started on their own operating system for every
release. The other three are built the same way but not run.

### 1. Check the download

Download `SHA256SUMS` from the same release and compare.

Windows (PowerShell):

```powershell
$file = "huddlefield-<version>-win-x64.zip"
$expected = (Select-String -Path SHA256SUMS -Pattern ([regex]::Escape($file))).Line.Split(' ')[0]
(Get-FileHash $file -Algorithm SHA256).Hash.ToLower() -eq $expected   # must print True
```

macOS and Linux:

```sh
shasum -a 256 -c SHA256SUMS --ignore-missing   # on Linux, sha256sum -c works too
```

If the hash doesn't match, delete the file and download it again. Don't run it.

### 2. Unpack and put it on your PATH

Windows: right-click the zip and choose **Extract All**. The result holds a folder named
`huddlefield-<version>-win-x64`, the one that contains `huddlefield.exe`. Move **that** folder somewhere permanent,
for example to `%LOCALAPPDATA%\Programs\`. Then add `%LOCALAPPDATA%\Programs\huddlefield-<version>-win-x64` to your
user `Path` (Settings → System → About → Advanced system settings → Environment Variables). That is the folder
`huddlefield.exe` is in.

macOS and Linux:

```sh
mkdir -p ~/.local/opt ~/.local/bin && tar -xzf huddlefield-<version>-<rid>.tar.gz -C ~/.local/opt
ln -s ~/.local/opt/huddlefield-<version>-<rid>/huddlefield ~/.local/bin/huddlefield
```

Many Linux distributions add `~/.local/bin` to your PATH only if it already exists when you log in. If
`huddlefield` isn't found, open a new login shell (or log out and in), or add `~/.local/bin` to your PATH yourself.

Linux also needs the ICU library, which .NET uses for Unicode. Many desktop installs have it; a fresh server, container
or WSL install often doesn't. Ubuntu 26.04: `sudo apt install libicu78` (24.04: `libicu74`). On Debian the package
is `libicu` plus the version your release ships (`apt search libicu`); on Fedora it is `libicu`. Without it `huddlefield` stops with "Couldn't find a valid ICU
package". **Don't** follow that message's advice to set `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`: without ICU,
accented names such as "José" can't be matched or redacted, so `analyze` refuses to run.

### 3. First run warnings

The downloads are **not code signed**. Signing and Apple notarization are still open, because of their cost and the
new credentials they need. So the operating system warns the first time:

- **Windows SmartScreen** may show "Windows protected your PC". After checking the hash, choose **More info → Run
  anyway**. The executable is a console program, so this usually appears only when you start it from Explorer.
- **macOS Gatekeeper** marks downloaded files as quarantined and may refuse an unsigned program ("cannot be
  opened because Apple cannot check it for malicious software"). The Apple Silicon build carries only an ad hoc
  signature. After checking the hash, remove the quarantine flag from the unpacked folder:

  ```sh
  xattr -dr com.apple.quarantine ~/.local/opt/huddlefield-<version>-<rid>
  ```

- **Linux** shows no warning. The tar keeps the executable bit. Without ICU it stops instead: see step 2.

Then check: `huddlefield --help`.

## The dotnet tool

With the .NET 10 SDK, download `Huddlefield.<version>.nupkg` into a folder of its own and install from it:

```
dotnet tool install --global Huddlefield --version <version> --add-source <that folder>
```

The command is `huddlefield`. Update with `dotnet tool update --global Huddlefield --version <new> --add-source …`.

## The assistant (optional)

The assistant answers questions about stored results, using Claude through the Agent SDK. It needs `huddlefield`
on your PATH and an API key, and **each question costs money**.

```sh
pipx install ./huddlefield_assistant-<version>-py3-none-any.whl
huddlefield-assistant --team <team> "How did speaking time change over the last three meetings?"
```

You can write names in your question. Your computer changes them to codes such as P1 and shows you what will be sent;
press Enter to send it, or type `n` to cancel. Check that line: a misspelled name, or someone who isn't in the team, is
not recognized. The answer shows names again; add `--codes` to keep the codes, for example before pasting an answer into
another Claude chat.

After an answer you can ask a follow-up, or press Enter to finish. Each follow-up is another paid question and includes
the earlier questions and answers, in codes. If someone's consent, name or code changes in between, the earlier ones are
forgotten. In a script, add `--yes` to send one question without asking.

pip downloads its dependencies, including the Claude Agent SDK and the Claude Code binary it bundles. That binary is
under Anthropic's terms. See [the assistant's README](../../assistant/README.md).

## The API key

Lenses, `--suggest` and the assistant call Claude, by Anthropic, with your own key. Create one in the Claude Console,
set a monthly spend limit there, and store it as a **user** environment variable named
`HUDDLEFIELD_ANTHROPIC_API_KEY`. It is deliberately not `ANTHROPIC_API_KEY`, so other Claude tools stay on their own
login.

- Windows: `[Environment]::SetEnvironmentVariable('HUDDLEFIELD_ANTHROPIC_API_KEY', '<key>', 'User')`, then open a
  new terminal.
- macOS and Linux: add `export HUDDLEFIELD_ANTHROPIC_API_KEY=<key>` to your shell profile.

Never put the key in a file inside a project folder or a transcript folder.

## Uninstall

Delete the unpacked folder and its PATH entry (or run `dotnet tool uninstall --global Huddlefield`, or `pipx uninstall
huddlefield-assistant`). Your stored data stays in `~/.huddlefield/` until you delete that folder.
