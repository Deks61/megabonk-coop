<#
.SYNOPSIS
    One-click installer/uninstaller for Megabonk Co-op (OmniBonk 1.0.2 on BepInEx 6.0.0-be.785 IL2CPP).
#>
[CmdletBinding()]
param(
    [string] $GameDir = "",
    [switch] $Uninstall,
    [switch] $Yes,
    [switch] $UseLan,
    [string] $LanServerUrl = "ws://127.0.0.1:5000",
    [switch] $ForceHashMismatch
)

$ErrorActionPreference = "Stop"
$ExpectedExeHash = "E2FA5120FBF41837891E0CA372210865B0EDD3826ABDB0E36D263B0F40FD5F01"
$BepInExUrl = "https://builds.bepinex.dev/projects/bepinex_be/785/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.785%2B6abdba4.zip"
$BepInExHash = "2A7CBF74D26ABE4765C3E662DB1721B923BAC39849EBFEF2CA5DC7DE7E2D9B7F"
$BepInExZipName = "BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.785+6abdba4.zip"
$UnityLibsUrl = "https://unity.bepinex.dev/libraries/2023.2.22.zip"
$UnityLibsHash = "F252E994E34039220993B27A0B6A047A54764ABEC3300144F81597B24D15D4B6"
$AppId = "3405340"

$ScriptRoot = $PSScriptRoot
$SourcePluginDir = Join-Path $ScriptRoot "OmniBonk"
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$LogLines = New-Object 'System.Collections.Generic.List[string]'

function Write-Log([string] $msg) {
    $line = "[$(Get-Date -Format 'HH:mm:ss')] $msg"
    $LogLines.Add($line)
    Write-Host $msg
}

function Fail-Box([string] $title, [string] $whatToDo) {
    Write-Host ""
    Write-Host "==================== ERROR: $title ====================" -ForegroundColor Red
    Write-Host $whatToDo -ForegroundColor Yellow
    Write-Host "===================================================================" -ForegroundColor Red
    if ($GameDir -and (Test-Path $GameDir)) {
        try {
            $logFile = Join-Path $GameDir "megabonk-coop-install.log"
            [System.IO.File]::WriteAllLines($logFile, $LogLines.ToArray(), $Utf8NoBom)
            Write-Host "Log saved to: $logFile"
        } catch {}
    }
    throw $title
}

function Find-MegabonkDir {
    $candidates = New-Object 'System.Collections.Generic.List[string]'
    $steamRoots = @()
    foreach ($regPath in @("HKCU:\Software\Valve\Steam", "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam", "HKLM:\SOFTWARE\Valve\Steam")) {
        $prop = Get-ItemProperty -Path $regPath -ErrorAction SilentlyContinue
        if ($prop.SteamPath) { $steamRoots += $prop.SteamPath }
        if ($prop.InstallPath) { $steamRoots += $prop.InstallPath }
    }
    foreach ($root in ($steamRoots | Select-Object -Unique)) {
        $libs = @($root)
        $vdf = Join-Path $root "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            $raw = Get-Content $vdf -Raw
            foreach ($m in [regex]::Matches($raw, '"path"\s+"([^"]+)"')) {
                $libs += ($m.Groups[1].Value -replace '\\\\', '\')
            }
        }
        foreach ($lib in ($libs | Select-Object -Unique)) {
            $acf = Join-Path $lib "steamapps\appmanifest_$AppId.acf"
            if (Test-Path $acf) {
                $acfRaw = Get-Content $acf -Raw
                if ($acfRaw -match '"installdir"\s+"([^"]+)"') {
                    $dir = Join-Path $lib "steamapps\common\$($Matches[1])"
                    if (Test-Path (Join-Path $dir "Megabonk.exe")) { $candidates.Add($dir) }
                }
            }
            $direct = Join-Path $lib "steamapps\common\Megabonk"
            if (Test-Path (Join-Path $direct "Megabonk.exe")) { $candidates.Add($direct) }
        }
    }
    return ($candidates | Select-Object -Unique | Select-Object -First 1)
}

function Set-CfgValue([string] $path, [string] $section, [string] $key, [string] $value) {
    $lines = New-Object 'System.Collections.Generic.List[string]'
    if (Test-Path $path) {
        foreach ($l in [System.IO.File]::ReadAllLines($path)) { $lines.Add($l) }
    } else {
        $parent = Split-Path $path -Parent
        if ($parent -and -not (Test-Path $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    }
    $inSection = $false; $sectionEnd = -1; $sectionFound = $false
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $t = $lines[$i].Trim()
        if ($t -match '^\[(.+)\]$') {
            if ($inSection) { $sectionEnd = $i; break }
            $inSection = ($Matches[1] -eq $section)
            if ($inSection) { $sectionFound = $true }
            continue
        }
        if ($inSection -and $t -match "^$([regex]::Escape($key))\s*=") {
            $lines[$i] = "$key = $value"
            [System.IO.File]::WriteAllLines($path, $lines.ToArray(), $Utf8NoBom)
            return
        }
    }
    if (-not $sectionFound) {
        $lines.Add(""); $lines.Add("[$section]"); $lines.Add("$key = $value")
    } elseif ($sectionEnd -ge 0) {
        $lines.Insert($sectionEnd, "$key = $value")
    } else {
        $lines.Add("$key = $value")
    }
    [System.IO.File]::WriteAllLines($path, $lines.ToArray(), $Utf8NoBom)
}

function Ensure-PinnedFile([string] $url, [string] $expectedHash, [string] $destPath, [string] $label) {
    $overrideZip = $env:MEGABONK_BEPINEX_ZIP
    if ($label -eq "BepInEx" -and $overrideZip -and (Test-Path $overrideZip)) {
        $h = (Get-FileHash $overrideZip -Algorithm SHA256).Hash
        if ($h -ne $expectedHash) {
            Fail-Box "BepInEx hash mismatch" "Local file $overrideZip has SHA-256 $h, expected $expectedHash."
        }
        Copy-Item $overrideZip $destPath -Force
        return
    }
    if (Test-Path $destPath) {
        $h = (Get-FileHash $destPath -Algorithm SHA256).Hash
        if ($h -eq $expectedHash) {
            Write-Log "$label already cached with matching SHA-256."
            return
        }
        Remove-Item $destPath -Force
    }
    Write-Log "Downloading $label from $url ..."
    $prevProgress = $ProgressPreference
    $ProgressPreference = 'SilentlyContinue'
    try {
        Invoke-WebRequest -Uri $url -OutFile $destPath -UseBasicParsing
    } finally {
        $ProgressPreference = $prevProgress
    }
    $h = (Get-FileHash $destPath -Algorithm SHA256).Hash
    if ($h -ne $expectedHash) {
        Remove-Item $destPath -Force -ErrorAction SilentlyContinue
        Fail-Box "$label hash mismatch" "Downloaded SHA-256 $h did not match pinned $expectedHash. Removed downloaded file."
    }
    Write-Log "$label verified (SHA-256: $h)."
}

# Interactive menu when invoked with no switches
if (-not $Uninstall -and -not $Yes) {
    Write-Host "=== Megabonk Co-op Installer (OmniBonk 1.0.2) ===" -ForegroundColor Cyan
    Write-Host "[1] Install / Update Co-op (Steam P2P)"
    Write-Host "[2] Uninstall Co-op mod"
    Write-Host "[3] Quit"
    $choice = Read-Host "Choose 1, 2, or 3"
    if ($choice -eq "2") { $Uninstall = $true }
    elseif ($choice -ne "1") { return }
}

if (-not $GameDir) {
    $GameDir = Find-MegabonkDir
}
if (-not $GameDir -or -not (Test-Path (Join-Path $GameDir "Megabonk.exe"))) {
    Fail-Box "Megabonk folder not found" "Could not find Megabonk.exe automatically. Re-run with -GameDir `"<path to Megabonk>`"."
}
Write-Log "Target game directory: $GameDir"

if ($Uninstall) {
    $pluginDir = Join-Path $GameDir "BepInEx\plugins\OmniBonk"
    if (Test-Path $pluginDir) {
        Remove-Item -Recurse -Force $pluginDir
        Write-Log "Removed $pluginDir"
    } else {
        Write-Log "OmniBonk plugin folder was not present."
    }
    $logFile = Join-Path $GameDir "megabonk-coop-install.log"
    [System.IO.File]::WriteAllLines($logFile, $LogLines.ToArray(), $Utf8NoBom)
    Write-Host "Uninstall complete. Note: BepInEx loader and your saves were kept intact." -ForegroundColor Green
    return
}

if (-not (Test-Path (Join-Path $SourcePluginDir "OmniBonk.dll"))) {
    Fail-Box "Missing release payload" "Expected OmniBonk.dll inside $SourcePluginDir."
}

$exePath = Join-Path $GameDir "Megabonk.exe"
$exeHash = (Get-FileHash $exePath -Algorithm SHA256).Hash
Write-Log "Megabonk.exe SHA-256: $exeHash"
if ($exeHash -ne $ExpectedExeHash -and -not $ForceHashMismatch) {
    Fail-Box "Game version mismatch" "Expected Megabonk 1.0.69 (SHA-256 $ExpectedExeHash), got $exeHash. Run 'Verify integrity of game files' in Steam, or pass -ForceHashMismatch."
}

# Back up player saves first
$savesDir = Join-Path $env:USERPROFILE "AppData\LocalLow\Ved\Megabonk\Saves"
$savesBackup = Join-Path $GameDir "BepInEx-Backup-Saves\Saves-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
if (Test-Path $savesDir) {
    New-Item -ItemType Directory -Force -Path (Split-Path $savesBackup -Parent) | Out-Null
    Copy-Item -Path $savesDir -Destination $savesBackup -Recurse -Force
    Write-Log "Backed up saves to $savesBackup"
}

# Check / install BepInEx 6.0.0-be.785
$needBepInEx = $true
$bepLog = Join-Path $GameDir "BepInEx\LogOutput.log"
if ((Test-Path (Join-Path $GameDir "winhttp.dll")) -and (Test-Path (Join-Path $GameDir "BepInEx\core\BepInEx.Unity.IL2CPP.dll"))) {
    if ((Test-Path $bepLog) -and ((Get-Content $bepLog -Head 3 -ErrorAction SilentlyContinue) -join "`n") -match "be\.785|be\.78[6-9]|be\.79\d") {
        $needBepInEx = $false
        Write-Log "Compatible BepInEx 6 IL2CPP (be.785+) already installed."
    }
}

$cacheDir = Join-Path $env:TEMP "megabonk-coop-cache"
New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null

if ($needBepInEx) {
    $bepZip = Join-Path $cacheDir $BepInExZipName
    Ensure-PinnedFile $BepInExUrl $BepInExHash $bepZip "BepInEx"
    Write-Log "Installing BepInEx 6.0.0-be.785 into $GameDir ..."
    foreach ($stale in @("BepInEx\core", "BepInEx\interop", "BepInEx\cache", "dotnet")) {
        $sp = Join-Path $GameDir $stale
        if (Test-Path $sp) { Remove-Item -Recurse -Force $sp }
    }
    Expand-Archive -Path $bepZip -DestinationPath $GameDir -Force

    # Also pre-seed unity-libs 2023.2.22.zip so first launch does not fail if TLS proxy blocks BepInEx updater
    $ulibDir = Join-Path $GameDir "BepInEx\unity-libs"
    New-Item -ItemType Directory -Force -Path $ulibDir | Out-Null
    $ulibZip = Join-Path $cacheDir "2023.2.22.zip"
    if ($env:MEGABONK_UNITYLIBS_ZIP -and (Test-Path $env:MEGABONK_UNITYLIBS_ZIP)) {
        Copy-Item $env:MEGABONK_UNITYLIBS_ZIP $ulibZip -Force
    } else {
        try { Ensure-PinnedFile $UnityLibsUrl $UnityLibsHash $ulibZip "UnityLibs 2023.2.22" } catch { Write-Log "Note: UnityLibs pre-seed skipped ($($_.Exception.Message)); BepInEx will download on first run." }
    }
    if (Test-Path $ulibZip) {
        Copy-Item $ulibZip (Join-Path $ulibDir "2023.2.22.zip") -Force
        Expand-Archive -Path $ulibZip -DestinationPath $ulibDir -Force
    }
}

# Disable incompatible MegabonkTogether if present
$oldMod = Join-Path $GameDir "BepInEx\plugins\MegabonkTogether"
if (Test-Path $oldMod) {
    $disabledDir = Join-Path $GameDir "BepInEx\plugins-disabled"
    New-Item -ItemType Directory -Force -Path $disabledDir | Out-Null
    Move-Item $oldMod (Join-Path $disabledDir "MegabonkTogether-$(Get-Date -Format 'yyyyMMdd-HHmmss')") -Force
    Write-Log "Moved incompatible MegabonkTogether plugin out of BepInEx\plugins."
}

# Back up existing OmniBonk and install new files
$targetPluginDir = Join-Path $GameDir "BepInEx\plugins\OmniBonk"
if (Test-Path $targetPluginDir) {
    $backupDir = Join-Path $GameDir "BepInEx\plugins-backup\OmniBonk-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
    New-Item -ItemType Directory -Force -Path (Split-Path $backupDir -Parent) | Out-Null
    Copy-Item -Path $targetPluginDir -Destination $backupDir -Recurse -Force
    Remove-Item -Recurse -Force $targetPluginDir
    Write-Log "Backed up previous OmniBonk plugin to $backupDir"
}
New-Item -ItemType Directory -Force -Path $targetPluginDir | Out-Null
Get-ChildItem $SourcePluginDir -File | Copy-Item -Destination $targetPluginDir -Force
Write-Log "Installed OmniBonk Release plugin to $targetPluginDir"

# Configure Steam P2P (or LAN) defaults without wiping user tweaks
$cfgPath = Join-Path $GameDir "BepInEx\config\OmniBonk.cfg"
Set-CfgValue $cfgPath "Network" "UseSteamTransport" $(if ($UseLan) { "false" } else { "true" })
Set-CfgValue $cfgPath "Network" "ServerUrl" $LanServerUrl
Set-CfgValue $cfgPath "Gameplay" "EnabledSharedExperience" "false"
Set-CfgValue $cfgPath "Gameplay" "AllowSavesDuringNetplay" "false"
Set-CfgValue $cfgPath "Updates" "ShowChangelog" "false"
Write-Log "Configured $cfgPath (UseSteamTransport=$(if ($UseLan) { 'false' } else { 'true' }), EnabledSharedExperience=false)"

$logFile = Join-Path $GameDir "megabonk-coop-install.log"
[System.IO.File]::WriteAllLines($logFile, $LogLines.ToArray(), $Utf8NoBom)

Write-Host ""
Write-Host "=== Installation Complete! ===" -ForegroundColor Green
Write-Host "How to HOST: Launch Megabonk via Steam -> click TOGETHER! -> Invite / Copy Code."
Write-Host "How to JOIN: Launch Megabonk via Steam -> click Join Game in Steam friends/overlay or TOGETHER! -> Join Code."
Write-Host "Install log: $logFile"
