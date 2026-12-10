#!/usr/bin/env pwsh
<#
.SYNOPSIS
    The steps of the node-template build type.

.DESCRIPTION
    Run by the NodeTemplate Forge build with values it has already resolved and validated
    (design/30-slices.md § S14). It reads no configuration file; `build node-template` reaches
    it only through Forge.

    Steps: clone the template, copy its files into the application directory without
    overwriting, run then delete template-setup.ps1, install unless -skipInstall, and run
    build:prod when -isProduction.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$workingDir,

    [Parameter(Mandatory)]
    [string]$appDir,

    [Parameter(Mandatory)]
    [string]$nodeTemplateRepositoryUrl,

    [Parameter(Mandatory)]
    [string]$nodeTemplateDirPath,

    [ValidateSet('npm', 'pnpm', 'yarn', '')]
    [string]$packageManager,

    [switch]$skipInstall,

    [switch]$isProduction
)

Import-Module (Join-Path $PSScriptRoot 'nuke-helpers.psm1') -Force

# Define file paths and setup variables
$templateSetupFile = "template-setup.ps1"
$templateSetupFilePath = Join-Path $workingDir $templateSetupFile
# The template's dev-server launcher. It is template-run.ps1; template branches from before the
# rename still call it template-build.ps1. It is never run here, only named once the build is done.
$templateRunFiles = @("template-run.ps1", "template-build.ps1")

$appDirPath = Join-Path $workingDir $appDir

if (-not (Test-Path $appDirPath)) {
    New-Item -ItemType Directory -Path $appDirPath -Force | Out-Null
}

$appDirPath = (Resolve-Path $appDirPath).Path

#region Template Repository Setup
Write-Host "[CLONE] Cloning Template..." -ForegroundColor Cyan
Write-Host "   Repository: $nodeTemplateRepositoryUrl" -ForegroundColor Gray
Write-Host "   Destination: $nodeTemplateDirPath" -ForegroundColor Gray

Invoke-SafeCommand {
    if (Test-Path $nodeTemplateDirPath) {
        Remove-Item -Recurse -Force $nodeTemplateDirPath
    }

    if ($nodeTemplateRepositoryUrl -match '^(.+?)#(.+)$') {
        $repoUrl = $Matches[1]
        $branch = $Matches[2].Trim()
        if ([string]::IsNullOrWhiteSpace($branch)) {
            throw "Branch Cannot be Empty"
        }

        Write-Host "   Using Branch: $branch" -ForegroundColor Gray
        git clone --depth 1 -b $branch $repoUrl $nodeTemplateDirPath

        if ($LASTEXITCODE -ne 0) {
            throw "Git Clone Failed: $LASTEXITCODE"
        }
    }
    else {
        git clone --depth 1 $nodeTemplateRepositoryUrl $nodeTemplateDirPath

        if ($LASTEXITCODE -ne 0) {
            throw "Git Clone Failed: $LASTEXITCODE"
        }
    }
}

Write-Host "[OK] Template Repository Cloned Successfully" -ForegroundColor Green
#endregion

#region Build Information Display
Write-Host ""
Write-Host "[CONFIG] Build Configuration:" -ForegroundColor Cyan
Write-Host "   Working Directory: $workingDir" -ForegroundColor Gray
Write-Host "   App Directory: $appDir" -ForegroundColor Gray
Write-Host "   App Path: $appDirPath" -ForegroundColor Gray
Write-Host "   Template URL: $nodeTemplateRepositoryUrl" -ForegroundColor Gray
Write-Host "   Template Path: $nodeTemplateDirPath" -ForegroundColor Gray
Write-Host "   Skip Install: $skipInstall" -ForegroundColor Gray
Write-Host "   Production Build: $isProduction" -ForegroundColor Gray
Write-Host ""
#endregion

#region Template File Copying
Write-Host "[COPY] Copying Template Files..." -ForegroundColor Cyan
Write-Host "   From: $nodeTemplateDirPath" -ForegroundColor Gray
Write-Host "   To: $appDirPath" -ForegroundColor Gray
Write-Host "   Mode: Preserve Existing Files" -ForegroundColor Gray

Copy-Directory `
    -sourceDir $nodeTemplateDirPath `
    -destinationDir (Join-Path $workingDir $appDir) `
    -overwrite:$false

Write-Host "[OK] Template Files Copied Successfully" -ForegroundColor Green
#endregion

#region Template Setup Script Execution
Invoke-Script `
    -WorkingDir $workingDir `
    -ScriptFile $templateSetupFile `
    -Message "Running Template Setup..."

if (Test-Path $templateSetupFilePath) {
    Write-Host "[CLEAN] Removing Template Setup Script..." -ForegroundColor Yellow

    Invoke-SafeCommand {
        Remove-Item $templateSetupFilePath -Force
    }

    Write-Host "[OK] Template Setup Script Removed" -ForegroundColor Green
}
#endregion

#region Package Manager Setup and Installation
Write-Host "[SETUP] Preparing Package Management..." -ForegroundColor Cyan
Set-Location $appDirPath

if (-not $packageManager) {
    $packageManager = Get-PackageManager -ProjectDir $appDirPath
}
else {
    Write-Host "[CONFIG] Using Specified Package Manager: $packageManager" -ForegroundColor Green
}

if (-not $skipInstall) {
    Write-Host "[INSTALL] Installing Dependencies..." -ForegroundColor Cyan
    Write-Host "   Command: $packageManager install" -ForegroundColor Gray

    Invoke-SafeCommand {
        & $packageManager install
    }

    Write-Host "[OK] Dependencies Installed Successfully" -ForegroundColor Green
}
else {
    Write-Host "[SKIP] Skipping Dependency Installation (skipInstall Flag Specified)" -ForegroundColor Yellow
}
#endregion

#region Production Build
if ($isProduction) {
    Write-Host "[BUILD] Building for Production..." -ForegroundColor Cyan
    Write-Host "   Command: $packageManager run build:prod" -ForegroundColor Gray

    Invoke-SafeCommand {
        & $packageManager run build:prod
    }

    Write-Host "[OK] Production Build Completed Successfully" -ForegroundColor Green
}
else {
    Write-Host "[SKIP] Skipping Production Build (isProduction Set to False)" -ForegroundColor Yellow
}
#endregion

#region Completion
Write-Host ""
Write-Host "[OK] Node Template Build Completed Successfully!" -ForegroundColor Green

if ($isProduction) {
    Write-Host "   Production Build: Ready for Deployment" -ForegroundColor Gray
}
else {
    Write-Host "   Development Setup: Ready for Development" -ForegroundColor Gray
}
Write-Host ""

$templateRunFilePath = $templateRunFiles |
    ForEach-Object { Join-Path $workingDir $_ } |
    Where-Object { Test-Path $_ } |
    Select-Object -First 1

if ($templateRunFilePath) {
    Write-Host "[INFO] Start the dev server: $templateRunFilePath" -ForegroundColor White
}
#endregion

exit 0
