<#
.SYNOPSIS
    Run on the developer's PC: builds the scheduled jobs for helmsdev02 into artifacts\sls-jobs.zip.

.DESCRIPTION
    The nightly interest job, the end-of-day (cash/non-cash) job, the nightly billing run and the nightly letter run
    (repayment disclosures), each carrying its own copy of .NET (self-contained), so helmsdev02 needs nothing installed. Copy the zip to the server, unzip it, and run
    install-jobs.ps1 from it as an administrator (README, "Scheduled jobs on helmsdev02"). Run both again after
    every change to the jobs, and after applying a migration.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $repo 'artifacts\sls-jobs'
$zip = Join-Path $repo 'artifacts\sls-jobs.zip'

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
foreach ($job in 'Accrual', 'Delinquency', 'Deferment', 'EndOfDay', 'Billing', 'Ach', 'AchReturns', 'Letters', 'Forgiveness', 'Run') {
    & dotnet publish (Join-Path $repo "src\Jobs\Sls.Jobs.$job") -c Release -r win-x64 --self-contained -o (Join-Path $out $job)
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish of $job failed." }
}
Copy-Item (Join-Path $PSScriptRoot 'install-jobs.ps1'), (Join-Path $PSScriptRoot 'run-job.ps1'), (Join-Path $PSScriptRoot 'jobs-login.sql'), (Join-Path $PSScriptRoot 'dev-jobs-login.sql') $out
Copy-Item (Join-Path $PSScriptRoot 'hooks-examples') $out -Recurse   # example begin and end scripts: not installed, copied to the hooks folder and changed by hand
$commit = (& git -C $repo log -1 --format='%h %s' 2>$null)
$changes = if (& git -C $repo status --porcelain 2>$null) { ' (plus changes not yet committed)' } else { '' }
"Built $(Get-Date -Format 'yyyy-MM-dd HH:mm') from commit $commit$changes" | Set-Content (Join-Path $out 'build-info.txt')

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip
Write-Host "Built $zip"
Write-Host (Get-Content (Join-Path $out 'build-info.txt'))
