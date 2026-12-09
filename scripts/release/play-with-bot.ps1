<#
.SYNOPSIS
    Launches Megabonk Co-op in solo-with-bot mode (Debug OmniBonk + local server + Bot window).
#>
[CmdletBinding()]
param(
    [string] $HostPath = "",
    [string] $ClientPath = "",
    [string] $DebugPluginDir = "",
    [string] $ServerDir = "",
    [switch] $BotInvincible,
    [switch] $BotVulnerable,
    [switch] $SharedXp,
    [switch] $NoSharedXp,
    [string] $BotCharacter = "",
    [switch] $NoMenu,
    [int] $SmokeTestSeconds = 0
)

$ErrorActionPreference = "Stop"
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$AppId = "3405340"

function Write-LinesUtf8NoBom([string] $path, [string[]] $lines) {
    $parent = Split-Path $path -Parent
    if ($parent -and -not (Test-Path $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    [System.IO.File]::WriteAllLines($path, $lines, $Utf8NoBom)
}

function Set-CfgValue([string] $path, [string] $section, [string] $key, [string] $value) {
    $lines = New-Object 'System.Collections.Generic.List[string]'
    if (Test-Path $path) {
        foreach ($l in [System.IO.File]::ReadAllLines($path)) { $lines.Add($l) }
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

function Get-CfgValue([string] $path, [string] $section, [string] $key) {
    if (-not (Test-Path $path)) { return $null }
    $inSection = $false
    foreach ($raw in [System.IO.File]::ReadAllLines($path)) {
        $t = $raw.Trim()
        if ($t -match '^\[(.+)\]$') {
            $inSection = ($Matches[1] -eq $section)
            continue
        }
        if ($inSection -and $t -match "^$([regex]::Escape($key))\s*=\s*(.*)$") {
            return $Matches[1].Trim()
        }
    }
    return $null
}

function Find-MegabonkDirs {
    $result = New-Object 'System.Collections.Generic.List[string]'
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
            $common = Join-Path $lib "steamapps\common"
            foreach ($name in @("Megabonk-CoopTest", "Megabonk")) {
                $p = Join-Path $common $name
                if (Test-Path (Join-Path $p "Megabonk.exe")) { $result.Add($p) }
            }
            $acf = Join-Path $lib "steamapps\appmanifest_$AppId.acf"
            if (Test-Path $acf) {
                $acfRaw = Get-Content $acf -Raw
                if ($acfRaw -match '"installdir"\s+"([^"]+)"') {
                    $dir = Join-Path $common $Matches[1]
                    if (Test-Path (Join-Path $dir "Megabonk.exe")) { $result.Add($dir) }
                }
            }
        }
    }
    return ($result | Select-Object -Unique)
}

function Restore-InterruptedBackup([string] $dir) {
    $pluginsRoot = Join-Path $dir "BepInEx\plugins"
    $pluginDir = Join-Path $pluginsRoot "OmniBonk"
    $pluginBackup = Join-Path $dir "BepInEx\bot-backup-plugins\OmniBonk.release-backup"
    if (Test-Path $pluginBackup) {
        if (Test-Path $pluginDir) { Remove-Item -Recurse -Force $pluginDir }
        Move-Item $pluginBackup $pluginDir -Force
        Write-Warning "Восстановлен Release-плагин в $dir после незавершённого сеанса."
    }
    $cfgDir = Join-Path $dir "BepInEx\config"
    $cfgPath = Join-Path $cfgDir "OmniBonk.cfg"
    $cfgBackup = Join-Path $cfgDir "OmniBonk.cfg.bot-backup"
    if (Test-Path $cfgBackup) {
        Move-Item $cfgBackup $cfgPath -Force
        Write-Warning "Восстановлен конфиг в $dir после незавершённого сеанса."
    }
}

# Resolve paths portably
if (-not $HostPath) {
    if ($env:MegabonkPath -and (Test-Path (Join-Path $env:MegabonkPath "Megabonk.exe"))) {
        $HostPath = $env:MegabonkPath
    } else {
        $HostPath = (Find-MegabonkDirs | Select-Object -First 1)
    }
}
if (-not $HostPath -or -not (Test-Path (Join-Path $HostPath "Megabonk.exe"))) {
    throw "Не найдена основная папка Megabonk. Передайте путь флагом -HostPath `"<путь к Megabonk>`"."
}

if (-not $ClientPath) {
    $parent = Split-Path $HostPath -Parent
    foreach ($candidate in @("$HostPath-Client", (Join-Path $parent "Megabonk-CoopTest-Client"), (Join-Path $parent "Megabonk-Client"))) {
        if (Test-Path (Join-Path $candidate "Megabonk.exe")) {
            $ClientPath = $candidate
            break
        }
    }
}
if (-not $ClientPath -and -not $NoMenu) {
    Write-Host "Для окна бота нужна вторая копия папки Megabonk (с BepInEx be.785+)." -ForegroundColor Yellow
    $inputClient = Read-Host "Введите путь ко второй папке игры (например, рядом как Megabonk-CoopTest-Client)"
    if ($inputClient) { $ClientPath = $inputClient.Trim().Trim('"') }
}
if (-not $ClientPath -or -not (Test-Path (Join-Path $ClientPath "Megabonk.exe"))) {
    throw "Не найдена вторая папка игры для бота ('$ClientPath'). Скопируйте папку Megabonk рядом как Megabonk-CoopTest-Client или передайте -ClientPath."
}
if ($HostPath.TrimEnd('\') -eq $ClientPath.TrimEnd('\')) {
    throw "Папка хоста и папка бота не могут совпадать ($HostPath)."
}

if (-not $DebugPluginDir) {
    foreach ($cand in @((Join-Path $PSScriptRoot "OmniBonk-Bot"), (Join-Path $PSScriptRoot "..\..\src\plugin\bin\Debug\net6.0"))) {
        if (Test-Path (Join-Path $cand "OmniBonk.dll")) { $DebugPluginDir = (Resolve-Path $cand).Path; break }
    }
}
if (-not $DebugPluginDir -or -not (Test-Path (Join-Path $DebugPluginDir "OmniBonk.dll"))) {
    throw "Не найдена Debug-сборка OmniBonk.dll (проверены OmniBonk-Bot и src\plugin\bin\Debug\net6.0)."
}

if (-not $ServerDir) {
    foreach ($cand in @((Join-Path $PSScriptRoot "OmniBonk-Server"), (Join-Path $PSScriptRoot "..\..\src\server\bin\Release\net6.0"), (Join-Path $PSScriptRoot "..\..\src\server\bin\Debug\net6.0"))) {
        if (Test-Path (Join-Path $cand "OmniBonk.Server.dll")) { $ServerDir = (Resolve-Path $cand).Path; break }
    }
}
if (-not $ServerDir -or -not (Test-Path (Join-Path $ServerDir "OmniBonk.Server.dll"))) {
    throw "Не найден OmniBonk.Server.dll (проверены OmniBonk-Server и src\server\bin\Release|Debug\net6.0)."
}
$serverDll = Join-Path $ServerDir "OmniBonk.Server.dll"

foreach ($dir in @($HostPath, $ClientPath)) {
    if (Get-Process -Name "Megabonk" -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dir*" }) {
        throw "Megabonk уже запущен из $dir. Закройте игру перед запуском лаунчера."
    }
}

Restore-InterruptedBackup $HostPath
Restore-InterruptedBackup $ClientPath

# Interactive choices
$useInvincible = $true
if ($BotVulnerable) { $useInvincible = $false }
elseif ($BotInvincible) { $useInvincible = $true }
elseif (-not $NoMenu) {
    Write-Host "=== Megabonk: Игра одному с ботом ===" -ForegroundColor Cyan
    Write-Host "Режим бота:"
    Write-Host "  [1] Уязвимый бот (получает урон, можно воскрешать друг друга)"
    Write-Host "  [2] Бессмертный бот (помогает, но не умирает)"
    $ans = Read-Host "Выбор (1 или 2, Enter = 1)"
    if ($ans -eq "2") { $useInvincible = $true } else { $useInvincible = $false }
}

$useSharedXp = $true
if ($NoSharedXp) { $useSharedXp = $false }
elseif ($SharedXp) { $useSharedXp = $true }
elseif (-not $NoMenu) {
    Write-Host ""
    Write-Host "Общий опыт (Shared Experience):"
    Write-Host "  [1] Вкл (общий опыт и общая пауза при выборе улучшений)"
    Write-Host "  [2] Выкл (отдельный опыт, без общей паузы)"
    $ansXp = Read-Host "Выбор (1 или 2, Enter = 1)"
    if ($ansXp -eq "2") { $useSharedXp = $false } else { $useSharedXp = $true }
}

if (-not $NoMenu -and -not $BotCharacter) {
    Write-Host ""
    Write-Host "Персонаж бота (пример: Fox, Cl4nk, SirOofie, Calcium, Megachad, Robinette, Monke):"
    $ansChar = Read-Host "Введите имя или нажмите Enter для случайного выбора"
    if ($ansChar) { $BotCharacter = $ansChar.Trim() }
}

$invincibleStr = if ($useInvincible) { "true" } else { "false" }
$sharedXpStr = if ($useSharedXp) { "true" } else { "false" }

# Backup Host Release plugin and config (stored outside BepInEx\plugins so BepInEx never scans it)
$hostPluginDir = Join-Path $HostPath "BepInEx\plugins\OmniBonk"
$hostPluginBackupDir = Join-Path $HostPath "BepInEx\bot-backup-plugins"
$hostPluginBackup = Join-Path $hostPluginBackupDir "OmniBonk.release-backup"
$hostCfgPath = Join-Path $HostPath "BepInEx\config\OmniBonk.cfg"
$hostCfgBackup = Join-Path $HostPath "BepInEx\config\OmniBonk.cfg.bot-backup"
$hostCfgExisted = Test-Path $hostCfgPath

$clientPluginDir = Join-Path $ClientPath "BepInEx\plugins\OmniBonk"
$clientCfgPath = Join-Path $ClientPath "BepInEx\config\OmniBonk.cfg"
$clientCfgBackup = Join-Path $ClientPath "BepInEx\config\OmniBonk.cfg.bot-backup"
$clientCfgExisted = Test-Path $clientCfgPath

$serverProc = $null
$botProc = $null
$hostProc = $null

try {
    if (Test-Path $hostPluginDir) {
        New-Item -ItemType Directory -Force -Path $hostPluginBackupDir | Out-Null
        Copy-Item -Path $hostPluginDir -Destination $hostPluginBackup -Recurse -Force
    }
    if ($hostCfgExisted) { Copy-Item $hostCfgPath $hostCfgBackup -Force }
    if ($clientCfgExisted) { Copy-Item $clientCfgPath $clientCfgBackup -Force }

    # Deploy identical Debug plugin build to Host and Client
    $builtHash = (Get-FileHash (Join-Path $DebugPluginDir "OmniBonk.dll") -Algorithm SHA256).Hash
    foreach ($pDir in @($hostPluginDir, $clientPluginDir)) {
        if (Test-Path $pDir) { Remove-Item -Recurse -Force $pDir }
        New-Item -ItemType Directory -Force -Path $pDir | Out-Null
        Get-ChildItem $DebugPluginDir -File | Where-Object { $_.Extension -in @(".dll", ".pdb", ".toml") } | Copy-Item -Destination $pDir -Force
        if ((Get-FileHash (Join-Path $pDir "OmniBonk.dll") -Algorithm SHA256).Hash -ne $builtHash) {
            throw "Ошибка копирования Debug-сборки в $pDir"
        }
    }

    # Remove stale room-code file so bot only joins this run
    $roomCodeFile = Join-Path ([System.IO.Path]::GetTempPath()) "OmniBonk-bot-roomcode.txt"
    Remove-Item $roomCodeFile -ErrorAction SilentlyContinue

    # Configure Host (human)
    $existingName = Get-CfgValue $hostCfgPath "Player" "PlayerName"
    $hostName = if ($existingName -and $existingName -ne "Bot") { $existingName } else { "Host" }
    Set-CfgValue $hostCfgPath "Player" "PlayerName" $hostName
    Set-CfgValue $hostCfgPath "Network" "UseSteamTransport" "false"
    Set-CfgValue $hostCfgPath "Network" "ServerUrl" "ws://127.0.0.1:5000"
    Set-CfgValue $hostCfgPath "Gameplay" "EnabledSharedExperience" $sharedXpStr
    Set-CfgValue $hostCfgPath "Gameplay" "AllowSavesDuringNetplay" "false"
    Set-CfgValue $hostCfgPath "Updates" "ShowChangelog" "false"
    Set-CfgValue $hostCfgPath "Bot" "BotMode" "false"
    Set-CfgValue $hostCfgPath "Bot" "AutoHost" "false"

    # Configure Client (Bot)
    Set-CfgValue $clientCfgPath "Player" "PlayerName" "Bot"
    Set-CfgValue $clientCfgPath "Network" "UseSteamTransport" "false"
    Set-CfgValue $clientCfgPath "Network" "ServerUrl" "ws://127.0.0.1:5000"
    Set-CfgValue $clientCfgPath "Gameplay" "EnabledSharedExperience" $sharedXpStr
    Set-CfgValue $clientCfgPath "Gameplay" "AllowSavesDuringNetplay" "false"
    Set-CfgValue $clientCfgPath "Updates" "ShowChangelog" "false"
    Set-CfgValue $clientCfgPath "Bot" "BotMode" "true"
    Set-CfgValue $clientCfgPath "Bot" "AutoHost" "false"
    Set-CfgValue $clientCfgPath "Bot" "BotInvincible" $invincibleStr
    Set-CfgValue $clientCfgPath "Bot" "BotFollowDistance" "6"
    Set-CfgValue $clientCfgPath "Bot" "BotStuckSeconds" "6"
    Set-CfgValue $clientCfgPath "Testing" "TestCharacter" $BotCharacter

    # Start local matchmaking server if port 5000 is free
    $listening = Get-NetTCPConnection -LocalPort 5000 -State Listen -ErrorAction SilentlyContinue
    if (-not $listening) {
        Write-Host "Запуск локального сервера OmniBonk.Server (порт 5000)..." -ForegroundColor Yellow
        $env:DOTNET_ROLL_FORWARD = "Major"
        $srvLog = Join-Path $env:TEMP "omnibonk-bot-server.log"
        $srvErr = Join-Path $env:TEMP "omnibonk-bot-server.err.log"
        $serverProc = Start-Process "dotnet" -ArgumentList "exec", "--roll-forward", "Major", ('"' + $serverDll + '"') `
            -WorkingDirectory $ServerDir -PassThru -WindowStyle Minimized `
            -RedirectStandardOutput $srvLog -RedirectStandardError $srvErr
        $deadline = (Get-Date).AddSeconds(30)
        while (-not (Get-NetTCPConnection -LocalPort 5000 -State Listen -ErrorAction SilentlyContinue)) {
            if ($serverProc.HasExited) { throw "Сервер OmniBonk.Server завершился с кодом $($serverProc.ExitCode)." }
            if ((Get-Date) -gt $deadline) { throw "Таймаут ожидания локального сервера на порту 5000." }
            Start-Sleep 1
        }
    } else {
        Write-Host "Локальный сервер уже слушает порт 5000." -ForegroundColor Yellow
    }

    # Launch Bot window first (small background window), then Host window in front
    $botExe = Join-Path $ClientPath "Megabonk.exe"
    Write-Host "Запуск окна бота ($ClientPath)..." -ForegroundColor Yellow
    $botProc = Start-Process $botExe -ArgumentList "-screen-fullscreen 0 -screen-width 640 -screen-height 360" -WorkingDirectory $ClientPath -PassThru
    Start-Sleep 4

    $hostExe = Join-Path $HostPath "Megabonk.exe"
    Write-Host "Запуск вашего основного окна Megabonk ($HostPath)..." -ForegroundColor Green
    $hostProc = Start-Process $hostExe -WorkingDirectory $HostPath -PassThru

    Write-Host ""
    Write-Host "==================== КАК НАЧАТЬ ИГРУ С БОТОМ ====================" -ForegroundColor Cyan
    Write-Host "1. В вашем основном окне Megabonk нажмите кнопку TOGETHER! (справа внизу)."
    Write-Host "2. Откроется лобби — подождите 3-10 секунд: бот сам зайдёт и нажмёт Ready."
    Write-Host "3. Нажмите Ready -> Start, выберите персонажа и карту — и играйте!"
    Write-Host "4. Когда выйдете из игры, это окно автоматически закроет бота/сервер"
    Write-Host "   и вернёт ваши обычные Steam-настройки."
    Write-Host "===================================================================" -ForegroundColor Cyan

    if ($SmokeTestSeconds -gt 0) {
        $end = (Get-Date).AddSeconds($SmokeTestSeconds)
        while ((Get-Date) -lt $end) {
            if ($hostProc.HasExited -or $botProc.HasExited) { break }
            Start-Sleep 1
        }
    } else {
        while (-not $hostProc.HasExited) {
            Start-Sleep 2
        }
    }
}
finally {
    Write-Host ""
    Write-Host "Завершение сеанса и восстановление конфигурации..." -ForegroundColor Yellow
    foreach ($p in @($hostProc, $botProc)) {
        if ($p -and -not $p.HasExited) { $null = $p.CloseMainWindow() }
    }
    Start-Sleep 5
    foreach ($p in @($hostProc, $botProc)) {
        if ($p -and -not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    }
    if ($serverProc -and -not $serverProc.HasExited) {
        Stop-Process -Id $serverProc.Id -Force -ErrorAction SilentlyContinue
    }

    # Restore Release plugin and Steam configs
    if (Test-Path $hostPluginBackup) {
        if (Test-Path $hostPluginDir) { Remove-Item -Recurse -Force $hostPluginDir }
        Move-Item $hostPluginBackup $hostPluginDir -Force
    }
    if ($hostCfgExisted -and (Test-Path $hostCfgBackup)) {
        Move-Item $hostCfgBackup $hostCfgPath -Force
    } elseif (-not $hostCfgExisted -and (Test-Path $hostCfgPath)) {
        Remove-Item $hostCfgPath -Force -ErrorAction SilentlyContinue
    }

    if ($clientCfgExisted -and (Test-Path $clientCfgBackup)) {
        Move-Item $clientCfgBackup $clientCfgPath -Force
    } elseif (-not $clientCfgExisted -and (Test-Path $clientCfgPath)) {
        Remove-Item $clientCfgPath -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Готово! Обычный Steam P2P-режим восстановлен." -ForegroundColor Green
}