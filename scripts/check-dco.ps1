# ADR 0018: every commit in a pull request carries its author's sign-off (Developer Certificate of Origin, see
# CONTRIBUTING.md). ci.yml's `dco` job runs this on the PR's merge commit; scripts/check-dco.tests.ps1 tests it.
# Locally, before a push: pwsh -NoProfile -File scripts/check-dco.ps1 -Range origin/main..HEAD
# A merge commit needs one only when it adds work of its own (a resolved conflict, an extra change): bringing main into
# a branch cleanly doesn't. Author emails are self-declared, so this catches a forgotten sign-off, not a forged one.
param([string]$Range = 'HEAD^1..HEAD^2', [string]$Repo = '.')

$ErrorActionPreference = 'Stop'

# Dependabot signs off with another address than the one it commits with.
$otherSigners = @{ '49699333+dependabot[bot]@users.noreply.github.com' = 'support@github.com' }

$commits = @(git -C $Repo rev-list --parents $Range --)
if ($LASTEXITCODE -ne 0) { throw "git rev-list $Range failed." }

$failures = [System.Collections.Generic.List[string]]::new()
$checked = 0
foreach ($line in $commits) {
  $commit, $parents = $line -split ' '
  if (@($parents).Count -eq 2) {
    # What the merge changed beyond git's own result; an octopus merge (3 or more parents) always needs a sign-off.
    $own = @(git -C $Repo show --remerge-diff --format= $commit)
    if ($LASTEXITCODE -ne 0) { throw "git show --remerge-diff $commit failed." }
    if (-not ($own | Where-Object { $_ })) { continue }
  }
  $checked++
  $author = "$(git -C $Repo show -s --format=%ae $commit)".Trim()
  if ($LASTEXITCODE -ne 0) { throw "git show $commit failed." }
  # The trailer block only (the message's last paragraph), so a quoted example higher up doesn't count.
  $trailers = @(git -C $Repo show -s '--format=%(trailers:key=Signed-off-by,valueonly,unfold)' $commit)
  if ($LASTEXITCODE -ne 0) { throw "git show $commit failed." }
  $signers = @($trailers | ForEach-Object { if ($_ -match '^\s*[^<>\s][^<>]* <([^<>\s]+)>\s*$') { $Matches[1] } })
  $accepted = @($author, $otherSigners[$author]) | Where-Object { $_ }
  if (-not ($signers | Where-Object { $accepted -contains $_ })) {
    # No email in the message: CI logs are public. The commit's subject stays out too: it is untrusted text.
    $why = if ($signers) { "its sign-off has another email than the commit's author" } else { 'it has no Signed-off-by line with a name and an email at its end' }
    $failures.Add("$($commit.Substring(0, 10)): $why")
  }
}

if ($failures.Count) {
  throw "Commits without their author's sign-off:`n- $($failures -join "`n- ")`nSee CONTRIBUTING.md; git rebase --signoff origin/main adds it to commits you already made."
}
"Sign-off checked ($checked of $($commits.Count) commits; the rest are clean merges)."
