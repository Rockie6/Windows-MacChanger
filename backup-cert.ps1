<#
    Backs up the MacChanger code-signing key to a password-protected PFX
    (AES-256/SHA-256).

    Usage:
        .\backup-cert.ps1
        .\backup-cert.ps1 -OutFile 'E:\secure\MacChanger-CodeSigning.pfx'

    The password is read securely and never written to disk or history. Keep it
    in a password manager, not next to the PFX.
#>
[CmdletBinding()]
param(
    [string]$OutFile,
    [System.Security.SecureString]$Password,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

if (-not $OutFile) {
    $OutFile = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'MacChanger-CodeSigning.pfx'
}

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Where-Object { $_.Subject -eq 'CN=MacChanger Code Signing' } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert) {
    throw "Code-signing certificate 'CN=MacChanger Code Signing' was not found in Cert:\CurrentUser\My."
}

if (-not $cert.HasPrivateKey) {
    throw 'The certificate has no private key; it cannot be used for backup/signing.'
}

if ((Test-Path $OutFile) -and -not $Force) {
    throw "File already exists: $OutFile (use -Force to overwrite)."
}

if (-not $Password) {
    $first = Read-Host -AsSecureString 'PFX password (use your password manager generator)'
    $second = Read-Host -AsSecureString 'Repeat PFX password'

    $b1 = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($first)
    $b2 = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($second)
    try {
        $s1 = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($b1)
        $s2 = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($b2)
    }
    finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b1)
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($b2)
    }

    if ($s1 -ne $s2) { throw 'The passwords do not match.' }

    $Password = $first
}

# Validate both the prompted and the supplied password the same way.
$plain = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Password)
try { $pwdText = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($plain) }
finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($plain) }

if ($pwdText.Length -lt 20) {
    throw 'Use a password of at least 20 characters (30-40 random characters is better).'
}

$dir = Split-Path $OutFile -Parent
if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }

Export-PfxCertificate -Cert $cert -FilePath $OutFile -Password $Password -CryptoAlgorithmOption AES256_SHA256 | Out-Null

# Prove the file opens with the password we used, and that it holds the right key.
$check = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($OutFile, $pwdText)
try {
    if ($check.Thumbprint -ne $cert.Thumbprint) { throw 'PFX verification failed: thumbprint mismatch.' }
    if (-not $check.HasPrivateKey) { throw 'PFX verification failed: no private key inside.' }
}
finally {
    $check.Dispose()
}

Write-Host ''
Write-Host "PFX written:   $OutFile"
Write-Host "Subject:       $($cert.Subject)"
Write-Host "Thumbprint:    $($cert.Thumbprint)"
Write-Host "Valid until:   $($cert.NotAfter)"
Write-Host "Encryption:    AES-256 / SHA-256"
Write-Host ''
Write-Host 'Next steps:'
Write-Host '  1. Store the password in a password manager (not in a file next to the PFX).'
Write-Host '  2. Keep a second copy of the PFX offline (encrypted USB, safe, or vault).'
Write-Host '  3. Test the backup by importing it on another machine, then remove it there.'
