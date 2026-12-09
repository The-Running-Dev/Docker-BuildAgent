#!/usr/bin/env pwsh

<#
    .SYNOPSIS
    Regenerates the documentation site's changelog page from the Git history.

    .DESCRIPTION
    Runs the Forge build from this repository's source with `--change-log-source releases`, which rewrites
    only the block between the forge:changelog markers in documentation/src/pages/CHANGELOG.md: one section
    per version tag, newest first, after the commits since the last tag. The same history always gives the
    same file. The Docs workflow runs the same command before it builds the site, so running this script is
    only needed to preview the page locally.

    It runs from source rather than the published image so the page uses the Forge in this checkout.
    .build/.build.env.map requires RegistryToken and NotificationsWebHookUrl; generating the change log reads
    neither, so placeholders stand in for any that are unset, for this process only.

    .EXAMPLE
    ./changelog.ps1
#>

$ErrorActionPreference = 'Stop'

$changeLog = 'documentation/src/pages/CHANGELOG.md'

foreach ($name in 'RegistryToken', 'NotificationsWebHookUrl') {
    if (-not [Environment]::GetEnvironmentVariable($name)) {
        [Environment]::SetEnvironmentVariable($name, 'https://example.invalid/unused-by-forge')
    }
}

Write-Host "Regenerating $changeLog from the Git History..." -ForegroundColor Cyan

Push-Location $PSScriptRoot
try {
    & dotnet run --project forge/Forge/Forge.csproj -- `
        --change-log-source releases `
        --change-log-file $changeLog `
        --notifications false `
        --dry-run true
}
finally {
    Pop-Location
}

if ($LASTEXITCODE -ne 0) {
    Write-Host "Failed to Generate Changelog. Exit Code: $LASTEXITCODE" -ForegroundColor Red

    exit $LASTEXITCODE
}

Write-Host "Changelog Regenerated: $changeLog" -ForegroundColor Green
