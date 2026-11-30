<#
.SYNOPSIS
    Started by Task Scheduler on helmsdev02 (install-jobs.ps1): runs one job against the local database and
    adds its output to that month's log in C:\Services\SlsJobs\logs.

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

function Write-Log([string]$text) { Add-Content $log $text }

if (-not (Invoke-Hook 'begin')) {
    Write-Log "===== $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') (the begin hook failed, so the $Job job was not run)"
    Write-Log ($hookLog -join "`r`n")
    exit 91
}

$output = & (Join-Path $root "$Job\Sls.Jobs.$Job.exe") --environment Test 2>&1
$code = $LASTEXITCODE

$endWorked = Invoke-Hook 'end' @{ JobExitCode = $code; JobOutput = "$output" }
if ($code -eq 0 -and -not $endWorked) { $code = 92 }

# The end-of-day job runs every 15 minutes and usually has nothing to do; only its real runs are logged (and any hook that did or said something).
$quiet = ($Job -in 'EndOfDay', 'AchReturns', 'Forgiveness') -and $code -eq 0 -and "$output" -match 'Nothing to do' -and $hookLog.Count -eq 0
if (-not $quiet) {
    Write-Log "===== $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') (exit code $code)"
    Write-Log $output
    if ($hookLog.Count -gt 0) { Write-Log ($hookLog -join "`r`n") }
}
exit $code
