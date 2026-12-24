# PreToolUse hook (Edit|Write): block writes that would put secrets into the repo.
# Claude Code sends the tool call as JSON on stdin. Exit code 2 blocks the call and
# shows stderr to Claude so it can correct itself. Exit 0 lets the call proceed.

$ErrorActionPreference = 'Stop'

try {
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
} catch {
    exit 0   # unreadable input: don't block work because of the guard itself
}

$input_ = $payload.tool_input
$path   = [string]$input_.file_path
$text   = @($input_.content, $input_.new_string) -join "`n"

# 1. Never write env or key files.
if ($path -match '(^|[\\/])\.env(\.|$)' -or $path -match '\.(pfx|pem|key)$') {
    [Console]::Error.WriteLine("Blocked: '$path' is a secrets file. Secrets come from environment variables, never from repo files.")
    exit 2
}

# 2. Never write anything that looks like an API key or connection secret.
$patterns = @(
    'sk-ant-[A-Za-z0-9_\-]{10,}',                 # Anthropic API key
    'AccountKey=[A-Za-z0-9+/=]{20,}',             # Azure storage key
    '(?i)password\s*=\s*[^;\s"'']{6,}'            # inline connection-string password
)
foreach ($p in $patterns) {
    if ($text -match $p) {
        [Console]::Error.WriteLine("Blocked: the content matches a secret pattern ($p). Read the value from configuration/environment instead.")
        exit 2
    }
}

exit 0
