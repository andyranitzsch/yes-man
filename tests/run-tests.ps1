$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$exe = Join-Path $root 'dist\ClaudeGate.exe'
if (-not (Test-Path $exe)) { throw "Build first: $exe not found" }

$work = Join-Path $env:TEMP ('ClaudeGate-tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
$script:failed = 0

function Check($name, $condition, $detail) {
    if ($condition) { Write-Host "PASS  $name" }
    else { Write-Host "FAIL  $name :: $detail"; $script:failed++ }
}

$fake = Join-Path $work 'fake-orca.cmd'
@'
@echo off
echo {"ok":true,"result":{"agents":[{"orcaSessionId":"s1","kind":"chat","agent":"claude","state":"blocked","workspace":"demo","title":"Blocked prompt"},{"orcaSessionId":"s2","kind":"terminal","agent":"codex","state":"waiting","workspace":"demo2","title":"Waiting prompt"},{"orcaSessionId":"s3","kind":"chat","agent":"claude","state":"done","workspace":"demo3","title":"Done prompt"}]}}
'@ | Set-Content -Encoding ASCII $fake

$env:CLAUDE_GATE_CLI = $fake
$env:CLAUDE_GATE_HOME = $work
$env:CLAUDE_GATE_DRY_RUN = '1'

$scan = (& $exe --scan 2>&1 | Out-String)
Check 'scan exits cleanly' ($LASTEXITCODE -eq 0) $scan
$parsed = $scan | ConvertFrom-Json
Check 'scan finds blocked' (@($parsed.waiting | Where-Object { $_.key -eq 's1' -and $_.state -eq 'blocked' }).Count -eq 1) $scan
Check 'scan finds waiting' (@($parsed.waiting | Where-Object { $_.key -eq 's2' -and $_.state -eq 'waiting' }).Count -eq 1) $scan
Check 'scan ignores done' (-not ($parsed.waiting | Where-Object { $_.key -eq 's3' })) $scan
Check 'scan returns two prompts' ($parsed.waiting.Count -eq 2) $scan

# Dry-run GUI: starts, logs would-press twice, sends no keys.
$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 3
$alive = -not $p.HasExited
if ($alive) { Stop-Process -Id $p.Id -Force }
Check 'gui stays alive' $alive 'process exited early'

$logPath = Join-Path $work 'activity.log'
$log = if (Test-Path $logPath) { Get-Content $logPath -Raw } else { '' }
Check 'dry-run logs would-press' ($log -match 'would-press') $log
Check 'dry-run logs both prompts' (([regex]::Matches($log, 'would-press')).Count -eq 2) $log
Check 'dry-run sends no press' (-not ($log -match "`tpress`t")) $log

Remove-Item Env:\CLAUDE_GATE_CLI -ErrorAction SilentlyContinue
Remove-Item Env:\CLAUDE_GATE_HOME -ErrorAction SilentlyContinue
Remove-Item Env:\CLAUDE_GATE_DRY_RUN -ErrorAction SilentlyContinue
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
if ($script:failed -gt 0) { Write-Host "$($script:failed) test(s) failed"; exit 1 }
Write-Host 'All tests passed'
exit 0


