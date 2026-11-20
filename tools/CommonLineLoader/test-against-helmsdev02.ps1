<#
.SYNOPSIS
  Loads a CommonLine 4 file into a helmsdev02 Pegasus database (Dev or UAT) through the real Loan Load API.

.DESCRIPTION
  Only the Pegasus website runs on helmsdev02, not the API. So this starts Sls.Api on THIS PC (port 5181), pointed at
  the database chosen by -Target, runs CommonLineLoader, and stops the API.

  WARNING: this saves loans and people in that database (UAT is what others see). Re-running the same file is safe (loans come back as DUPLICATE).

.PARAMETER File       CommonLine file to send. Default: the 3-loan demo sample.
.PARAMETER ApiKey     Existing API key. If left out, one is created (needs -Agency) and printed once, so save it for next time.
.PARAMETER Agency     Agency code for a new key. Default TXHEF.
.PARAMETER KeepDates  Don't move the sample's 2025 dates to today.
.PARAMETER DryRun     Show the JSON only. Needs no key and doesn't touch the database.
.PARAMETER Target     Dev (default, ScholarshipLoanServicing_Dev) or UAT (ScholarshipLoanServicing, the stable copy the test site shows).

.EXAMPLE
  .\test-against-helmsdev02.ps1 -DryRun
  .\test-against-helmsdev02.ps1
  .\test-against-helmsdev02.ps1 -ApiKey sls_xxxxx -File C:\somewhere\79877F5D-8B02-49DF-89CC-8ACC4EF6806F
#>
param(
    [string]$File,
    [string]$ApiKey = $env:PEGASUS_API_KEY,
    [string]$Agency = 'TXHEF',
    [switch]$KeepDates,
    [switch]$DryRun,
    [ValidateSet('Dev','UAT')][string]$Target = 'Dev',
    [int]$Port = 5181
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Resolve-Path (Join-Path $here '..\..')
if (-not $File) { $File = Join-Path $here 'samples\demo-applications.txt' }
if (-not (Test-Path $File)) { throw "File not found: $File" }

$loaderArgs = @($File)
if (-not $KeepDates) { $loaderArgs += '--shift-to-today' }

if ($DryRun) {
    Push-Location $here
    try { & dotnet run -- --dry-run @loaderArgs } finally { Pop-Location }
    return
}

$db = if ($Target -eq 'UAT') { 'ScholarshipLoanServicing' } else { 'ScholarshipLoanServicing_Dev' }
$conn = "Server=helmsdev02;Database=$db;Integrated Security=True;TrustServerCertificate=True;"
Write-Host "Target: $Target ($db on helmsdev02)" -ForegroundColor Cyan
$env:ConnectionStrings__Sls = $conn
$env:ASPNETCORE_ENVIRONMENT = 'Development'

# Fail early if the server can't be reached (off VPN, etc.).
try { $null = [System.Net.Dns]::GetHostEntry('helmsdev02') } catch { throw "helmsdev02 doesn't resolve. Are you on the VPN?" }

Write-Host "Building the API..." -ForegroundColor Cyan
& dotnet build (Join-Path $repo 'src\Sls.Api') -nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The API did not build.' }

if (-not $ApiKey) {
    Write-Host "Creating an API key for agency $Agency on helmsdev02 ..." -ForegroundColor Cyan
    $out = & dotnet run --no-build --project (Join-Path $repo 'src\Sls.Api') -- --create-api-key "CommonLine loader" --agency $Agency | Out-String
    if ($out -notmatch '(sls_\S+)') { throw "Couldn't create a key:`n$out" }
    $ApiKey = $Matches[1]
    Write-Host "  Key (shown once, pass it as -ApiKey next time): $ApiKey" -ForegroundColor Yellow
}

$log = Join-Path $env:TEMP 'cl4-api.log'
Write-Host "Starting the API on http://localhost:$Port (log: $log) ..." -ForegroundColor Cyan
$api = Start-Process dotnet -ArgumentList 'run', '--no-build', '--no-launch-profile', '--project', "`"$(Join-Path $repo 'src\Sls.Api')`"", '--urls', "http://localhost:$Port" `
    -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError "$log.err"
try {
    $up = $false
    for ($i = 0; $i -lt 60 -and -not $up; $i++) {
        if ($api.HasExited) { throw "The API stopped at startup. See $log and $log.err" }
        try { $c = New-Object Net.Sockets.TcpClient; $c.Connect('localhost', $Port); $c.Close(); $up = $true } catch { Start-Sleep 1 }
    }
    if (-not $up) { throw "The API didn't start in 60 seconds. See $log" }

    Push-Location $here
    try { & dotnet run -- --url "http://localhost:$Port" --api-key $ApiKey @loaderArgs } finally { Pop-Location }
}
finally {
    if ($api -and -not $api.HasExited) { & taskkill /PID $api.Id /T /F | Out-Null }
    Write-Host "API stopped." -ForegroundColor DarkGray
}
