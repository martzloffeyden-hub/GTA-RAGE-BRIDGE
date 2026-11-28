# Rage Bridge V - architecture

## The problem

LSPD First Response (LSPDFR) and its callout plugins are written against the RAGE Plugin Hook (RPH) API. RPH only
works in a way that conflicts with the story-mode setup used here (ScriptHookV + ScriptHookVDotNet 3). Rage Bridge V
makes the plugins run anyway: it is a single SHVDN3 script (`RageBridge.dll`) that hosts the plugin DLLs inside
SHVDN's AppDomain and answers every call they make to `Rage.*` and `LSPD_First_Response.*` from its own code.

## Clean-room rule

Nothing in this repository is copied from RPH or LSPDFR, and no decompiler output is used. The public API surface
(type names, member names, signatures, enum values) is re-implemented from what plugins visibly call. Where a value
had to match (e.g. enum numbers that plugins pass straight to natives) it was confirmed by reading the plugin's own IL
with the tools described below, not by reading RPH. No LSPDFR audio, XML or DLL is shipped: the bridge reads the
user's own installed `lspdfr\` data folder at run time (read only).

## Layout

| Folder | Role |
| --- | --- |
| `src/Rage/` | RPH API surface: `Entity`/`Ped`/`Vehicle` (`Entity.cs`), `Blip.cs`, `Native.cs` (`NativeFunction`), `GameFiber.cs`, `Tasks.cs`, `Game.cs`, `Ini.cs` (`InitializationFile`), `Math.cs`, `Types.cs` |
| `src/Lspdfr/Api.cs` | LSPDFR API facade: `Functions.*`, `Callout`, events, `LHandle` |
| `src/Core/` | The patrol engine: `Host` (entry script), `PoliceState`, `Callouts`, `Pursuits`, `Pullover`, `Interaction`, `Reinforcements`, `Scanner`, `Ui`, `Plugins`, `Entities`, `Runtime`, `Rules` (pure logic) |
| `tools/PatchSig.cs` | Post-build IL patch (see below) |
| `tools/BindCheck.cs` | Offline binding proof against the plugins installed on the user's PC |
| `tests/RulesTests.cs` | Test bench for the pure logic |

## Main loop

`RageBridge.Host` (a `GTA.Script`) starts, logs, and checks whether the real RPH is running: if so the bridge stays
asleep so LSPDFR is never loaded twice. Otherwise it loads plugins (`Plugins.cs`), then each frame:

1. samples watched keys once (`Runtime`, edge detection shared with `Game.IsKeyDown`);
2. ticks the patrol engine (duty, callout dispatcher, pursuits at 4 Hz, pullovers, interaction hints);
3. draws the HUD (`Ui.cs`) and runs the plugins' `FrameRender` handlers;
4. grows the fiber pool when fibers are waiting for a host.

Player controls: duty Ctrl+Alt+P (menu), accept callout Y, end callout End, traffic stop LShift in a police vehicle,
ped interaction E, backup B, onboard computer F10 (all configurable in `RageBridge.ini`).

## Key design decisions

**AssemblyResolve instead of patching plugins.** Plugins reference `RagePluginHook` (RPH plugins) or
`LSPD First Response` (LSPDFR plugins). `Plugins.cs` loads each DLL from `plugins\LSPDFR` and `plugins` with
`Assembly.LoadFrom` and answers the `AppDomain.AssemblyResolve` event for those two names (and SHVDN's old name used
by some plugins) with the bridge assembly itself. The plugin DLLs on disk are never modified.

**GameFiber = pooled SHVDN script.** RPH runs each fiber as a cooperative Win32 fiber on the game thread. SHVDN has no
fibers, but every `GTA.Script` has its own thread, scheduled one at a time. `GameFiber.cs` keeps a pool of host
scripts (not auto-instantiated; the main host spawns them on demand, up to 96). A running fiber borrows one;
`GameFiber.Sleep/Yield` map onto `Script.Wait`, so natives stay legal inside the fiber. A plugin's own
`System.Threading.Thread` gets a catchable exception instead of calling natives (which would corrupt the game).

**Dynamic natives.** `NativeFunction.Natives.SET_PED_X(...)` is served by the C# runtime binder: names map to
`GTA.Native.Hash`, hashes (`0x...`, `_0x...`, `x...`) are accepted, by-ref arguments and generic return types work.
An unknown name logs once and is ignored instead of throwing.

**Static compatibility check.** `Rules.cs` contains an IL token walker; `Plugins.cs` resolves every member reference
of a callout type before enabling it. A reference into the bridge's own surface that does not resolve is a real gap and
the callout is disabled up front; a missing optional third-party plugin is only reported.

**Crash isolation.** Every handler and fiber is attributed to its plugin. After `CrashsAvantDesactivation` errors the
plugin's callouts are disabled and its fibers aborted; the game continues.

**PatchSig.** RPH is C++/CLI and its `NativeString.Value` returns `sbyte modopt(IsSignUnspecifiedByte)*`. C# cannot
declare a modopt and member binding compares it, so after compilation `tools/PatchSig.cs` adds the modifier with
Mono.Cecil. Mono.Cecil is a build-time dependency only: it is not committed (put `Mono.Cecil.dll` in `tools/_deps/`).

**Own patrol engine.** LSPDFR itself is not reproduced; the bridge has a small engine so callouts have something to
run on: duty, callout life cycle (display, Y to accept, `Process` each tick, End), suspect flight/surrender
(`Pursuits.cs`), traffic stop (`Pullover.cs`), on-foot ID/frisk/cuff/booking (`Interaction.cs`), backup units
(`Reinforcements.cs`), a police scanner that stitches the user's own LSPDFR WAV files (`Scanner.cs`, radio filter,
background thread), and a glass-style computer/HUD drawn only with `DRAW_RECT` and text natives (`Ui.cs`).

**Player safety (`Shield`, `Entities.cs`).** Rule: plugin hazards never kill the player. While a callout runs, fire and
explosion proofs are set on the player and the current car one bit at a time and restored to their previous value
(other mods' proofs survive). Bullets stay real so suspects can fight back. Blasts that would reach the player are
turned to `noDamage`, and plugins cannot zero the player's or the car's health.

## Game-engine facts relied on

- `GET_SCRIPT_TASK_STATUS` values: installed plugins compare `Task.Status` with 2, 7 and 1.
- `GetEntitiesFlags` is the only 64-bit enum (confirmed from `conv.i8` before calls).
- Entity handles are recycled by the game; wrapper caches and per-entity flags are keyed and purged accordingly.
- Negative engine/tank health sets a car on fire, so it is never applied to the player's car.

## Interop

Publishes `RageBridge.OnDuty` (bool) with `AppDomain.SetData` at start (false), duty start (true) and duty end
(false). Other mods can read it with `AppDomain.CurrentDomain.GetData("RageBridge.OnDuty")`.

## Test bench

`tests/RulesTests.cs` (58 checks, 61 when the game folder is given through `GTAV_DIR`) covers: joaat hashing, native
name/hash parsing, INI round trips (case, comments, ANSI/UTF-8/BOM, comma floats), persona/plate/warrant generation,
weighted callout picks, scanner key/area parsing, WAV read/write/resample/radio filter, LSPDFR/StopThePed XML parsing,
the IL scanner, heading maths. `tools/BindCheck.cs` (run by `scripts/build.post.ps1` when `plugins\LSPDFR` exists)
loads every installed plugin with the bridge's resolver, resolves each member reference and JIT-compiles every
method; on the author's PC: 12 plugins, 95/95 callouts bind, 7440 methods JIT-compiled, 0 gaps.

## Limitations

- Texture drawing of RPH is a no-op (no Direct3D hook); plugins drawing with game natives work.
- Raw native addresses and some RPH-internal features have no SHVDN equivalent and are not available.
- Plugins that need LSPDFR internals not reachable from the public API will not work. Coverage was measured only
  against the plugin set that was installed on the author's PC.
- Plugins, LSPDFR data and RPH itself are never shipped; they are optional content the user installs.
- Tested in game only briefly (one session log): see `facts.json` status.
