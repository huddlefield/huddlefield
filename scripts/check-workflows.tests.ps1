# ADR 0014, M7 Step 5: the real workflows must pass scripts/check-workflows.ps1, and each copy with one limit loosened
# must fail it. ci.yml runs this after the check itself. Copies go to a temp folder, never the repo.
$ErrorActionPreference = 'Stop'
$check = Join-Path $PSScriptRoot 'check-workflows.ps1'
$source = Join-Path $PSScriptRoot '../.github/workflows'
# Pins are read from the workflows, so a Dependabot update doesn't break these cases.
function Get-Pin([string]$file, [string]$action) {
  $m = [regex]::Match((Get-Content (Join-Path $source $file) -Raw), "actions/$action@[0-9a-f]{40} # v[0-9.]+")
  if (-not $m.Success) { throw "No pinned actions/$action in $file." }
  $m.Value
}
$checkout = Get-Pin 'ci.yml' 'checkout'
$dotnet = Get-Pin 'ci.yml' 'setup-dotnet'
$cache = Get-Pin 'ci.yml' 'cache'
$download = Get-Pin 'release.yml' 'download-artifact'

# Each case: name = @(file, find, replace[, find, replace...]); every find must exist in that file.
$cases = [ordered]@{
  'top permissions read'            = @('ci.yml', "permissions: {}`n", "permissions:`n  contents: read`n")
  'top write-all'                   = @('release.yml', 'permissions: {}', 'permissions: write-all')
  'job without permissions'         = @('ci.yml', "    timeout-minutes: 5`n    permissions:`n      contents: read`n", "    timeout-minutes: 5`n")
  'job permissions read-all'        = @('ci.yml', "    timeout-minutes: 5`n    permissions:`n      contents: read`n", "    timeout-minutes: 5`n    permissions: read-all`n")
  'contents write in ci'            = @('ci.yml', "    timeout-minutes: 15`n    permissions:`n      contents: read`n", "    timeout-minutes: 15`n    permissions:`n      contents: write`n")
  'extra read scope'                = @('release.yml', "    timeout-minutes: 20`n    permissions:`n      contents: read`n", "    timeout-minutes: 20`n    permissions:`n      contents: read`n      actions: read`n")
  'write in release build'          = @('release.yml', "    timeout-minutes: 20`n    permissions:`n      contents: read`n", "    timeout-minutes: 20`n    permissions:`n      contents: write`n")
  'packages write in release'       = @('release.yml', "      contents: write`n", "      contents: write`n      packages: write`n")
  'id-token in release'             = @('release.yml', "      contents: write`n", "      contents: write`n      id-token: write`n")
  'contents write in attest'        = @('release.yml', "      attestations: write`n", "      attestations: write`n      contents: write`n")
  'attestations write in publish'   = @('release.yml', "    environment: nuget`n    permissions:`n      id-token: write`n", "    environment: nuget`n    permissions:`n      id-token: write`n      attestations: write`n")
  'publish environment dropped'     = @('release.yml', "    environment: nuget`n", '')
  'publish environment renamed'     = @('release.yml', "    environment: nuget`n", "    environment: other`n")
  'nuget environment in attest'     = @('release.yml', "    timeout-minutes: 10`n    permissions:`n", "    timeout-minutes: 10`n    environment: nuget`n    permissions:`n")
  'job token in publish'            = @('release.yml', '          NUGET_USER: MichaelSafro75', "          NUGET_USER: MichaelSafro75`n          GH_TOKEN: `${{ github.token }}")
  'stored key in publish'           = @('release.yml', '          NUGET_USER: MichaelSafro75', "          NUGET_USER: MichaelSafro75`n          KEY: `${{ secrets.NUGET_API_KEY }}")
  'checkout in attest'              = @('release.yml', "      attestations: write`n`n    steps:`n", "      attestations: write`n`n    steps:`n      - uses: $checkout`n        with:`n          persist-credentials: false`n`n")
  'checkout in release'             = @('release.yml', "        shell: bash`n`n    steps:`n      # No name", "        shell: bash`n`n    steps:`n      - uses: $checkout`n        with:`n          persist-credentials: false`n`n      # No name")
  'checkout in publish'             = @('release.yml', "      - name: Publish to nuget.org`n", "      - uses: $checkout`n        with:`n          persist-credentials: false`n`n      - name: Publish to nuget.org`n")
  'repo script in publish'          = @('release.yml', '          dotnet nuget push ', "          pwsh -NoProfile -File scripts/x.ps1`n          dotnet nuget push ")
  'git clone in publish'            = @('release.yml', '          dotnet nuget push ', "          git clone `"`$URL`" repo`n          dotnet nuget push ")
  'dotnet run in publish'           = @('release.yml', '          dotnet nuget push ', "          dotnet run --project x`n          dotnet nuget push ")
  'read scope in publish'           = @('release.yml', "    environment: nuget`n    permissions:`n      id-token: write`n", "    environment: nuget`n    permissions:`n      id-token: write`n      contents: read`n")
  'attest without a tag'            = @('release.yml', "    needs: [build, downloads]`n    if: github.event_name == 'push'`n", "    needs: [build, downloads]`n")
  'publish without a tag'           = @('release.yml', "    needs: [release]`n    if: github.event_name == 'push'`n", "    needs: [release]`n")
  'action by tag'                   = @('ci.yml', $dotnet, 'actions/setup-dotnet@v6')
  'short SHA'                       = @('ci.yml', $dotnet, ($dotnet -replace '@([0-9a-f]{7})[0-9a-f]+', '@$1'))
  'no version comment'              = @('release.yml', "$download`n", (($download -replace ' #.*') + "`n"))
  'third-party action'              = @('ci.yml', $cache, ($cache -replace '^actions/', 'someone/'))
  'local action'                    = @('ci.yml', $cache, './.github/actions/cache')
  'checkout keeps token in ci'      = @('ci.yml', "          fetch-depth: 2`n          persist-credentials: false`n", "          fetch-depth: 2`n")
  'checkout keeps token in release' = @('release.yml', "          persist-credentials: false`n", "          persist-credentials: true`n")
  'bare checkout'                   = @('release.yml', "      - uses: $checkout`n        with:`n          persist-credentials: false`n", "      - uses: $checkout`n")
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
  'github-script'                   = @('ci.yml', $cache, ($cache -replace '^actions/cache', 'actions/github-script'))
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
