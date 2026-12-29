$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$exe = Join-Path $root 'dist\ClaudeGate.exe'
if (-not (Test-Path $exe)) { throw "Build first: $exe not found" }

$work = Join-Path $env:TEMP ('claudegate-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
$script:failed = 0

function Check($name, $condition, $detail) {
    if ($condition) { Write-Host "PASS  $name" }
    else { Write-Host "FAIL  $name :: $detail"; $script:failed++ }
}

function Write-Policy($homeDir, [bool]$enabled, [bool]$paused, [bool]$dryRun, $rules) {
    $policy = @{ version = 1; enabled = $enabled; paused = $paused; dryRun = $dryRun; rules = $rules }
    $policy | ConvertTo-Json -Depth 8 | Set-Content -Encoding UTF8 (Join-Path $homeDir 'policy.json')
}

function Set-FreshHeartbeat($homeDir) {
    Set-Content -Path (Join-Path $homeDir 'heartbeat') -Value (Get-Date).ToUniversalTime().ToString('o')
}

function Run-Hook($homeDir, $json) {
    $env:CLAUDE_GATE_HOME = $homeDir
    $out = $json | & $exe hook 2>$null
    return ($out -join '')
}

$allowText = '{"hookSpecificOutput":{"hookEventName":"PermissionRequest","decision":{"behavior":"allow"}}}'
$bashRule = @(@{ enabled = $true; id = 'npm-test'; tool = 'Bash'; pattern = '^npm test$'; note = '' })
$fileRule = @(@{ enabled = $true; id = 'ws-files'; tool = 'Read|Edit|Write'; pattern = '^.+$'; note = '' })
$bash = '{"hook_event_name":"PermissionRequest","tool_name":"Bash","tool_input":{"command":"COMMAND"},"cwd":"C:\\work\\repo","session_id":"s1"}'

# --- active policy: allow and guards ---
$h = Join-Path $work 'active'; New-Item -ItemType Directory -Force $h | Out-Null
Write-Policy $h $true $false $false $bashRule; Set-FreshHeartbeat $h

$out = Run-Hook $h ($bash.Replace('COMMAND', 'npm test'))
Check 'allows matching simple command' ($out -eq $allowText) $out

$out = Run-Hook $h ($bash.Replace('COMMAND', 'npm test; rm -rf /'))
Check 'rejects shell metacharacters' ($out -eq '') $out

$out = Run-Hook $h ($bash.Replace('COMMAND', 'npm test\nrm -rf /'))
Check 'rejects newline injection' ($out -eq '') $out

$out = Run-Hook $h ($bash.Replace('COMMAND', 'rm -rf /'))
Check 'rejects built-in deny command' ($out -eq '') $out

# --- file tools ---
Write-Policy $h $true $false $false $fileRule; Set-FreshHeartbeat $h
$edit = '{"hook_event_name":"PermissionRequest","tool_name":"Edit","tool_input":{"file_path":"C:\\work\\repo\\src\\a.ts"},"cwd":"C:\\work\\repo","session_id":"s1"}'
Check 'allows workspace file' ((Run-Hook $h $edit) -eq $allowText) ''

$envFile = '{"hook_event_name":"PermissionRequest","tool_name":"Edit","tool_input":{"file_path":"C:\\work\\repo\\.env"},"cwd":"C:\\work\\repo","session_id":"s1"}'
Check 'denies .env' ((Run-Hook $h $envFile) -eq '') ''

$claudeSettings = '{"hook_event_name":"PermissionRequest","tool_name":"Edit","tool_input":{"file_path":"C:\\work\\repo\\.claude\\settings.json"},"cwd":"C:\\work\\repo","session_id":"s1"}'
Check 'denies .claude write' ((Run-Hook $h $claudeSettings) -eq '') ''

$outside = '{"hook_event_name":"PermissionRequest","tool_name":"Read","tool_input":{"file_path":"C:\\work\\repo\\..\\secret.txt"},"cwd":"C:\\work\\repo","session_id":"s1"}'
Check 'denies outside workspace' ((Run-Hook $h $outside) -eq '') ''

$askTool = '{"hook_event_name":"PermissionRequest","tool_name":"AskUserQuestion","tool_input":{"questions":[]},"cwd":"C:\\work\\repo","session_id":"s1"}'
Check 'never allows AskUserQuestion' ((Run-Hook $h $askTool) -eq '') ''

# --- safety gates ---
Write-Policy $h $true $false $false $bashRule; Set-FreshHeartbeat $h
Write-Policy $h $true $true $false $bashRule; Set-FreshHeartbeat $h
Check 'paused falls back' ((Run-Hook $h ($bash.Replace('COMMAND', 'npm test'))) -eq '') ''

Write-Policy $h $true $false $true $bashRule; Set-FreshHeartbeat $h
Check 'dry-run logs only' ((Run-Hook $h ($bash.Replace('COMMAND', 'npm test'))) -eq '') ''

Write-Policy $h $false $false $false $bashRule; Set-FreshHeartbeat $h
Check 'disabled falls back' ((Run-Hook $h ($bash.Replace('COMMAND', 'npm test'))) -eq '') ''

Write-Policy $h $true $false $false $bashRule
(Get-Item (Join-Path $h 'heartbeat')).LastWriteTimeUtc = (Get-Date).ToUniversalTime().AddSeconds(-60)
Check 'stale heartbeat falls back' ((Run-Hook $h ($bash.Replace('COMMAND', 'npm test'))) -eq '') ''

Check 'malformed input falls back' ((Run-Hook $h 'not json') -eq '') ''

$audit = Get-Content (Join-Path $h 'audit.jsonl') -ErrorAction SilentlyContinue | ForEach-Object { ($_ | ConvertFrom-Json).decision }
Check 'audit recorded dry-run' ($audit -contains 'would-allow') ($audit -join ',')

# --- installer merge/remove ---
$s = Join-Path $work 'settings.json'
@'
{
  "model": "sonnet",
  "hooks": {
    "PermissionRequest": [
      { "matcher": "*", "hooks": [ { "type": "command", "command": "C:\\Windows\\System32\\cmd.exe", "args": ["/d", "/c", "orca-agent-hook.exe", "claude"], "timeout": 10 } ] }
    ],
    "PreToolUse": [ { "matcher": "Bash", "hooks": [ { "type": "command", "command": "echo", "args": ["hi"] } ] } ]
  },
  "other": 42
}
'@ | Set-Content -Encoding UTF8 $s
$env:CLAUDE_GATE_CLAUDE_SETTINGS = $s
& $exe install | Out-Null
Check 'install reports installed' ((& $exe status) -match 'yes') ''
$installedText = Get-Content $s -Raw
Check 'install adds our hook' ($installedText -match 'ClaudeGate\.exe') ''
Check 'install keeps existing hook' ($installedText -match 'orca-agent-hook\.exe') ''
Check 'install keeps other events' ($installedText -match 'PreToolUse') ''
Check 'backup written' (Test-Path ($s + '.claudegate.bak')) ''

& $exe uninstall | Out-Null
$removedText = Get-Content $s -Raw
Check 'uninstall removes our hook' (-not ($removedText -match 'ClaudeGate\.exe')) ''
Check 'uninstall keeps existing hook' ($removedText -match 'orca-agent-hook\.exe') ''
Check 'uninstall reports not installed' ((& $exe status) -match 'no') ''

Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
if ($script:failed -gt 0) { Write-Host "$($script:failed) test(s) failed"; exit 1 }
Write-Host 'All tests passed'
exit 0

