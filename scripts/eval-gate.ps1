# ADR 0014: the local eval gate. Paid (about $1.30 a run: $1.24 for the selection eval and its judge at the baseline, cents for the lens tests): ask before running it.
# 0. Free: `gate --preflight` refuses an out-of-date baseline or uncommitted changes before anything is paid for.
# 1. The live lens contract tests on every fixture. A failure stops here; nothing is written.
# 2. The remedy-selection eval on today's lens, playbook, synthesis and eval files, against evals/selection/baseline.json.
#    It writes evals/gate/last.json, which you commit with the change it covers. The pre-push hook refuses a v* tag
#    unless that record passed on today's files (`dotnet run --project evals/Huddlefield.Evals -- gate-check`, free).
# The key comes from the HUDDLEFIELD_ANTHROPIC_API_KEY user env var, as for every paid run.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
  if (-not $env:HUDDLEFIELD_ANTHROPIC_API_KEY) { throw 'HUDDLEFIELD_ANTHROPIC_API_KEY is not set.' }

  dotnet build -warnaserror --nologo -v quiet
  if ($LASTEXITCODE) { throw 'Build failed.' }

  # Free: an out-of-date baseline or uncommitted change would refuse the record after the paid lens tests.
  dotnet run --project evals/Huddlefield.Evals --no-build -- gate --preflight
  if ($LASTEXITCODE) { throw 'Gate preflight failed: nothing paid has run.' }

  # Never re-record fixtures here: they are gate inputs, and a leftover HUDDLEFIELD_RECORD_FIXTURES=1 would rewrite them.
  $recording = $env:HUDDLEFIELD_RECORD_FIXTURES
  $env:HUDDLEFIELD_LIVE_TESTS = '1'
  Remove-Item Env:HUDDLEFIELD_RECORD_FIXTURES -ErrorAction SilentlyContinue
  try {
    dotnet test --no-build --filter live=true
    if ($LASTEXITCODE) { throw 'The live lens tests failed: no gate record written.' }
  } finally {
    Remove-Item Env:HUDDLEFIELD_LIVE_TESTS
    if ($null -ne $recording) { $env:HUDDLEFIELD_RECORD_FIXTURES = $recording }
  }

  dotnet run --project evals/Huddlefield.Evals --no-build -- gate --lens-tests passed
  exit $LASTEXITCODE
} finally {
  Pop-Location
}
