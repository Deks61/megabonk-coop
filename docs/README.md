# OmniBonk — Developer Documentation

Working documentation for OmniBonk. These documents answer what is broken in netplay right now,
how each fix was reasoned out, and what the transport layer looks like.

## Index

Open bugs live in [`netplay/08-observed-bugs.md`](netplay/08-observed-bugs.md); how to test a change
in game, by hand or hands-off, is in [`netplay/05-local-testing.md`](netplay/05-local-testing.md).

### Netplay

| Doc | What it covers |
|---|---|
| [`netplay/01-critical-fixes.md`](netplay/01-critical-fixes.md) | Ranked fix list (the P0/P1/P2 ids cited in code) with root cause, patch, and test for each |
| [`netplay/02-delivery-method-reference.md`](netplay/02-delivery-method-reference.md) | Reliability policy, the full current message→channel map, and how to classify a new message |
| [`netplay/04-performance-and-gc.md`](netplay/04-performance-and-gc.md) | Measured allocation sites, hot paths, and the ordered list of what to fix for 400–600 enemy density |
| [`netplay/05-local-testing.md`](netplay/05-local-testing.md) | Two netplay clients on one PC and one Steam account, including the hands-off auto-host session (`scripts/test/run-local-session.ps1`), and what that setup cannot prove |
| [`netplay/07-shared-experience-audit.md`](netplay/07-shared-experience-audit.md) | The shared-experience pause/reward barrier: protocol, its holes (the SE ids cited in code), and the softlock reports |
| [`netplay/08-observed-bugs.md`](netplay/08-observed-bugs.md) | Bugs seen in play (the OB ids cited in code): what each looked like, the cause, and its status |
| [`netplay/09-performance-audit.md`](netplay/09-performance-audit.md) | Second pass on per-frame cost: the globally patched Unity properties, the per-enemy interpolator Update, and what a profiler capture would settle |

### Feature designs

| Doc | What it covers |
|---|---|
| [`netplay/17-enemy-cap.md`](netplay/17-enemy-cap.md) | The enemy cap: current state, the cost of raising it, and the No Enemy Cap plan |
| [`netplay/18-endless-and-projectile-cap-plan.md`](netplay/18-endless-and-projectile-cap-plan.md) | Endless Run and No Projectile Cap: research, plan, and what was built |
| [`netplay/20-shrine-charge-scaling-plan.md`](netplay/20-shrine-charge-scaling-plan.md) | Duo Shrines: charge-shrine decompile notes, the design as built, and the hands-off result |

### Transport (Steamworks)

| Doc | What it covers |
|---|---|
| [`steamworks/00-migration-plan.md`](steamworks/00-migration-plan.md) | The phased move from LiteNetLib and a self-hosted rendezvous server to Steamworks.NET |
| [`steamworks/01-api-mapping.md`](steamworks/01-api-mapping.md) | LiteNetLib → `ISteamNetworkingSockets` API and delivery-flag mapping reference |
| [`steamworks/03-observed-steam-usage.md`](steamworks/03-observed-steam-usage.md) | How a shipping Steamworks mod for this game uses the API (facts only, no code) |
| [`steamworks/05-interop-struct-shapes.md`](steamworks/05-interop-struct-shapes.md) | Which Steamworks structs are safe to touch through the interop layer, and why |
| [`steamworks/07-lossy-link-playtest.md`](steamworks/07-lossy-link-playtest.md) | Procedure for a playtest over a lossy link |

### UI

| Doc | What it covers |
|---|---|
| [`ui/00-lobby-panel.md`](ui/00-lobby-panel.md) | Lobby panel design |
| [`ui/01-ui-asset-bundle.md`](ui/01-ui-asset-bundle.md) | The UI AssetBundle: the prefab contract and the build workflow |
| [`ui/04-custom-button-null-background.md`](ui/04-custom-button-null-background.md) | Why every mod-made button threw on hover, and the fix |
| [`ui/05-drop-the-netplay-menu.md`](ui/05-drop-the-netplay-menu.md) | TOGETHER! going straight to the lobby |

### Reverse engineering

| Doc | What it covers |
|---|---|
| [`reverse-engineering/00-decompilation-guide.md`](reverse-engineering/00-decompilation-guide.md) | Toolchain and workflow for inspecting the IL2CPP game build |
| [`reverse-engineering/01-investigation-targets.md`](reverse-engineering/01-investigation-targets.md) | Concrete types and methods to decompile, each tied to an open question in the code |
| [`reverse-engineering/02-item-visual-audit.md`](reverse-engineering/02-item-visual-audit.md) | Which items and weapons draw visuals on one machine only, the game chokepoints, and the replication design (OB-56) |
| [`reverse-engineering/03-enemy-limits.md`](reverse-engineering/03-enemy-limits.md) | The three limits on enemies alive at once (the game's 550, the mod's 500/600, the enemy pool's 700) and how No Enemy Cap lifts each |

### Audits

| Doc | What it covers |
|---|---|
| [`AUDIT_unneeded-files.md`](AUDIT_unneeded-files.md) | Which DLLs ship and why: the cut from 32 to 5 |
| [`AUDIT_optimized-netplay.md`](AUDIT_optimized-netplay.md) | Audit of the `Sea-Bass-cmd/optimized-netplay` fork, and why it was not merged |

### Reference

| Doc | What it covers |
|---|---|
| [`PROTON_SETUP.md`](PROTON_SETUP.md) | Running the mod on Linux via Proton |
| [`Setup-Own-Server.md`](Setup-Own-Server.md) | Self-hosting the matchmaking and relay server |
| [`../NETPLAY_CHANGES.md`](../NETPLAY_CHANGES.md) | Player-facing description of gameplay changes the mod makes |

## Status legend

Used throughout these documents:

| Tag | Meaning |
|---|---|
| **CONFIRMED** | Verified by reading the code on `main` at the cited line. Reproducible by inspection. |
| **LIKELY** | Strong inference from code structure, but the failing path was not observed running. |
| **UNVERIFIED** | Depends on IL2CPP game internals not yet decompiled. Do not act on it without checking first. |

## Ground rules

1. **Most of these docs were written before anything was compiled or run**, by source analysis in
   an environment with no .NET SDK and no game install. Treat every code block as a proposal
   unless the surrounding text says it was played or run hands-off.
2. **Reliability is a correctness property, not a performance knob.** See
   [`02-delivery-method-reference.md`](netplay/02-delivery-method-reference.md) before
   changing any `DeliveryMethod`.
3. **Test under packet loss, not on LAN.** Most netplay bugs in this codebase are invisible
   at 0% loss. Use `clumsy` (Windows) or `tc netem` (Linux) at 2–5% before calling anything
   fixed.
4. **Wire-format changes need a version gate.** `MemoryPack` serializes positionally. Adding
   a field to any message in `src/common/Messages/` silently corrupts sessions between
   mismatched builds. See fix P1-3.

## Line numbers

Line numbers in older documents refer to the code as it was when they were written. Re-verify
against the current branch before acting on one.

## Licence

OmniBonk is GPL-2.0 (`LICENSE`), as was Megabonk Together, which it is derived from. It must stay
GPL-2.0 and keep crediting the original project and its author (`Fcornaire/megabonk-together`).

## Known traps

Each of these has cost real time; `CLAUDE.md` holds the decompilation ones.

- **`GetComponentsInChildren<T>(bool)` compiles but throws `MissingMethodException` in game.** Use
  `Il2CppFindHelper.RuntimeGetComponentsInChildren<T>`.
- **Static `.rdata` constants can be read straight from `GameAssembly.dll`** (PE section mapping, image
  base `0x180000000`). That is how the mine explosion formula's 1 / 0.3 / 3 were found.
- **`DynamicData` tags die with their wrapper** (OB-25, OB-58). Key anything a guard depends on by
  `GetInstanceID()`.
- **A client never runs `Set`/`TryInit` on a received projectile.** Anything those compute is a prefab
  default on clients.
- **New union tags are append-only** and need a row in
  [`netplay/02-delivery-method-reference.md`](netplay/02-delivery-method-reference.md). A new tag
  alone needs no `Protocol.Version` bump, but bump it when an older peer that lacks the message would
  silently misbehave (see `src/common/Protocol.cs`).
