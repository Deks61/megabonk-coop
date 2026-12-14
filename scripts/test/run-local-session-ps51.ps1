<#
.SYNOPSIS
    PowerShell 5.1 compatible runner for a hands-off OmniBonk session (auto-host + BotMode copies).
#>
[CmdletBinding()]
param(
    [string] $HostPath = "",
    [string] $ClientPath = "",
    [double] $Minutes = 3.5,
    [double] $StageMinutes = 1.5,
    [string] $Map = "Desert",
    [string] $HostItems = "",
    [string] $ClientItems = "EnergyCore, SoulHarvester, Ghost",
    [string] $HostWeapons = "",
    [string] $ClientWeapons = "",
    [string] $HostCharacter = "",
    [string] $ClientCharacter = "",
    [string] $ThirdPath = "",
    [string] $ThirdItems = "",
    [string] $ThirdWeapons = "",
    [string] $ThirdCharacter = "",
    [string] $OutDir = "",
    [switch] $ClientVulnerable,
    [switch] $SeekBurgers,
    [switch] $NoEnemyCap,
    [switch] $SharedXp,
    [switch] $SkipChestAnimation,
    [switch] $DuoShrines,
    [switch] $ShareShrines,
    [switch] $ShowLobbyOptions,
    [switch] $OpenPauseMenu,
    [switch] $SeekShadyGuy,
    [int] $TestSpawnEnemies = 0,
    [double] $TestKillHostAtSeconds = 0,
    [switch] $HostVulnerable,
    [switch] $NoBuild,
    [switch] $KeepConfigs
)

$ErrorActionPreference = "Stop"
if (-not $HostPath) { $HostPath = $env:MegabonkPath }
if (-not $HostPath -or -not (Test-Path (Join-Path $HostPath "Megabonk.exe"))) {
    throw "Pass -HostPath '<path to test Megabonk copy>' or set MegabonkPath before running."
}
if (-not $ClientPath) { $ClientPath = "$HostPath-Client" }
if (-not (Test-Path (Join-Path $ClientPath "Megabonk.exe"))) {
    throw "Client copy not found at '$ClientPath'. Pass -ClientPath '<path to second test Megabonk copy>'."
}
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
if (-not $OutDir) { $OutDir = Join-Path $repo "artifacts\local-session\$(Get-Date -Format 'yyyyMMdd-HHmmss')" }
New-Item -ItemType Directory -Force $OutDir | Out-Null

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Write-LinesUtf8NoBom([string] $path, [string[]] $lines) {
    $parent = Split-Path $path -Parent
    if ($parent -and -not (Test-Path $parent)) {
        New-Item -ItemType Directory -Force $parent | Out-Null
    }
    [System.IO.File]::WriteAllLines($path, $lines, $utf8NoBom)
}

function Set-CfgValue([string] $path, [string] $section, [string] $key, [string] $value) {
    $lines = New-Object 'System.Collections.Generic.List[string]'
    if (Test-Path $path) {
        $existing = [System.IO.File]::ReadAllLines($path)
        foreach ($l in $existing) { $lines.Add($l) }
    }
    $inSection = $false; $sectionEnd = -1; $sectionFound = $false
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i].Trim()
        if ($line -match '^\[(.+)\]$') {
            if ($inSection) { $sectionEnd = $i; break }
            $inSection = ($Matches[1] -eq $section)
            if ($inSection) { $sectionFound = $true }
            continue
        }
        if ($inSection -and $line -match "^$([regex]::Escape($key))\s*=") {
            $lines[$i] = "$key = $value"
            Write-LinesUtf8NoBom $path $lines.ToArray()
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
    Write-LinesUtf8NoBom $path $lines.ToArray()
}

function Get-Copies {
    $list = @(
        @{ Name = "host";   Path = $HostPath;   Player = "AutoHost"; Items = $HostItems;   Weapons = $HostWeapons;   Character = $HostCharacter;   AutoHost = "true" },
        @{ Name = "client"; Path = $ClientPath; Player = "Bot";      Items = $ClientItems; Weapons = $ClientWeapons; Character = $ClientCharacter; AutoHost = "false" }
    )
    if ($ThirdPath) {
        $list += @{ Name = "client2"; Path = $ThirdPath; Player = "Bot2"; Items = $ThirdItems; Weapons = $ThirdWeapons; Character = $ThirdCharacter; AutoHost = "false" }
    }
    return $list
}

# Restore any leftover session-backup configs first
foreach ($copy in Get-Copies) {
    Get-ChildItem (Join-Path $copy.Path "BepInEx\config") -Filter "*.session-backup" -ErrorAction SilentlyContinue | ForEach-Object {
        Move-Item $_.FullName ($_.FullName -replace '\.session-backup$', '') -Force
        Write-Warning "Restored $($_.Name) left by an interrupted run."
    }
}

# 1. Build and deploy.
if (-not $NoBuild) {
    Write-Host "Building Debug..."
    $env:MegabonkPath = $HostPath
    dotnet build (Join-Path $repo "src\plugin\OmniBonk.Plugin.csproj") -c Debug --no-restore -nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Plugin build failed." }
    dotnet build (Join-Path $repo "src\server\OmniBonk.Server.csproj") -c Debug --no-restore -nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Server build failed." }
}
$buildOut = Join-Path $repo "src\plugin\bin\Debug\net6.0"
$builtDll = Join-Path $buildOut "OmniBonk.dll"
if (-not (Test-Path $builtDll)) { throw "No Debug build at $buildOut." }
$builtHash = (Get-FileHash $builtDll -Algorithm SHA256).Hash

foreach ($copy in Get-Copies) {
    if (Get-Process Megabonk -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$($copy.Path)*" }) {
        throw "Megabonk is already running from $($copy.Path). Close it first."
    }
    $old = Get-ChildItem (Join-Path $copy.Path "BepInEx\plugins") -Recurse -Filter "MegabonkTogether.dll" -ErrorAction SilentlyContinue
    if ($old) { throw "Old MegabonkTogether plugin at $($old[0].DirectoryName): OmniBonk will not load beside it. Move it out of plugins." }
    $plugins = Join-Path $copy.Path "BepInEx\plugins\OmniBonk"
    New-Item -ItemType Directory -Force $plugins | Out-Null
    Get-ChildItem $buildOut -File | Copy-Item -Destination $plugins -Force
    if ((Get-FileHash (Join-Path $plugins "OmniBonk.dll") -Algorithm SHA256).Hash -ne $builtHash) { throw "Copy to $plugins did not take." }
}
Write-Host "Deployed build $($builtHash.Substring(0, 12)) to $(@(Get-Copies).Count) copies."

# 2. Back up and write the test settings.
$backups = @()
foreach ($copy in Get-Copies) {
    foreach ($file in "OmniBonk.cfg", "BepInEx.cfg") {
        $path = Join-Path $copy.Path "BepInEx\config\$file"
        if (Test-Path $path) {
            $backup = "$path.session-backup"
            Copy-Item $path $backup -Force
            $backups += @{ Path = $path; Backup = $backup; Existed = $true }
        } else {
            $backups += @{ Path = $path; Backup = "$path.session-backup"; Existed = $false }
        }
    }
    $cfg = Join-Path $copy.Path "BepInEx\config\OmniBonk.cfg"
    Set-CfgValue $cfg "Bot" "BotMode" "true"
    $isInvincible = "true"
    if ($ClientVulnerable -and $copy.Name -like "client*") { $isInvincible = "false" }
    if ($HostVulnerable -and $copy.AutoHost -eq "true") { $isInvincible = "false" }
    Set-CfgValue $cfg "Bot" "BotInvincible" $isInvincible
    Set-CfgValue $cfg "Bot" "AutoHost" $copy.AutoHost
    Set-CfgValue $cfg "Bot" "AutoHostPlayers" ([string]@(Get-Copies).Count)
    Set-CfgValue $cfg "Testing" "TestSeekBurgers" $(if ($SeekBurgers) { "true" } else { "false" })
    Set-CfgValue $cfg "Testing" "TestSpawnEnemies" $(if ($copy.AutoHost -eq "true") { [string]$TestSpawnEnemies } else { "0" })
    Set-CfgValue $cfg "Testing" "TestKillHostAtSeconds" $(if ($copy.AutoHost -eq "true") { [string]$TestKillHostAtSeconds } else { "0" })
    Set-CfgValue $cfg "Lobby" "NoEnemyCap" $(if ($NoEnemyCap) { "true" } else { "false" })
    Set-CfgValue $cfg "Lobby" "SkipChestAnimation" $(if ($SkipChestAnimation) { "true" } else { "false" })
    Set-CfgValue $cfg "Lobby" "ShrineDuoBoost" $(if ($DuoShrines) { "true" } else { "false" })
    Set-CfgValue $cfg "Testing" "TestShareShrines" $(if ($ShareShrines) { "true" } else { "false" })
    Set-CfgValue $cfg "Testing" "TestShowLobbyOptions" $(if ($ShowLobbyOptions -and $copy.AutoHost -eq "true") { "true" } else { "false" })
    Set-CfgValue $cfg "Gameplay" "EnabledSharedExperience" $(if ($SharedXp) { "true" } else { "false" })
    Set-CfgValue $cfg "Testing" "TestSeekShadyGuy" $(if ($SeekShadyGuy) { "true" } else { "false" })
    Set-CfgValue $cfg "Testing" "TestOpenPauseMenu" $(if ($OpenPauseMenu -and $copy.AutoHost -ne "true") { "true" } else { "false" })
    Set-CfgValue $cfg "Bot" "AutoHostStageMinutes" ([string]$StageMinutes)
    Set-CfgValue $cfg "Bot" "AutoHostMap" $Map
    Set-CfgValue $cfg "Testing" "TestItems" $copy.Items
    Set-CfgValue $cfg "Testing" "TestWeapons" $copy.Weapons
    Set-CfgValue $cfg "Testing" "TestCharacter" $copy.Character
    Set-CfgValue $cfg "Player" "PlayerName" $copy.Player
    Set-CfgValue $cfg "Network" "ServerUrl" "ws://127.0.0.1:5000"
    Set-CfgValue $cfg "Network" "UseSteamTransport" "false"
    Set-CfgValue $cfg "Updates" "ShowChangelog" "false"
    Set-CfgValue $cfg "Lobby" "EndlessRun" "false"
    Set-CfgValue $cfg "Gameplay" "AllowSavesDuringNetplay" "false"
    Set-CfgValue $cfg "Diagnostics" "LogDesync" "true"
    Set-CfgValue (Join-Path $copy.Path "BepInEx\config\BepInEx.cfg") "Logging.Disk" "WriteUnityLog" "true"
}

$server = $null
$processes = @()
try {
    # 3. Matchmaking server.
    $listening = Get-NetTCPConnection -LocalPort 5000 -State Listen -ErrorAction SilentlyContinue
    if (-not $listening) {
        Write-Host "Starting the matchmaking server..."
        $srvDir = Join-Path $repo "src\server\bin\Debug\net6.0"
        $srvDll = Join-Path $srvDir "OmniBonk.Server.dll"
        if (-not (Test-Path $srvDll)) { throw "Server DLL not built at $srvDll" }
        $env:DOTNET_ROLL_FORWARD = "Major"
        $server = Start-Process "dotnet" -ArgumentList "exec", "--roll-forward", "Major", ('"' + $srvDll + '"') `
            -WorkingDirectory $srvDir -PassThru -WindowStyle Minimized `
            -RedirectStandardOutput (Join-Path $OutDir "server.log") `
            -RedirectStandardError (Join-Path $OutDir "server.err.log")
        $deadline = (Get-Date).AddSeconds(30)
        while (-not (Get-NetTCPConnection -LocalPort 5000 -State Listen -ErrorAction SilentlyContinue)) {
            if ($server.HasExited) { throw "Matchmaking server exited prematurely with code $($server.ExitCode)." }
            if ((Get-Date) -gt $deadline) { throw "The matchmaking server did not start listening on 5000." }
            Start-Sleep 1
        }
        Write-Host "Matchmaking server is listening on port 5000."
    }

    # 4. Launch, host first so its room code is written before the bot looks for it.
    $windowArgs = "-screen-fullscreen 0 -screen-width 960 -screen-height 540"
    foreach ($copy in Get-Copies) {
        $exe = Join-Path $copy.Path "Megabonk.exe"
        Write-Host "Launching the $($copy.Name) copy: $exe"
        $processes += Start-Process $exe -ArgumentList $windowArgs -WorkingDirectory $copy.Path -PassThru
        Start-Sleep 20
    }

    # 5. Let it play.
    $end = (Get-Date).AddMinutes($Minutes)
    Write-Host "Session running until $($end.ToString('HH:mm:ss'))."
    while ((Get-Date) -lt $end) {
        if ($processes | Where-Object { $_.HasExited }) { Write-Warning "A copy exited early."; break }
        Start-Sleep 10
    }
}
finally {
    foreach ($p in $processes) {
        if ($p -and -not $p.HasExited) { $null = $p.CloseMainWindow() }
    }
    Start-Sleep 10
    foreach ($p in $processes) {
        if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    }
    if ($server -and -not $server.HasExited) { Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue }

    if (-not $KeepConfigs) {
        foreach ($b in $backups) {
            if ($b.Existed -and (Test-Path $b.Backup)) {
                Move-Item $b.Backup $b.Path -Force
            } elseif (-not $b.Existed -and (Test-Path $b.Path)) {
                Remove-Item $b.Path -Force -ErrorAction SilentlyContinue
            }
        }
        Write-Host "Restored the copies' configs."
    }

    foreach ($copy in Get-Copies) {
        $log = Join-Path $copy.Path "BepInEx\LogOutput.log"
        if (Test-Path $log) { Copy-Item $log (Join-Path $OutDir "$($copy.Name).LogOutput.log") -Force }
        $err = Join-Path $copy.Path "BepInEx\ErrorLog.log"
        if (Test-Path $err) { Copy-Item $err (Join-Path $OutDir "$($copy.Name).ErrorLog.log") -Force }
    }

    $pattern = '\[bot\]|\[revive|\[stealth\]|\[item-fx\]|\[rocket\]|\[report\]|\[endless\]|\[desync\]|\[log-capture\]|\[readiness\]|\[barrier\]|\[timer-sync\]|\[pause\]|protocol|Lobby is ready|Exception|\[Error|\[Fatal'
    $summary = New-Object 'System.Collections.Generic.List[string]'
    foreach ($copy in Get-Copies) {
        $summary.Add("=== $($copy.Name)")
        $log = Join-Path $OutDir "$($copy.Name).LogOutput.log"
        if (Test-Path $log) {
            $matches = Select-String -Path $log -Pattern $pattern
            foreach ($m in $matches) { $summary.Add($m.Line) }
        }
    }
    Write-LinesUtf8NoBom (Join-Path $OutDir "summary.txt") $summary.ToArray()
    Write-Host "Logs and summary in $OutDir"
}
