# SessionStart hook (startup|compact): orient a fresh or compacted session in a few lines.
# Whatever this prints on stdout is added to Claude's context, so a new session per step costs
# almost nothing to start. Never fails the session: any problem prints nothing.

$ErrorActionPreference = 'Stop'

try {
    $root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { (Get-Location).Path }
    $lines = Get-Content -LiteralPath (Join-Path $root 'docs/plan.md') -Encoding utf8

    $start = [Array]::FindIndex($lines, [Predicate[string]] { param($l) $l -match '^## .*\(current\)' })
    if ($start -lt 0) { exit 0 }
    $milestone = $lines[$start] -replace '^##\s*', ''

    $next = $null
    for ($i = $start + 1; $i -lt $lines.Count -and $lines[$i] -notmatch '^## '; $i++) {
        if ($lines[$i] -match '^- \[ \] ') { $next = $lines[$i] -replace '^- \[ \] ', ''; break }
    }

    $branch = (git -C $root branch --show-current 2>$null)

    Write-Output "Current milestone: $milestone"
    if ($next) { Write-Output "Next open step: $next" }
    if ($branch) { Write-Output "Git branch: $branch" }
    Write-Output 'Full step prompts: docs/implementation-plan.md. Read files before editing; plan in plan mode first.'
} catch {
    exit 0
}
