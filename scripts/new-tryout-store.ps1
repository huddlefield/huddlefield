#Requires -Version 7
<#
.SYNOPSIS
  Builds a synthetic Huddlefield store for trying out the MCP server (M6 Step 5). Synthetic samples only.
.DESCRIPTION
  Creates the workspace "tryout" in -Store (default .huddlefield/tryout.db, the store .mcp.json points at), adds the
  invented people from samples/team-sync*.vtt with verbal consent, and stores three weekly meetings:
    week 1  Dana, Sam, Priya, all granting group and role_profile. Too short for action-modes (under 120 s), so no findings.
    week 2  plus Kai, who later narrows consent to group: Kai is an anon label to Claude and Kai's findings are hidden.
    week 3  Dana, Sam, Priya and Lee, who withdraws afterwards: the meeting's metrics are withheld from Claude (ADR 0013).
  Free unless -Lens is given: each lens run is a paid model call (weeks 2 and 3; week 1 is too short).
  Build first (dotnet build); the CLI is run with --no-build.
.EXAMPLE
  pwsh -NoProfile -File scripts/new-tryout-store.ps1 -Force -Lens action-modes
#>
[CmdletBinding()]
param(
    [string]$Store = '.huddlefield/tryout.db',
    [string[]]$Lens = @(),
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $Db = [System.IO.Path]::GetFullPath($Store, $root)
    # Only the repo's scratch folder, which Claude Code's file tools are denied and -Force may clear: never a real store.
    $scratch = [System.IO.Path]::GetFullPath('.huddlefield', $root) + [System.IO.Path]::DirectorySeparatorChar
    if (-not $Db.StartsWith($scratch, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "-Store must be inside $scratch (synthetic try-out stores only)." }
    if (Test-Path $Db) {
        if (-not $Force) { throw "$Db already exists. Pass -Force to recreate it." }
        foreach ($file in $Db, "$Db-wal", "$Db-shm") { if (Test-Path $file) { Remove-Item $file -Force } }
    }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Db) | Out-Null

    function Invoke-Huddlefield {
        dotnet run --project src/Huddlefield.Cli --no-build -- @args --db $Db
        if ($LASTEXITCODE -ne 0) { throw "huddlefield $($args -join ' ') exited with $LASTEXITCODE" }
    }

    $team = 'tryout'
    Invoke-Huddlefield workspace init $team | Out-Null
    $statement = 'Synthetic sample speaker for the MCP try-out.'
    foreach ($person in 'Dana Lee', 'Sam Ortiz', 'Priya Nair', 'Kai Moreno', 'Lee Park') {
        Invoke-Huddlefield people new $person --team $team | Out-Null
        Invoke-Huddlefield consent verbal --person $person --team $team --scopes 'group,role_profile' --statement $statement --template v4 | Out-Null
    }

    $lensArgs = @($Lens | ForEach-Object { '--lens', $_ })
    if ($Lens) { Write-Host "Running lenses $($Lens -join ', ') (paid model calls)." }
    $meetings = [ordered]@{
        'samples/team-sync.vtt'       = '2026-10-01'
        'samples/team-sync-week2.vtt' = '2026-10-08'
        'samples/team-sync-week3.vtt' = '2026-10-15'
    }
    foreach ($meeting in $meetings.GetEnumerator()) {
        $report = Invoke-Huddlefield analyze $meeting.Key --team $team --date $meeting.Value @lensArgs
        Write-Host "Stored $($meeting.Key) as $($meeting.Value)."
        # The report goes to stdout; show only what a lens did, so a skipped or failed lens isn't silent.
        $report | Where-Object { $_ -match '^## Lens: |^Skipped: |inconclusive|failed' } | ForEach-Object { Write-Host "  $_" }
    }

    # Consent changes after analysis: the MCP server reads consent per call, so these hide data already stored.
    Invoke-Huddlefield consent verbal --person 'Kai Moreno' --team $team --scopes group --statement $statement --template v4 | Out-Null
    Write-Host "Kai Moreno narrowed consent to group: an anon label in the 2026-10-08 meeting, and Kai's findings are hidden."
    Invoke-Huddlefield consent withdraw --person 'Lee Park' --team $team | Out-Null
    Write-Host "Lee Park withdrew: the 2026-10-15 meeting's metrics are now withheld from Claude."
    Write-Host "Store ready: $Db (team $team)."
}
finally {
    Pop-Location
}
