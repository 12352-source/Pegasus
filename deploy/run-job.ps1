<#
.SYNOPSIS
    Started by Task Scheduler on helmsdev02 (install-jobs.ps1): runs one job against the local database and records the run (its result,
    summary and output) in the database's JobRuns table, shown on the Job Runs page (R-126). Only if the database can't be reached is the
    old flat file written, to that month's log in C:\Services\SlsJobs\logs.

.DESCRIPTION
    Site hooks (docs/12-site-setup-and-hooks.md): when the install has a site id (site-id.txt next to this script, written by
    install-jobs.ps1 -SiteId), the wrapper looks in the hooks folder for
        <Job>.<SiteId>.begin.ps1   run BEFORE the job: may set $env: variables (for example $env:Ach__FileNamePattern) that override the job's settings,
                                   or prepare files (for example turn the bank's own return format into the standard Nacha file in ach\inbound)
        <Job>.<SiteId>.end.ps1     run AFTER the job: may rename, move or encrypt what the job wrote (for example the ACH debit file)
    A hook that isn't there is simply skipped. Both are called with named parameters (-Job -SiteId -Root -Target; the end hook also gets
    -JobExitCode and -JobOutput) and their output goes to the same log.
      - A begin hook that fails (an error, or a non-zero exit code) stops the job: it is not run, and this script exits 91.
      - An end hook that fails is logged and this script exits 92 (unless the job itself failed). The job is never run again because of it.
#>
param(
    [Parameter(Mandatory)][ValidateSet('Accrual', 'Delinquency', 'Deferment', 'EndOfDay', 'Billing', 'Ach', 'AchReturns', 'Letters', 'Forgiveness')][string]$Job,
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
    $env:Ach__OutboundFolder = Join-Path $root 'ach\outbound'
    $env:Ach__InboundFolder = Join-Path $root 'ach\inbound'
}
# The shared encryption key ring (the email password is encrypted with it): the same certificate the site uses, in the machine store.
$keyRing = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Subject -eq 'CN=Scholarship Loan Servicing key ring' -and $_.HasPrivateKey } |
    Sort-Object NotAfter -Descending | Select-Object -First 1
if ($keyRing) { $env:DataProtection__CertificateThumbprint = $keyRing.Thumbprint }

# ---- Site hooks ----
$siteId = ''
$siteFile = Join-Path $root 'site-id.txt'
if (Test-Path $siteFile) { $siteId = (Get-Content $siteFile -Raw).Trim() }
if ($siteId -and $siteId -notmatch '^[A-Za-z0-9_-]{1,30}$') { $siteId = '' }   # never build a path from anything but a plain id
$hookLog = New-Object System.Collections.Generic.List[string]

# Runs <Job>.<SiteId>.<stage>.ps1 if there is one. Returns $true when there was none or it worked.
function Invoke-Hook([string]$stage, [hashtable]$extra = @{}) {
    if (-not $siteId) { return $true }
    $file = Join-Path (Join-Path $root 'hooks') "$Job.$siteId.$stage.ps1"
    if (-not (Test-Path -LiteralPath $file)) { return $true }
    $arguments = @{ Job = $Job; SiteId = $siteId; Root = $root; Target = $Target } + $extra
    $global:LASTEXITCODE = 0
    $worked = $true
    try { $hookOutput = & $file @arguments 2>&1 }
    catch { $hookOutput = "$_"; $worked = $false }
    if ($LASTEXITCODE -ne 0) { $worked = $false }
    # A hook that worked and said nothing leaves no trace (the returns job runs every 15 minutes and usually has nothing to do).
    if (-not $worked -or "$hookOutput".Trim()) {
        $hookLog.Add("----- $stage hook $(Split-Path $file -Leaf) $(if ($worked) { 'output' } else { 'FAILED' })")
        if ("$hookOutput".Trim()) { $hookLog.Add("$hookOutput") }
    }
    return $worked
}

# ---- The run log (R-126): one row in the JobRuns table. Only when that fails is the old flat file written, so an outage is never invisible. ----
$started = (Get-Date).ToUniversalTime()
$machine = $env:COMPUTERNAME

function Get-LogConnectionString {
    if ($env:ConnectionStrings__Sls) { return $env:ConnectionStrings__Sls }
    $settings = Join-Path (Join-Path $root $Job) "appsettings.$Target.json"
    if (-not (Test-Path -LiteralPath $settings)) { throw "No connection string: $settings is missing." }
    $cs = (Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json).ConnectionStrings.Sls
    if (-not $cs) { throw "No connection string in $settings." }
    return $cs
}

# Records the run. Returns $null when it worked, else why it did not.
function Save-JobRun([int]$exitCode, [string]$outputText, [string]$hookText, [bool]$isQuiet, [string]$summary) {
    try {
        $severity = switch ($exitCode) { 0 { 'OK' } 1 { 'WARNING' } default { 'ERROR' } }
        $maxOutput = 500000
        if ($outputText.Length -gt $maxOutput) { $outputText = $outputText.Substring(0, $maxOutput) + "`r`n[The output was cut here: it was longer than $maxOutput characters.]" }
        if ($hookText.Length -gt $maxOutput) { $hookText = $hookText.Substring(0, $maxOutput) + "`r`n[Cut here.]" }
        if ($summary.Length -gt 300) { $summary = $summary.Substring(0, 297) + '...' }
        $connection = New-Object System.Data.SqlClient.SqlConnection (Get-LogConnectionString)
        try {
            $connection.Open()
            $command = $connection.CreateCommand()
            $command.CommandText = @'
INSERT INTO JobRuns (JobName, Target, SiteId, MachineName, StartedAtUtc, EndedAtUtc, ExitCode, Severity, IsQuiet, Summary, Output, HookOutput,
                     CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId)
VALUES (@job, @target, @site, @machine, @started, @ended, @code, @severity, @quiet, @summary, @output, @hook, SYSUTCDATETIME(), 1, SYSUTCDATETIME(), 1);
-- Runs that had nothing to do are kept a week, every other run 13 months (R-128).
DELETE FROM JobRuns WHERE (IsQuiet = 1 AND StartedAtUtc < DATEADD(day, -7, SYSUTCDATETIME())) OR StartedAtUtc < DATEADD(day, -396, SYSUTCDATETIME());
'@
            function Add-Parameter([string]$name, $type, $value, [int]$size = 0) {
                $p = if ($size -ne 0) { $command.Parameters.Add($name, $type, $size) } else { $command.Parameters.Add($name, $type) }
                $p.Value = if ($null -eq $value -or ($value -is [string] -and $value -eq '')) { [DBNull]::Value } else { $value }
            }
            Add-Parameter '@job' ([System.Data.SqlDbType]::VarChar) $Job 20
            Add-Parameter '@target' ([System.Data.SqlDbType]::VarChar) $Target 4
            Add-Parameter '@site' ([System.Data.SqlDbType]::VarChar) $siteId 30
            Add-Parameter '@machine' ([System.Data.SqlDbType]::NVarChar) $machine 60
            Add-Parameter '@started' ([System.Data.SqlDbType]::DateTime2) $started
            Add-Parameter '@ended' ([System.Data.SqlDbType]::DateTime2) ((Get-Date).ToUniversalTime())
            Add-Parameter '@code' ([System.Data.SqlDbType]::Int) $exitCode
            Add-Parameter '@severity' ([System.Data.SqlDbType]::VarChar) $severity 7
            Add-Parameter '@quiet' ([System.Data.SqlDbType]::Bit) $isQuiet
            Add-Parameter '@summary' ([System.Data.SqlDbType]::NVarChar) $summary 300
            Add-Parameter '@output' ([System.Data.SqlDbType]::NVarChar) $(if ($isQuiet) { $null } else { $outputText }) -1
            Add-Parameter '@hook' ([System.Data.SqlDbType]::NVarChar) $hookText -1
            [void]$command.ExecuteNonQuery()
        }
        finally { $connection.Dispose() }
        return $null
    }
    catch { return "$($_.Exception.Message)" }
}

# One line that says what the run did: the first line the job printed, or why there was none.
function Get-RunSummary([int]$exitCode, [string]$outputText, [string]$hookText, [bool]$isQuiet) {
    if ($isQuiet) { return 'Nothing to do' }
    # A failed hook is the reason for 91 and 92: use what the hook said when the job itself printed nothing.
    $source = if ($outputText.Trim()) { $outputText } else { ($hookText -split "`r?`n" | Where-Object { $_ -notmatch '^-----' }) -join "`r`n" }
    $first = ($source -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -First 1)
    $lead = switch ($exitCode) { 91 { 'The begin hook failed, so the job was not run. ' } 92 { 'The end hook failed. ' } default { '' } }
    if (-not $first) { $first = if ($exitCode -eq 0) { 'It printed nothing.' } else { "Exit code $exitCode and it printed nothing." } }
    return "$lead$($first.Trim())"
}

# The old flat file: only a fallback, written when the database could not record the run (R-126).
function Write-Log([string]$text) { Add-Content $log $text }

# Records the run in the database; if that fails, writes it to the flat file with the reason.
function Record-Run([int]$exitCode, [string]$outputText, [string]$hookText, [bool]$isQuiet) {
    $problem = Save-JobRun $exitCode $outputText $hookText $isQuiet (Get-RunSummary $exitCode $outputText $hookText $isQuiet)
    if ($null -eq $problem -or $isQuiet) { return }
    Write-Log "===== $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') (exit code $exitCode; the database could not record this run: $problem)"
    if ($outputText) { Write-Log $outputText }
    if ($hookText) { Write-Log $hookText }
}

if (-not (Invoke-Hook 'begin')) {
    Record-Run 91 '' ($hookLog -join "`r`n") $false
    exit 91
}

# If the job program can't even be started (missing, blocked), that is an Error run with the reason, not a silent exit code 0.
$global:LASTEXITCODE = $null
try {
    $output = & (Join-Path $root "$Job\Sls.Jobs.$Job.exe") --environment Test 2>&1
    $code = if ($null -eq $LASTEXITCODE) { 2 } else { $LASTEXITCODE }
}
catch {
    $output = "The $Job job program could not be started: $($_.Exception.Message)"
    $code = 2
}

$endWorked = Invoke-Hook 'end' @{ JobExitCode = $code; JobOutput = "$output" }
if ($code -eq 0 -and -not $endWorked) { $code = 92 }

# The 15-minute jobs and the forgiveness run usually have nothing to do: that is recorded as a small row (kept a week), with no output (R-128).
$quiet = ($Job -in 'EndOfDay', 'AchReturns', 'Forgiveness') -and $code -eq 0 -and "$output" -match 'Nothing to do' -and $hookLog.Count -eq 0
$outputText = ($output | ForEach-Object { "$_" }) -join "`r`n"
Record-Run $code $outputText ($hookLog -join "`r`n") $quiet
exit $code
