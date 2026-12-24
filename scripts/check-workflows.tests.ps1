# ADR 0014, M7 Step 5: the real workflows must pass scripts/check-workflows.ps1, and each copy with one limit loosened
# must fail it. ci.yml runs this after the check itself. Copies go to a temp folder, never the repo.
$ErrorActionPreference = 'Stop'
$check = Join-Path $PSScriptRoot 'check-workflows.ps1'
$source = Join-Path $PSScriptRoot '../.github/workflows'
$checkout = 'actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1'
$download = 'actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333 # v8.0.2'

# Each case: name = @(file, find, replace[, find, replace...]); every find must exist in that file.
$cases = [ordered]@{
  'top permissions read'            = @('ci.yml', "permissions: {}`n", "permissions:`n  contents: read`n")
  'top write-all'                   = @('release.yml', 'permissions: {}', 'permissions: write-all')
  'job without permissions'         = @('ci.yml', "    timeout-minutes: 10`n    permissions:`n      contents: read`n", "    timeout-minutes: 10`n")
  'job permissions read-all'        = @('ci.yml', "    timeout-minutes: 10`n    permissions:`n      contents: read`n", "    timeout-minutes: 10`n    permissions: read-all`n")
  'contents write in ci'            = @('ci.yml', "    timeout-minutes: 15`n    permissions:`n      contents: read`n", "    timeout-minutes: 15`n    permissions:`n      contents: write`n")
  'extra read scope'                = @('release.yml', "    timeout-minutes: 20`n    permissions:`n      contents: read`n", "    timeout-minutes: 20`n    permissions:`n      contents: read`n      actions: read`n")
  'write in release build'          = @('release.yml', "    timeout-minutes: 20`n    permissions:`n      contents: read`n", "    timeout-minutes: 20`n    permissions:`n      contents: write`n")
  'packages write in release'       = @('release.yml', "      contents: write`n", "      contents: write`n      packages: write`n")
  'id-token in release'             = @('release.yml', "      contents: write`n", "      contents: write`n      id-token: write`n")
  'action by tag'                   = @('ci.yml', 'actions/setup-python@6d4fd22b20465ccc0f7354476588e8df7c9ca0e0 # v7.1.0', 'actions/setup-python@v7')
  'short SHA'                       = @('ci.yml', 'actions/setup-python@6d4fd22b20465ccc0f7354476588e8df7c9ca0e0', 'actions/setup-python@6d4fd22')
  'no version comment'              = @('release.yml', "$download`n", "actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333`n")
  'third-party action'              = @('ci.yml', 'actions/cache@55cc8345863c7cc4c66a329aec7e433d2d1c52a9', 'someone/cache@55cc8345863c7cc4c66a329aec7e433d2d1c52a9')
  'local action'                    = @('ci.yml', 'actions/cache@55cc8345863c7cc4c66a329aec7e433d2d1c52a9 # v6.1.0', './.github/actions/cache')
  'checkout keeps token in ci'      = @('ci.yml', "          fetch-depth: 2`n          persist-credentials: false`n", "          fetch-depth: 2`n")
  'checkout keeps token in release' = @('release.yml', "          persist-credentials: false`n", "          persist-credentials: true`n")
  'bare checkout'                   = @('ci.yml', "      - uses: $checkout`n        with:`n          persist-credentials: false`n", "      - uses: $checkout`n")
  'pull_request_target'             = @('ci.yml', '  pull_request:', '  pull_request_target:')
  'workflow_run'                    = @('release.yml', '  workflow_dispatch:', "  workflow_dispatch:`n  workflow_run:`n    workflows: [CI]")
  'secret in ci'                    = @('ci.yml', '  DOTNET_NOLOGO: true', "  DOTNET_NOLOGO: true`n  KEY: `${{ secrets.X }}")
  'token in release build'          = @('release.yml', '      IS_TAG: ${{ github.event_name == ''push'' }}', "      IS_TAG: `${{ github.event_name == 'push' }}`n      GH_TOKEN: `${{ github.token }}")
  'OIDC request in ci'              = @('ci.yml', '          "MCP client setup checked."', "          `"MCP client setup checked.`"`n          curl `"`$env:ACTIONS_ID_TOKEN_REQUEST_URL`"")
  'unaudited environment'           = @('release.yml', "    timeout-minutes: 5`n", "    timeout-minutes: 5`n    environment: release`n")
  'review environment dropped'      = @('claude-review.yml', "    environment: claude-review`n", '')
  'expression in a script'          = @('release.yml', 'gh release create "$TAG"', 'gh release create "${{ github.ref_name }}"')
  'expression in a one-line run'    = @('ci.yml', 'run: pwsh -NoProfile -File scripts/release-notes.tests.ps1', 'run: echo ${{ github.event.pull_request.title }}')
  # M7 close review: forms the text check used to miss.
  'pull_request_target in a list'   = @('claude-review.yml', "on:`n  pull_request:`n    types: [opened, ready_for_review, labeled]`n", "on: [pull_request, pull_request_target]`n")
  'pull_request_target as a scalar' = @('claude-review.yml', "on:`n  pull_request:`n    types: [opened, ready_for_review, labeled]`n", "on: pull_request_target`n")
  'expression in a script comment'  = @('release.yml', '          # Case-sensitive and no leading zeros', '          # ${{ github.event.head_commit.message }} Case-sensitive and no leading zeros')
  'secret in a script comment'      = @('release.yml', '          # Case-sensitive and no leading zeros', '          # ${{ secrets.X }} Case-sensitive and no leading zeros')
  'write scope with a comment'      = @('release.yml', "    timeout-minutes: 20`n    permissions:`n      contents: read`n", "    timeout-minutes: 20`n    permissions:`n      contents: write # tags`n")
  'job key with a comment'          = @('claude-review.yml', "jobs:`n  review:`n", "jobs:`n  extra: # x`n    runs-on: ubuntu-latest`n    permissions:`n      contents: write`n    steps:`n      - run: echo hi`n  review:`n")
  'quoted job key'                  = @('claude-review.yml', "jobs:`n  review:`n", "jobs:`n  `"extra`":`n    runs-on: ubuntu-latest`n    permissions:`n      contents: write`n    steps:`n      - run: echo hi`n  review:`n")
  'quoted run key'                  = @('ci.yml', 'run: pwsh -NoProfile -File scripts/release-notes.tests.ps1', '"run": echo ${{ github.event.pull_request.title }}')
  'flow-mapping step'               = @('ci.yml', 'run: pwsh -NoProfile -File scripts/release-notes.tests.ps1', '{ run: "echo ${{ github.event.pull_request.title }}" }')
  'space before the colon'          = @('ci.yml', 'run: pwsh -NoProfile -File scripts/release-notes.tests.ps1', 'run : echo ${{ github.event.pull_request.title }}')
  'github-script'                   = @('ci.yml', 'actions/cache@55cc8345863c7cc4c66a329aec7e433d2d1c52a9 # v6.1.0', 'actions/github-script@55cc8345863c7cc4c66a329aec7e433d2d1c52a9 # v7.0.1')
}

$dir = Join-Path ([IO.Path]::GetTempPath()) "workflows-check-$PID"
$bad = [System.Collections.Generic.List[string]]::new()
try {
  $originals = @{}
  foreach ($f in Get-ChildItem $source -File -Filter *.yml) { $originals[$f.Name] = (Get-Content $f.FullName -Raw) -replace "`r`n", "`n" }

  function Write-Copy([string]$case, [hashtable]$changed) {
    $target = Join-Path $dir ($case -replace '\W', '_')
    New-Item -ItemType Directory -Force $target | Out-Null
    foreach ($n in $originals.Keys) { Set-Content (Join-Path $target $n) ($changed[$n] ?? $originals[$n]) -NoNewline }
    $target
  }

  $real = Write-Copy 'real' @{}
  try { & $check -Dir $real | Out-Null } catch { $bad.Add("the real workflows fail: $($_.Exception.Message)") }

  foreach ($name in $cases.Keys) {
    $spec = $cases[$name]
    $text = $originals[$spec[0]]
    for ($i = 1; $i -lt $spec.Count; $i += 2) {
      if (-not $text.Contains($spec[$i])) { $bad.Add("${name}: '$($spec[$i])' not found in $($spec[0]) (update the case)"); $text = $null; break }
      $text = $text.Replace($spec[$i], $spec[$i + 1])
    }
    if ($null -eq $text) { continue }
    $copy = Write-Copy $name @{ $spec[0] = $text }
    $failed = $false
    try { & $check -Dir $copy | Out-Null } catch { $failed = $true }
    if (-not $failed) { $bad.Add("${name}: passed the check") }
  }
} finally {
  if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
}

if ($bad.Count) { throw "Workflow limit tests failed:`n- $($bad -join "`n- ")" }
"Workflow limit tests passed ($($cases.Count) loosened copies fail)."
