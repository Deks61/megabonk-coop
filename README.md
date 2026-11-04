# OmniBonk

<p align="center">
  <img src="images/omnibonk.png" alt="OmniBonk" />
</p>

<!-- Shield -->

[![Download][download-shield]][download-url]
[![Forks][forks-shield]][forks-url]
[![Stargazers][stars-shield]][stars-url]
[![Issues][issues-shield]][issues-url]
[![GPL-2.0 License][license-shield]][license-url]

# About The Mod

An fully synced (i think) online shared experience co-op mod up to 6 players for Megabonk based on [Megabonk Together](https://github.com/Fcornaire/megabonk-together) by Fcornaire, running on BepInEX. Built with Claude.

Features:
- P2P via Steamworks, LAN networking
- Up to 6 players
  - Can't fit teammate cards on the HUD beyond 6 players
- All in-game mechanics are synchronised (Haven't noticed any issues)
  - XP (Tome works perfectly)
  - Difficulty (I forgot the calculation for this)
  - Weapons
  - Projectiles/Sizes
  - Monsters
  - Chest/Shrines/Challenges
  - Mini-bosses/Portal and Final Boss
  - Stat counters
  - VFX
  - Skip chest animation
- Duo-charging Shrine
  - Increase speed of Charging Shrine up to 2 players. Item still stack.
- Revives
  - Revive via interacting with player's coffin which will spawn a Ghost you'll have to kill
- Shared experience mode
  - Game pauses for everyone when opening chest or leveling up, and etc
  - Fail-safe that triggers after 20s if users are stuck "Waiting for other players" or no players are choosing items after time is up
- Controller input grace period
  - 0.35s by default to prevent accidentally choosing incorrect items while bunny hopping with controller
- Endless run
  - Any tier opens up Portals
  - Boss room every 3 stages
  - After every boss room, enemies get ×1.5 HP and deal ×1.25 damage, on top of the game's own difficulty that rises with time
  - End-game summary shows how much round you've survived
- More (Enable via lobby settings - Host)
  - No projectile cap
    - Go beyond 80
  - No enemy cap
    - Base game has a hard cap of 550
  - Skip Chest Animation
- More explanatory settings in `BepInEx/config/OmniBonk.cfg`
- Leaderboard scores are disabled, but you can still get achievements
  - Might consider doing a Endless run leaderboard

> [!IMPORTANT]
> **Everyone in a session must run the same version.** In the lobby, a player on a different
> version shows **WRONG VERSION**, and the host cannot start until they update. On the Steam transport, a lobby from a different version cannot be joined at all.

## Changelog

<details>
<summary>📋 Click to view full changelog</summary>

### OmniBonk v1.0.0

- A lot of things are sync now, including game mechanics and vfx
- Skip chest animation won't cause any issue on Shared Experience
- Endless run, No Projectile and Enemies cap. Go Bonkers with it!

</details>

# Install

OmniBonk is developed and tested on Windows. It was never tested on Linux or Steam Deck.
> [!NOTE]
> Back up your save before installing. It is in `{user}/AppData/LocalLow/Ved/Megabonk`; copying
> that whole folder is the simplest way.

OmniBonk runs on the [BepInEx 6 Bleeding Edge build](https://builds.bepinex.dev/projects/bepinex_be).
1. Download the latest BepInEx IL2CPP build
2. Extract to your root folder of Megabonk (i.e `{your own path}/steamapps/common/Megabonk`)
3. Launch the game once with BepInEX, so that it will generates the files it needs
4. Close the game, then download the [latest release](https://github.com/CEOYap/OmniBonk/releases/latest).
5. Extract the zip and copy the `OmniBonk` folder into `BepInEx/plugins` (i.e `../steamapps/common/Megabonk/BepInEx/plugins`)
6. Launch the game

There should be an `OmniBonk` button with the version release on the bottom right.

> [!NOTE]
> The button cannot be selected with a controller yet. Click it with the mouse; you can switch back
> to the controller afterwards.

# Updating
- **Manually** - Download the latest release and replace the `BepInEx/plugins/OmniBonk` folder with the one in the zip. Your settings in
  `BepInEx/config/OmniBonk.cfg` are kept.
- **Thunderstore or r2modman or similar** - Update through the mod manager

Everyone in a session needs the same OmniBonk version; the lobby shows **WRONG VERSION** otherwise.

# Self-Hosting a Server

If you want to run your own matchmaking/relay server, check the [Self-Hosting Guide](docs/Setup-Own-Server.md).

# Building (Developer)

You need [.NET SDK](https://dotnet.microsoft.com/download) (6.0 or later) and Git.

1. Clone the repository
2. Point the build at your game install, so it compiles against your game's own files and copies
   the result into its `BepInEx/plugins/OmniBonk` folder. Run the game once with BepInEx first,
   so `BepInEx/interop` exists:

   ```powershell
   $env:MegabonkPath = "C:\Program Files (x86)\Steam\steamapps\common\Megabonk"
   ```

3. Build the solution:

   ```powershell
   dotnet build OmniBonk.sln
   ```

   This builds the mod (`src/plugin/bin/Debug/net6.0/OmniBonk.dll`, with `OmniBonk.Common.dll`)
   and the matchmaking server (`src/server/bin/Debug/net6.0/OmniBonk.Server.dll`). Add
   `-c Release` for a release build; only Debug builds are copied into the game.

> [!IMPORTANT]
> A Debug build with `MegabonkPath` set overwrites `BepInEx/plugins/OmniBonk` in your game folder
> each time. Close the game before building, or the copy fails because the DLL is in use.

`[Network] ServerUrl` in `{your game path}/BepInEx/config/OmniBonk.cfg` defaults to `ws://127.0.0.1:5000`. It is only used when `[Network] UseSteamTransport` is `false`.

## Developer testing tools

Debug builds include tools for testing multiplayer alone on one PC, using extra copies of the game.
Full setup: [`docs/netplay/05-local-testing.md`](docs/netplay/05-local-testing.md).

| Tool | Setting | What it does |
|---|---|---|
| Test bot | `[Bot] BotMode = true` | That copy joins your lobby by itself, follows you, can't take damage, picks rewards, opens nearby chests and shrines, and revives you |
| Test loadout | `[Testing] TestItems = IceCube, CursedDoll*2, Cactus` | That copy is given these items when a multiplayer run starts, so a test covers the items you choose instead of whatever the chests roll |
| End-screen report | always on | Each copy writes its end-screen damage rows and kill count to `BepInEx/LogOutput.log` as `[report]` lines, so a run can be checked from the logs |

> [!NOTE]
> The test bot and the test loadout exist only in **Debug** builds. Releases are built in
> Release mode and leave them out entirely, so players can't turn them on by editing their
> config, and the settings don't appear in their config file. The end-screen report is in
> every build.


# License

OmniBonk is distributed under the GPL-2.0 (see [LICENSE](LICENSE)). It is based on
[Megabonk Together](https://github.com/Fcornaire/megabonk-together) by Fcornaire.

<!-- MARKDOWN LINKS & IMAGES -->
<!-- https://www.markdownguide.org/basic-syntax/#reference-style-links -->

[contributors-shield]: https://img.shields.io/github/contributors/CEOYap/OmniBonk.svg?style=for-the-badge
[contributors-url]: https://github.com/CEOYap/OmniBonk/graphs/contributors
[forks-shield]: https://img.shields.io/github/forks/CEOYap/OmniBonk.svg?style=for-the-badge
[forks-url]: https://github.com/CEOYap/OmniBonk/network/members
[stars-shield]: https://img.shields.io/github/stars/CEOYap/OmniBonk.svg?style=for-the-badge
[stars-url]: https://github.com/CEOYap/OmniBonk/stargazers
[issues-shield]: https://img.shields.io/github/issues/CEOYap/OmniBonk.svg?style=for-the-badge
[issues-url]: https://github.com/CEOYap/OmniBonk/issues
[license-shield]: https://img.shields.io/github/license/CEOYap/OmniBonk.svg?style=for-the-badge
[download-shield]: https://img.shields.io/github/downloads/CEOYap/OmniBonk/total?style=for-the-badge
[download-url]: https://github.com/CEOYap/OmniBonk/releases
[license-url]: https://github.com/CEOYap/OmniBonk/blob/main/LICENSE
