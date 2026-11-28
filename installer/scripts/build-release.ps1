#requires -Version 5.1
<#
.SYNOPSIS
    Builds the complete Windows on-premise installer (PCSSetup.exe).

.DESCRIPTION
    Builds the frontend, self-contained win-x64 API, launcher and single-file
    installer in dependency order. The installer project validates and embeds
    the generated payloads. The target computer does not need the .NET runtime.

.REQUIREMENTS
    Windows, .NET 10 SDK, Node.js 22 and npm.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

function Invoke-Step {
    param(
        [Parameter(Mandatory)] [string] $Name,
        [Parameter(Mandatory)] [scriptblock] $Action
    )

    Write-Host ""
    Write-Host "==> $Name"
    $global:LASTEXITCODE = 0
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "$Name failed with exit code $LASTEXITCODE"
    }
}

function Assert-File {
    param([Parameter(Mandatory)] [string] $Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "Required build output was not produced: $Path"
    }
}

$root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$backend = Join-Path $root "backend"
$frontend = Join-Path $root "frontend"
$apiProject = Join-Path $backend "src\PCS.API\PCS.API.csproj"
$launcherProject = Join-Path $backend "src\PCS.Launcher\PCS.Launcher.csproj"
$installerProject = Join-Path $backend "src\PCS.Installer\PCS.Installer.csproj"
$apiOutput = Join-Path $backend "publish\PCS.API"
$setupOutput = Join-Path $backend "src\PCS.Installer\Setup\PCSSetup.exe"

foreach ($tool in @("dotnet", "node", "npm")) {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
        throw "Required tool '$tool' was not found on PATH."
    }
}

foreach ($path in @($apiProject, $launcherProject, $installerProject, (Join-Path $frontend "package-lock.json"))) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Required source file was not found: $path"
    }
}

$nodeVersion = (& node --version).Trim()
if ($LASTEXITCODE -ne 0 -or $nodeVersion -notmatch '^v22\.') {
    throw "Node.js 22 is required. Detected: $nodeVersion"
}

Write-Host ""
Write-Host "====================================="
Write-Host " PCS Build & Release"
Write-Host "====================================="
Write-Host "Repository: $root"
Write-Host "Node.js: $nodeVersion"
dotnet --version
if ($LASTEXITCODE -ne 0) { throw ".NET SDK detection failed." }

# Use a relative API endpoint for the locally hosted desktop application.
Push-Location $frontend
try {
    $env:VITE_API_URL = "/api"
    Invoke-Step "Install locked frontend dependencies" {
        npm ci --legacy-peer-deps --include=optional --no-audit --no-fund
    }
    Invoke-Step "Build production frontend" {
        npm run build
    }
}
finally {
    Remove-Item Env:VITE_API_URL -ErrorAction SilentlyContinue
    Pop-Location
}

Assert-File (Join-Path $frontend "dist\index.html")

# Remove only generated API publish output; never touch source or user data.
if (Test-Path -LiteralPath $apiOutput) {
    Remove-Item -LiteralPath $apiOutput -Recurse -Force
}

Invoke-Step "Publish self-contained PCS API (win-x64)" {
    dotnet publish $apiProject --configuration Release --runtime win-x64 --self-contained true --output $apiOutput
}
Assert-File (Join-Path $apiOutput "PCS.API.exe")

Invoke-Step "Publish PCS Launcher" {
    dotnet publish $launcherProject --configuration Release
}
$launcherOutput = Join-Path $backend "src\PCS.Launcher\bin\Release\net10.0-windows\win-x64\publish"
Assert-File (Join-Path $launcherOutput "PCS.Launcher.exe")

Invoke-Step "Publish single-file PCS Installer and assemble setup package" {
    dotnet publish $installerProject --configuration Release
}
Assert-File $setupOutput

$setupItem = Get-Item -LiteralPath $setupOutput
if ($setupItem.Length -le 0) {
    throw "PCSSetup.exe is empty."
}

$hash = (Get-FileHash -LiteralPath $setupOutput -Algorithm SHA256).Hash
$sizeMb = [math]::Round($setupItem.Length / 1MB, 2)

Write-Host ""
Write-Host "====================================="
Write-Host " PCS Setup build completed"
Write-Host " File:   $setupOutput"
Write-Host " Size:   $sizeMb MB"
Write-Host " SHA256: $hash"
Write-Host "====================================="
