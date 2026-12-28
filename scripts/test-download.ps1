# M8 Step 3 (ADR 0016): builds one self-contained download of the huddlefield CLI for a runtime identifier: a single-file
# executable with the native SQLite library, the data folders and the notices beside it, archived as
# huddlefield-<version>-<rid>.zip (Windows) or .tar.gz (keeps the executable bit). Checks the folder before archiving,
# and with -Smoke (host RID only) extracts the archive and runs the extracted copy: its version and one free command.
# ci.yml runs it with -Smoke for the runner's RID on every PR; release.yml builds all six RIDs, each on its own OS (macOS signs
# the executable ad hoc only when built on a Mac).
param(
  # The host's RID when omitted.
  [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
  [string]$Rid,
  [Parameter(Mandatory)][string]$Version,
  # Where the archive is kept; needed without -Smoke. With -Smoke and no -Out, the archive is removed afterwards.
  [string]$Out,
  [switch]$Smoke
)

$ErrorActionPreference = 'Stop'
if ($Version -cnotmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$') {
  throw "Version must look like 1.2.3 or 1.2.3-dryrun, not '$Version'." }
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$os = $IsWindows ? 'win' : ($IsMacOS ? 'osx' : 'linux')
$hostRid = "$os-$([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant())"
if (-not $Rid) { $Rid = $hostRid }
if ($Smoke -and $Rid -ne $hostRid) { throw "-Smoke runs the download, so it needs the host's RID ($hostRid), not $Rid." }
if (-not $Smoke -and -not $Out) { throw 'Without -Smoke, pass -Out: the archive is all this run makes.' }

$temp = Join-Path ([System.IO.Path]::GetTempPath()) "huddlefield-download-$PID"
if (-not $Out) { $Out = Join-Path $temp 'out' }
$name = "huddlefield-$Version-$Rid"
$folder = Join-Path $temp $name
New-Item -ItemType Directory -Path $Out, $folder -Force | Out-Null
$isWin = $Rid.StartsWith('win-')
$exeName = $isWin ? 'huddlefield.exe' : 'huddlefield'
# Kept beside the executable (ADR 0016); only the host RID's store command proves it loads, so every RID checks it is there.
$sqlite = $isWin ? 'e_sqlite3.dll' : ($Rid.StartsWith('osx-') ? 'libe_sqlite3.dylib' : 'libe_sqlite3.so')
# Windows' own bsdtar, not Git's GNU tar, which reads "C:" in a path as a remote host. A tar.gz built on Windows lacks
# the executable bit, which is why release.yml builds each RID on its own OS.
$tar = $IsWindows ? (Join-Path $env:SystemRoot 'System32/tar.exe') : 'tar'

function Test-Shipped([string]$dir) {
  $files = @(Get-ChildItem $dir -Recurse -File | ForEach-Object { [System.IO.Path]::GetRelativePath($dir, $_.FullName).Replace('\', '/') })
  foreach ($file in $exeName, $sqlite, 'lenses/action-modes/lens.json', 'lenses/models.json', 'synthesis/synthesis.json',
    'playbook/entry.schema.json', 'playbook/selection/selection.json', 'consent-templates/v4.md',
    'LICENSE', 'NOTICE', 'THIRD-PARTY-NOTICES.md', 'third-party/Apache-2.0.txt') {
    if ($file -notin $files) { throw "The download lacks $file." }
  }
  if ($files -match '^lenses/[^/]+/fixtures/') { throw 'Lens fixtures were published.' }
  if ($files -match '\.pdb$') { throw 'Debug symbols were published.' }
  $files
}

try {
  # Single file, not trimmed: the Anthropic and MCP SDKs serialize by reflection. Native SQLite stays beside the
  # executable instead of self-extracting to a temp folder at run time.
  dotnet publish (Join-Path $root 'src/Huddlefield.Cli') -c Release -r $Rid --self-contained -o $folder --nologo `
    -p:PublishSingleFile=true -p:DebugType=none -p:Version=$Version
  if ($LASTEXITCODE -ne 0) { throw "dotnet publish exited with $LASTEXITCODE." }
  Move-Item (Join-Path $folder ($isWin ? 'Huddlefield.Cli.exe' : 'Huddlefield.Cli')) (Join-Path $folder $exeName)

  # The bundled .NET runtime's notices must be one of the committed notice files (scripts/third-party-notices.ps1),
  # so a runtime that brings new notices fails here instead of shipping without them.
  $assets = Get-Content (Join-Path $root 'src/Huddlefield.Cli/obj/project.assets.json') -Raw | ConvertFrom-Json
  $pack = $assets.project.frameworks.'net10.0'.downloadDependencies | Where-Object name -eq "Microsoft.NETCore.App.Runtime.$Rid"
  if (-not $pack) { throw "No .NET runtime pack for $Rid in the restore." }
  $packVersion = $pack.version.Trim('[]').Split(',')[0].Trim()
  $relative = "microsoft.netcore.app.runtime.$($Rid.ToLowerInvariant())/$packVersion/THIRD-PARTY-NOTICES.TXT"
  $runtimeNotices = @($assets.packageFolders.PSObject.Properties.Name) | ForEach-Object { Join-Path $_ $relative } |
    Where-Object { Test-Path $_ } | Select-Object -First 1
  if (-not $runtimeNotices) { throw "No package folder holds the runtime pack's notices ($relative)." }
  $normalize = { param($path) (Get-Content $path -Raw).Replace("`r`n", "`n").TrimEnd() }
  $runtimeText = & $normalize $runtimeNotices
  if (-not (Get-ChildItem (Join-Path $folder 'third-party') -File | Where-Object { (& $normalize $_.FullName) -ceq $runtimeText })) {
    throw ".NET runtime $packVersion brings notices that aren't in third-party/; add them (scripts/third-party-notices.ps1)." }

  $null = Test-Shipped $folder
  $archive = Join-Path $Out ($isWin ? "$name.zip" : "$name.tar.gz")
  Remove-Item $archive -ErrorAction SilentlyContinue
  if ($isWin) { Compress-Archive -Path $folder -DestinationPath $archive }
  else {
    & $tar -czf $archive -C $temp $name
    if ($LASTEXITCODE -ne 0) { throw "tar exited with $LASTEXITCODE." }
  }

  if ($Smoke) {
    $check = Join-Path $temp 'extracted'
    New-Item -ItemType Directory -Path $check -Force | Out-Null
    if ($isWin) { Expand-Archive $archive -DestinationPath $check }
    else {
      & $tar -xzf $archive -C $check
      if ($LASTEXITCODE -ne 0) { throw "tar exited with $LASTEXITCODE." }
    }
    $null = Test-Shipped (Join-Path $check $name)
    $exe = Join-Path $check "$name/$exeName"
    # System.CommandLine prints the informational version, which may carry a +commit suffix.
    $shown = (& $exe --version | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $shown -notmatch "^$([regex]::Escape($Version))(\+[0-9a-f]+)?$") {
      throw "huddlefield --version printed '$shown', expected $Version." }
    $db = Join-Path $temp 'download-smoke.db'
    $init = & $exe workspace init download-smoke --db $db 2>&1
    if ($LASTEXITCODE -ne 0) { throw "huddlefield workspace init exited with $LASTEXITCODE`:`n$($init -join "`n")" }
    "Download $name extracts and runs ($shown)."
  }
  else { "Download $name built: $archive" }
}
finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }
