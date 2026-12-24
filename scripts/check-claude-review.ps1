# ADR 0014: checks that .github/workflows/claude-review.yml keeps its limits. ci.yml runs it on every PR, and
# scripts/check-claude-review.tests.ps1 checks that loosened copies fail it.
# The review stays headless, read-only and capped. The job that reaches the API (OIDC federation, no stored key; M7
# Step 5) holds no write scope beyond its own OIDC token, and the job that posts never reaches the API. Text checks,
# not a YAML parse (no parser in the toolchain): comment and blank lines are dropped first, then the layout is
# asserted (exact trigger block, review job, then post job).
param([string]$Path = '.github/workflows/claude-review.yml')

$ErrorActionPreference = 'Stop'
$lines = (Get-Content $Path -Raw) -replace "`r`n", "`n" -split "`n" | Where-Object { $_.Trim() -and $_ -notmatch '^\s*#' }
$wf = ($lines -join "`n") + "`n"
$failures = [System.Collections.Generic.List[string]]::new()

function Need([string]$text, [string]$pattern, [string]$why) { if ($text -notmatch $pattern) { $failures.Add($why) } }
function NeedText([string]$text, [string]$literal, [string]$why) { if (-not $text.Contains($literal)) { $failures.Add($why) } }
function Never([string]$text, [string]$pattern, [string]$why) { if ($text -match $pattern) { $failures.Add($why) } }
function Count([string]$text, [string]$pattern) { [regex]::Matches($text, $pattern).Count }

$parts = $wf -split '(?m)^jobs:$'
if ($parts.Count -ne 2) { throw "$Path must have exactly one 'jobs:' block." }
$top = $parts[0]
$jobParts = $parts[1] -split '(?m)^  post:$'
if ($jobParts.Count -ne 2 -or $jobParts[0] -notmatch '^\n  review:\n') {
  throw "$Path must have a 'review' job followed by a 'post' job, and no other jobs."
}
$review = $jobParts[0]
$post = $jobParts[1]
if ($post -match '(?m)^  \S') { throw "$Path must have no job after 'post'." }

# Trigger: same-repo pull requests only, nothing else.
$expectedTop = "name: Claude review`non:`n  pull_request:`n    types: [opened, ready_for_review, labeled]`npermissions: {}`n"
if ($top -ne $expectedTop) { $failures.Add('The trigger block must be exactly pull_request (opened, ready_for_review, labeled) with permissions: {}.') }
NeedText $review ("    if: >-`n      github.event.pull_request.head.repo.full_name == github.repository &&`n" +
  "      !github.event.pull_request.draft &&`n" +
  "      (github.event.action != 'labeled' || github.event.label.name == 'claude-review')`n    runs-on:") `
  'The review job must keep its exact condition (same repo, not a draft, only the claude-review label).'

# Review job: reads only, capped, installs the pinned CLI from the base commit, refuses symlinks.
Need $review '(?m)^    permissions:\n      contents: read\n      id-token: write\n    \S' "The review job's permissions must be exactly 'contents: read' and 'id-token: write'."
Need $review '(?m)^    environment: claude-review$' 'The review job must use the claude-review environment.'
Need $review '(?m)^    timeout-minutes: 10$' 'The review job must have timeout-minutes: 10.'
Need $review 'persist-credentials: false' 'Checkout must not persist the token.'
foreach ($use in [regex]::Matches($review, '(?m)^\s*-?\s*uses:\s*(\S+)')) {
  if ($use.Groups[1].Value -notmatch '^actions/(checkout|setup-node|upload-artifact)@[0-9a-f]{40}$') { $failures.Add("The review job must not use $($use.Groups[1].Value).") }
}
NeedText $review 'git show "$BASE_SHA:.github/claude-review/$f"' 'Claude Code must be installed from the base commit''s package files.'
NeedText $review 'npm ci --ignore-scripts --no-audit --no-fund --userconfig /dev/null' 'Claude Code must be installed from the lockfile with scripts and PR npm config off.'
NeedText $review "git ls-files -s | grep -q '^120000'" 'The review must refuse a tree with symlinks.'
NeedText $review 'git show "$BASE_SHA:.github/claude-review/prompt.md"' 'The review instructions must come from the base commit.'
NeedText $review "s/sk-ant-[A-Za-z0-9_-]+/[redacted]/g" 'The review text must be redacted before it is posted.'
NeedText $review "s/eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*/[redacted]/g" 'Token-shaped text (JWTs) must be redacted before it is posted.'

# The one claude call: exactly these flags, each once.
if ((Count $wf '\$CLAUDE_BIN') -ne 1 -or (Count $wf '"\$CLAUDE_BIN" -p ') -ne 1) { $failures.Add('Claude Code must be called exactly once, through $CLAUDE_BIN.') }
Never $wf '(?m)\.bin/claude (?!--version$)|npx|claude-code-action' 'Claude Code must not be called any other way.'
$start = [array]::FindIndex([string[]]$lines, [Predicate[string]] { param($l) $l.Contains('"$CLAUDE_BIN" -p ') })
$call = ''
if ($start -ge 0) {
  for ($i = $start; $i -lt $lines.Count; $i++) { $call += $lines[$i] + "`n"; if (-not $lines[$i].TrimEnd().EndsWith('\')) { break } }
}
$allowed = @('restricted', 'tools', 'strict-mcp-config', 'mcp-config', 'permission-mode', 'add-dir', 'append-system-prompt-file',
  'model', 'max-turns', 'max-budget-usd', 'output-format', 'no-session-persistence')
$flags = [regex]::Matches($call, '(?<![\w-])--([a-z][a-z-]*)') | ForEach-Object { $_.Groups[1].Value }
foreach ($flag in $flags) { if ($flag -notin $allowed) { $failures.Add("The claude call must not pass --$flag.") } }
foreach ($flag in $allowed) {
  if ((Count $wf "(?<![\w-])--$flag(?![\w-])") -ne 1 -or (Count $call "(?<![\w-])--$flag(?![\w-])") -ne 1) {
    $failures.Add("The claude call must pass --$flag exactly once, and nothing else may.")
  }
}
foreach ($flag in @('--restricted', '--tools "Read,Grep,Glob"', '--strict-mcp-config', '--mcp-config ''{"mcpServers":{}}''',
    '--permission-mode dontAsk', '--add-dir "$REVIEW_DIR"', '--max-turns 20', '--model claude-sonnet-5-5', '--no-session-persistence')) {
  Need $call ([regex]::Escape($flag) + '(\s|$)') "The claude call must pass $flag."
}
$budget = [regex]::Match($call, '--max-budget-usd (\d+(?:\.\d+)?)(\s|$)')
if (-not $budget.Success -or [decimal]::Parse($budget.Groups[1].Value, [cultureinfo]::InvariantCulture) -gt 1) {
  $failures.Add('The claude call must pass --max-budget-usd of at most 1.00.')
}
Never $wf '(?i)bypassPermissions|dangerously|acceptEdits|allowed-?tools|--settings\b|--plugin-dir|--agents\b|Bash\(|WebFetch|WebSearch' `
  'No permission bypass, extra tools, settings, plugins or agents in the review.'

# No stored secret (M7 Step 5): the claude step exchanges the job's OIDC token, for the Anthropic API audience only,
# under a federation rule named by two non-secret environment variables.
Never $wf '\bsecrets\b' 'The workflow must not use secrets; the review authenticates by OIDC federation.'
if ((Count $wf '\bvars\.') -ne 2) { $failures.Add('Only the federation rule and organization ids may come from vars.') }
NeedText $review ("        id: claude`n        env:`n          ANTHROPIC_FEDERATION_RULE_ID: `${{ vars.ANTHROPIC_FEDERATION_RULE_ID }}`n" +
  "          ANTHROPIC_ORGANIZATION_ID: `${{ vars.ANTHROPIC_ORGANIZATION_ID }}`n        run:") `
  'The federation ids must be set only in the Claude review step''s env.'
NeedText $review 'unset ANTHROPIC_API_KEY ANTHROPIC_AUTH_TOKEN ANTHROPIC_PROFILE ANTHROPIC_IDENTITY_TOKEN' `
  'The claude step must unset any key, auth token or profile, which would override federation.'
NeedText $review '"$ACTIONS_ID_TOKEN_REQUEST_URL&audience=https://api.anthropic.com"' 'The OIDC token must be requested for the Anthropic API only.'
if ((Count $wf '"\$ACTIONS_ID_TOKEN_REQUEST_URL&') -ne 1 -or (Count $wf 'ACTIONS_ID_TOKEN_REQUEST_URL') -ne 2) { $failures.Add('The OIDC token must be requested exactly once.') }
NeedText $review ("        exit 1`n          fi`n          unset ACTIONS_ID_TOKEN_REQUEST_TOKEN ACTIONS_ID_TOKEN_REQUEST_URL`n          `"`$CLAUDE_BIN`" -p ") `
  'The OIDC request variables must be unset right after the fetch, before Claude runs.'
NeedText $review 'export ANTHROPIC_IDENTITY_TOKEN_FILE="$RUNNER_TEMP/oidc/token"' 'The OIDC token must sit outside the checkout and the review folder.'
NeedText $review 'rm -f "$ANTHROPIC_IDENTITY_TOKEN_FILE"' 'The OIDC token file must be removed after the call.'
if ((Count $wf '(?m):\s*write\b') -ne 2) { $failures.Add("Only the review job's id-token and the post job's pull-requests may be write.") }
if ((Count $wf 'id-token') -ne 1) { $failures.Add('Only the review job may request an OIDC token.') }
Never $wf 'write-all' 'No write-all permissions.'
if ((Count $wf 'github\.token') -ne 1 -or $post -notmatch 'GH_TOKEN: \$\{\{ github\.token \}\}') { $failures.Add('Only the post job may use the token.') }

# Post job: writes the comment, holds no key, runs no repository or third-party code.
Need $post '(?m)^    permissions:\n      pull-requests: write\n    \S' "The post job's permissions must be exactly 'pull-requests: write'."
Never $post 'secrets|vars\.|ANTHROPIC|ACTIONS_ID_TOKEN|id-token|environment:|checkout' 'The post job must not reach the API or hold an environment or a checkout.'
$postUses = [regex]::Matches($post, '(?m)^\s*-?\s*uses:\s*(\S+)')
if ($postUses.Count -ne 1 -or $postUses[0].Groups[1].Value -notmatch '^actions/download-artifact@[0-9a-f]{40}$') {
  $failures.Add('The post job may only use actions/download-artifact.')
}
Never $post '(?m)\beval\b|\bsource\b|\|[ \t]*(ba)?sh\b|\bbash[ \t]+[^-\s]|\bsh[ \t]+-c\b|\bnode\b|\bpython' 'The post job must not run the review text or other code.'
NeedText $post 'head -c 60000' 'The post job must cap the comment length.'

if ($failures.Count) { throw "Claude review limits loosened in ${Path}:`n- $($failures -join "`n- ")" }
'Claude review limits checked.'
