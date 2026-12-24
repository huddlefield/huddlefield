# ADR 0018: scripts/check-dco.ps1 must pass signed-off commits and fail the rest. ci.yml runs this next to the other script
# tests. Commits are made in a throwaway repo in the temp folder, never in this one.
$ErrorActionPreference = 'Stop'
$check = Join-Path $PSScriptRoot 'check-dco.ps1'
$ann = 'ann@example.com'
$bot = '49699333+dependabot[bot]@users.noreply.github.com'

# Each case: name = @(should pass, author email, message).
$cases = [ordered]@{
  'signed by the author'         = @($true, $ann, "Change`n`nSigned-off-by: Ann Example <$ann>")
  'signed, then a co-author'     = @($true, $ann, "Change`n`nSigned-off-by: Ann Example <$ann>`nCo-Authored-By: A Tool <tool@example.com>")
  'email in another case'        = @($true, $ann, "Change`n`nSigned-off-by: Ann Example <Ann@Example.com>")
  'two signers, one the author'  = @($true, $ann, "Change`n`nSigned-off-by: Bo <bo@example.com>`nSigned-off-by: Ann <$ann>")
  'Dependabot'                   = @($true, $bot, "Bump x`n`nBumps x.`n`n---`nupdated-dependencies:`n- dependency-name: x`n  dependency-type: direct:production`n...`n`nSigned-off-by: dependabot[bot] <support@github.com>")
  'no sign-off'                  = @($false, $ann, 'Change')
  'only a co-author'             = @($false, $ann, "Change`n`nCo-Authored-By: Ann Example <$ann>")
  'signed by someone else'       = @($false, $ann, "Change`n`nSigned-off-by: Bo <bo@example.com>")
  'the Dependabot address'       = @($false, $ann, "Change`n`nSigned-off-by: dependabot[bot] <support@github.com>")
  'no name'                      = @($false, $ann, "Change`n`nSigned-off-by: <$ann>")
  'no email'                     = @($false, $ann, "Change`n`nSigned-off-by: Ann Example")
  'in the subject'               = @($false, $ann, "Signed-off-by: Ann Example <$ann>`n`nMore about it")
  'an example higher up'         = @($false, $ann, "Change`n`nSigned-off-by: Ann Example <$ann>`n`nThat was an example.")
  'quoted inside a sentence'     = @($false, $ann, "Change`n`nAdd 'Signed-off-by: Ann Example <$ann>' to commits")
}

$bad = [System.Collections.Generic.List[string]]::new()
$dir = Join-Path ([IO.Path]::GetTempPath()) "dco-$([guid]::NewGuid().ToString('N'))"

function Invoke-Git {
  git -C $dir -c user.name=Test -c user.email=test@example.com -c commit.gpgsign=false -c core.hooksPath=/dev/null @args
  if ($LASTEXITCODE -ne 0) { throw "git $args failed." }
}
function Add-Commit([string]$email, [string]$message) {
  Invoke-Git commit -q --allow-empty "--author=Someone <$email>" -m $message
}
function Test-Passes([string]$range) {
  try { & $check -Range $range -Repo $dir | Out-Null; $true } catch { $script:lastError = $_.Exception.Message; $false }
}

try {
  New-Item -ItemType Directory $dir | Out-Null
  Invoke-Git init -q -b main
  # The base is unsigned: commits outside the range must not count.
  Add-Commit $ann 'Base'
  $base = Invoke-Git rev-parse HEAD

  foreach ($name in $cases.Keys) {
    $pass, $email, $message = $cases[$name]
    Invoke-Git checkout -q --detach $base
    Add-Commit $email $message
    if ((Test-Passes "$base..HEAD") -ne $pass) { $bad.Add("${name}: expected $(if ($pass) { 'a pass' } else { 'a refusal' })") }
    elseif (-not $pass -and $lastError -notmatch 'sign-off') { $bad.Add("${name}: refused for another reason: $lastError") }
    if (-not $pass -and $lastError -match '@') { $bad.Add("${name}: the message shows an email address") }
  }

  # The default range on a PR's merge commit: an unsigned commit under a signed one fails, and an unsigned merge of main doesn't.
  $signed = "Change`n`nSigned-off-by: Ann <$ann>"
  foreach ($first in 'unsigned', 'signed') {
    Invoke-Git checkout -q --detach $base
    Add-Commit $ann $(if ($first -eq 'signed') { $signed } else { 'Change' })
    Add-Commit $ann $signed
    $topic = Invoke-Git rev-parse HEAD
    Invoke-Git checkout -q --detach $base
    Add-Commit $ann 'Later work on main'
    $main = Invoke-Git rev-parse HEAD
    Invoke-Git checkout -q --detach $topic
    Invoke-Git merge -q --no-ff -m 'Merge main' $main
    $topic = Invoke-Git rev-parse HEAD
    Invoke-Git checkout -q --detach $main
    Invoke-Git merge -q --no-ff -m 'PR merge commit' $topic
    if ((Test-Passes 'HEAD^1..HEAD^2') -ne ($first -eq 'signed')) { $bad.Add("PR merge commit, first commit ${first}: wrong verdict") }
  }

  # A merge that adds work of its own needs a sign-off; both sides are signed here.
  $file = Join-Path $dir 'notes.txt'
  function Add-File([string]$text) { Set-Content $file $text; Invoke-Git add notes.txt; Add-Commit $ann $signed }
  Invoke-Git checkout -q --detach $base
  Add-File 'main'
  $main = Invoke-Git rev-parse HEAD
  Invoke-Git checkout -q --detach $base
  Add-File 'topic'
  $conflicting = Invoke-Git rev-parse HEAD
  Invoke-Git checkout -q --detach $base
  Add-Commit $ann $signed
  $clean = Invoke-Git rev-parse HEAD
  foreach ($case in @('conflict', $conflicting), @('extra change', $clean)) {
    foreach ($message in 'Merge main', $signed) {
      Invoke-Git checkout -q --detach $case[1]
      # Exits 1 on the conflict, as expected; the commit below resolves it.
      git -C $dir -c user.name=Test -c user.email=test@example.com merge -q --no-ff --no-commit $main *> $null
      Set-Content $file 'resolved by hand'
      Invoke-Git add notes.txt
      Add-Commit $ann $message
      if (@((Invoke-Git show -s --format=%P HEAD) -split ' ').Count -ne 2) { throw "$($case[0]): no merge commit was made." }
      if ((Test-Passes "$main..HEAD") -ne ($message -eq $signed)) { $bad.Add("merge with a $($case[0]), signed $($message -eq $signed): wrong verdict") }
    }
  }

  # A range git can't read must fail, not count as zero commits.
  if (Test-Passes 'no-such-ref..HEAD') { $bad.Add('unknown range: passed the check') }
} finally {
  if (Test-Path $dir) { Remove-Item -Recurse -Force $dir }
}

if ($bad.Count) { throw "Sign-off check tests failed:`n- $($bad -join "`n- ")" }
"Sign-off check tests passed ($($cases.Count) commits, 6 merges, 1 bad range)."
