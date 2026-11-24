<#
.SYNOPSIS
    EXAMPLE end hook for the ACH job (docs/12-site-setup-and-hooks.md). Copy it to the hooks folder as Ach.<SiteId>.end.ps1 and change it.

.DESCRIPTION
    Runs after the ACH job, even when the job built no file. It gets the job's exit code (-JobExitCode) and what it printed (-JobOutput).
    The debit files hold real bank account numbers: send them only where this client's process expects them, never copy them to a shared place
    that isn't theirs, and never write a file's contents to the log (the file name is fine). Pegasus keeps its own copy of every file it builds
    (ACH Files page > Download a copy), so renaming or moving the one in the folder loses nothing.
    To report a problem, throw an error or exit with a non-zero code: the log says so and the task shows as failed. The job is not run again.
#>
param([string]$Job, [string]$SiteId, [string]$Root, [string]$Target, [int]$JobExitCode, [string]$JobOutput)

if ($JobExitCode -ne 0) { return }   # the job failed; there is nothing to move

$outbound = if ($env:Ach__OutboundFolder) { $env:Ach__OutboundFolder } else { Join-Path $Root 'ach\outbound' }
$sent = Join-Path $Root 'ach\sent-to-client'
New-Item -ItemType Directory -Force $sent | Out-Null

# Move every debit file built in the last 10 minutes into this client's pick-up folder.
Get-ChildItem $outbound -Recurse -File -Filter *.ach |
    Where-Object { $_.LastWriteTime -gt (Get-Date).AddMinutes(-10) } |
    ForEach-Object {
        Move-Item -LiteralPath $_.FullName -Destination $sent -Force
        "Moved $($_.Name) to $sent"
    }
