Megabonk Co-op (OmniBonk fork for Megabonk 1.0.69)
===================================================

[RU] Как установить и играть по сети (Steam P2P, без проброса портов)
--------------------------------------------------------------------
1. Запустите `install-megabonk-coop.bat` (или передайте путь флагом `-GameDir "..."`).
   - Если Windows SmartScreen покажет предупреждение: нажмите "Подробнее" -> "Выполнить в любом случае".
   - Скрипт автоматически найдёт Megabonk в Steam, проверит версию игры (1.0.69), сделает бэкап сохранений, установит/обновит BepInEx 6 (be.785) и мод OmniBonk.
   - У всех участников сессии должна быть установлена одинаковая версия мода.
2. Как создать игру (Хост):
   - Запустите Megabonk через Steam.
   - В главном меню нажмите `TOGETHER!` (внизу справа).
   - Нажмите `Invite` (через оверлей Steam) или `Copy Code` и отправьте код другу.
   - Выберите персонажей/карту и нажмите `Ready` -> `Start`.
3. Как присоединиться (Клиент):
   - Запустите Megabonk через Steam.
   - Примите приглашение друга в Steam или нажмите `TOGETHER!` -> `Join Code`.
4. Локальная сеть (LAN) без Steam:
   - В `BepInEx\config\OmniBonk.cfg` поставьте `UseSteamTransport = false` и `ServerUrl = ws://<IP-хоста>:5000`.
   - На ПК хоста запустите `OmniBonk-Server\start-lan-server.bat`.
5. Удаление:
   - Запустите `install-megabonk-coop.bat` и выберите `[2] Uninstall`.

[EN] Install & Play (Steam P2P, no port forwarding)
---------------------------------------------------
1. Run `install-megabonk-coop.bat` (select `[1] Install / Update`). Share the same archive with your friends.
2. Host: Launch Megabonk through Steam -> `TOGETHER!` -> `Invite` via Steam or `Copy Code` -> `Ready` -> `Start`.
3. Join: Launch Megabonk through Steam -> accept Steam invite or click `Join Code`.
4. Credits: Fork of CEOYap/omnibonk (GPL-2.0), based on Fcornaire/megabonk-together (GPL-2.0).
