<div align="center">
  <img src="images/omnibonk.png" alt="Megabonk Co-op (OmniBonk)" width="520" />

  # Megabonk Co-op (OmniBonk Fork)

  **Кооперативный мультиплеер (до 6 игроков) + режим игры одному с ботом для Megabonk `1.0.69`**

  [![Latest Release][release-shield]][release-url]
  [![License: GPL-2.0][license-shield]][license-url]
  [![Platform: Windows IL2CPP][platform-shield]][release-url]
  [![Forks][forks-shield]][forks-url]
  [![Stars][stars-shield]][stars-url]

</div>

---

Форк [**CEOYap/OmniBonk**](https://github.com/CEOYap/omnibonk) (на базе [Megabonk Together](https://github.com/Fcornaire/megabonk-together)) под **BepInEx 6 (IL2CPP)** с поддержкой **Steamworks P2P**, локальной сети (**LAN**) и доработанным режимом **игры одному с напарником-ботом**.

> [!IMPORTANT]
> У всех игроков в сессии должна стоять **одинаковая версия** мода — иначе в лобби появится **WRONG VERSION**, а подключение через Steam не пропустит.

---

## Что нового в этом форке (What's New)

Проверено в живых 2-клиентских сессиях на Megabonk `1.0.69` (`Unity 2023.2.22f1`, `BepInEx 6.0.0-be.785`):

| Область | Улучшение |
|---|---|
| **Воскрешение ботом** | Бот корректно находит гроб погибшего игрока (`InteractableReviver`), не телепортируется обратно в мёртвого владельца, взаимодействует напрямую при смещении гроба к поверхности, побеждает духа и очищает гроб на клиенте после возрождения без зацикливания (`BotController`, `BotTargets`, `InteractableReviver`, `SynchronizationService`). |
| **Камера после возрождения** | Исправлен баг отвязанной/летающей по всей карте камеры: `CameraSwitcher` теперь сохраняет и восстанавливает `localPosition`/`localRotation` дочерней камеры (`CameraShake`), сбрасывает `DeathCamera` / `ECameraState` в `Player3rd`/`Player1st` и переносит риг к возрождённому игроку (`MovePositionOnly()`). |
| **Невидимость и защита в меню наград** | При открытии экрана прокачки (`LevelupScreen`), сундука (`ChestWindowUi`) или святилища (`EncounterUi`) персонаж становится визуально невидимым, полностью неуязвимым на всё время выбора (+ 1 с после закрытия) и теряет агро врагов (`RewardStealthHelper`, `PlayerHealthPatches`, `TargetSwitcher`). Одиночная игра не затрагивается. |
| **Соло с ботом в 1 клик** | Портативный лаунчер [`scripts/release/play-with-bot.bat`](scripts/release/play-with-bot.bat) поднимает локальный сервер, запускает окно бота и ваше основное окно, а после выхода возвращает обычные настройки Steam P2P. |
| **Автоустановщик и фиксы сборки** | [`scripts/release/install-megabonk-coop.bat`](scripts/release/install-megabonk-coop.bat) с проверкой SHA-256 `Megabonk.exe` (`1.0.69`), бэкапом сохранений и автоустановкой BepInEx `be.785`; исправлены конфликты `stripped-libs` при сборке в MSBuild и обход прокси на loopback WebSocket (`127.0.0.1`). |

---

## Возможности (Features)

- **Steamworks P2P и LAN**: игра через оверлей/код Steam без проброса портов или через свой/локальный сервер (`OmniBonk.Server`)
- **До 6 игроков**: карточки союзников, синхронизация врагов, снарядов, боссов, сундуков, святилищ, испытаний, предметов и VFX
- **Механика воскрешения**: после смерти появляется гроб павшего игрока — союзник (или бот) активирует его и побеждает духа для возрождения
- **Duo-святилища**: Charge Shrine заряжаются в 1.5x быстрее при 2 игроках внутри
- **Shared Experience (опционально)**: общий опыт и синхронизированная пауза на выборе улучшений (с fail-safe таймером 20 с) и защитой от случайного выбора кнопкой прыжка (`EncounterInputGraceSeconds = 0.35`)
- **Endless Run и настройки хоста в лобби**: бесконечные этапы с боссом каждые 3 комнаты, снятие лимитов на снаряды (`NoProjectileCap`) и врагов (`NoEnemyCap`), пропуск анимации сундуков (`SkipChestAnimation`)
- **Безопасность сохранений**: сохранения в коопе по умолчанию отключены (`AllowSavesDuringNetplay = false`), отправка в таблицу лидеров отключена, ачивки работают

---

## Быстрая установка (Quick Install)

> [!NOTE]
> Обязательно сделайте резервную копию сохранений перед первым запуском: скопируйте папку `%USERPROFILE%\AppData\LocalLow\Ved\Megabonk`. (Автоустановщик дополнительно делает бэкап `Saves` сам.)

### Вариант 1 — Автоустановщик (рекомендуется)
1. Скачайте **`Megabonk-Coop-vX.Y.Z-win-x64.zip`** со страницы [**Releases**](../../releases).
2. Распакуйте архив в любую папку и запустите **`install-megabonk-coop.bat`**.
3. Выберите `[1] Install / Update Co-op (Steam P2P)` — скрипт найдёт игру в Steam, проверит версию `1.0.69`, установит **BepInEx `6.0.0-be.785`** и скопирует плагин `OmniBonk`.
4. Отправьте этот же архив друзьям.

### Вариант 2 — Вручную
1. Скачайте [BepInEx 6 Bleeding Edge (Unity.IL2CPP win-x64, build 785+)](https://builds.bepinex.dev/projects/bepinex_be) и распакуйте в папку с `Megabonk.exe`.
2. Запустите игру один раз, чтобы BepInEx сгенерировал `BepInEx\interop`, затем закройте игру.
3. Скопируйте папку `OmniBonk` из архива в `Megabonk\BepInEx\plugins\OmniBonk`.
4. Запустите игру — в правом нижнем углу меню появится кнопка **`TOGETHER!`** (нажимается мышью).

---

## Как играть по сети

- **Хост (Steam P2P)**: запустите Megabonk в Steam → `TOGETHER!` → выберите режим → `Invite` (оверлей Steam) или `Copy Code` → `Ready` → `Start`.
- **Клиент (Steam P2P)**: примите приглашение друга в Steam или нажмите `TOGETHER!` → `Join Code`.
- **LAN / выделенный сервер**: в `BepInEx\config\OmniBonk.cfg` у всех игроков выставьте `UseSteamTransport = false` и `ServerUrl = ws://<IP-хоста>:5000`, а на хосте запустите `OmniBonk-Server\start-lan-server.bat` (подробнее в [`docs/Setup-Own-Server.md`](docs/Setup-Own-Server.md)).

---

## Игра одному с ботом (Solo with Bot)

Для локальной игры с напарником-ботом используется пара `Debug`-сборка (`BotMode`) + локальный сервер `OmniBonk.Server` + вторая копия папки с игрой (например, `Megabonk-CoopTest-Client`):

1. Скопируйте папку игры (где уже установлен BepInEx `be.785+`) в соседнюю директорию, например `Megabonk-CoopTest-Client`.
2. Скачайте **`Megabonk-Coop-BotMode-vX.Y.Z-win-x64.zip`** из [**Releases**](../../releases) (или соберите `Debug`-конфигурацию из исходников) и запустите [`play-with-bot.bat`](scripts/release/play-with-bot.bat).
3. В консоли выберите режим бота (уязвимый / бессмертный), режим `Shared Experience` и при желании имя персонажа бота.
4. В открывшемся основном окне нажмите `TOGETHER!` — бот за 3–10 секунд сам найдёт код комнаты, зайдёт и нажмёт `Ready`.
5. Закрывайте игру через внутриигровое меню выхода, чтобы скрипт корректно остановил бота/сервер и вернул настройки Steam P2P.

> [!NOTE]
> Код бота и тестовые настройки (`BotMode`, `BotInvincible`, `TestKillHostAtSeconds` и др.) компилируются **только в `Debug`**-сборке и полностью исключены из `Release`.

---

## Сборка из исходников (Building from Source)

Требуется [.NET SDK](https://dotnet.microsoft.com/download) (8.0+ с поддержкой сборки проектов `net6.0`) и игра с уже сгенерированной папкой `BepInEx\interop`.

```powershell
$env:MegabonkPath = "C:\Program Files (x86)\Steam\steamapps\common\Megabonk"
dotnet build OmniBonk.sln -c Release
```

- Сборка плагина (Release): `src\plugin\bin\Release\net6.0\OmniBonk.dll` (+ `OmniBonk.Common.dll`)
- Сборка сервера матчмейкинга: `src\server\bin\Release\net6.0\OmniBonk.Server.dll`
- Сборка с `BotMode`: замените `-c Release` на `-c Debug` (плагин также скопируется в `$env:MegabonkPath\BepInEx\plugins\OmniBonk`)
- Автотест двух копий на Windows PowerShell 5.1: [`scripts/test/run-local-session-ps51.ps1`](scripts/test/run-local-session-ps51.ps1) (подробности в [`docs/netplay/05-local-testing.md`](docs/netplay/05-local-testing.md))

---

## Благодарности и лицензия (Credits & License)

- Распространяется по лицензии **GPL-2.0** (см. [`LICENSE`](LICENSE)).
- Основано на [**CEOYap/omnibonk**](https://github.com/CEOYap/omnibonk) и [**Fcornaire/megabonk-together**](https://github.com/Fcornaire/megabonk-together).

<!-- MARKDOWN LINKS & IMAGES -->
[release-shield]: https://img.shields.io/github/v/release/Deks61/megabonk-coop?style=for-the-badge
[release-url]: https://github.com/Deks61/megabonk-coop/releases/latest
[license-shield]: https://img.shields.io/github/license/Deks61/megabonk-coop?style=for-the-badge
[license-url]: https://github.com/Deks61/megabonk-coop/blob/main/LICENSE
[platform-shield]: https://img.shields.io/badge/BepInEx_6_IL2CPP-Megabonk_1.0.69-blue?style=for-the-badge
[forks-shield]: https://img.shields.io/github/forks/Deks61/megabonk-coop?style=for-the-badge
[forks-url]: https://github.com/Deks61/megabonk-coop/network/members
[stars-shield]: https://img.shields.io/github/stars/Deks61/megabonk-coop?style=for-the-badge
[stars-url]: https://github.com/Deks61/megabonk-coop/stargazers
