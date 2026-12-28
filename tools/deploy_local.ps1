<#
.SYNOPSIS
    Builds and deploys MilkiDeliveryAccess (Demo) + BepInEx 5.4.23.6 + Prism x64 into a local Milki Delivery Demo installation.
.DESCRIPTION
    Pure Windows PowerShell 5.1 script. Supports deploying or cleanly uninstalling the mod.
.PARAMETER GameDir
    Target Milki Delivery Demo installation directory (containing MilkiDelivery.exe).
.PARAMETER Configuration
    Build configuration (Release or Debug). Default: Release.
.PARAMETER SkipBuild
    Skip running dotnet build and deploy existing build outputs.
.PARAMETER Uninstall
    Remove MilkiDeliveryAccess plugin files (and optionally BepInEx when -RemoveBepInEx is set).
.PARAMETER RemoveBepInEx
    When combined with -Uninstall, also removes BepInEx, winhttp.dll, doorstop_config.ini, and .doorstop_version.
#>
[CmdletBinding()]
param(
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Milki Delivery Demo",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [switch]$SkipBuild,
    [switch]$Uninstall,
    [switch]$RemoveBepInEx
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$WorkspaceRoot = (Resolve-Path (Join-Path $RepoRoot "..")).Path

function Resolve-VendorPath {
    param([string]$RelativeSubPath)
    $candidates = @(
        (Join-Path $RepoRoot "vendor\$RelativeSubPath"),
        (Join-Path $WorkspaceRoot "vendor\$RelativeSubPath")
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }
    return $null
}

function Ensure-BepInExDiskLogging {
    param([string]$TargetGameDir)

    $cfgDir = Join-Path $TargetGameDir "BepInEx\config"
    $cfgPath = Join-Path $cfgDir "BepInEx.cfg"
    New-Item -ItemType Directory -Force -Path $cfgDir | Out-Null
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)

    if (-not (Test-Path -LiteralPath $cfgPath)) {
        $minimal = @(
            "[Logging.Disk]",
            "Enabled = true",
            "WriteUnityLog = true",
            ""
        ) -join "`r`n"
        [System.IO.File]::WriteAllText($cfgPath, $minimal, $utf8NoBom)
        Write-Host "  Created minimal BepInEx.cfg with [Logging.Disk] WriteUnityLog = true" -ForegroundColor DarkCyan
        return
    }

    $lines = [System.IO.File]::ReadAllLines($cfgPath)
    $out = New-Object System.Collections.Generic.List[string]
    $inDiskSection = $false
    $foundDiskSection = $false
    $updatedWriteUnityLog = $false

    foreach ($line in $lines) {
        $trimmed = $line.Trim()
        if ($trimmed -match '^\[(.+)\]$') {
            if ($inDiskSection -and -not $updatedWriteUnityLog) {
                $out.Add("WriteUnityLog = true")
                $updatedWriteUnityLog = $true
            }
            $sectionName = $Matches[1].Trim()
            $inDiskSection = ($sectionName -eq "Logging.Disk")
            if ($inDiskSection) {
                $foundDiskSection = $true
            }
            $out.Add($line)
            continue
        }

        if ($inDiskSection -and ($trimmed -match '^WriteUnityLog\s*=')) {
            $out.Add("WriteUnityLog = true")
            $updatedWriteUnityLog = $true
            continue
        }

        $out.Add($line)
    }

    if ($inDiskSection -and -not $updatedWriteUnityLog) {
        $out.Add("WriteUnityLog = true")
        $updatedWriteUnityLog = $true
    }

    if (-not $foundDiskSection) {
        if ($out.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace($out[$out.Count - 1])) {
            $out.Add("")
        }
        $out.Add("[Logging.Disk]")
        $out.Add("Enabled = true")
        $out.Add("WriteUnityLog = true")
    }

    [System.IO.File]::WriteAllText($cfgPath, ($out -join "`r`n") + "`r`n", $utf8NoBom)
    Write-Host "  Ensured [Logging.Disk] WriteUnityLog = true in BepInEx\config\BepInEx.cfg" -ForegroundColor DarkCyan
}

if (-not (Test-Path -LiteralPath $GameDir)) {
    throw "Game directory not found: $GameDir"
}
if (-not (Test-Path -LiteralPath (Join-Path $GameDir "MilkiDelivery.exe"))) {
    throw "MilkiDelivery.exe not found in: $GameDir"
}

$PluginDir = Join-Path $GameDir "BepInEx\plugins\MilkiDeliveryAccess"

if ($Uninstall) {
    Write-Host "[deploy_local] Uninstalling MilkiDeliveryAccess from: $GameDir" -ForegroundColor Yellow
    if (Test-Path -LiteralPath $PluginDir) {
        Remove-Item -LiteralPath $PluginDir -Recurse -Force
        Write-Host "  Removed: $PluginDir"
    } else {
        Write-Host "  Plugin directory not present: $PluginDir"
    }

    if ($RemoveBepInEx) {
        foreach ($rel in @("BepInEx", "winhttp.dll", "doorstop_config.ini", ".doorstop_version", "changelog.txt")) {
            $p = Join-Path $GameDir $rel
            if (Test-Path -LiteralPath $p) {
                Remove-Item -LiteralPath $p -Recurse -Force
                Write-Host "  Removed: $p"
            }
        }
    }
    Write-Host "[deploy_local] Uninstall complete." -ForegroundColor Green
    exit 0
}

$BepInExExtracted = Resolve-VendorPath "bepinex\extracted"
if (-not $BepInExExtracted) {
    throw "Vendored BepInEx extracted directory not found under vendor\bepinex\extracted"
}

$PrismDll = Resolve-VendorPath "prism\dynamic\release\bin\prism.dll"
if (-not $PrismDll) {
    throw "Vendored Prism DLL not found under vendor\prism\dynamic\release\bin\prism.dll"
}

$DemoProj = Join-Path $RepoRoot "src\MilkiDeliveryAccess.Demo\MilkiDeliveryAccess.Demo.csproj"

if (-not $SkipBuild) {
    Write-Host "[deploy_local] Building MilkiDeliveryAccess.Demo ($Configuration)..." -ForegroundColor Cyan
    & dotnet build $DemoProj -c $Configuration "-p:GameDir=$GameDir" "-p:BuildMod=true"
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed with exit code $LASTEXITCODE"
    }
}

$DemoBinDir = Join-Path $RepoRoot "src\MilkiDeliveryAccess.Demo\bin\$Configuration\netstandard2.1"
$DemoDll = Join-Path $DemoBinDir "MilkiDeliveryAccess.Demo.dll"
$CoreDll = Join-Path $DemoBinDir "MilkiDeliveryAccess.Core.dll"

if (-not (Test-Path -LiteralPath $DemoDll)) {
    throw "Built mod DLL not found: $DemoDll"
}
if (-not (Test-Path -LiteralPath $CoreDll)) {
    throw "Built Core DLL not found: $CoreDll"
}

Write-Host "[deploy_local] Deploying BepInEx 5.4.23.6 into: $GameDir" -ForegroundColor Cyan
Get-ChildItem -LiteralPath $BepInExExtracted -Force | ForEach-Object {
    $dest = Join-Path $GameDir $_.Name
    if ($_.PSIsContainer) {
        Copy-Item -LiteralPath $_.FullName -Destination $GameDir -Recurse -Force
    } else {
        Copy-Item -LiteralPath $_.FullName -Destination $dest -Force
    }
}

Write-Host "[deploy_local] Deploying plugin files into: $PluginDir" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $PluginDir | Out-Null
Copy-Item -LiteralPath $DemoDll -Destination (Join-Path $PluginDir "MilkiDeliveryAccess.Demo.dll") -Force
Copy-Item -LiteralPath $CoreDll -Destination (Join-Path $PluginDir "MilkiDeliveryAccess.Core.dll") -Force
Copy-Item -LiteralPath $PrismDll -Destination (Join-Path $PluginDir "prism.dll") -Force

# Copy locales (canonical *.txt plus any optional community *.json; clean stale matching .json superseded by .txt)
$DestLocalesDir = Join-Path $PluginDir "locales"
New-Item -ItemType Directory -Force -Path $DestLocalesDir | Out-Null

$RepoLocalesDir = Join-Path $RepoRoot "locales"
if (Test-Path -LiteralPath $RepoLocalesDir) {
    Get-ChildItem -LiteralPath $RepoLocalesDir -Filter "*.txt" -File | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $DestLocalesDir $_.Name) -Force
        # Remove superseded legacy .json of the same stem (e.g. mod_en.json replaced by mod_en.txt)
        $legacyJson = Join-Path $DestLocalesDir ($_.BaseName + ".json")
        if (Test-Path -LiteralPath $legacyJson) {
            Remove-Item -LiteralPath $legacyJson -Force
        }
    }
    Get-ChildItem -LiteralPath $RepoLocalesDir -Filter "*.json" -File | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $DestLocalesDir $_.Name) -Force
    }
}

$DocsGameTh = Join-Path $WorkspaceRoot "docs\game-strings-th.json"
$DestGameThTxt = Join-Path $DestLocalesDir "game_th.txt"
$DestGameThJson = Join-Path $DestLocalesDir "game_th.json"
if ((-not (Test-Path -LiteralPath $DestGameThTxt)) -and (-not (Test-Path -LiteralPath $DestGameThJson)) -and (Test-Path -LiteralPath $DocsGameTh)) {
    Copy-Item -LiteralPath $DocsGameTh -Destination $DestGameThJson -Force
}

# Ensure Unity exceptions and runtime logs are written to BepInEx\LogOutput.log
Ensure-BepInExDiskLogging -TargetGameDir $GameDir

foreach ($docName in @("README.md", "README.th.md", "THIRD-PARTY-NOTICES.md", "LICENSE")) {
    $docPath = Join-Path $RepoRoot $docName
    if (Test-Path -LiteralPath $docPath) {
        Copy-Item -LiteralPath $docPath -Destination (Join-Path $PluginDir $docName) -Force
    }
}

# Read version from Directory.Build.props and write install-manifest.json matching ModInstallerEngine schema
$ModVersion = "1.0.0"
$BuildPropsPath = Join-Path $RepoRoot "Directory.Build.props"
if (Test-Path -LiteralPath $BuildPropsPath) {
    $propsXml = [xml](Get-Content -LiteralPath $BuildPropsPath -Raw)
    $verNode = $propsXml.SelectSingleNode("//PropertyGroup/Version")
    if ($null -ne $verNode -and -not [string]::IsNullOrWhiteSpace($verNode.InnerText)) {
        $ModVersion = $verNode.InnerText.Trim()
    }
}

$ManifestPath = Join-Path $PluginDir "install-manifest.json"
$NormalizedGamePrefix = $GameDir.TrimEnd('\', '/') + "\"
$InstalledFiles = @(Get-ChildItem -LiteralPath $PluginDir -Recurse -File | Where-Object {
    $_.FullName -ne $ManifestPath
} | ForEach-Object {
    $_.FullName.Substring($NormalizedGamePrefix.Length)
} | Sort-Object)

$ManifestObj = [ordered]@{
    version        = $ModVersion
    edition        = "Demo"
    installedAtUtc = [DateTime]::UtcNow.ToString("O")
    installedFiles = $InstalledFiles
}
$ManifestJson = $ManifestObj | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($ManifestPath, $ManifestJson, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "[deploy_local] Deployed successfully (v$ModVersion):" -ForegroundColor Green
Get-ChildItem -LiteralPath $PluginDir -Recurse -File | ForEach-Object {
    Write-Host ("  " + $_.FullName.Replace($GameDir + "\", ""))
}
