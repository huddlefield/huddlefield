#Requires -Version 7.0
<#
.SYNOPSIS
  One-time developer machine setup for Huddlefield on Windows 10/11.
.DESCRIPTION
  Installs only what is missing: Git for Windows, .NET 10 SDK, Python 3.12, GitHub CLI,
  VS Code (+ C# Dev Kit, Python, Claude Code extensions) and Claude Code.
  Safe to re-run. Does not store any API key.
.EXAMPLE
  pwsh -NoProfile -File scripts/setup-dev.ps1
  pwsh -NoProfile -File scripts/setup-dev.ps1 -SkipVSCode
#>
param(
    [switch]$SkipVSCode
)

$ErrorActionPreference = 'Stop'

function Test-Cmd([string]$name) { [bool](Get-Command $name -ErrorAction SilentlyContinue) }

function Install-WingetPackage([string]$id, [string]$label, [string]$version) {
    Write-Host "Installing $label ($id)..." -ForegroundColor Cyan
    $versionArgs = $version ? @('--version', $version) : @()
    winget install --id $id --exact @versionArgs --silent --accept-package-agreements --accept-source-agreements
    # 0 = installed; -1978335189 / -1978335135 = already installed or no newer version
    if ($LASTEXITCODE -notin 0, -1978335189, -1978335135) {
        Write-Warning "winget could not install $id (exit $LASTEXITCODE). Install it manually, then re-run."
    }
}

function Update-SessionPath {
    $machine = [Environment]::GetEnvironmentVariable('Path', 'Machine')
    $user    = [Environment]::GetEnvironmentVariable('Path', 'User')
    $env:Path = "$machine;$user"
}

if (-not (Test-Cmd 'winget')) {
    throw "winget is not available. Install 'App Installer' from the Microsoft Store, then re-run."
}

# 1. Git for Windows (Claude Code uses Git Bash for its Bash tool on native Windows)
if (-not (Test-Cmd 'git')) { Install-WingetPackage 'Git.Git' 'Git for Windows' } else { Write-Host "Git: present" }

# 2. .NET 10 SDK: exactly the version global.json pins (rollForward disable), so the downloads bundle a known runtime
Update-SessionPath
$sdk = (Get-Content (Join-Path $PSScriptRoot '..' 'global.json') -Raw | ConvertFrom-Json).sdk.version
$hasSdk = (Test-Cmd 'dotnet') -and ((dotnet --list-sdks) -match "^$([regex]::Escape($sdk)) ")
if (-not $hasSdk) { Install-WingetPackage 'Microsoft.DotNet.SDK.10' ".NET SDK $sdk" $sdk } else { Write-Host ".NET SDK $($sdk): present" }

# 3. Python 3.12 (only for the optional assistant/ package, milestone 6)
if (-not (Test-Cmd 'py') -or -not ((py -0p 2>$null) -match '3\.12')) {
    Install-WingetPackage 'Python.Python.3.12' 'Python 3.12'
} else { Write-Host "Python 3.12: present" }

# 4. GitHub CLI (repo creation, PRs, Actions secrets)
if (-not (Test-Cmd 'gh')) { Install-WingetPackage 'GitHub.cli' 'GitHub CLI' } else { Write-Host "GitHub CLI: present" }

# 5. VS Code + extensions
Update-SessionPath
if (-not $SkipVSCode) {
    if (-not (Test-Cmd 'code')) { Install-WingetPackage 'Microsoft.VisualStudioCode' 'VS Code'; Update-SessionPath }
    foreach ($ext in 'ms-dotnettools.csdevkit', 'ms-python.python', 'anthropic.claude-code') {
        code --install-extension $ext --force | Out-Null
        Write-Host "VS Code extension: $ext"
    }
}

# 6. Claude Code (native installer; auto-updates in the background)
if (-not (Test-Cmd 'claude')) {
    Write-Host "Installing Claude Code..." -ForegroundColor Cyan
    Invoke-RestMethod https://claude.ai/install.ps1 | Invoke-Expression
    Update-SessionPath
    $env:Path += ";$env:USERPROFILE\.local\bin"
} else { Write-Host "Claude Code: present" }

# 7. Report
Write-Host "`nVersions:" -ForegroundColor Green
git --version
dotnet --version
gh --version | Select-Object -First 1
if (Test-Cmd 'claude') { claude --version } else { Write-Warning "Open a new terminal and run 'claude --version'." }

Write-Host @"

Next steps (manual):
  1. Open a NEW terminal so PATH changes apply.
  2. gh auth login                       # sign in to GitHub
  3. claude                              # sign in with your Claude subscription (browser opens)
  4. Create an API key for the APP (not for Claude Code) at https://platform.claude.com
     and store it for your user only:
       [Environment]::SetEnvironmentVariable('HUDDLEFIELD_ANTHROPIC_API_KEY','<key>','User')
     Huddlefield.Cli maps it to ANTHROPIC_API_KEY at runtime. Using a separate variable keeps
     Claude Code on your subscription instead of billing the API key.
"@
