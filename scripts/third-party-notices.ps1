# M8 Step 3 (ADR 0016): writes THIRD-PARTY-NOTICES.md and the notice files under third-party/ from the
# packages the huddlefield tool ships with (the CLI's runtime packages in obj/project.assets.json, their nuspec license
# and copyright, and any LICENSE or NOTICE file inside each package). The files are committed so a dependency change
# shows up as a reviewed diff; -Check (ci.yml, release.yml) fails when they no longer match, or when a package's license
# is not on the allowlist. Test-only packages are not shipped and not listed.
param(
  # Compare instead of writing; exit 1 on any difference.
  [switch]$Check,
  # Where the files go (tests point this at a temp copy); the repo root when omitted.
  [string]$Root,
  # An assets file to read instead of restoring the CLI (tests).
  [string]$Assets
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path }
# Licenses whose duties are met by passing on the copyright notice and license text (plus any NOTICE file).
$allowed = 'MIT', 'Apache-2.0', 'BSD-2-Clause', 'BSD-3-Clause'
# Facts the package metadata doesn't carry.
$notes = @{
  'SQLitePCLRaw.lib.e_sqlite3' = 'Bundles the native SQLite library, which is in the public domain (https://sqlite.org/copyright.html).'
}

if (-not $Assets) {
  dotnet restore (Join-Path $Root 'src/Huddlefield.Cli') --nologo -v q | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "dotnet restore exited with $LASTEXITCODE." }
  $Assets = Join-Path $Root 'src/Huddlefield.Cli/obj/project.assets.json'
}
$data = Get-Content $Assets -Raw | ConvertFrom-Json
# The global packages folder first, then any fallback folders (a package may be resolved from either).
$folders = @($data.packageFolders.PSObject.Properties.Name)
$target = $data.targets.'net10.0'
if (-not $target) { throw "$Assets has no net10.0 target." }

function Read-Text([string]$path) { (Get-Content $path -Raw).Replace("`r`n", "`n").TrimEnd() + "`n" }
# A nuspec value on one line, safe inside a Markdown table cell.
function Get-Cell([string]$text) { ($text -replace '\s+', ' ').Trim().Replace('|', '\|') }

$packages = foreach ($entry in $target.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' }) {
  $id, $version = $entry.Name.Split('/')
  $relative = "$($id.ToLowerInvariant())/$($version.ToLowerInvariant())"
  $dir = $folders | ForEach-Object { Join-Path $_ $relative } | Where-Object { Test-Path $_ } | Select-Object -First 1
  if (-not $dir) { throw "$id $version is in none of the package folders ($($folders -join ', '))." }
  $nuspecFile = Get-ChildItem $dir -Filter '*.nuspec' | Select-Object -First 1
  if (-not $nuspecFile) { throw "No nuspec for $id $version in $dir." }
  $meta = ([xml](Get-Content $nuspecFile.FullName -Raw)).package.metadata
  $license = $meta.license
  if ($license -isnot [System.Xml.XmlElement] -or $license.type -ne 'expression') {
    throw "$id $version has no SPDX license expression; check its license by hand before shipping it." }
  if ($license.InnerText -notin $allowed) {
    throw "$id $version is licensed '$($license.InnerText)', which is not on the allowlist ($($allowed -join ', '))." }
  $files = @(Get-ChildItem $dir -File)
  $licenseFile = $files | Where-Object Name -match '^LICEN[CS]E(\.(txt|md))?$' | Select-Object -First 1
  # MIT and Apache-2.0 texts are added below; a BSD text needs the holder's own wording, so it must come in the package.
  if (-not $licenseFile -and $license.InnerText -like 'BSD-*') {
    throw "$id $version is $($license.InnerText) but carries no LICENSE file; add its license text by hand before shipping it." }
  [pscustomobject]@{
    Id        = $id
    Version   = $version
    License   = $license.InnerText
    Copyright = Get-Cell ($meta.copyright ? $meta.copyright : "The authors: $($meta.authors)")
    Url       = $meta.projectUrl
    LicenseFile = $licenseFile
    Notices   = @($files | Where-Object Name -match 'NOTICE')
  }
}
$packages = @($packages | Sort-Object Id)

# Notice files a package carries (Apache-2.0 §4(d) and Microsoft's THIRD-PARTY-NOTICES), stored once each.
$out = [ordered]@{}
$noticeOf = @{}
foreach ($package in $packages) {
  foreach ($notice in $package.Notices) {
    $text = Read-Text $notice.FullName
    $existing = $out.Keys | Where-Object { $out[$_] -ceq $text } | Select-Object -First 1
    if (-not $existing) { $existing = "third-party/$($package.Id).$($notice.Name)"; $out[$existing] = $text }
    $noticeOf[$package.Id] = @($noticeOf[$package.Id]) + $existing | Where-Object { $_ }
  }
}

$mit = @'
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
'@.Replace("`r`n", "`n")

$sb = [System.Text.StringBuilder]::new()
$null = $sb.Append(@'
# Third-party notices

Huddlefield ships with the packages below. Each keeps its own license; this file passes on their copyright notices,
license texts and notice files. It is generated by `scripts/third-party-notices.ps1` from the package metadata; don't
edit it by hand.

The self-contained downloads also contain the .NET runtime (MIT, © .NET Foundation and Contributors,
https://github.com/dotnet/runtime); its notices are in the `third-party/` file the .NET packages below point to.

| Package | Version | License | Copyright |
|---|---|---|---|

'@.Replace("`r`n", "`n"))
foreach ($p in $packages) { $null = $sb.Append("| $($p.Id) | $($p.Version) | $($p.License) | $($p.Copyright) |`n") }

foreach ($p in $packages) {
  $null = $sb.Append("`n## $($p.Id) $($p.Version)`n`n")
  if ($p.Url) { $null = $sb.Append("$($p.Url)`n`n") }
  if ($notes[$p.Id]) { $null = $sb.Append("$($notes[$p.Id])`n`n") }
  if ($p.LicenseFile) {
    $null = $sb.Append("License ($($p.License)), as shipped in the package:`n`n``````text`n$(Read-Text $p.LicenseFile.FullName)```````n")
  }
  elseif ($p.License -eq 'MIT') {
    $null = $sb.Append("License: MIT.`n`n``````text`n$($p.Copyright)`n`n$mit`n```````n")
  }
  else {
    $null = $sb.Append("License: $($p.License), $($p.Copyright.TrimEnd('.')). The license text is at the end of this file.`n")
  }
  foreach ($n in $noticeOf[$p.Id]) { $null = $sb.Append("`nThe package's notices: ``$n``.`n") }
}

$apacheFile = Join-Path $Root 'third-party/Apache-2.0.txt'
if ($packages.License -contains 'Apache-2.0') {
  $null = $sb.Append("`n## Apache License 2.0`n`n``````text`n$(Read-Text $apacheFile)```````n")
}
$out['THIRD-PARTY-NOTICES.md'] = $sb.ToString()

# third-party/ holds the Apache text (committed by hand, from https://www.apache.org/licenses/LICENSE-2.0.txt) and the
# generated notice files; anything else there is stale.
$keep = @('third-party/Apache-2.0.txt') + @($out.Keys)
$stale = @(Get-ChildItem (Join-Path $Root 'third-party') -File -ErrorAction SilentlyContinue |
    ForEach-Object { "third-party/$($_.Name)" } | Where-Object { $_ -notin $keep })

if ($Check) {
  $differ = @(foreach ($path in $out.Keys) {
      $file = Join-Path $Root $path
      if (-not (Test-Path $file) -or (Read-Text $file) -cne $out[$path]) { $path } }) + $stale
  if ($differ) {
    [Console]::Error.WriteLine("Out of date: $($differ -join ', '). Run: pwsh -NoProfile -File scripts/third-party-notices.ps1")
    exit 1
  }
  "Third-party notices match the $($packages.Count) shipped packages."
  exit 0
}

foreach ($path in $out.Keys) {
  $file = Join-Path $Root $path
  New-Item -ItemType Directory -Path (Split-Path $file) -Force | Out-Null
  [System.IO.File]::WriteAllText($file, $out[$path])
}
foreach ($path in $stale) { Remove-Item (Join-Path $Root $path) }
"Wrote THIRD-PARTY-NOTICES.md and $($out.Count - 1) notice file(s) for $($packages.Count) packages."
