<#
.SYNOPSIS
    Run once, on the developer's PC: makes the key ring certificate that locks the shared encryption keys
    (docs/03-security-and-permissions.md, "Encryption keys") and points this PC's site and API at it.

.DESCRIPTION
    1. Makes a self-signed RSA certificate in your personal certificate store (or reuses the one already there).
    2. Exports it, with its private key, to a password-protected .pfx file for helmsdev02's install script.
       Copy that file to the server, install, then DELETE it. Never put it in the repo or email it.
    3. Saves its thumbprint in your user secrets (DataProtection:CertificateThumbprint).

    Apply the AddDataProtectionKeys migration BEFORE running this: from step 3 on, the site keeps its keys in
    that table. Then run --move-keys-to-database (README, "Test copy on helmsdev02").
#>
param(
    [string]$PfxPath = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'sls-keyring.pfx')
)
$ErrorActionPreference = 'Stop'
$subject = 'CN=Scholarship Loan Servicing key ring'
$repo = Split-Path $PSScriptRoot -Parent

$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq $subject -and $_.HasPrivateKey } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if ($cert) {
    Write-Host "Using the key ring certificate already in your store ($($cert.Thumbprint))."
} else {
    $cert = New-SelfSignedCertificate -Subject $subject -CertStoreLocation Cert:\CurrentUser\My `
        -KeyAlgorithm RSA -KeyLength 3072 -KeyUsage KeyEncipherment, DataEncipherment -Type DocumentEncryptionCert `
        -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(10) -FriendlyName 'Scholarship Loan Servicing key ring'
    Write-Host "Made the key ring certificate $($cert.Thumbprint)."
}

$password = Read-Host 'Choose a password for the .pfx file (you will type it again on helmsdev02)' -AsSecureString
Export-PfxCertificate -Cert $cert -FilePath $PfxPath -Password $password | Out-Null
Write-Host "Exported to $PfxPath. Copy it to helmsdev02, run the install script, then delete it from both places."

& dotnet user-secrets set 'DataProtection:CertificateThumbprint' $cert.Thumbprint --project (Join-Path $repo 'src\Sls.Api') | Out-Null
Write-Host "Saved the thumbprint in your user secrets. This PC's site and API now keep their keys in the database."
Write-Host 'Next: dotnet run --project src/Sls.Api -- --move-keys-to-database'
