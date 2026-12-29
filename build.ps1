param(
    [string]$Thumbprint = '',
    [string]$PfxPath = '',
    [string]$PfxPassword = '',
    [string]$TimestampServer = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$framework = Split-Path -Parent $csc
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null

$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$out = Join-Path $dist 'ClaudeGate.exe'
$manifest = Join-Path $root 'app.manifest'
$icon = Join-Path $root 'assets\app.ico'

& $csc /nologo /target:exe /optimize+ /out:$out `
  /win32manifest:$manifest /win32icon:$icon `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  /r:"$framework\System.Web.Extensions.dll" `
  $sources

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (-not $Thumbprint -and -not $PfxPath) {
    Write-Warning 'Built unsigned. Pass -Thumbprint (certificate in Cert:\CurrentUser\My) or -PfxPath with a trusted code-signing certificate to sign.'
    Write-Host "Built $out"
    exit 0
}

$cert = $null
if ($Thumbprint) {
    $wanted = ($Thumbprint -replace '\s', '').ToUpperInvariant()
    $cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Thumbprint -eq $wanted } | Select-Object -First 1
    if (-not $cert) { throw "No certificate found in Cert:\CurrentUser\My with thumbprint $Thumbprint." }
} else {
    if (-not (Test-Path $PfxPath)) { throw "PFX not found: $PfxPath" }
    if (-not $PfxPassword) { $PfxPassword = $env:CLAUDE_GATE_PFX_PASSWORD }
    if (-not $PfxPassword) { throw 'Set CLAUDE_GATE_PFX_PASSWORD or pass -PfxPassword for the PFX.' }
    $secure = ConvertTo-SecureString $PfxPassword -AsPlainText -Force
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(
        $PfxPath,
        $secure,
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
}
if (-not $cert.HasPrivateKey) { throw 'Signing certificate has no private key. Import the PFX with its private key first.' }

$signResult = Set-AuthenticodeSignature -FilePath $out -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $TimestampServer
$verify = Get-AuthenticodeSignature -FilePath $out
if (-not $verify.SignerCertificate -or $verify.Status -eq 'NotSigned' -or $verify.Status -eq 'HashMismatch') {
    $detail = if ($signResult -and $signResult.StatusMessage) { $signResult.StatusMessage } else { '' }
    throw "Signing failed: $($verify.Status) $detail"
}
Write-Host ("Signature: {0} | Signer: {1}" -f $verify.Status, $verify.SignerCertificate.Subject)
if ($verify.Status -ne 'Valid') {
    Write-Warning "Signature is present but not trusted on this machine ($($verify.Status)). Use a publicly trusted code-signing certificate for distribution."
}
Write-Host "Built $out"
