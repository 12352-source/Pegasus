<#
.SYNOPSIS
    EXAMPLE begin hook for the ACH returns job (docs/12-site-setup-and-hooks.md). Copy it to the hooks folder as AchReturns.<SiteId>.begin.ps1 and change it.

.DESCRIPTION
    Runs just before every pick-up of the bank's return files (every 15 minutes), so it must be quick and say nothing when there is nothing to do.
    Use it when the bank's files don't arrive in the standard Nacha layout where Pegasus looks (ach\inbound): decrypt them, unzip them, or convert
    them, and leave plain Nacha files in the inbound folder. Pegasus only reads files in that folder. To stop the pick-up, throw an error or exit
    with a non-zero code. Return files hold real bank account numbers: never write their contents to the log.
#>
param([string]$Job, [string]$SiteId, [string]$Root, [string]$Target)

$inbound = if ($env:Ach__InboundFolder) { $env:Ach__InboundFolder } else { Join-Path $Root 'ach\inbound' }
$drop = Join-Path $Root 'ach\bank-drop'   # where this client's bank (or their transmissions team) puts files
if (-not (Test-Path $drop)) { return }

Get-ChildItem $drop -File -Filter *.zip | ForEach-Object {
    Expand-Archive -LiteralPath $_.FullName -DestinationPath $inbound -Force
    Remove-Item -LiteralPath $_.FullName
    "Unzipped $($_.Name) into the inbound folder"
}
