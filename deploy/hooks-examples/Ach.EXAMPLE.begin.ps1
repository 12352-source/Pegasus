<#
.SYNOPSIS
    EXAMPLE begin hook for the ACH job (docs/12-site-setup-and-hooks.md). Copy it to the hooks folder as Ach.<SiteId>.begin.ps1 and change it.

.DESCRIPTION
    Runs just before the ACH job. Anything set as $env:Section__Name overrides the setting Section:Name for this run only, so a client whose
    standards differ from Pegasus's defaults can change them here without a code change. Say nothing unless something needs a person: whatever
    this script writes goes to the job's log. To stop the job, throw an error or exit with a non-zero code.
#>
param([string]$Job, [string]$SiteId, [string]$Root, [string]$Target)

# This client's bank wants file names like ACME_PPD_20261125_1.txt ({lender}, {date} as yyyyMMdd, {modifier} is A, B, ...).
$env:Ach__FileNamePattern = '{lender}_PPD_{date}_{modifier}.txt'

# Their transmissions team collects from their own share instead of the default folder.
# $env:Ach__OutboundFolder = '\\fileserver\transmissions\acme\outbound'
