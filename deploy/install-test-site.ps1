<#
.SYNOPSIS
    Run on helmsdev02, as an administrator, from the unzipped sls-test-site folder: installs or updates the
    Scholarship Loan Servicing test copy (README, "Test copy on helmsdev02").

.DESCRIPTION
    First time, pass the key ring certificate made on the developer's PC:
        .\install-test-site.ps1 -PfxPath C:\Temp\sls-keyring.pfx
    It asks for the .pfx password and the SSN matching key (Security:SsnHmacKey from the developer's user
    secrets). After that, to update the site, just:
        .\install-test-site.ps1

    What it does (each step is skipped if already done):
      - copies the site to C:\Services\SlsTestSite and runs it as the Windows service SlsTestSite, under its own
        virtual account NT SERVICE\SlsTestSite (no password), starting automatically. The names can be chosen
        (-ServiceName, -InstallPath, -DisplayName): see the parameters below. The defaults are these.
      - imports the key ring certificate, and makes a self-signed HTTPS certificate for helmsdev02 if the server
        has none, and lets only the service account read their private keys
      - keeps the secrets in C:\Services\SlsTestSite-secrets\secrets.json, readable only by administrators and
        the service account. Anything else you add to that file (for example the Scheduler block for
        NexusOrchestrator) is kept when this is run again.
      - gives the service account read/write on the database (test-site-login.sql)
      - opens port 7238 in the firewall for the domain network
#>
#Requires -RunAsAdministrator
param(
    [string]$PfxPath,
    [int]$Port = 0,
    # Test = the UAT copy (SlsTestSite, port 7238, the UAT database). Dev = a second, separate copy (SlsDevSite,
    # port 7239, the Dev database) that is rebuilt freely. The two never share files, a service or a login.
    [ValidateSet('Test', 'Dev')][string]$Target = 'Test',
    # Names (R-153). Leave them out for the standard ones (SlsTestSite or SlsDevSite). The service name is letters, digits, - and _, starting with a letter, up to 60.
    # The service runs as NT SERVICE\<ServiceName>, the secrets sit next to the install folder as <InstallPath>-secrets, and the database login is made for that account.
    [string]$ServiceName = '',
    # The folder the site is copied to. Default C:\Services\<ServiceName>.
    [string]$InstallPath = '',
    # What Services and Task Manager show. Default Pegasus (test) or Pegasus (dev).
    [string]$DisplayName = ''
)
$ErrorActionPreference = 'Stop'
$isDev = $Target -eq 'Dev'
if ($Port -eq 0) { $Port = if ($isDev) { 7239 } else { 7238 } }
$serviceName = if ($ServiceName) { $ServiceName } elseif ($isDev) { 'SlsDevSite' } else { 'SlsTestSite' }
if ($serviceName -notmatch '^[A-Za-z][A-Za-z0-9_-]{0,59}$') { throw 'The service name is letters, digits, - and _ only, starting with a letter, up to 60 characters.' }
$label = if ($isDev) { 'dev' } else { 'test' }
$displayName = if ($DisplayName) { $DisplayName } else { "Pegasus ($label)" }
$account = "NT SERVICE\$serviceName"
$installPath = if ($InstallPath) { $InstallPath.TrimEnd('\') } else { "C:\Services\$serviceName" }
if (-not [IO.Path]::IsPathRooted($installPath)) { throw '-InstallPath must be a full path such as D:\Pegasus\Site.' }
$secretsFolder = "$installPath-secrets"
$secretsFile = Join-Path $secretsFolder 'secrets.json'
$loginScript = if ($isDev) { 'dev-site-login.sql' } else { 'test-site-login.sql' }
# The package's own settings are the UAT ones; the dev copy overrides them with environment variables on its service.
$serviceEnvironment = @('ASPNETCORE_ENVIRONMENT=Test', "SecretsFile=$secretsFile")
if ($isDev) {
    $serviceEnvironment += @(
        'ConnectionStrings__Sls=Server=localhost;Database=ScholarshipLoanServicing_Dev;Integrated Security=True;TrustServerCertificate=True;',
        "Kestrel__Endpoints__Https__Url=https://*:$Port",
        'HelpAssistant__Enabled=true',
        'HelpAssistant__Provider=Offline')
}
$keyRingSubject = 'CN=Scholarship Loan Servicing key ring'
$source = Join-Path $PSScriptRoot 'site'
if (-not (Test-Path (Join-Path $source 'Sls.Web.exe'))) { throw "Run this from the unzipped sls-test-site folder (no site\Sls.Web.exe next to it)." }
$buildInfo = Join-Path $source 'build-info.txt'
Write-Host "Installing from $source"
Write-Host "  $(if (Test-Path $buildInfo) { Get-Content $buildInfo } else { 'an older package with no build label' })"

function Grant-PrivateKeyRead([System.Security.Cryptography.X509Certificates.X509Certificate2]$cert) {
    $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
    if ($rsa -is [System.Security.Cryptography.RSACng]) {
        $file = Join-Path $env:ProgramData "Microsoft\Crypto\Keys\$($rsa.Key.UniqueName)"
    } else {
        $file = Join-Path $env:ProgramData "Microsoft\Crypto\RSA\MachineKeys\$($rsa.CspKeyContainerInfo.UniqueKeyContainerName)"
    }
    & icacls $file /grant "${account}:R" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Couldn't let $account read the private key of $($cert.Subject)." }
}

# 1. Stop the old copy, if any, and copy in the new one.
$service = Get-Service $serviceName -ErrorAction SilentlyContinue
if ($service -and $service.Status -ne 'Stopped') {
    Write-Host 'Stopping the running test site...'
    Stop-Service $serviceName
    (Get-Service $serviceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
}
& robocopy $source $installPath /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying the site to $installPath failed (robocopy $LASTEXITCODE)." }
Write-Host "Copied the site to $installPath."

# 2. The service, under its own virtual account. Restarts itself a minute after a crash.
if (-not $service) {
    New-Service -Name $serviceName -BinaryPathName "`"$installPath\Sls.Web.exe`"" -DisplayName $displayName `
        -Description "The $label copy of the Pegasus website. Test data only." -StartupType Automatic | Out-Null
    & sc.exe config $serviceName obj= $account | Out-Null
    & sc.exe failure $serviceName reset= 86400 actions= restart/60000 | Out-Null
    Write-Host "Created the service $serviceName, running as $account."
}
# Also renames a service installed before the Pegasus name.
Set-Service $serviceName -DisplayName $displayName -Description "The $label copy of the Pegasus website. Test data only."
Set-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$serviceName" -Name Environment -Type MultiString -Value $serviceEnvironment
# The site logs warnings and errors to the Application event log; only an administrator can register its name.
if (-not [Diagnostics.EventLog]::SourceExists('Sls.Web')) { New-EventLog -LogName Application -Source 'Sls.Web' }

# 3. Certificates: the key ring certificate (from the developer's PC) and one for HTTPS.
if ($PfxPath) {
    $pfxPassword = Read-Host 'Password for the .pfx file' -AsSecureString
    $keyRing = Import-PfxCertificate -FilePath $PfxPath -CertStoreLocation Cert:\LocalMachine\My -Password $pfxPassword
    Write-Host "Imported the key ring certificate $($keyRing.Thumbprint). Delete $PfxPath now."
} else {
    $keyRing = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -eq $keyRingSubject -and $_.HasPrivateKey } |
        Sort-Object NotAfter -Descending | Select-Object -First 1
    if (-not $keyRing) { throw 'The key ring certificate isn''t installed yet. Run again with -PfxPath <the .pfx from the developer''s PC>.' }
}
Grant-PrivateKeyRead $keyRing

$https = Get-ChildItem Cert:\LocalMachine\My | Where-Object {
        $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(7) -and ($_.DnsNameList.Unicode -contains 'helmsdev02' -or $_.Subject -eq 'CN=helmsdev02') } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $https) {
    $https = New-SelfSignedCertificate -DnsName 'helmsdev02' -CertStoreLocation Cert:\LocalMachine\My -FriendlyName 'Scholarship Loan Servicing test site (self-signed)'
    Write-Host "Made a self-signed HTTPS certificate for helmsdev02 ($($https.Thumbprint)). Browsers will warn until a Nelnet certificate replaces it."
}
Grant-PrivateKeyRead $https

# 4. Secrets, in a file only administrators, SYSTEM and the service can read.
New-Item -ItemType Directory -Force $secretsFolder | Out-Null
& icacls $secretsFolder /inheritance:r /grant:r 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' "${account}:(OI)(CI)R" | Out-Null
$ssnKey = $null
if (Test-Path $secretsFile) { $ssnKey = (Get-Content $secretsFile -Raw | ConvertFrom-Json).Security.SsnHmacKey }
if (-not $ssnKey) {
    $secure = Read-Host 'SSN matching key (Security:SsnHmacKey from the developer''s user secrets)' -AsSecureString
    $ssnKey = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
    if ($ssnKey.Length -lt 40) { throw 'That doesn''t look like the SSN matching key (base64, at least 44 characters).' }
}
# Keep everything else already in the file (the Scheduler block for NexusOrchestrator, for example): only these two values are set here.
$secrets = [ordered]@{}
if (Test-Path $secretsFile) { (Get-Content $secretsFile -Raw | ConvertFrom-Json).PSObject.Properties | ForEach-Object { $secrets[$_.Name] = $_.Value } }
$secrets['Security'] = [pscustomobject]@{ SsnHmacKey = $ssnKey }
$secrets['DataProtection'] = [pscustomobject]@{ CertificateThumbprint = $keyRing.Thumbprint }
$secrets | ConvertTo-Json -Depth 10 | Set-Content $secretsFile -Encoding UTF8
Write-Host "Saved the secrets in $secretsFile."

# 5. Database access for the service account.
if (Get-Command sqlcmd -ErrorAction SilentlyContinue) {
    # The login script names the standard service account; with another service name the account in it is changed to match, in a temporary copy.
    $loginSql = Join-Path $env:TEMP "sls-site-login-$([guid]::NewGuid().ToString('N')).sql"
    (Get-Content (Join-Path $PSScriptRoot $loginScript) -Raw).Replace($(if ($isDev) { 'SlsDevSite' } else { 'SlsTestSite' }), $serviceName) | Set-Content $loginSql -Encoding UTF8
    & sqlcmd -S localhost -E -I -b -i $loginSql | Out-Null
    $sqlExit = $LASTEXITCODE
    Remove-Item $loginSql -Force -ErrorAction SilentlyContinue
    if ($sqlExit -ne 0) { $LASTEXITCODE = $sqlExit }
    if ($LASTEXITCODE -ne 0) { throw "Setting up the database login failed. Run $loginScript in SQL Server Management Studio as a SQL administrator, then run this again." }
    Write-Host "Gave $account read/write on the database."
} else {
    Write-Warning "sqlcmd isn't installed here. Run $loginScript in SQL Server Management Studio once, as a SQL administrator."
}

# 6. Firewall, for the domain network only.
$ruleName = "Scholarship Loan Servicing ($label)"
if (-not (Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue)) {
    New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort $Port -Action Allow -Profile Domain | Out-Null
    Write-Host "Opened port $Port for the domain network."
}

# 7. Start it and check it's listening.
Start-Service $serviceName
$listening = $false
foreach ($i in 1..20) {
    Start-Sleep -Seconds 1
    if ((Get-Service $serviceName).Status -ne 'Running') { break }
    if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) { $listening = $true; break }
}
if ($listening) {
    Write-Host "Running. Testers open https://helmsdev02:$Port (each must be added on the Users page as US\theirname)."
} else {
    Write-Warning "The site didn't start. Its errors are in Event Viewer > Windows Logs > Application (source Sls.Web or .NET Runtime). Latest:"
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-2) } -ErrorAction SilentlyContinue |
        Where-Object { $_.LevelDisplayName -in 'Error', 'Critical' } | Select-Object -First 3 | ForEach-Object { $_.Message }
}
