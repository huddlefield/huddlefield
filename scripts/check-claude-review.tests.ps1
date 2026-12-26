# ADR 0014: the real claude-review.yml must pass scripts/check-claude-review.ps1, and each copy with one limit loosened
# must fail it. ci.yml runs this after the check itself. Copies go to a temp folder, never the repo.
$ErrorActionPreference = 'Stop'
$check = Join-Path $PSScriptRoot 'check-claude-review.ps1'
$source = Join-Path $PSScriptRoot '../.github/workflows/claude-review.yml'
$wf = (Get-Content $source -Raw) -replace "`r`n", "`n"
$ruleLine = '          ANTHROPIC_FEDERATION_RULE_ID: ${{ vars.ANTHROPIC_FEDERATION_RULE_ID }}' + "`n"
# Pins are read from the workflow, so a Dependabot update doesn't break these cases.
function Get-Pin([string]$action) {
  $m = [regex]::Match($wf, "actions/$action@[0-9a-f]{40}")
  if (-not $m.Success) { throw "No pinned actions/$action in claude-review.yml." }
  $m.Value
}
$node = Get-Pin 'setup-node'
$download = Get-Pin 'download-artifact'
$checkout = Get-Pin 'checkout'

# Each case: name = @(find, replace[, find, replace...]); every find must exist in the workflow.
$cases = [ordered]@{
  'no --restricted (still in a comment)' = @('--restricted --tools', '--tools')
  'contents: write'                     = @("      contents: read`n", "      contents: write`n")
  'pull_request_target'                 = @('  pull_request:', '  pull_request_target:')
  'extra trigger'                       = @("on:`n", "on:`n  workflow_dispatch:`n")
  'fork guard dropped'                  = @('github.event.pull_request.head.repo.full_name == github.repository &&', '')
  'fork guard defeated'                 = @("== 'claude-review')", "== 'claude-review') || true")
  'extra permission in review'          = @("      contents: read`n", "      contents: read`n      issues: read`n")
  'top permissions widened'             = @('permissions: {}', 'permissions: read-all')
  'third-party action in review'        = @($node, ($node -replace '^actions/', 'someone/'))
  'action by tag in review'             = @($node, 'actions/setup-node@v7')
  'install from the head'               = @('git show "$BASE_SHA:.github/claude-review/$f"', 'git show "$HEAD_SHA:.github/claude-review/$f"')
  'PR npm config allowed'               = @(' --userconfig /dev/null', '')
  'symlink check dropped'               = @("grep -q '^120000'", "grep -q '^999999'")
  'prompt from the head'                = @('git show "$BASE_SHA:.github/claude-review/prompt.md"', 'git show "$HEAD_SHA:.github/claude-review/prompt.md"')
  'no redaction'                        = @('s/sk-ant-', 's/xx-')
  'no JWT redaction'                    = @('s/eyJ', 's/xxx')
  'budget 5'                            = @('--max-budget-usd 1.00', '--max-budget-usd 5')
  'second budget'                       = @('--max-budget-usd 1.00', '--max-budget-usd 1.00 --max-budget-usd 50')
  'extra tools'                         = @('--max-turns 20', '--max-turns 20 --tools Bash')
  'default tools'                       = @('--max-turns 20', '--max-turns 20 --tools default')
  'other flag'                          = @('--max-turns 20', '--max-turns 20 --verbose')
  'bypass'                              = @('--permission-mode dontAsk', '--permission-mode bypassPermissions')
  'second claude call'                  = @('node_modules/.bin/claude --version', 'node_modules/.bin/claude -p hi')
  'stored key added'                    = @($ruleLine, ($ruleLine + "          ANTHROPIC_API_KEY: `${{ secrets.CLAUDE_CI_API_KEY }}`n"))
  'rule id at job level'                = @($ruleLine, '', "      HEAD_SHA:", "      ANTHROPIC_FEDERATION_RULE_ID: `${{ vars.ANTHROPIC_FEDERATION_RULE_ID }}`n      HEAD_SHA:")
  'key not unset'                       = @('unset ANTHROPIC_API_KEY ', 'unset ')
  'any audience'                        = @('&audience=https://api.anthropic.com', '')
  'token file in the review folder'     = @('ANTHROPIC_IDENTITY_TOKEN_FILE="$RUNNER_TEMP/oidc/token"', 'ANTHROPIC_IDENTITY_TOKEN_FILE="$REVIEW_DIR/token"')
  'token file kept'                     = @('rm -f "$ANTHROPIC_IDENTITY_TOKEN_FILE"', 'true')
  'request variables kept'              = @('unset ACTIONS_ID_TOKEN_REQUEST_TOKEN ACTIONS_ID_TOKEN_REQUEST_URL', 'true')
  'second token request'                = @('rm -f "$ANTHROPIC_IDENTITY_TOKEN_FILE"', "rm -f `"`$ANTHROPIC_IDENTITY_TOKEN_FILE`"`n          curl -fsS `"`$ACTIONS_ID_TOKEN_REQUEST_URL&audience=x`"")
  'id-token in post'                    = @("      pull-requests: write`n", "      pull-requests: write`n      id-token: write`n")
  'contents write in post'              = @("      pull-requests: write`n", "      pull-requests: write`n      contents: write`n")
  'secret by index in post'             = @('GH_TOKEN: ${{ github.token }}', 'GH_TOKEN: ${{ secrets[''X''] }}')
  'all secrets in post'                 = @('GH_TOKEN: ${{ github.token }}', 'GH_TOKEN: ${{ toJSON(secrets) }}')
  'key in post env'                     = @('REPO: ${{ github.repository }}', 'ANTHROPIC_API_KEY: x')
  'rule in post env'                    = @('REPO: ${{ github.repository }}', 'RULE: ${{ vars.ANTHROPIC_FEDERATION_RULE_ID }}')
  'checkout in post'                    = @("      - uses: $download", "      - uses: $checkout`n      - uses: $download")
  'third-party action in post'          = @($download, ($download -replace '^actions/', 'someone/'))
  'action by tag in post'               = @($download, 'actions/download-artifact@v8')
  'review text run in post'             = @('gh api -X PATCH', 'eval gh api -X PATCH')
  'no comment cap'                      = @('head -c 60000', 'cat')
}

$dir = Join-Path ([IO.Path]::GetTempPath()) "claude-review-check-$PID"
New-Item -ItemType Directory -Force $dir | Out-Null
$bad = [System.Collections.Generic.List[string]]::new()
try {
  $real = Join-Path $dir 'real.yml'
  Set-Content $real $wf -NoNewline
  try { & $check -Path $real | Out-Null } catch { $bad.Add("the real workflow fails: $($_.Exception.Message)") }

  foreach ($name in $cases.Keys) {
    $pairs = $cases[$name]
    $text = $wf
    for ($i = 0; $i -lt $pairs.Count; $i += 2) {
      if (-not $text.Contains($pairs[$i])) { $bad.Add("${name}: '$($pairs[$i])' not found (update the case)"); $text = $null; break }
      $text = $text.Replace($pairs[$i], $pairs[$i + 1])
    }
    if ($null -eq $text) { continue }
    $file = Join-Path $dir (($name -replace '\W', '_') + '.yml')
    Set-Content $file $text -NoNewline
    $failed = $false
    try { & $check -Path $file | Out-Null } catch { $failed = $true }
    if (-not $failed) { $bad.Add("${name}: passed the check") }
  }
} finally {
  Remove-Item -Recurse -Force $dir
}

if ($bad.Count) { throw "Claude review limit tests failed:`n- $($bad -join "`n- ")" }
"Claude review limit tests passed ($($cases.Count) loosened copies fail)."
