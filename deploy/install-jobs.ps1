<#
.SYNOPSIS
    Run on helmsdev02, as an administrator, from the unzipped sls-jobs folder: installs or updates the scheduled
    jobs (README, "Scheduled jobs on helmsdev02"). `-Target Dev` installs a separate set against the Dev database instead (README, "Dev and UAT databases").

.DESCRIPTION
    What it does (safe to run again; each run replaces the programs and the schedule):
      - copies the jobs to C:\Services\SlsJobs (every run is recorded in the database and shown on the Job Runs page; the flat files in C:\Services\SlsJobs\logs are only a fallback for when the database can't be reached)
      - gives the computer's SYSTEM account read/write on the database (jobs-login.sql)
      - creates four Task Scheduler tasks under \Pegasus, run as SYSTEM:
          Interest accrual        every night at 00:15: charges interest through yesterday
          Monthly bills           every night at 01:00: makes the bills due today (Q-97) into C:\Services\SlsJobs\print\bills
          Repayment disclosures   every night at 01:30: makes the waiting disclosures (Q-89) into C:\Services\SlsJobs\print\letters
          End of day         every 15 minutes: checks a business day once it has ended (cash/non-cash)
    The jobs use the UAT database (appsettings.Test.json). To run one now, use Task Scheduler's Run, or:
        Start-ScheduledTask -TaskPath \Pegasus\ -TaskName 'Interest accrual'

    With -Target Dev the same programs are installed a second time against the DEV database: files in C:\Services\SlsDevJobs
    (print folders and logs under it), tasks under \Pegasus Dev\, database access from dev-jobs-login.sql
    (ScholarshipLoanServicing_Dev). The two sets share no files, tasks or database, so Dev can be reinstalled freely:
        .\install-jobs.ps1 -Target Dev
        Start-ScheduledTask -TaskPath '\Pegasus Dev\' -TaskName 'Interest accrual'
#>
#Requires -RunAsAdministrator
param(
    # Test = the UAT jobs (C:\Services\SlsJobs, \Pegasus\). Dev = a second set against the Dev database (C:\Services\SlsDevJobs, \Pegasus Dev\).
    [ValidateSet('Test', 'Dev')][string]$Target = 'Test',
    # This install's site id (docs/12-site-setup-and-hooks.md): a short name for the client, used to find that client's begin and end scripts in the hooks folder.
    # Letters, digits, - and _ only, up to 30. Leave it out to keep the id already set; "none" removes it.
    [string]$SiteId = ''
)
$ErrorActionPreference = 'Stop'
if ($SiteId -and $SiteId -ne 'none' -and $SiteId -notmatch '^[A-Za-z0-9_-]{1,30}$') { throw "A site id is letters, digits, - and _ only, up to 30 characters." }
$isDev = $Target -eq 'Dev'
$installPath = if ($isDev) { 'C:\Services\SlsDevJobs' } else { 'C:\Services\SlsJobs' }
$taskPath = if ($isDev) { '\Pegasus Dev\' } else { '\Pegasus\' }
$loginScript = if ($isDev) { 'dev-jobs-login.sql' } else { 'jobs-login.sql' }
if (-not (Test-Path (Join-Path $PSScriptRoot 'Accrual\Sls.Jobs.Accrual.exe'))) { throw 'Run this from the unzipped sls-jobs folder (no Accrual\Sls.Jobs.Accrual.exe next to it).' }
$buildInfo = Join-Path $PSScriptRoot 'build-info.txt'
Write-Host "Installing from $PSScriptRoot"
Write-Host "  $(if (Test-Path $buildInfo) { Get-Content $buildInfo } else { 'a package with no build label' })"

# 1. Copy the programs, keeping the logs. A job that's running right now is waited for.
foreach ($name in 'Interest accrual', 'Delinquency', 'Deferments', 'End of day', 'Monthly bills', 'ACH files', 'ACH returns', 'Repayment disclosures', 'Forgiveness') {
    $task = Get-ScheduledTask -TaskPath $taskPath -TaskName $name -ErrorAction SilentlyContinue
    if ($task) {
        $task | Disable-ScheduledTask | Out-Null
        while ((Get-ScheduledTask -TaskPath $taskPath -TaskName $name).State -eq 'Running') { Start-Sleep -Seconds 2 }
    }
}
New-Item -ItemType Directory -Force $installPath | Out-Null
foreach ($job in 'Accrual', 'Delinquency', 'Deferment', 'EndOfDay', 'Billing', 'Ach', 'AchReturns', 'Letters', 'Forgiveness') {
    & robocopy (Join-Path $PSScriptRoot $job) (Join-Path $installPath $job) /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying $job to $installPath failed (robocopy $LASTEXITCODE)." }
}
Copy-Item (Join-Path $PSScriptRoot 'run-job.ps1'), $buildInfo $installPath -Force
# The ACH folders (R-109, R-112): debit files are written to ach\outbound for the transmissions team to collect, and the bank's return files are picked up from ach\inbound.
# Point Ach:OutboundFolder and Ach:InboundFolder at the transmissions team's shared folders when they are agreed (Q-162).
New-Item -ItemType Directory -Force (Join-Path $installPath 'ach\outbound'), (Join-Path $installPath 'ach\inbound') | Out-Null
Write-Host "Copied the jobs to $installPath."

# The site id and the hooks folder (docs/12-site-setup-and-hooks.md). The hooks run as SYSTEM, so only administrators may change them. Nothing here is replaced by a reinstall.
$siteFile = Join-Path $installPath 'site-id.txt'
if ($SiteId -eq 'none') { Remove-Item $siteFile -Force -ErrorAction SilentlyContinue; Write-Host 'Removed the site id: no hooks will run.' }
elseif ($SiteId) { Set-Content $siteFile $SiteId -Encoding ascii; Write-Host "Site id set to $SiteId." }
$hooks = Join-Path $installPath 'hooks'
New-Item -ItemType Directory -Force $hooks | Out-Null
& icacls $hooks /inheritance:r /grant:r 'Administrators:(OI)(CI)F' 'SYSTEM:(OI)(CI)F' | Out-Null
$currentSite = if (Test-Path $siteFile) { (Get-Content $siteFile -Raw).Trim() } else { '' }
Write-Host "Site id: $(if ($currentSite) { $currentSite } else { '(none)' }). Hooks go in $hooks as <Job>.<SiteId>.begin.ps1 or .end.ps1."

# 2. Database access for SYSTEM.
if (Get-Command sqlcmd -ErrorAction SilentlyContinue) {
    & sqlcmd -S localhost -E -I -b -i (Join-Path $PSScriptRoot $loginScript) | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Setting up database access failed. Run $loginScript in SQL Server Management Studio as a SQL administrator, then run this again." }
    Write-Host "Gave SYSTEM read/write on the $Target database."
} else {
    Write-Warning "sqlcmd isn't installed here. Run $loginScript in SQL Server Management Studio once, as a SQL administrator."
}

# 3. The schedule.
function Register-Job([string]$name, [string]$job, $trigger, [string]$description) {
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' `
        -Argument "-NoProfile -ExecutionPolicy Bypass -File `"$installPath\run-job.ps1`" -Job $job -Target $Target" -WorkingDirectory $installPath
    $settings = New-ScheduledTaskSettingsSet -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Hours 2) -StartWhenAvailable
    $principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    Register-ScheduledTask -TaskPath $taskPath -TaskName $name -Action $action -Trigger $trigger -Settings $settings `
        -Principal $principal -Description $description -Force | Out-Null
    Write-Host "Scheduled '$name'."
}

Register-Job 'Interest accrual' 'Accrual' (New-ScheduledTaskTrigger -Daily -At '00:15') `
    'Pegasus: charges every active loan''s daily interest through yesterday. Safe to run again.'

Register-Job 'Delinquency' 'Delinquency' (New-ScheduledTaskTrigger -Daily -At '00:45') `
    'Pegasus: brings every active loan''s days and amount past due up to date and charges the late fee for each missed installment, after the interest run and before the bills. Safe to run again.'

Register-Job 'Deferments' 'Deferment' (New-ScheduledTaskTrigger -Daily -At '00:50') `
    'Pegasus: for deferred loans, makes the pending repayment terms ahead of the end of the deferment and starts repayment the day after it ends, after the interest run and before the repayment disclosures. Safe to run again.'

Register-Job 'Forgiveness' 'Forgiveness' (New-ScheduledTaskTrigger -Daily -At '00:55') `
    "Pegasus ($Target): posts the saved list of every forgiveness batch a person has submitted, after the late fees are charged and before the bills and the ACH files. Does nothing when no batch is waiting. Safe to run again."

Register-Job 'Monthly bills' 'Billing' (New-ScheduledTaskTrigger -Daily -At '01:00') `
    "Pegasus ($Target): makes the monthly bills due today, after the interest run, into $installPath\print\bills. Safe to run again."

Register-Job 'ACH files' 'Ach' (New-ScheduledTaskTrigger -Daily -At '01:20') `
    "Pegasus ($Target): posts the ACH debits whose day has come and builds each lender's Nacha debit file for the next banking day, after the bills, into $installPath\ach\outbound (the transmissions team's watched folder, Q-162 b). Safe to run again."

Register-Job 'Repayment disclosures' 'Letters' (New-ScheduledTaskTrigger -Daily -At '01:30') `
    "Pegasus ($Target): makes the Loan Repayment Disclosures waiting (new loans, changed terms, staff requests), after the interest run, into $installPath\print\letters. Safe to run again."

# Every 15 minutes, all day: a daily trigger that repeats (works on Windows Server 2016's PowerShell 5.1).
$every15 = New-ScheduledTaskTrigger -Daily -At '00:05'
$every15.Repetition = (New-ScheduledTaskTrigger -Once -At '00:05' -RepetitionInterval (New-TimeSpan -Minutes 15) `
    -RepetitionDuration (New-TimeSpan -Hours 23 -Minutes 55)).Repetition
Register-Job 'End of day' 'EndOfDay' $every15 `
    'Pegasus: once a business day has ended, snapshots balances and runs the cash/non-cash check. Does nothing otherwise.'
Register-Job 'ACH returns' 'AchReturns' $every15 `
    "Pegasus ($Target): loads the bank's return and notification files dropped in $installPath\ach\inbound (the transmissions team's folder, Q-162 c), reverses the returned payments and lists what needs a person. Does nothing when there is no new file."

Write-Host ''
Write-Host "Done. Every run is recorded on the Pegasus Job Runs page (flat files in $installPath\logs only if the database couldn't be reached). Run a job now with: Start-ScheduledTask -TaskPath $taskPath -TaskName 'Interest accrual'"
