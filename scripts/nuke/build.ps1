#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Unified build script for Docker-BuildAgent container.

.DESCRIPTION
    Routes to the appropriate build workflow based on the specified type.
    This consolidates all build types into a single entry point.

    Build Types:
    - docker: Build and push Docker images
    - node: Build Node.js applications
    - node-in-docker: Build Node.js app and Docker image
    - node-template: Build Node.js documentation from template
    - forge: Run Forge build targets (changelog, etc.)

.PARAMETER Type
    The build type to execute.

.PARAMETER WorkingDir
    The root directory of the project. Defaults to current directory.

.PARAMETER ArtifactsDir
    Directory containing compiled Nuke DLLs. Defaults to /nuke/forge.

.EXAMPLE
    build.ps1 forge --change-log-source all

.EXAMPLE
    build.ps1 docker --image-tag myapp:latest

.EXAMPLE
    build.ps1 node-template -AppDir documentation
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0, Mandatory)]
    [ValidateSet('docker', 'node', 'node-in-docker', 'node-template', 'forge')]
    [string]$type,

    [Parameter(Mandatory = $false)]
    [string]$workingDir = $(Get-Location).Path,

    [Parameter(Mandatory = $false)]
    [string]$artifactsDir = "/nuke/forge",

    # Node-template parameters. Only the ones given are forwarded, so the project configuration file and the
    # NodeTemplateParams defaults decide the rest (design/30-slices.md § S14).
    [Parameter(Mandatory = $false)]
    [string]$appDir,

    [Parameter(Mandatory = $false)]
    [string]$nodeTemplateRepositoryUrl,

    # Internal to the image: where the template is cloned. Not a build parameter.
    [Parameter(Mandatory = $false)]
    [string]$nodeTemplateDirPath = '/node-template',

    [Parameter(Mandatory = $false)]
    [switch]$skipInstall,

    [Parameter(Mandatory = $false)]
    [ValidateSet('npm', 'pnpm', 'yarn', '')]
    [string]$packageManager,

    [Parameter(Mandatory = $false)]
    [switch]$isProduction,

    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$nukeArgs
)

# Import the helper module for common build operations
Import-Module (Join-Path $PSScriptRoot 'nuke-helpers.psm1') -Force

# node-template runs through Forge like every other type, so the project configuration file is validated
# before anything runs. The PowerShell spellings become build parameters; only bound ones are forwarded,
# which is decided here because $PSBoundParameters inside a function holds that function's parameters.
$nodeTemplateArgs = @()
if ($PSBoundParameters.ContainsKey('appDir')) { $nodeTemplateArgs += @('--app-dir', $appDir) }
if ($PSBoundParameters.ContainsKey('packageManager') -and $packageManager) { $nodeTemplateArgs += @('--package-manager', $packageManager) }
if ($PSBoundParameters.ContainsKey('skipInstall')) { $nodeTemplateArgs += @('--skip-install', $(if ($skipInstall) { 'true' } else { 'false' })) }
if ($PSBoundParameters.ContainsKey('isProduction')) { $nodeTemplateArgs += @('--is-production', $(if ($isProduction) { 'true' } else { 'false' })) }
if ($PSBoundParameters.ContainsKey('nodeTemplateRepositoryUrl')) { $nodeTemplateArgs += @('--node-template-repository-url', $nodeTemplateRepositoryUrl) }

# Route based on build type
if ($null -eq $nukeArgs) {
    $nukeArgs = @()
}

if ($type -eq 'node-template') {
    $nukeArgs = @($nodeTemplateArgs) + @($nukeArgs)

    if (-not $env:BUILDAGENT_NODE_TEMPLATE_SCRIPT) {
        $env:BUILDAGENT_NODE_TEMPLATE_SCRIPT = Join-Path $PSScriptRoot 'node-template.ps1'
    }

    $env:BUILDAGENT_NODE_TEMPLATE_DIR = $nodeTemplateDirPath
}

Invoke-Forge `
    -BuildTypes @($type) `
    -Arguments $nukeArgs `
    -WorkingDir $workingDir `
    -ArtifactsDir $artifactsDir
