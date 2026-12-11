<#
    Signs publish\MacChanger-1.0.0-Win-x64.exe with the local self-signed certificate.
    Run it after every publish: the signature covers the exact file bytes, so
    any rebuild invalidates the old one.
#>
[CmdletBinding()]
param(
    [string]$Exe,
    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'

if (-not $Exe) {
    $Exe = Join-Path $PSScriptRoot 'publish\MacChanger-1.0.0-Win-x64.exe'
}

$signtool = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } |
    Sort-Object FullName -Descending |
    Select-Object -First 1 -ExpandProperty FullName

if (-not $signtool) {
    throw 'signtool.exe not found. Install the Windows SDK signing tools.'
}

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq 'CN=MacChanger Code Signing' } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert) {
    throw "Code-signing certificate 'CN=MacChanger Code Signing' was not found in Cert:\CurrentUser\My."
}

Write-Host "Signing with $($cert.Subject) ($($cert.Thumbprint)), valid until $($cert.NotAfter)"
& $signtool sign /fd SHA256 /tr $TimestampUrl /td SHA256 /sha1 $cert.Thumbprint $Exe
if ($LASTEXITCODE -ne 0) { throw "signtool sign failed with exit code $LASTEXITCODE." }

Write-Host ''
Write-Host 'Signature details (the untrusted-root error is expected until trust-cert.ps1 runs):'
& $signtool verify /pa /v /r 'MacChanger Code Signing' $Exe

Write-Host ''
Get-FileHash $Exe -Algorithm SHA256 | Format-List Algorithm, Hash, Path
