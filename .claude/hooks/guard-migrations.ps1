# PreToolUse hook (Edit|Write): block changes to a database migration that is already on main
# (ADR 0006: shipped migrations are never edited; a fix is a new migration). New migrations pass.
# Exit code 2 blocks the call and shows stderr to Claude. Best effort: it fails open when git or a
# current origin/main is unavailable, and it cannot see shell renames or deletes; the CI check in
# ci.yml catches all of those.

$ErrorActionPreference = 'Stop'

try {
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
} catch {
    exit 0   # unreadable input: don't block work because of the guard itself
}

$path = [string]$payload.tool_input.file_path
if (-not $path) { exit 0 }

$normalized = $path -replace '\\', '/'
if ($normalized -notmatch '/src/Huddlefield\.Store/Migrations/[^/]+\.sql$') { exit 0 }

try {
    $folder = Split-Path -Parent $path
    if (-not (Test-Path -LiteralPath $folder)) { exit 0 }
    $root = (git -C $folder rev-parse --show-toplevel 2>$null)
    if (-not $root) { exit 0 }
    $relative = [IO.Path]::GetRelativePath($root, $path) -replace '\\', '/'
    git -C $root cat-file -e "origin/main:$relative" 2>$null
    $onMain = $LASTEXITCODE -eq 0
} catch {
    exit 0   # no git or no origin/main: the CI check still guards
}

if ($onMain) {
    [Console]::Error.WriteLine(
        "Blocked: '$relative' is already on main, and shipped migrations are never edited (ADR 0006). " +
        "Add a new migration with /new-migration instead.")
    exit 2
}

exit 0
