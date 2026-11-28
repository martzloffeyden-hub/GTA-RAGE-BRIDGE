<p align="center"><img src="docs/media/banner.png" alt="Rage Bridge V - Run unmodified LSPDFR callout plugins in story mode, without RAGE Plugin Hook" width="100%"></p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-RAGE-BRIDGE/releases/latest"><img alt="download" src="https://img.shields.io/badge/download-v1.0.0-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <a href="#status"><img alt="status" src="https://img.shields.io/badge/status-loaded%20in%20game-FFC24D?style=for-the-badge&labelColor=0B1220"></a>
  <img alt="tests" src="https://img.shields.io/badge/tests-58%20checks-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="warnings" src="https://img.shields.io/badge/warnings-0-7CFFB2?style=for-the-badge&labelColor=0B1220">
  <img alt="GTA V" src="https://img.shields.io/badge/GTA%20V-Legacy-E8F1FF?style=for-the-badge&labelColor=0B1220">
  <a href="#compatibility"><img alt="Enhanced" src="https://img.shields.io/badge/Enhanced-compiles-00D2E6?style=for-the-badge&labelColor=0B1220"></a>
  <a href="LICENSE"><img alt="license" src="https://img.shields.io/badge/license-MIT-E8F1FF?style=for-the-badge&labelColor=0B1220"></a>
</p>

<p align="center">
  <a href="https://github.com/martzloffeyden-hub/GTA-RAGE-BRIDGE/releases/latest"><b>Download</b></a> &nbsp;·&nbsp; <a href="#install">Install</a> &nbsp;·&nbsp; <a href="#controls">Controls</a> &nbsp;·&nbsp; <a href="#configuration">Configuration</a> &nbsp;·&nbsp; <a href="docs/ARCHITECTURE.md">Architecture</a> &nbsp;·&nbsp; <a href="https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER">Law & order mods in Los Santos Atelier</a>
</p>

---

**Rage Bridge V** · Hosts the RAGE Plugin Hook and LSPDFR plugin API inside ScriptHookVDotNet 3, so installed LSPDFR callout plugins load and run in story mode. A small patrol engine provides duty, callouts, pursuits, traffic stops, ped interaction, backup and an onboard computer.

## Highlights

- Loads real LSPDFR and RPH plugin DLLs through AssemblyResolve; the plugin files are never modified
- GameFiber implemented as pooled SHVDN scripts, so GameFiber.Sleep and natives behave like in RPH
- Static IL compatibility check and per-plugin crash isolation (callouts disabled after repeated errors)
- Own patrol engine: callouts, pursuits, traffic stops, frisk/cuff/booking, backup units, scanner audio
- Glass-style HUD and onboard computer drawn with game natives only
- BindCheck tool proves offline that your installed plugins bind to the bridge

## Status

> [!NOTE]
> **Loaded in game, lightly played.** RageBridge.log in the game folder shows a story-mode session (2026-11-28) where the bridge started and loaded the 686 Callouts plugin; only 4 log lines, no errors. BindCheck: 12 installed plugins, 95/95 callouts bind, 7440 methods JIT-compile, 0 gaps. Bug reports from longer sessions are very welcome.

## Install

**1. Script-mod basics** (GTA V Legacy, story mode):

|  | Version |  |
|---|---|---|
| ScriptHookVDotNet 3 | 3.7.0 nightly (built against nightly.188) | [link](https://github.com/scripthookvdotnet/scripthookvdotnet-nightly/releases) |
| ScriptHookV | current for your game build | [link](http://www.dev-c.com/gtav/scripthookv/) |
| LSPDFR plugins (and optionally the lspdfr data folder) *(optional)* | user-supplied, third party, not shipped | [link](https://www.lcpdfr.com/lspdfr/) |

**2. [Download Rage Bridge V](https://github.com/martzloffeyden-hub/GTA-RAGE-BRIDGE/releases/latest)** (`GTA-RAGE-BRIDGE-v1.0.0.zip`), right-click the zip → *Properties* → *Unblock*, then copy its `scripts` folder into your GTA V folder. It adds:

```
scripts/RageBridge.dll
scripts/RageBridge/RageBridge.ini
```

**3. Play.** Load story mode and press <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>P</kbd> to open the Rage Bridge menu (go on/off duty, patrol car, equipment, calls, backup).

Uninstall: delete those files (or run `scripts\uninstall.ps1 -GameDir "<GTA V>"` from a clone, which moves them aside). Your existing `.ini` is never overwritten by `scripts\install.ps1`.

> [!WARNING]
> Single-player only. Never load script mods in GTA Online.

## Controls

| Keys | Action |
|---|---|
| <kbd>Ctrl</kbd>+<kbd>Alt</kbd>+<kbd>P</kbd> | Open the Rage Bridge menu (go on/off duty, patrol car, equipment, calls, backup) |
| <kbd>Y</kbd> | Accept an incoming callout |
| <kbd>End</kbd> | End the current callout |
| <kbd>Left Shift</kbd> | Traffic stop on the car ahead (in a police vehicle) |
| <kbd>E</kbd> | Interact with a ped on foot (ID, questions, frisk, cuff, escort); also on/off duty at a station entrance |
| <kbd>B</kbd> | Backup menu |
| <kbd>F10</kbd> | Onboard computer (people, vehicles, calls, log, system) |

## How it works

RageBridge.Host is a GTA.Script. It answers AppDomain.AssemblyResolve for 'RagePluginHook' and 'LSPD First Response' with the bridge assembly, so plugin DLLs bind to a clean-room re-implementation of the public API surface (Rage.* and LSPD_First_Response.*). GameFiber runs each fiber on a pooled SHVDN script. NativeFunction is served through the C# dynamic binder onto SHVDN Function.Call. An IL walker checks every member reference of a callout before enabling it. A post-build step patches one C++/CLI signature (NativeString.get_Value modopt) with Mono.Cecil. If the real RAGE Plugin Hook is running, the bridge sleeps.

The full design (main loop, engine facts it relies on, decisions and their reasons) is in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

## Works with the rest of the Atelier

Mods in [Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER) never reference each other: they share values through `AppDomain.CurrentDomain.SetData/GetData`. Each one runs fine alone; together they react to each other.

|  | Key | Type / source | Meaning |
|---|---|---|---|
| publishes | `RageBridge.OnDuty` | bool | True while the player is on duty |

**Player safety.** While a callout runs, fire and explosion proofs are set on the player and the current car one bit at a time and restored to their previous value; plugins cannot zero the player's or the car's health, and blasts reaching the player are made harmless. Bullets stay real so suspects can fight back.

## Configuration

Everything lives in `scripts/RageBridge/RageBridge.ini` (created by the zip, commented in English, never overwritten by the installer).

<details><summary>All 19 settings</summary>

| Key | Default | Meaning |
|---|---|---|
| `[Touches]` `PriseDeService` | `P` | Ctrl+Alt + this key opens the Rage Bridge menu |
| `[Touches]` `Interagir` | `E` | Ped interaction / station entrance duty |
| `[Touches]` `ControleRoutier` | `LShiftKey` | Traffic stop key |
| `[Touches]` `Renforts` | `B` | Backup menu key |
| `[Touches]` `Ordinateur` | `F10` | Onboard computer key |
| `[Touches]` `AccepterAppel` | `Y` | Accept a callout |
| `[Touches]` `TerminerAppel` | `End` | End the current callout |
| `[Appels]` `DelaiMinSecondes` | `60` | Minimum delay between automatic callouts (seconds) |
| `[Appels]` `DelaiMaxSecondes` | `150` | Maximum delay between automatic callouts (seconds) |
| `[Appels]` `DelaiAcceptationSecondes` | `15` | Seconds to accept a callout before it expires |
| `[Radio]` `Volume` | `0.85` | Scanner volume |
| `[Radio]` `FiltreRadio` | `true` | Apply a radio band-pass filter to scanner audio |
| `[Plugins]` `ChargerPluginsLSPDFR` | `true` | Load the plugins found in plugins\LSPDFR |
| `[Plugins]` `CrashsAvantDesactivation` | `6` | Errors after which a plugin is isolated |
| `[Plugins]` `Desactives` | `` | Comma separated plugin or callout names not to load |
| `[Service]` `BlipsCommissariats` | `true` | Show police station blips |
| `[Service]` `EquipementDeService` | `true` | Give duty equipment when going on duty |
| `[Renforts]` `DureeSecondes` | `300` | How long backup units stay (seconds) |
| `[Interface]` `FlouArrierePlan` | `true` | Blur the scene behind the onboard computer (small GPU cost) |

</details>

INI key names are kept from the original release so existing configurations keep working.

## Compatibility

|  |  |
|---|---|
| GTA V Legacy | supported (built and checked against game build 1.0.3889) |
| ScriptHookVDotNet | 3.7.0 nightly (built against nightly.188) |
| GTA V Enhanced | compiles against ScriptHookVDotNet Enhanced 3.9.0; not run in game yet |

Every PC owner of GTA V Enhanced also owns GTA V Legacy (Steam, Epic and Rockstar Launcher list both), which is where the script-mod ecosystem lives.

## Build from source

```powershell
.\scripts\build.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
.\scripts\install.ps1 -GameDir "C:\Path\To\Grand Theft Auto V"
```

The build uses the .NET Framework 4 compiler that ships with Windows, treats every warning as an error, runs the test benches, checks the script entry points by reflection and writes `build\BUILD_REPORT.txt` with SHA-256 hashes. The game folder is only read, for compile-time references. Add `-ShvdnEnhancedDir <folder>` to probe the API against ScriptHookVDotNet Enhanced.

**Test bench:** 58 automated checks in `tests/RulesTests.cs` - Pure logic: joaat hashing, native name parsing, INI handling, personas/plates, callout picking, scanner keys, WAV/radio DSP, LSPDFR/StopThePed XML parsing, IL scanner (61 checks when GTAV_DIR points to a game with LSPDFR data).

## Limitations

- Texture drawing from RPH is a no-op (no Direct3D hook)
- Raw native addresses and other RPH internals have no SHVDN equivalent
- Compatibility measured only against the plugin set installed on the author's PC
- Little in-game evidence so far (one short session)

## Roadmap

- More in-game testing with a wider plugin set
- Cover more of the LSPDFR API as plugins need it

## Credits

Concept, game design, rules and in-game testing by **[martzloffeyden-hub](https://github.com/martzloffeyden-hub)**. Code, test benches and documentation written with **[Claude](https://www.anthropic.com/claude)** (Anthropic) in Claude Code, as an AI pair-programmer. Decisions that shaped this mod:

- The project owner set the player-safety rule (plugin hazards never kill the player) and asked for the Shield pattern shared with other mods
- The project owner required that the bridge sleeps when the real RAGE Plugin Hook is running (no double LSPDFR)
- The project owner played the builds on a mid-range laptop, hence the throttled 4 Hz pursuit tick and cheap HUD

Part of **[Los Santos Atelier](https://github.com/martzloffeyden-hub/LOS-SANTOS-ATELIER)**, an ecosystem of GTA V mods built by one player and Claude.

## Legal

Rage Bridge V is an independent, non-commercial fan project. It is not affiliated with or endorsed by Rockstar Games or Take-Two Interactive. *Grand Theft Auto* and *GTA V* are trademarks of Take-Two Interactive. This repository contains no game files; the mod uses the game you own at runtime. Code is released under the [MIT License](LICENSE).
