# M7 Step 4: packs the huddlefield dotnet tool, installs it from the package into a temp tool path and checks the
# installed tool, not the build output: its version, that the shipped data folders came along, and one free command.
# ci.yml runs it on every PR so a broken pack shows up before a tag; release.yml runs it and keeps the package.
param(
  [Parameter(Mandatory)][string]$Version,
  # Where the .nupkg is kept; a temp folder (removed afterwards) when omitted.
  [string]$Out,
  [string]$Configuration = 'Release',
  # Pack the binaries already built with -p:Version=$Version (release.yml), so the package holds what was tested.
  [switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
# No leading zeros or empty parts: NuGet would normalize them and name the package differently.
if ($Version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') {
  throw "Version must look like 1.2.3 or 1.2.3-dryrun, not '$Version'." }
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$temp = Join-Path ([System.IO.Path]::GetTempPath()) "huddlefield-package-$PID"
if (-not $Out) { $Out = Join-Path $temp 'nupkg' }
$toolPath = Join-Path $temp 'tool'
New-Item -ItemType Directory -Path $Out, $toolPath -Force | Out-Null

try {
  $noBuildArg = $NoBuild ? @('--no-build') : @()
  dotnet pack (Join-Path $root 'src/Huddlefield.Cli') -c $Configuration -p:Version=$Version -o $Out --nologo @noBuildArg
  if ($LASTEXITCODE -ne 0) { throw "dotnet pack exited with $LASTEXITCODE." }
  $package = Join-Path $Out "Huddlefield.$Version.nupkg"
  if (-not (Test-Path $package)) { throw "Expected $package after packing." }

  # What nuget.org shows, since a published version can't be changed (M8 Step 6d).
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $zip = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $package).Path)
  try {
    if (-not $zip.GetEntry('README.md')) { throw "The package lacks its README.md." }
    $reader = [System.IO.StreamReader]::new($zip.GetEntry('Huddlefield.nuspec').Open())
    try { $meta = ([xml]$reader.ReadToEnd()).package.metadata } finally { $reader.Dispose() }
  }
  finally { $zip.Dispose() }
  $repo = 'https://github.com/huddlefield/huddlefield'
  if ($meta.id -cne 'Huddlefield' -or $meta.version -cne $Version -or $meta.readme -cne 'README.md' -or
    $meta.license.InnerText -cne 'Apache-2.0' -or $meta.projectUrl -cne $repo -or $meta.repository.url -cne $repo) {
    throw "The package's id, version, README, license or links are wrong:`n$($meta.OuterXml)" }

  # Install from the local package only: --add-source would also query nuget.org, which may answer first with
  # someone else's Huddlefield at the same version (NuGet ignores source order), and that tool would then run here.
  $config = Join-Path $temp 'nuget.config'
  $source = [System.Security.SecurityElement]::Escape((Resolve-Path $Out).Path)
  Set-Content $config "<?xml version=`"1.0`" encoding=`"utf-8`"?>`n<configuration><packageSources><clear /><add key=`"local`" value=`"$source`" /></packageSources></configuration>"
  dotnet tool install Huddlefield --version $Version --configfile $config --tool-path $toolPath
  if ($LASTEXITCODE -ne 0) { throw "dotnet tool install exited with $LASTEXITCODE." }
  $exe = Join-Path $toolPath ($IsWindows ? 'huddlefield.exe' : 'huddlefield')

  # System.CommandLine prints the informational version, which may carry a +commit suffix.
  $shown = (& $exe --version | Out-String).Trim()
  if ($LASTEXITCODE -ne 0 -or $shown -notmatch "^$([regex]::Escape($Version))(\+[0-9a-f]+)?$") {
    throw "huddlefield --version printed '$shown', expected $Version." }

  # The lens, synthesis, playbook and consent folders, the license and the notices ship in the tool (lens fixtures stay in the repo).
  $store = Join-Path $toolPath '.store'
  $shipped = @(Get-ChildItem $store -Recurse -File)
  foreach ($file in 'lenses/action-modes/lens.json', 'lenses/models.json', 'synthesis/synthesis.json', 'playbook/entry.schema.json',
    'playbook/selection/selection.json', 'consent-templates/v4.md', 'LICENSE', 'NOTICE',
    'THIRD-PARTY-NOTICES.md', 'third-party/Apache-2.0.txt') {
    $suffix = '/' + $file
    if (-not ($shipped | Where-Object { $_.FullName.Replace('\', '/').EndsWith($suffix) })) { throw "The installed tool lacks $file." }
  }
  if ($shipped | Where-Object { $_.FullName.Replace('\', '/') -match '/lenses/[^/]+/fixtures/' }) { throw "Lens fixtures were packed." }

  # One free command against a scratch store, as a coach's first step.
  $db = Join-Path $temp 'package-smoke.db'
  $init = & $exe workspace init package-smoke --db $db 2>&1
  if ($LASTEXITCODE -ne 0) { throw "huddlefield workspace init exited with $LASTEXITCODE`:`n$($init -join "`n")" }

  "Package Huddlefield $Version installs and runs ($shown)."
}
finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }
