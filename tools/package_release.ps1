<#
.SYNOPSIS
    Builds and packages MilkiDeliveryAccess release artifacts (Demo mod ZIP + single-file Installer EXE) and SHA256SUMS.txt into dist\.
.DESCRIPTION
    Pure Windows PowerShell 5.1 script.
    Produces:
      - dist\MilkiDeliveryAccess-Demo-v<ver>-win-x64.zip (unless -SkipDemoMod is set)
      - dist\MilkiDeliveryAccess-Installer-v<ver>-win-x64.exe (single-file standalone EXE with embedded prism.dll & locales, unless -SkipInstaller is set)
      - dist\SHA256SUMS.txt
.PARAMETER Version
    Override release version (defaults to <Version> in Directory.Build.props).
.PARAMETER Configuration
    Build configuration (Release or Debug). Default: Release.
.PARAMETER GameDir
    Path to Milki Delivery Demo (for building MilkiDeliveryAccess.Demo).
.PARAMETER OutputDir
    Output directory for release artifacts (defaults to <repo>\dist).
.PARAMETER SkipDemoMod
    Skip building and packaging the Demo mod zip (useful in CI when game DLLs are unavailable).
.PARAMETER SkipInstaller
    Skip building and packaging the single-file Windows Installer executable.
.PARAMETER SelfContainedInstaller
    Publish the Windows Installer as a zero-prerequisite self-contained single-file win-x64 EXE (default: framework-dependent win-x64 single-file EXE for offline local builds).
#>
[CmdletBinding()]
param(
    [string]$Version = "",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Milki Delivery Demo",
    [string]$OutputDir = "",
    [switch]$SkipDemoMod,
    [switch]$SkipInstaller,
    [switch]$SelfContainedInstaller
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression.FileSystem

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$WorkspaceRoot = (Resolve-Path (Join-Path $RepoRoot "..")).Path

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot "dist"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$props = Get-Content -LiteralPath (Join-Path $RepoRoot "Directory.Build.props") -Raw
    $Version = $props.Project.PropertyGroup.Version
    if ($Version -is [array]) { $Version = $Version[0] }
    $Version = "$Version".Trim()
}
if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "Unable to determine Version from Directory.Build.props"
}
# Strip leading 'v' if caller passed e.g. v1.0.0
$CleanVersion = $Version.TrimStart("v", "V")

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

function Copy-Locales {
    param([string]$DestLocalesDir)
    New-Item -ItemType Directory -Force -Path $DestLocalesDir | Out-Null
    $repoLocales = Join-Path $RepoRoot "locales"
    if (Test-Path -LiteralPath $repoLocales) {
        Get-ChildItem -LiteralPath $repoLocales -Filter "*.txt" -File | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $DestLocalesDir $_.Name) -Force
        }
        Get-ChildItem -LiteralPath $repoLocales -Filter "*.json" -File | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $DestLocalesDir $_.Name) -Force
        }
    }
    $docsGameTh = Join-Path $WorkspaceRoot "docs\game-strings-th.json"
    $destGameThTxt = Join-Path $DestLocalesDir "game_th.txt"
    $destGameThJson = Join-Path $DestLocalesDir "game_th.json"
    if ((-not (Test-Path -LiteralPath $destGameThTxt)) -and (-not (Test-Path -LiteralPath $destGameThJson)) -and (Test-Path -LiteralPath $docsGameTh)) {
        Copy-Item -LiteralPath $docsGameTh -Destination $destGameThJson -Force
    }
}

function New-CleanZip {
    param(
        [string]$SourceDir,
        [string]$ZipPath
    )
    if (Test-Path -LiteralPath $ZipPath) {
        Remove-Item -LiteralPath $ZipPath -Force
    }
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $SourceDir,
        $ZipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false
    )
}

New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
$StageRoot = Join-Path $OutputDir "_staging"
if (Test-Path -LiteralPath $StageRoot) {
    Remove-Item -LiteralPath $StageRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $StageRoot | Out-Null

$PrismDll = Resolve-VendorPath "prism\dynamic\release\bin\prism.dll"
$Artifacts = New-Object System.Collections.Generic.List[string]

# 1. Package Demo Mod ZIP
if (-not $SkipDemoMod) {
    $BepInExExtracted = Resolve-VendorPath "bepinex\extracted"
    if (-not $BepInExExtracted) {
        throw "Vendored BepInEx extracted directory not found under vendor\bepinex\extracted"
    }
    if (-not $PrismDll) {
        throw "Vendored Prism DLL not found under vendor\prism\dynamic\release\bin\prism.dll"
    }
    if (-not (Test-Path -LiteralPath (Join-Path $GameDir "MilkiDelivery_Data\Managed\Assembly-CSharp.dll"))) {
        throw "Game Managed DLLs not found in: $GameDir (pass -SkipDemoMod for headless CI packaging)"
    }

    Write-Host "[package_release] Building MilkiDeliveryAccess.Demo ($Configuration)..." -ForegroundColor Cyan
    $DemoProj = Join-Path $RepoRoot "src\MilkiDeliveryAccess.Demo\MilkiDeliveryAccess.Demo.csproj"
    & dotnet build $DemoProj -c $Configuration "-p:GameDir=$GameDir" "-p:BuildMod=true" "-p:Version=$CleanVersion"
    if ($LASTEXITCODE -ne 0) {
        throw "Demo mod build failed with exit code $LASTEXITCODE"
    }

    $DemoBinDir = Join-Path $RepoRoot "src\MilkiDeliveryAccess.Demo\bin\$Configuration\netstandard2.1"
    $DemoStage = Join-Path $StageRoot "demo"
    New-Item -ItemType Directory -Force -Path $DemoStage | Out-Null

    # Copy BepInEx root contents (winhttp.dll, doorstop_config.ini, .doorstop_version, BepInEx\core\...)
    Get-ChildItem -LiteralPath $BepInExExtracted -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $DemoStage -Recurse -Force
    }

    $PluginStage = Join-Path $DemoStage "BepInEx\plugins\MilkiDeliveryAccess"
    New-Item -ItemType Directory -Force -Path $PluginStage | Out-Null

    Copy-Item -LiteralPath (Join-Path $DemoBinDir "MilkiDeliveryAccess.Demo.dll") -Destination $PluginStage -Force
    Copy-Item -LiteralPath (Join-Path $DemoBinDir "MilkiDeliveryAccess.Core.dll") -Destination $PluginStage -Force
    Copy-Item -LiteralPath $PrismDll -Destination (Join-Path $PluginStage "prism.dll") -Force
    Copy-Locales -DestLocalesDir (Join-Path $PluginStage "locales")

    foreach ($doc in @("README.md", "README.th.md", "THIRD-PARTY-NOTICES.md", "LICENSE")) {
        $srcDoc = Join-Path $RepoRoot $doc
        if (Test-Path -LiteralPath $srcDoc) {
            Copy-Item -LiteralPath $srcDoc -Destination (Join-Path $PluginStage $doc) -Force
        }
    }

    # Prism's notice and license texts have to travel with prism.dll (see THIRD-PARTY-NOTICES.md).
    $PrismLicenseStage = Join-Path $PluginStage "prism-licenses"
    New-Item -ItemType Directory -Force -Path $PrismLicenseStage | Out-Null
    foreach ($item in @("NOTICE", "LICENSES")) {
        $srcItem = Resolve-VendorPath "prism\$item"
        if (-not $srcItem) {
            throw "Prism's $item not found under vendor\prism (it is part of prism-windows-x64.zip)"
        }
        Copy-Item -LiteralPath $srcItem -Destination $PrismLicenseStage -Recurse -Force
    }

    # Include a non-destructive recommended BepInEx.cfg reference (never overwrites an existing user's BepInEx\config\BepInEx.cfg on update)
    $BepCfgDir = Join-Path $DemoStage "BepInEx\config"
    New-Item -ItemType Directory -Force -Path $BepCfgDir | Out-Null
    $RecommendedCfg = @(
        "# Recommended BepInEx logging settings for Milki Delivery Access.",
        "# To capture Unity runtime exceptions in BepInEx\LogOutput.log on manual installs,",
        "# set WriteUnityLog = true under [Logging.Disk] in BepInEx\config\BepInEx.cfg",
        "# (the Windows Installer and tools\deploy_local.ps1 apply this automatically).",
        "",
        "[Logging.Disk]",
        "Enabled = true",
        "WriteUnityLog = true",
        ""
    ) -join "`r`n"
    [System.IO.File]::WriteAllText(
        (Join-Path $BepCfgDir "BepInEx.cfg.recommended"),
        $RecommendedCfg,
        (New-Object System.Text.UTF8Encoding($false))
    )

    $DemoZipName = "MilkiDeliveryAccess-Demo-v$CleanVersion-win-x64.zip"
    $DemoZipPath = Join-Path $OutputDir $DemoZipName
    New-CleanZip -SourceDir $DemoStage -ZipPath $DemoZipPath
    $Artifacts.Add($DemoZipPath)
    Write-Host "[package_release] Created: $DemoZipPath" -ForegroundColor Green
}

# 2. Package Windows Installer Single-File Standalone EXE (prism.dll & mod_{en,th}.txt embedded inside)
if (-not $SkipInstaller) {
    $modeLabel = if ($SelfContainedInstaller) { "self-contained" } else { "framework-dependent" }
    Write-Host "[package_release] Publishing single-file MilkiDeliveryAccess.Installer ($Configuration, $modeLabel)..." -ForegroundColor Cyan
    $InstallerProj = Join-Path $RepoRoot "src\MilkiDeliveryAccess.Installer\MilkiDeliveryAccess.Installer.csproj"
    $InstallerStage = Join-Path $StageRoot "installer"
    New-Item -ItemType Directory -Force -Path $InstallerStage | Out-Null

    if (-not ($PrismDll -and (Test-Path -LiteralPath $PrismDll))) {
        Write-Warning "prism.dll not found in vendor\; single-file installer will be built without embedded prism.dll."
    }

    $scFlag = if ($SelfContainedInstaller) { "true" } else { "false" }
    $publishArgs = @(
        "publish", $InstallerProj,
        "-c", $Configuration,
        "-r", "win-x64",
        "--self-contained=$scFlag",
        "-o", $InstallerStage,
        "-p:Version=$CleanVersion",
        "-p:BuildMod=false",
        "-p:PublishSingleFile=true",
        "-p:DebugType=embedded",
        "-p:DebugSymbols=false",
        "-p:IncludeNativeLibrariesForSelfExtract=true"
    )
    if ($SelfContainedInstaller) {
        $publishArgs += "-p:EnableCompressionInSingleFile=true"
    }
    if ($PrismDll -and (Test-Path -LiteralPath $PrismDll)) {
        $publishArgs += "-p:PrismDllPath=$PrismDll"
    }

    & dotnet @publishArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Installer publish failed with exit code $LASTEXITCODE"
    }

    $PublishedExe = Join-Path $InstallerStage "MilkiDeliveryAccess.Installer.exe"
    if (-not (Test-Path -LiteralPath $PublishedExe)) {
        throw "Expected single-file installer executable not found at: $PublishedExe"
    }

    $InstallerExeName = "MilkiDeliveryAccess-Installer-v$CleanVersion-win-x64.exe"
    $InstallerExePath = Join-Path $OutputDir $InstallerExeName
    if (Test-Path -LiteralPath $InstallerExePath) {
        Remove-Item -LiteralPath $InstallerExePath -Force
    }
    Copy-Item -LiteralPath $PublishedExe -Destination $InstallerExePath -Force
    $Artifacts.Add($InstallerExePath)
    $sizeMb = [Math]::Round(((Get-Item -LiteralPath $InstallerExePath).Length / 1MB), 2)
    Write-Host "[package_release] Created: $InstallerExePath ($sizeMb MB)" -ForegroundColor Green
}

# 3. Clean up staging and write SHA256SUMS.txt
Remove-Item -LiteralPath $StageRoot -Recurse -Force

$SumsPath = Join-Path $OutputDir "SHA256SUMS.txt"
$SumLines = New-Object System.Collections.Generic.List[string]
foreach ($art in $Artifacts) {
    $hash = (Get-FileHash -LiteralPath $art -Algorithm SHA256).Hash.ToLowerInvariant()
    $name = Split-Path -Leaf $art
    $SumLines.Add("$hash  $name")
}
[System.IO.File]::WriteAllLines($SumsPath, $SumLines, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "[package_release] Wrote checksums: $SumsPath" -ForegroundColor Green
Get-Content -LiteralPath $SumsPath
