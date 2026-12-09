<#
.SYNOPSIS
    Run on helmsdev02, as an administrator, from the unzipped sls-jobs folder: installs or updates the scheduled
    jobs (README, "Scheduled jobs on helmsdev02"). `-Target Dev` installs a separate set against the Dev database instead (README, "Dev and UAT databases").

.DESCRIPTION
    What it does (safe to run again; each run replaces the programs and the schedule):
      - copies the jobs to C:\Services\SlsJobs (every run is recorded in the database and shown on the Job Runs page; the flat files in C:\Services\SlsJobs\logs are only a fallback for when the database can't be reached)
      - gives the computer's SYSTEM account read/write on the database (jobs-login.sql)
      - creates ONE Task Scheduler task under \Pegasus, run as SYSTEM: Heartbeat, every minute. It starts the jobs that are due on the Pegasus Job Schedule page
        (the schedule is data in the database, R-132: Accrual 00:15, Delinquency 00:45, Deferment 00:50, Forgiveness 00:55, Billing 01:00, ACH 01:20, Letters 01:30,
        End of day and ACH returns every 15 minutes, until someone changes them there). The old task for each job is removed.
    The jobs use the UAT database (appsettings.Test.json). To run one now, use the Run now button on the Job Schedule page, or:
        C:\Services\SlsJobs\Run\Sls.Jobs.Run.exe Accrual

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
    [string]$SiteId = '',
    # Who starts the jobs (docs/12, R-146): Internal = this heartbeat, Nexus = NexusOrchestrator. Leave it out to keep what is set now. Nexus registers the heartbeat OFF and sets the machine
    # setting Scheduler__Provider=Nexus, so a stray heartbeat starts nothing; Internal turns it back on. Only one may start the jobs, or each would run twice.
    [ValidateSet('', 'Internal', 'Nexus')][string]$Scheduler = '',
    # Names (R-153). The folder the jobs are copied to (default C:\Services\SlsJobs, Dev C:\Services\SlsDevJobs) and the Task Scheduler folder the heartbeat is registered in
    # (default \Pegasus\, Dev \Pegasus Dev\). With another install folder, point NexusOrchestrator's script at it too (Scheduler:Nexus:Command, docs/help/nexus-scheduler.md).
    [string]$InstallPath = '',
    [string]$TaskFolder = ''
)
$ErrorActionPreference = 'Stop'
if ($SiteId -and $SiteId -ne 'none' -and $SiteId -notmatch '^[A-Za-z0-9_-]{1,30}$') { throw "A site id is letters, digits, - and _ only, up to 30 characters." }
$isDev = $Target -eq 'Dev'
$installPath = if ($InstallPath) { $InstallPath.TrimEnd('\') } elseif ($isDev) { 'C:\Services\SlsDevJobs' } else { 'C:\Services\SlsJobs' }
if (-not [IO.Path]::IsPathRooted($installPath)) { throw '-InstallPath must be a full path such as D:\Pegasus\Jobs.' }
$taskPath = if ($TaskFolder) { '\' + $TaskFolder.Trim('\') + '\' } elseif ($isDev) { '\Pegasus Dev\' } else { '\Pegasus\' }
if ($taskPath -notmatch '^\\[A-Za-z0-9 _.-]+(\\[A-Za-z0-9 _.-]+)*\\$') { throw 'The task folder is letters, digits, spaces, - _ and . only (for example Pegasus or Nelnet\Pegasus).' }
$loginScript = if ($isDev) { 'dev-jobs-login.sql' } else { 'jobs-login.sql' }
if (-not (Test-Path (Join-Path $PSScriptRoot 'Accrual\Sls.Jobs.Accrual.exe'))) { throw 'Run this from the unzipped sls-jobs folder (no Accrual\Sls.Jobs.Accrual.exe next to it).' }
$buildInfo = Join-Path $PSScriptRoot 'build-info.txt'
Write-Host "Installing from $PSScriptRoot"
Write-Host "  $(if (Test-Path $buildInfo) { Get-Content $buildInfo } else { 'a package with no build label' })"

# 1. Copy the programs, keeping the logs. A job that's running right now is waited for.
foreach ($name in 'Heartbeat', 'Interest accrual', 'Delinquency', 'Deferments', 'End of day', 'Monthly bills', 'ACH files', 'ACH returns', 'Repayment disclosures', 'Forgiveness') {
    $task = Get-ScheduledTask -TaskPath $taskPath -TaskName $name -ErrorAction SilentlyContinue
    if ($task) {
        $task | Disable-ScheduledTask | Out-Null
        while ((Get-ScheduledTask -TaskPath $taskPath -TaskName $name).State -eq 'Running') { Start-Sleep -Seconds 2 }
    }
}
New-Item -ItemType Directory -Force $installPath | Out-Null
foreach ($job in 'Accrual', 'Delinquency', 'Deferment', 'EndOfDay', 'Billing', 'Ach', 'AchReturns', 'Letters', 'Forgiveness', 'Run') {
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

# 3. The schedule (R-132). There is ONE Task Scheduler task: the heartbeat, every minute. It reads the job schedule from the database (the Job Schedule page edits it) and starts the jobs
#    that are due, so nothing here needs changing when someone changes a time. Several heartbeats may overlap (a long job keeps its heartbeat waiting), hence MultipleInstances Parallel.
$launcher = Join-Path $installPath 'Run\Sls.Jobs.Run.exe'
$action = New-ScheduledTaskAction -Execute $launcher -Argument "tick --target $Target --root `"$installPath`"" -WorkingDirectory $installPath
$settings = New-ScheduledTaskSettingsSet -MultipleInstances Parallel -ExecutionTimeLimit (New-TimeSpan -Hours 3 -Minutes 15) -StartWhenAvailable
$principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\SYSTEM' -LogonType ServiceAccount -RunLevel Highest
# Every minute, all day: a daily trigger that repeats (works on Windows Server 2016's PowerShell 5.1).
$everyMinute = New-ScheduledTaskTrigger -Daily -At '00:00'
$everyMinute.Repetition = (New-ScheduledTaskTrigger -Once -At '00:00' -RepetitionInterval (New-TimeSpan -Minutes 1) -RepetitionDuration (New-TimeSpan -Hours 23 -Minutes 59)).Repetition
Register-ScheduledTask -TaskPath $taskPath -TaskName 'Heartbeat' -Action $action -Trigger $everyMinute -Settings $settings -Principal $principal -Force `
    -Description "Pegasus ($Target): every minute, starts the jobs that are due on the Job Schedule page. Several may run at once. Safe to run again." | Out-Null
if ($Scheduler -eq 'Nexus') { [Environment]::SetEnvironmentVariable('Scheduler__Provider', 'Nexus', 'Machine') }
elseif ($Scheduler -eq 'Internal') { [Environment]::SetEnvironmentVariable('Scheduler__Provider', $null, 'Machine') }
$provider = if ($Scheduler) { $Scheduler } else { [Environment]::GetEnvironmentVariable('Scheduler__Provider', 'Machine') }
if ($provider -eq 'Nexus') {
    Disable-ScheduledTask -TaskPath $taskPath -TaskName 'Heartbeat' | Out-Null
    Write-Host "Scheduled 'Heartbeat' but left it OFF: NexusOrchestrator starts the jobs. (-Scheduler Internal turns it back on.)"
}
else { Write-Host "Scheduled 'Heartbeat' (every minute)." }

# The old tasks, one per job, are gone: the heartbeat starts every job now (running them as well would run each job twice).
foreach ($name in 'Interest accrual', 'Delinquency', 'Deferments', 'End of day', 'Monthly bills', 'ACH files', 'ACH returns', 'Repayment disclosures', 'Forgiveness') {
    if (Get-ScheduledTask -TaskPath $taskPath -TaskName $name -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskPath $taskPath -TaskName $name -Confirm:$false
        Write-Host "Removed the old task '$name'."
    }
}

Write-Host ''
Write-Host "Done. The jobs and when they run are on the Pegasus Job Schedule page; every run is on the Job Runs page (flat files in $installPath\logs only if the database couldn't be reached)."
Write-Host "Run a job now from the Job Schedule page, or by hand: $installPath\Run\Sls.Jobs.Run.exe Accrual --target $Target   (or: Start-ScheduledTask -TaskPath $taskPath -TaskName 'Heartbeat' to start the heartbeat)"
