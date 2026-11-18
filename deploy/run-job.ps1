<#
.SYNOPSIS
    Started by Task Scheduler on helmsdev02 (install-jobs.ps1): runs one job against the local database and
    adds its output to that month's log in C:\Services\SlsJobs\logs.
#>
param(
    [Parameter(Mandatory)][ValidateSet('Accrual', 'Delinquency', 'Deferment', 'EndOfDay', 'Billing', 'Letters')][string]$Job
)
$root = $PSScriptRoot
$logs = Join-Path $root 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs "$($Job.ToLowerInvariant())-$(Get-Date -Format 'yyyy-MM').log"

$output = & (Join-Path $root "$Job\Sls.Jobs.$Job.exe") --environment Test 2>&1
$code = $LASTEXITCODE
# The end-of-day job runs every 15 minutes and usually has nothing to do; only its real runs are logged.
if (-not ($Job -eq 'EndOfDay' -and $code -eq 0 -and "$output" -match 'Nothing to do')) {
    Add-Content $log "===== $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') (exit code $code)"
    Add-Content $log $output
}
exit $code
