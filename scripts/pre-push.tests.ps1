# M7 close: .githooks/pre-push refuses pushes to main, more than one new v* tag, and a tag that isn't the checked-out
# commit, and lets branch pushes and tag deletions through. Each case stops before the hook's gate-check, so nothing
# here builds or pays. ci.yml runs this on both OSes.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$hook = Join-Path $root '.githooks/pre-push'
# Git for Windows puts bash, not always sh, on PATH; the hook is POSIX sh either way.
$shell = (Get-Command sh -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1) ??
  (Get-Command bash -CommandType Application | Select-Object -First 1)
$zero = '0' * 40
$head = (git -C $root rev-parse HEAD).Trim()
$other = 'f' * 40 # not a commit in this checkout

# Each case: name = @(stdin lines, expected exit code, text stderr must contain).
$cases = [ordered]@{
  'branch push'             = @("refs/heads/x $head refs/heads/x $zero", 0, '')
  'nothing pushed'          = @('', 0, '')
  'push to main'            = @("refs/heads/main $head refs/heads/main $zero", 1, 'direct pushes to main are blocked')
  'two new tags'            = @("refs/tags/v9.0.0 $head refs/tags/v9.0.0 $zero`nrefs/tags/v9.0.1 $head refs/tags/v9.0.1 $zero", 1, 'one v* tag at a time')
  'tag deleted with branch' = @("(delete) $zero refs/tags/v9.0.0 $head`nrefs/heads/x $head refs/heads/x $zero", 0, '')
  'tag on another commit'   = @("refs/tags/v9.0.0 $other refs/tags/v9.0.0 $zero", 1, 'check out the tagged commit')
  'main after a branch'     = @("refs/heads/x $head refs/heads/x $zero`nrefs/heads/main $head refs/heads/main $zero", 1, 'direct pushes to main are blocked')
}

$failures = [System.Collections.Generic.List[string]]::new()
Push-Location $root
try {
  foreach ($case in $cases.GetEnumerator()) {
    $stdin, $expected, $text = $case.Value
    $stderr = Join-Path ([IO.Path]::GetTempPath()) "pre-push-test-$PID.txt"
    $refs = if ($stdin) { $stdin + "`n" } else { '' }
    $refs | & $shell.Source $hook 2> $stderr | Out-Null
    $code = $LASTEXITCODE
    $errors = Get-Content $stderr -Raw -ErrorAction SilentlyContinue
    Remove-Item $stderr -ErrorAction SilentlyContinue
    if ($code -ne $expected) { $failures.Add("$($case.Key): exit $code, expected $expected ($errors)") }
    elseif ($text -and -not "$errors".Contains($text)) { $failures.Add("$($case.Key): stderr lacks '$text' ($errors)") }
  }
} finally {
  Pop-Location
}

if ($failures.Count) { throw "pre-push hook tests failed:`n- $($failures -join "`n- ")" }
"pre-push hook: $($cases.Count) cases checked."
