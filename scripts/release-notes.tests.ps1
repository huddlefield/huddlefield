# M7 Step 4: scripts/release-notes.ps1 builds notes from the real docs for a closed milestone, and refuses a tag whose
# plan marker or learning-log entry is missing, doubled or for another version. ci.yml runs this. Copies go to a temp
# folder, never the repo.
$ErrorActionPreference = 'Stop'
$notes = Join-Path $PSScriptRoot 'release-notes.ps1'
$root = Join-Path $PSScriptRoot '..'
$failures = [System.Collections.Generic.List[string]]::new()

# The real docs: v0.6.0 closed M6.
$real = (& $notes -Tag v0.6.0 -PlanPath (Join-Path $root 'docs/plan.md') -LogPath (Join-Path $root 'docs/learning-log.md')) -join "`n"
foreach ($expected in '# Huddlefield v0.6.0: M6 — MCP server; Python assistant (Agent SDK)', '## What''s in it', '## Learning log',
  '- [x] Step 1: ADR 0013', '| # | What happened |', '**Patterns worth keeping:**') {
  if (-not $real.Contains($expected)) { $failures.Add("real v0.6.0 notes lack '$expected'") }
}
foreach ($unexpected in '(done, v0.6.0)', '## M7', '## M5', 'closed 2026-11-09') {
  if ($real.Contains($unexpected)) { $failures.Add("real v0.6.0 notes contain '$unexpected'") }
}

$plan = @"
# Plan
## M1 — First (done, v0.1.0)
- [x] Step 1: one
## M2 — Second (done, v0.2.0)
- [x] Step 1: two
## M3 — Third (current)
- [ ] Step 1: three
"@
$log = @"
# Learning log
## M1 — First (closed 2026-01-01, v0.1.0)
lesson one
## M2 — Second (closed 2026-02-01, v0.2.0)
lesson two
"@
$temp = Join-Path ([System.IO.Path]::GetTempPath()) "release-notes-tests-$PID"
New-Item -ItemType Directory -Path $temp -Force | Out-Null
try {
  function Invoke-Notes([string]$tag, [string]$planText, [string]$logText) {
    Set-Content (Join-Path $temp 'plan.md') $planText -NoNewline
    Set-Content (Join-Path $temp 'log.md') $logText -NoNewline
    (& $notes -Tag $tag -PlanPath (Join-Path $temp 'plan.md') -LogPath (Join-Path $temp 'log.md')) -join "`n"
  }

  $ok = Invoke-Notes v0.1.0 $plan $log
  if (-not ($ok.Contains('# Huddlefield v0.1.0: M1 — First') -and $ok.Contains('- [x] Step 1: one') -and $ok.Contains('lesson one')) -or
      $ok.Contains('two')) { $failures.Add("v0.1.0 notes wrong:`n$ok") }

  # A '## ' line inside a code fence doesn't end the section.
  $fenced = Invoke-Notes v0.1.0 $plan ($log -replace 'lesson one', "lesson one`n``````md`n## not a heading`n```````nafter the fence")
  if (-not $fenced.Contains('after the fence') -or $fenced.Contains('lesson two')) { $failures.Add("fenced notes wrong:`n$fenced") }

  # A heading-like example inside a code fence isn't a second entry (M7 close review).
  $example = Invoke-Notes v0.1.0 $plan ($log -replace '# Learning log', "# Learning log`n``````md`n## M1 — First (closed 2026-01-01, v0.1.0)`n``````")
  if (-not $example.Contains('lesson one')) { $failures.Add("notes with a fenced example heading wrong:`n$example") }

  # A shorter or other-character fence line inside a fence is text, not its end (M7 close review).
  $nested = Invoke-Notes v0.1.0 $plan ($log -replace 'lesson one', "lesson one`n````````md`n``````n## M1 — First (closed 2026-01-01, v0.1.0)`n## not the end`n`````````nafter the fence")
  if (-not ($nested.Contains('not the end') -and $nested.Contains('after the fence')) -or $nested.Contains('lesson two')) { $failures.Add("nested-fence notes wrong:`n$nested") }

  # Each case must throw: name = @(tag, plan, log).
  $cases = [ordered]@{
    'not a version tag'      = @('v0.2', $plan, $log)
    'prerelease tag'         = @('v0.2.0-rc1', $plan, $log)
    'leading zero'           = @('v0.02.0', ($plan -replace 'v0\.2\.0', 'v0.02.0'), ($log -replace 'v0\.2\.0', 'v0.02.0'))
    'upper-case V'           = @('V0.1.0', ($plan -replace 'v0\.1\.0', 'V0.1.0'), ($log -replace 'v0\.1\.0', 'V0.1.0'))
    'no plan marker'         = @('v0.3.0', $plan, ($log + "`n## M3 — Third (closed 2026-03-01, v0.3.0)`nx"))
    'no learning-log entry'  = @('v0.3.0', ($plan -replace '\(current\)', '(done, v0.3.0)'), $log)
    'marker for v0.2.00'     = @('v0.2.0', ($plan -replace 'v0\.2\.0', 'v0.2.00'), $log)
    'doubled plan marker'    = @('v0.1.0', ($plan -replace 'Second \(done, v0\.2\.0\)', 'Second (done, v0.1.0)'), $log)
    'doubled log entry'      = @('v0.1.0', $plan, ($log -replace '2026-02-01, v0\.2\.0', '2026-02-01, v0.1.0'))
    'upper-case Done'        = @('v0.1.0', ($plan -replace '\(done, v0\.1\.0\)', '(Done, v0.1.0)'), $log)
    'only body mentions it'  = @('v0.1.0', $plan, ($log -replace '## M1 — First \(closed 2026-01-01, v0\.1\.0\)', 'see M1 (v0.1.0)'))
  }
  foreach ($case in $cases.GetEnumerator()) {
    $threw = $false
    $tag, $planText, $logText = $case.Value
    try { Invoke-Notes $tag $planText $logText | Out-Null } catch { $threw = $true }
    if (-not $threw) { $failures.Add("'$($case.Key)' was not refused") }
  }
}
finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }

if ($failures.Count) { throw "release-notes.ps1 tests failed:`n- $($failures -join "`n- ")" }
"release-notes.ps1: real v0.6.0 notes and $($cases.Count) refusals checked."
