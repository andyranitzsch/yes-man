$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$framework = Split-Path -Parent $csc
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null

$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$out = Join-Path $dist 'ClaudeGate.exe'

& $csc /nologo /target:exe /optimize+ /out:$out `
  /win32manifest:"$root\app.manifest" /win32icon:"$root\assets\app.ico" `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  /r:"$framework\System.Web.Extensions.dll" `
  /r:"$framework\WPF\UIAutomationClient.dll" /r:"$framework\WPF\UIAutomationTypes.dll" `
  /r:"$framework\WPF\WindowsBase.dll" `
  $sources

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Built $out"

