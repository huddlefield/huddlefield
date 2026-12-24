# PostToolUse hook (Edit|Write): enforce architecture rule "only Huddlefield.Llm talks to a model".
# If a C# file or project outside src/Huddlefield.Llm references the Anthropic SDK, report it
# back to Claude (exit 2 + stderr) so it moves the code behind IChatClient.

$ErrorActionPreference = 'Stop'

try {
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
} catch {
    exit 0
}

$path = [string]$payload.tool_input.file_path
if (-not $path) { exit 0 }

$normalized = $path -replace '\\', '/'
if ($normalized -notmatch '\.(cs|csproj)$') { exit 0 }
if ($normalized -match '/src/Huddlefield\.Llm/') { exit 0 }
if (-not (Test-Path -LiteralPath $path)) { exit 0 }

$content = Get-Content -LiteralPath $path -Raw
if ($content -match '(?m)^\s*using\s+Anthropic(\.|;)' -or
    $content -match 'PackageReference\s+Include="Anthropic"') {
    [Console]::Error.WriteLine(
        "Architecture rule broken in '$path': only src/Huddlefield.Llm may reference the Anthropic SDK. " +
        "Depend on Microsoft.Extensions.AI.IChatClient here and move the Anthropic-specific code into Huddlefield.Llm.")
    exit 2
}

exit 0
