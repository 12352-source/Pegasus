<#
.SYNOPSIS
    Runs one job by hand: a thin starter for the job launcher (Run\Sls.Jobs.Run.exe, R-138). Jobs are started on their schedule by the one-minute heartbeat
    (the Job Schedule page), not by this script; the launcher does what this script used to do (the site hooks, the job program, the run record).

.DESCRIPTION
    .\run-job.ps1 -Job Accrual            runs the Accrual job against the install's own database (UAT) and records the run on the Job Runs page
    .\run-job.ps1 -Job Accrual -Target Dev    the Dev database and the print and ACH folders under this install (the Pegasus Dev install)

    Exits with the job's exit code: 0 fine, 1 needs a person, 2 bad setup or the program could not be started, 91 the begin hook failed, 92 the end hook failed.
    Site hooks, settings and the run log are described in docs/12-site-setup-and-hooks.md.
#>
param(
    [Parameter(Mandatory)][ValidateSet('Accrual', 'Delinquency', 'Deferment', 'EndOfDay', 'Billing', 'Ach', 'AchReturns', 'Letters', 'Forgiveness')][string]$Job,
    [ValidateSet('Test', 'Dev')][string]$Target = 'Test'
)
$launcher = Join-Path $PSScriptRoot 'Run\Sls.Jobs.Run.exe'
if (-not (Test-Path -LiteralPath $launcher)) { Write-Error "The job launcher isn't installed: $launcher is missing."; exit 2 }
& $launcher $Job --target $Target --root $PSScriptRoot
exit $LASTEXITCODE
