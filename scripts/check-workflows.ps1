# ADR 0014, M7 Step 5: least privilege for every workflow in .github/workflows. ci.yml runs it on every PR, and
# scripts/check-workflows.tests.ps1 checks that loosened copies fail it. docs/ci-secrets.md is the audit this enforces;
# change both together. Text checks, not a YAML parse (no parser in the toolchain), as in check-claude-review.ps1:
# blank lines and whole-line comments outside block scalars are dropped first; a line the checks can't read fails.
#   - no token scope at the top (`permissions: {}`); each job names its own, and write scopes only where audited;
#   - every action is GitHub-owned and pinned to a full commit SHA with its version as a comment;
#   - no trigger that runs with secrets on code from forks, and no `${{ }}` inside a `run:` script (injection);
#   - every checkout leaves no token in .git/config;
#   - the release jobs that hold a write scope or an OIDC token run on a tag push only and take nothing from the repo;
#   - no repository secrets at all; the job token, OIDC tokens and environments only in the audited jobs.
param([string]$Dir = (Join-Path $PSScriptRoot '../.github/workflows'))

$ErrorActionPreference = 'Stop'

# The audit (docs/ci-secrets.md): file/job => what it may hold beyond `contents: read`.
$writeScopes = @{ 'claude-review.yml/review' = @('id-token'); 'claude-review.yml/post' = @('pull-requests'); 'release.yml/release' = @('contents')
  'release.yml/attest' = @('id-token', 'attestations'); 'release.yml/publish' = @('id-token') }
$tokenJobs = @('claude-review.yml/post', 'release.yml/release')
$environments = @{ 'claude-review.yml/review' = 'claude-review'; 'release.yml/publish' = 'nuget' }
# These sign, release or publish what other jobs built: no checkout, no repo code, no read scope, tag pushes only.
$noRepoCode = @('release.yml/attest', 'release.yml/release', 'release.yml/publish')

function Get-Indent([string]$line) { ($line -replace '^(\s*).*', '$1').Length }

$failures = [System.Collections.Generic.List[string]]::new()
$files = @(Get-ChildItem $Dir -File | Where-Object { $_.Extension -in '.yml', '.yaml' })
if (-not $files) { throw "No workflows in $Dir." }

foreach ($file in $files) {
  $name = $file.Name
  # A `#` line inside a block scalar (`run: |`, `script: >`) is text, and GitHub still fills in its `${{ }}`: keep it.
  $lines = [System.Collections.Generic.List[string]]::new()
  $block = -1
  foreach ($l in (Get-Content $file.FullName -Raw) -replace "`r`n", "`n" -split "`n") {
    if (-not $l.Trim()) { continue }
    $indent = Get-Indent $l
    if ($block -ge 0 -and $indent -gt $block) { $lines.Add($l); continue }
    $block = -1
    if ($l -match '^\s*#') { continue }
    # The checks read plain `key: value` lines only: a quoted key (but the top-level "on"), a flow mapping or a space
    # before the colon would hide a run, uses or permission line from them, so it fails instead.
    if ($l -match '^\s*(?:-\s+)?["'']' -and $l -notmatch '^["'']on["'']:') { $failures.Add("${name}: '$($l.Trim())' has a quoted key; write it plain.") }
    if ($l -match '^\s*(?:-\s*)?\{' -or ($l -match '^\s*(?:-\s+)?[\w-]+:\s*\{' -and $l -notmatch '^\s*permissions:\s*\{\}\s*$')) { $failures.Add("${name}: '$($l.Trim())' is a flow mapping; write it as block keys.") }
    if ($l -match '^\s*(?:-\s+)?[\w-]+\s+:(\s|$)') { $failures.Add("${name}: '$($l.Trim())' has a space before the colon.") }
    $lines.Add($l)
    if ($l -match '^\s*(?:-\s+)?[\w-]+:\s*[|>][-+0-9]*\s*(#.*)?$') { $block = $indent }
  }
  $wf = ($lines -join "`n") + "`n"
  $parts = $wf -split '(?m)^jobs:$'
  if ($parts.Count -ne 2) { $failures.Add("${name}: must have exactly one 'jobs:' block."); continue }
  $top = $parts[0]

  if ($top -notmatch '(?m)^permissions: \{\}$') { $failures.Add("${name}: the top level must have 'permissions: {}'.") }
  # Any form: block keys, `on: [a, b]` or `on: a`.
  $on = [regex]::Match($top, '(?ms)^["'']?on["'']?:(.*?)(?=^\S|\z)')
  if (-not $on.Success) { $failures.Add("${name}: no top-level 'on:' found.") }
  elseif ($on.Groups[1].Value -match '\b(pull_request_target|workflow_run)\b') { $failures.Add("${name}: no pull_request_target or workflow_run triggers.") }
  if ($wf -match '(?i)\b(write-all|read-all)\b') { $failures.Add("${name}: no read-all or write-all.") }
  if ($wf -match '\bsecrets\b') { $failures.Add("${name}: no secrets; CI holds none (docs/ci-secrets.md).") }

  # Jobs: two-space keys under `jobs:`; any other line at that depth fails, so no job escapes the checks below.
  $jobMatches = [regex]::Matches($parts[1], '(?m)^  ([A-Za-z_][\w-]*):$')
  if (-not $jobMatches.Count) { $failures.Add("${name}: no jobs found.") }
  foreach ($odd in [regex]::Matches($parts[1], '(?m)^  (?! )(?![A-Za-z_][\w-]*:$).*$')) { $failures.Add("${name}: job key '$($odd.Value.Trim())' must be a plain name with nothing after the colon.") }
  if ($parts[1] -match '(?m)^\S') { $failures.Add("${name}: 'jobs:' must be the last top-level key.") }
  for ($j = 0; $j -lt $jobMatches.Count; $j++) {
    $start = $jobMatches[$j].Index
    $end = if ($j + 1 -lt $jobMatches.Count) { $jobMatches[$j + 1].Index } else { $parts[1].Length }
    $body = $parts[1].Substring($start, $end - $start)
    $job = "$name/$($jobMatches[$j].Groups[1].Value)"
    $allowed = @($writeScopes[$job] | Where-Object { $_ })

    $perm = [regex]::Match($body, '(?m)^    permissions:[ \t]*(\S.*)?\n((?:      .*\n)*)')
    if (-not $perm.Success) { $failures.Add("${job}: must name its own permissions.") }
    elseif ($perm.Groups[1].Success -and $perm.Groups[1].Value -ne '{}') { $failures.Add("${job}: permissions must be a list of scopes or {}.") }
    else {
      foreach ($scopeLine in $perm.Groups[2].Value -split "`n" | Where-Object { $_ }) {
        $scope = [regex]::Match($scopeLine, '^      ([a-z-]+):\s*(\S+)\s*$')
        if (-not $scope.Success) { $failures.Add("${job}: permission line '$($scopeLine.Trim())' must be 'scope: level' with nothing after it."); continue }
        $key = $scope.Groups[1].Value; $level = $scope.Groups[2].Value
        if ($level -notin 'read', 'write', 'none') { $failures.Add("${job}: unknown level '$level' for $key.") }
        if ($level -eq 'write' -and $key -notin $allowed) { $failures.Add("${job}: '${key}: write' is not in the audit.") }
        if ($level -eq 'read' -and $key -ne 'contents') { $failures.Add("${job}: '${key}: read' is not in the audit.") }
      }
      foreach ($key in $allowed) {
        if ($perm.Groups[2].Value -notmatch "(?m)^      ${key}: write\s*$") { $failures.Add("${job}: the audit lists '${key}: write'; update docs/ci-secrets.md and this script together.") }
      }
    }

    if ($job -in $noRepoCode) {
      if ($body -notmatch "(?m)^    if: github\.event_name == 'push'$") { $failures.Add("${job}: must run on a tag push only (if: github.event_name == 'push').") }
      foreach ($u in [regex]::Matches($body, '(?m)^\s*(?:-\s+)?uses:\s*([^@\s]+)')) {
        if ($u.Groups[1].Value -notin 'actions/download-artifact', 'actions/attest') { $failures.Add("${job}: may not use $($u.Groups[1].Value); it takes only the other jobs' files.") }
      }
      if ($body -match '\b(pwsh|powershell|git|scripts/|gh repo|gh api)\b|\bdotnet (?!nuget push )') { $failures.Add("${job}: may not run '$($Matches[0].Trim())'; nothing from the repo runs here.") }
      if ($perm.Success -and $perm.Groups[2].Value -match ':\s*read\s*$') { $failures.Add("${job}: needs no read scope.") }
    }
    if ($body -match 'github\.token|GITHUB_TOKEN' -and $job -notin $tokenJobs) { $failures.Add("${job}: may not use the job token.") }
    if ($body -match 'ACTIONS_ID_TOKEN_REQUEST' -and $allowed -notcontains 'id-token') { $failures.Add("${job}: may not request an OIDC token.") }
    $envMatch = [regex]::Match($body, '(?m)^    environment:\s*(\S+)\s*$')
    if ($envMatch.Success -and $environments[$job] -ne $envMatch.Groups[1].Value) { $failures.Add("${job}: environment '$($envMatch.Groups[1].Value)' is not in the audit.") }
    if ($body -match '(?m)^    environment:' -and -not $envMatch.Success) { $failures.Add("${job}: environment must be a plain name.") }
    if ($environments.ContainsKey($job) -and -not $envMatch.Success) { $failures.Add("${job}: must run in environment '$($environments[$job])'.") }
  }

  # Actions: GitHub-owned, full SHA, version comment. Steps: checkouts keep no token; no expressions inside scripts.
  for ($i = 0; $i -lt $lines.Count; $i++) {
    $line = $lines[$i]
    $use = [regex]::Match($line, '^(\s*)(?:-\s+)?uses:\s*(\S+)(.*)$')
    if ($use.Success) {
      $ref = $use.Groups[2].Value
      # github-script runs `with: script:` as code, which the expression check below doesn't read.
      if ($ref -match '^actions/github-script@') { $failures.Add("${name}: no actions/github-script; use a run step with env.") }
      elseif ($ref -notmatch '^actions/[\w.-]+@[0-9a-f]{40}$') { $failures.Add("${name}: '$ref' must be an actions/* action pinned to a full commit SHA.") }
      elseif ($use.Groups[3].Value -notmatch '^\s+#\s*v\d+\.\d+\.\d+\s*$') { $failures.Add("${name}: '$ref' needs its version as a comment (# vX.Y.Z).") }
      if ($ref -match '^actions/checkout@') {
        # The step runs until the next line indented no deeper than its own `-` or key.
        $indent = Get-Indent $line
        $step = ''
        for ($k = $i + 1; $k -lt $lines.Count; $k++) {
          if ((Get-Indent $lines[$k]) -le $indent) { break }
          $step += $lines[$k] + "`n"
        }
        if ($step -notmatch '(?m)^\s+persist-credentials: false\s*$') { $failures.Add("${name}: checkout at '$($line.Trim())' must set persist-credentials: false.") }
      }
    }
    $run = [regex]::Match($line, '^(\s*)(?:-\s+)?run:\s*(.*)$')
    if ($run.Success) {
      if ($run.Groups[2].Value -match '\$\{\{') { $failures.Add("${name}: '$($line.Trim())' puts an expression in a script; pass it through env.") }
      if ($run.Groups[2].Value -match '^[|>]') {
        $indent = Get-Indent $line
        for ($k = $i + 1; $k -lt $lines.Count; $k++) {
          if ((Get-Indent $lines[$k]) -le $indent) { break }
          if ($lines[$k] -match '\$\{\{') { $failures.Add("${name}: '$($lines[$k].Trim())' puts an expression in a script; pass it through env.") }
        }
      }
    }
  }
}

if ($failures.Count) { throw "Workflow limits loosened:`n- $($failures -join "`n- ")" }
"Workflow limits checked ($($files.Count) workflows)."
