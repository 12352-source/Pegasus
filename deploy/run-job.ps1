<#
.SYNOPSIS
    Started by Task Scheduler on helmsdev02 (install-jobs.ps1): runs one job against the local database and
    adds its output to that month's log in C:\Services\SlsJobs\logs.
#>
param(
    [Parameter(Mandatory)][ValidateSet('Accrual', 'Delinquency', 'Deferment', 'EndOfDay', 'Billing', 'Letters')][string]$Job,
    # Test = the UAT database (the package's own settings). Dev = the Dev database and print folders under this install folder, set here so the same programs serve both.
    [ValidateSet('Test', 'Dev')][string]$Target = 'Test'
)
$root = $PSScriptRoot
$logs = Join-Path $root 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs "$($Job.ToLowerInvariant())-$(Get-Date -Format 'yyyy-MM').log"

if ($Target -eq 'Dev') {
    $env:ConnectionStrings__Sls = 'Server=localhost;Database=ScholarshipLoanServicing_Dev;Integrated Security=True;TrustServerCertificate=True;'
    $env:Billing__PrintFolder = Join-Path $root 'print\bills'
    $env:Letters__PrintFolder = Join-Path $root 'print\letters'
}
$output = & (Join-Path $root "$Job\Sls.Jobs.$Job.exe") --environment Test 2>&1
$code = $LASTEXITCODE
# The end-of-day job runs every 15 minutes and usually has nothing to do; only its real runs are logged.
if (-not ($Job -eq 'EndOfDay' -and $code -eq 0 -and "$output" -match 'Nothing to do')) {
    Add-Content $log "===== $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') (exit code $code)"
    Add-Content $log $output
}
exit $code
