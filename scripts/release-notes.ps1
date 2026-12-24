# M7 Step 4 (ADR 0014): release notes for a version tag, from texts already reviewed in the milestone's close PR: the
# docs/plan.md milestone marked "(done, vX.Y.Z)" and the docs/learning-log.md section headed "... vX.Y.Z)". Free and
# deterministic; release.yml writes its output to the GitHub release. Refuses a tag with no close entry in either file.
# scripts/release-notes.tests.ps1 checks it.
param(
  [Parameter(Mandatory)][string]$Tag,
  [string]$PlanPath = 'docs/plan.md',
  [string]$LogPath = 'docs/learning-log.md'
)

$ErrorActionPreference = 'Stop'
if ($Tag -cnotmatch '^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') { throw "Release tags look like v1.2.3, not '$Tag'." }

# One level-2 section: from its heading to the next level-2 heading outside a code fence. Exactly one heading may match.
# The open code fence after $line ('' when none). As in CommonMark, a fence closes only with the same character, at
# least as many of them, and nothing after; any other fence line inside it is text.
function Step-Fence([string]$line, [string]$open) {
  $m = [regex]::Match($line, '^\s*(`{3,}|~{3,})(.*)$')
  if (-not $m.Success) { return $open }
  $fence = $m.Groups[1].Value
  if (-not $open) { return $fence }
  if ($fence[0] -eq $open[0] -and $fence.Length -ge $open.Length -and -not $m.Groups[2].Value.Trim()) { return '' }
  $open
}

function Get-Section([string]$Path, [string]$headingPattern, [string]$what) {
  $lines = (Get-Content $Path -Raw) -replace "`r`n", "`n" -split "`n"
  # Headings count only outside code fences, and case-sensitively like the tag.
  $fence = ''
  $starts = @(for ($i = 0; $i -lt $lines.Count; $i++) {
      $fence = Step-Fence $lines[$i] $fence
      if (-not $fence -and $lines[$i] -cmatch $headingPattern) { $i }
    })
  if ($starts.Count -ne 1) { throw "$Path needs exactly one $what for $Tag; found $($starts.Count)." }
  $end = $lines.Count
  $fence = ''
  for ($i = $starts[0] + 1; $i -lt $lines.Count; $i++) {
    $fence = Step-Fence $lines[$i] $fence
    if (-not $fence -and $lines[$i] -match '^## ') { $end = $i; break }
  }
  ($lines[$starts[0]..($end - 1)] -join "`n").Trim()
}

$version = [regex]::Escape($Tag)
$plan = Get-Section $PlanPath "^## .*\(done, $version\)\s*$" "milestone marked '(done, $Tag)'"
$log = Get-Section $LogPath "^## .*\b$version\)\s*$" "learning-log entry headed '... $Tag)'"

# The plan's heading becomes the title; demote both sections one level under it.
$title = ($plan -split "`n")[0] -replace '^## ', '' -replace '\s*\(done, [^)]+\)\s*$', ''
$planBody = (($plan -split "`n") | Select-Object -Skip 1) -join "`n"
$logBody = (($log -split "`n") | Select-Object -Skip 1) -join "`n"
@"
# Huddlefield ${Tag}: $title

## What's in it
$($planBody.Trim())

## Learning log
$($logBody.Trim())
"@
