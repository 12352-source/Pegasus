<#
.SYNOPSIS
    Run on the developer's PC: builds the website for the helmsdev02 test copy into artifacts\sls-test-site.zip.

.DESCRIPTION
    The site carries its own copy of .NET (self-contained), so helmsdev02 needs nothing installed. Copy the zip to
    the server, unzip it, and run install-test-site.ps1 from it as an administrator (README, "Test copy on
    helmsdev02"). Run this again, and the install script again, after every change you want testers to see,
    and always after applying a migration: the test copy shares the development database.
#>
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $repo 'artifacts\sls-test-site'
$zip = Join-Path $repo 'artifacts\sls-test-site.zip'

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
& dotnet publish (Join-Path $repo 'src\Sls.Web') -c Release -r win-x64 --self-contained -o (Join-Path $out 'site')
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
Copy-Item (Join-Path $PSScriptRoot 'install-test-site.ps1'), (Join-Path $PSScriptRoot 'test-site-login.sql'), (Join-Path $PSScriptRoot 'dev-site-login.sql') $out
$commit = (& git -C $repo log -1 --format='%h %s' 2>$null)
$changes = if (& git -C $repo status --porcelain 2>$null) { ' (plus changes not yet committed)' } else { '' }
"Built $(Get-Date -Format 'yyyy-MM-dd HH:mm') from commit $commit$changes" | Set-Content (Join-Path $out 'site\build-info.txt')

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip
Write-Host "Built $zip"
Write-Host (Get-Content (Join-Path $out 'site\build-info.txt'))
