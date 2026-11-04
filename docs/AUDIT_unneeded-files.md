# Audit: unneeded files and shipped DLLs

**Date:** 2026-11-04 · **Branch:** `claude/omnibonk-1.0`

**Done 2026-11-04:** the four "Safe to delete" items were removed. The exception is
`docs/superpowers/specs/2026-10-19-test-bot-design.md`, which was kept because
`docs/netplay/05-local-testing.md` and `17-enemy-cap.md` link to it. The xunit notes were also removed
from `.claude/agents/devops-engineer.md` and the build-and-release skill. `dotnet build OmniBonk.sln`
passes in both Debug and Release with 0 errors. The Release plugin output dropped from 33 to 32 DLLs.
Hands-off session `artifacts/local-session/20261104-121556` (8 min, host + 1 client, 0% loss):
`ProfanityFilter.dll` was first removed from both installs' `plugins/OmniBonk` (the script copies the
build over the folder but does not delete stale files). Both copies then loaded `OmniBonk 1.0.0`,
lobbied, started on Desert and went through the portal to stage 2. No `FileNotFound`, `FileLoad` or
`TypeLoad` errors appeared. The only errors were `SteamAPI_Init() failed` and the client's UDP bind
`SocketException (10048)`, and both also appear in the 2026-10-28 run from before this change. The
matchmaker ran from source (`dotnet run`), so the server without xunit was exercised too. Not covered:
packet loss, Steam transport, Proton, Thunderstore install.

Status words follow [`docs/README.md`](README.md): nothing here has been run in-game.

**Done 2026-11-04, second pass (items 5–8):** the release went from **32 DLLs to 5** (`OmniBonk`,
`OmniBonk.Common`, `LiteNetLib`, `MemoryPack.Core`, `Tomlyn`).

- **5.** `HostBuilder` became a plain `ServiceCollection`, and `Plugin.Host` became `Plugin.Services`.
  `Microsoft.Extensions.Hosting` is gone. `Microsoft.Extensions.DependencyInjection` 6.0.0 is referenced
  with `ExcludeAssets="runtime"`, so the runtime binds to BepInEx's `dotnet/` copy.
- **6.** TextCopy was replaced with `GUIUtility.systemCopyBuffer`. That adds a reference to
  `UnityEngine.IMGUIModule` from interop, plus a new stripped lib and a `strip-dlls.bat` line. The
  getter and setter are present in `dump.cs`, so IL2CPP did not strip them. `OmniBonk.dll` now asks
  for DI.Abstractions **6.0.0.0**, the version BepInEx carries.
- **7.** Done as part of 5: no `Microsoft.Extensions.*` ships.
- **8.** `bug_report.md` was removed; the `.yml` issue form stays.
- **9. Not done:** `togetherButton.png` and `icon.png` (the Thunderstore icon is a crop of it) both
  still show the old "TOGETHER!" button. They need new art, not deletion.

Hands-off session `artifacts/local-session/20261104-123517`, host + 1 client, 8 min. The leftover
DLLs were first moved out of both installs, so each `plugins/OmniBonk` held only the 5 DLLs. Both
copies loaded `OmniBonk 1.0.0` and reached stage 2. The logs show no
`FileNotFound`/`FileLoad`/`TypeLoad`/`MissingMethod` errors. A Debug-only check on the auto-host
(`LobbyPanel.TestClipboardRoundTrip`) pressed Copy Code and read the clipboard back:
`[clipboard] round trip ok: copied and read back the lobby code GZP94Q`.

**Still UNVERIFIED:** a BepInEx pack whose `dotnet/` folder lacks
`Microsoft.Extensions.DependencyInjection` 6.0.0.0. Both local installs have it, and they run
BepInEx be.755 (host) and be.785 (client). It is assumed, not checked, for the older
`BepInExPack_IL2CPP` 6.0.738 that `build-plugin-thunderstore.yml` declares as its dependency. If that pack lacks it, the
plugin fails at load with `FileNotFoundException`. Also not verified: clipboard under Proton/Linux,
and paste from another app (only copy-then-read inside the game ran).

## What the release contains

All three plugin workflows (`build-plugin.yml`, `build-plugin-thunderstore.yml`,
`build-plugin-proton.yml`) do the same thing: build `src/plugin/OmniBonk.Plugin.csproj` in Release and
copy every top-level `*.dll`, `*.pdb` and `CHANGELOG.toml` from `bin/Release/net6.0` into an
`OmniBonk/` folder. The `runtimes/` subfolder and the `*.deps.json` files are **not** shipped (the
globs are top-level and match `.dll`/`.pdb` only).

`CopyLocalLockFileAssemblies=true` puts every NuGet runtime assembly, transitive ones included, in
that folder. All game, Unity and Steamworks references are `<Private>false</Private>`, and
`BepInEx.Unity.IL2CPP` is `IncludeAssets="compile"`, so **no interop, Il2CppInterop, Harmony,
BepInEx or UnityEngine assembly ships**. That part is already right.

A local Release build (`CI=true`, 2026-11-04) produced **33 DLLs**, the same set as the installed
copy in `Megabonk/BepInEx/plugins/OmniBonk`:

| Shipped DLL(s) | Comes from | Referenced by (assembly refs in the output) |
|---|---|---|
| `OmniBonk.dll`, `OmniBonk.Common.dll` | our projects | — |
| `LiteNetLib.dll` | `LiteNetLib` 1.3.5 | `OmniBonk` |
| `MemoryPack.Core.dll` | `MemoryPack` (via Common) | `OmniBonk`, `OmniBonk.Common` |
| `Tomlyn.dll` | `Tomlyn` | `OmniBonk` (`ChangelogService`) |
| `TextCopy.dll` | `TextCopy` | `OmniBonk` (`WindowManager.cs:306`, `LobbyPanel.cs:1089,1107`) |
| `ProfanityFilter.dll` | `Profanity.Detector` 0.1.8 | **nothing** |
| 26 × `Microsoft.Extensions.*` + `System.Diagnostics.EventLog.dll` | `Microsoft.Extensions.Hosting` 6.0.1 | see below |

Evidence: an assembly-reference scan of every DLL in the output (System.Reflection.Metadata), the
`targets` section of `src/plugin/obj/project.assets.json`, and grep of `src/`.

---

## Safe to delete

### 1. `ProfanityFilter.dll` — remove the `Profanity.Detector` PackageReference

- `src/plugin/OmniBonk.Plugin.csproj:55` still has `<PackageReference Include="Profanity.Detector" Version="0.1.8" />`.
- No `.cs` file in `src/` mentions `Profanity`/`ProfanityFilter`. The last code use left in
  `2652532 feat(ui): delete NetworkMenuTab`; the package reference stayed behind.
- No DLL in the output references the `ProfanityFilter` assembly, and the package has no dependencies.
- **So the DLL still ships in every release** (it is in the installed plugin folder too). Deleting it
  from a game install only lasts until the next update; the fix is the csproj line.
- Runtime risk: none found. Nothing references the assembly, so nothing can try to load it.
- Side note: commit `106884e` says a Steam persona "is not run through the profanity filter the typed
  name goes through". No such filter exists in the current code, so the typed name is not filtered
  either. Worth knowing if anyone expected it to be.

### 2. `xunit` PackageReference in `src/server/OmniBonk.Server.csproj:19`

- No test project, no `using Xunit`, no `[Fact]` anywhere in `src/server`.
- Already called dead weight in `.claude/skills/build-and-release/SKILL.md`.
- Removing it drops `xunit.*.dll` from the server build and its Docker image. Not part of the plugin release.

### 3. `Microsoft.Extensions.Hosting.Abstractions` PackageReference in `src/common/OmniBonk.Common.csproj`

- `src/common` has no `using Microsoft.Extensions…` (two commented-out lines only).
- The plugin still gets the package transitively from `Microsoft.Extensions.Hosting`; the server gets
  it from ASP.NET. The release contents do not change. This is just a cleaner wire-format project.
- Verify with a full `dotnet build OmniBonk.sln` (server included) after removal.

### 4. `docs/superpowers/plans/` (2 files; the spec stays, it is linked)

- Plans/specs for work that has landed: `2026-07-29-claude-md.md` (CLAUDE.md exists) and the
  `2026-10-19-test-bot*` pair (the bots and `run-local-session.ps1` exist).
- Not linked from `docs/README.md`. Deleting loses only planning history, which git keeps.
- Judgement call rather than a technical one: keep them if you like having the design record.

---

## Probably removable, verify first

### 5. Up to 24 `Microsoft.Extensions.*` DLLs — replace `HostBuilder` with a plain `ServiceCollection`

The biggest win, but it is a **code change, not a file deletion**, and it needs an in-game run.

- `Plugin.cs:200-266` builds a `HostBuilder` only to get an `IServiceProvider`. No service takes an
  `ILogger`, `IOptions`, `IConfiguration`, `IHostEnvironment` or `IHostApplicationLifetime`, and nothing
  implements `IHostedService`/`BackgroundService` (grep of `src/plugin`), so `Host.StartAsync` has
  nothing to start.
- `Microsoft.Extensions.Hosting` drags in Configuration (8 DLLs), FileProviders + FileSystemGlobbing (3),
  Logging + 6 logging providers (7), Options (2), Primitives, Hosting + Hosting.Abstractions, and
  `System.Diagnostics.EventLog`, the Windows Event Log API.
- **Do not just delete those DLLs from the package.** `Microsoft.Extensions.Hosting.dll` references
  them, and `HostBuilder.Build()` uses the Configuration, FileProviders, Logging and Options ones.
  This is the transitive-dependency trap: our code never names them, but they still load. The provider DLLs
  (`Logging.Console/Debug/EventLog/EventSource`, `Configuration.CommandLine/EnvironmentVariables/UserSecrets`,
  `System.Diagnostics.EventLog`) are used only by `Host.CreateDefaultBuilder`, which we do not call, so
  they are **probably** never loaded. That is UNVERIFIED and not worth relying on.
- The clean fix: swap the package for `Microsoft.Extensions.DependencyInjection`, build with
  `new ServiceCollection() … .BuildServiceProvider()`, change `Plugin.Host` to an `IServiceProvider`
  (two call sites: `Patches/Interactables/InteractableCharacterFight.cs:10`, `Patches/WeaponUtility.cs:13`),
  and drop `Host.StartAsync`. Then only `Microsoft.Extensions.DependencyInjection(.Abstractions)` ship.
- How to check: build, confirm the output lists 2 `Microsoft.Extensions.*` DLLs, then run a hands-off
  session (`scripts/test/run-local-session.ps1`). Startup is the risk; a missing assembly fails at plugin load.
- Also update `.claude/skills/bepinex/SKILL.md:43`, which documents `new HostBuilder()`.

### 6. `TextCopy.dll` (and with it the `DependencyInjection.Abstractions` 7.0 bump)

- Used for clipboard copy/paste of the room code in 3 places. Needed as things stand.
- Unity's `GUIUtility.systemCopyBuffer` does the same job and the game already has it. That needs a
  reference to `UnityEngine.IMGUIModule`, so a new stripped lib and a `strip-dlls.bat` line. Whether
  the IL2CPP proxy for it works in Megabonk is **UNVERIFIED**.
- Side effect: `TextCopy` 6.2.1 depends on `Microsoft.Extensions.DependencyInjection.Abstractions`
  **7.0.0**, so `OmniBonk.dll` is compiled against Abstractions **7.0.0.0** while BepInEx's own
  `dotnet/` runtime folder carries **6.0.0.0** of it. Dropping TextCopy would let the plugin use the
  same 6.0 the runtime already has.
- How to check: replace the 3 calls, run in-game, and paste a room code both ways (Proton too if possible).

### 7. Six `Microsoft.Extensions.*` DLLs that BepInEx's runtime folder already has

`Megabonk/dotnet/` (BepInEx's CoreCLR, set as `corlib_dir` in `doorstop_config.ini`) contains
`DependencyInjection`, `DependencyInjection.Abstractions`, `Logging`, `Logging.Abstractions`,
`Options` and `Primitives`, all **6.0.0.0**.

- Ours are the same 6.0.0.0, except `DependencyInjection.Abstractions`, which is 7.0.0.0 (point 6).
- **Keep them for now.** If the runtime binds to its own copies, ours are dead weight. But the
  Abstractions one is a higher version than the runtime's, and `OmniBonk.dll` asks for 7.0.0.0. Removing
  it is very likely to fail at plugin load. For the other five, whether CoreCLR prefers the
  `dotnet/` copy is UNVERIFIED, and BepInEx packs could ship a different `dotnet/` folder. The saving
  (~270 KB) is not worth the risk. Most of this goes away anyway if point 5 is done.

### 8. `.github/ISSUE_TEMPLATE/bug_report.md` vs `bug_report.yml`

- Two "Bug report" templates, one Markdown and one issue form. GitHub lists both in the template picker.
- Keep the `.yml` form unless you prefer free text. Check on GitHub's "New issue" page that only one shows.

### 9. `images/togetherButton.png`

- Used only as the README logo (`README.md:4`). The file name is from the old mod. Check whether the
  image itself still shows the old branding; if so, replace it (for example with `images/icon.png`).
  Do not just delete it.

---

## Keep (looked suspicious, is needed)

| Item | Why it looked removable | Why it stays |
|---|---|---|
| Every file in `src/plugin/stripped-libs/` (17 DLLs) | Committed DLLs | Each one has a matching `<Reference>` in the csproj and a line in `strip-dlls.bat`. CI compiles against them. None is orphaned. |
| `LiteNetLib`, `MemoryPack.Core`, `Tomlyn`, `OmniBonk.Common` | Third-party DLLs | Directly referenced by `OmniBonk.dll`. Not in BepInEx core or `dotnet/`. |
| `*.pdb` in the package | Not needed to run | Give file/line numbers in the stack traces players paste into bug reports. |
| `src/plugin/Resources/megabonktogether.ui` | Old name | The UI AssetBundle, embedded into `OmniBonk.dll` (csproj `EmbeddedResource`, `UiAssetService.cs:31`). Renaming means touching `unity-ui/Assets/Editor/BuildUiBundle.cs`, the csproj and the service together. Cosmetic only. |
| `[BepInIncompatibility("MegabonkTogether")]`, `MegabonkTogether` checks in `run-local-session.ps1` | Old name | Deliberate (CLAUDE.md): stops the two plugins loading together. |
| `images/timer.gif` (6.2 MB, the biggest tracked file) | Size | Shown in `NETPLAY_CHANGES.md`, which `docs/README.md` lists as the player-facing changes doc. Could be re-encoded smaller. |
| `images/icon.png` | — | The Thunderstore workflow fails without it. |
| `NETPLAY_CHANGES.md` | Old, has typos ("chnages") | Player-facing, linked from `docs/README.md` and README. Could be edited, not deleted. |
| `docs/AUDIT_optimized-netplay.md`, `docs/netplay/*-session-handover.md` | Historical, old fork name | Linked from about 10 other docs and agent/skill files. Deleting breaks links. Archiving them is a separate decision. |
| `scripts/proton/build.sh`, `scripts/checks/*`, `scripts/re/*`, `scripts/test/*` | Possibly unused | Each is referenced from README, docs or agent definitions. |
| `unity-ui/` | Unity project in a mod repo | Source for the UI bundle above. |
| `omnibonk.code-workspace` | Editor file | Harmless dev convenience. |
| The `runtimes/` folder and `*.deps.json` in `bin/` | Build clutter | Not shipped: the workflow globs skip them. |
| The `CopyLocalLockFileAssemblies` + `Private=false` setup | — | Correct: ships NuGet deps, keeps game/BepInEx assemblies out. |

## Out of scope, noticed in passing

- **Untracked** `images/omnibonk.psd`: source art. Commit it or add it to `.gitignore`. Not a repo problem yet.
- `Megabonk/BepInEx/plugins/OmniBonk.7z` sits in the local game install. BepInEx ignores it. Local only.
- The server pins `LiteNetLib` 1.3.1 and the plugin pins 1.3.5. Not a deletion question, but worth aligning.
- No compiled output (`bin/`, `obj/`, zips) is committed. `.gitignore` covers it.
