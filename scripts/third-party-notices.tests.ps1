# M8 Step 3: the committed notices must pass scripts/third-party-notices.ps1 -Check, and each broken copy must fail it.
# Copies and fake packages go to a temp folder, never the repo. ci.yml runs this after the check itself.
$ErrorActionPreference = 'Stop'
$script = Join-Path $PSScriptRoot 'third-party-notices.ps1'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$temp = Join-Path ([System.IO.Path]::GetTempPath()) "huddlefield-notices-$PID"
$failures = @()

# A fake package store with one package, and an assets file naming it.
function New-Case([string]$name, [string]$license, [string]$licenseType = 'expression') {
  $root = Join-Path $temp $name
  $dir = Join-Path $root 'packages/fake.package/1.0.0'
  New-Item -ItemType Directory -Path $dir, (Join-Path $root 'third-party') -Force | Out-Null
  Copy-Item (Join-Path $repo 'third-party/Apache-2.0.txt') (Join-Path $root 'third-party')
  Set-Content (Join-Path $dir 'fake.package.nuspec') @"
<?xml version="1.0" encoding="utf-8"?>
<package><metadata><id>Fake.Package</id><version>1.0.0</version><authors>Someone</authors>
<license type="$licenseType">$license</license><copyright>Copyright 2026 Someone</copyright></metadata></package>
"@
  $assets = Join-Path $root 'project.assets.json'
  @{ targets = @{ 'net10.0' = @{ 'Fake.Package/1.0.0' = @{ type = 'package' } } }
    packageFolders = @{ ((Join-Path $root 'packages') + [System.IO.Path]::DirectorySeparatorChar) = @{} } } |
    ConvertTo-Json -Depth 5 | Set-Content $assets
  [pscustomobject]@{ Root = $root; Assets = $assets }
}

function Invoke-Script([string[]]$arguments) {
  $output = & pwsh -NoProfile -File $script @arguments 2>&1
  [pscustomobject]@{ Code = $LASTEXITCODE; Output = ($output -join "`n") }
}

try {
  $real = Invoke-Script @('-Check')
  if ($real.Code -ne 0) { $failures += "the committed notices fail -Check: $($real.Output)" }

  $mit = New-Case 'mit' 'MIT'
  $written = Invoke-Script @('-Root', $mit.Root, '-Assets', $mit.Assets)
  if ($written.Code -ne 0) { $failures += "an MIT package can't be written: $($written.Output)" }
  elseif ((Invoke-Script @('-Check', '-Root', $mit.Root, '-Assets', $mit.Assets)).Code -ne 0) {
    $failures += 'freshly written notices fail -Check' }
  else {
    $md = Join-Path $mit.Root 'THIRD-PARTY-NOTICES.md'
    if (-not (Select-String -Path $md -SimpleMatch 'Copyright 2026 Someone' -Quiet)) { $failures += 'the copyright line is missing' }
    Add-Content $md 'edited by hand'
    if ((Invoke-Script @('-Check', '-Root', $mit.Root, '-Assets', $mit.Assets)).Code -eq 0) { $failures += 'a hand edit passes -Check' }
    Invoke-Script @('-Root', $mit.Root, '-Assets', $mit.Assets) | Out-Null
    Set-Content (Join-Path $mit.Root 'third-party/left-over.txt') 'stale'
    if ((Invoke-Script @('-Check', '-Root', $mit.Root, '-Assets', $mit.Assets)).Code -eq 0) { $failures += 'a stale third-party file passes -Check' }
  }

  foreach ($case in @(@('gpl', 'GPL-3.0-only', 'expression'), @('compound', 'MIT OR GPL-2.0-only', 'expression'),
      @('file', 'LICENSE.txt', 'file'), @('bsd-without-text', 'BSD-3-Clause', 'expression'))) {
    $bad = New-Case $case[0] $case[1] $case[2]
    $result = Invoke-Script @('-Check', '-Root', $bad.Root, '-Assets', $bad.Assets)
    if ($result.Code -eq 0) { $failures += "a package licensed '$($case[1])' ($($case[2])) passes" }
  }
}
finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }

if ($failures) { $failures | ForEach-Object { [Console]::Error.WriteLine("FAIL: $_") }; exit 1 }
'Third-party notices tests passed.'
