# Plan 2274: the mod start's exceptions (ZipStorer codepage, the HUD's load failure, the FAR save)

**Status:** branch `2274-mod-start-exceptions` (from `origin/main` bf11ed47). Two defects fixed, one open (FAR), and the exception list of one modded boot measured.

## Problem

Plan 2261 logged three mod-start exceptions it did not fix, and one harness failure:

1. `TypeInitializationException` in `System.IO.Compression.ZipStorer` ("No data is available for encoding 437"): a mod's ZipStorer copy reads code page 437 in
   a static field, and .NET 8 has that code page only through the code-pages provider.
2. A harness load ended with `NullReferenceException` at `Boot.cs:1091` (`_hud.ExternalGui` null), after the FAR save NRE. Plan 2261 saw it on `origin/main`,
   exit 1 in one run and 0 in another.
3. FAR's `MainThread.StartCoroutine` NRE on save: a stand-in gap, or the mod's own state?

## Fixes

### 1. The code-pages provider is registered once, before any mod runs

`modhost/Runtime/NativeHostStartup.cs` (`NativeHostStartup.Begin`) calls `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` once per process.
It is called first in `NativeModuleProvider.InstallIfEnabled` and in the provider's constructor (the tests and any other entry build a provider directly).
The provider is part of the shared framework (`System.Text.Encoding.CodePages`, .NET Core 3.0 and later), so no package is added. Registration must come before a
mod's type initialiser runs: a type initialiser that fails is cached as failed for the process.

Test: `modhost/Tests/NativeHostStartupTests.cs` (two tests): a ZipStorer-style static reads `Encoding.GetEncoding(437)` and encodes U+00E9 to 0x82 and back;
`Begin` is idempotent.

### 2. The HUD's build stopped at a freed mod panel, and the load failed on the null layer

Root cause, from the log (`r1`, the 59-folder set, before the change):

- `ModFlightPanels.All` was a `Lazy` list, built once per process. Its entries are the Readouts head's two flight boxes (`AltitudeReadoutPanel`,
  `OrbitReadoutPanel`), which are children of the flight's HUD.
- The first flight (the loading run's new game) ends, its HUD is freed, and the boxes with it.
- The resumed flight's `Hud._Ready` then did `root.AddChild(panel.Control)` on a freed control: `ObjectDisposedException` at `Hud.cs` (the mod-panel loop).
  `_Ready` stopped there, so `Hud.ExternalGui` (created after the loop) stayed null.
- `Boot.cs:1091` (`_hud.ExternalGui!.PartPictureMaker`) then threw the `NullReferenceException` that failed the load. The NRE at `Boot.cs:1091` is the
  symptom; the freed box is the cause.

Fixes:

- `godot-modapi/Mods/ModFlightPanels.cs`: the list is rebuilt when any panel's control is no longer valid (`GodotObject.IsInstanceValid`); a list of
  live panels is kept as before.
- `mods/Readouts/Head/ReadoutsHead.cs`: `FlightPanels` hands out a new box for a freed one (fields, not `readonly`), so the next flight adds live controls.
- `godot/Scripts/Hud.cs`: each mod panel's `AddChild` is in its own `try`; a failure is logged (`a mod's flight panel was not added to the HUD ...`) and the
  HUD build goes on to create the mod window layer.
- `godot/Scripts/Boot.cs`: the part-picture hook is set only when the layer exists; otherwise a logged line says mod windows are off this flight, instead of a
  null reference that failed the load.

### 3. FAR's save NRE: not fixed, open

`FARDebugAndSettings.SaveConfigs` calls `FerramAerospaceResearch.Threading.MainThread.StartCoroutine`, and its instance is null at that point. FAR's
`Threading.MainThread` is the mod's own class (its DLL has the names `MainThread`, `AddComponent`, `DontDestroyOnLoad`; both calls are stood in). The
stand-ins do what they should for those calls. What is missing is the addon that makes the instance, and I did not identify it: reading the mod's
source or IL was not done for this plan. So this is not confirmed as a stand-in gap, and it is in known-bugs P2 (open) with the next step.
The exposure renderer's NRE at a craft's `OnDestroy` (`FARAeroComponents.VehicleExposure.OnDestroy` -> `Geometry.Exposure.Renderer.ReleaseUnmanagedResources`)
is logged the same way; it is also open.

## Measurements

Harness: `-harness loading -loading-menu-wait 15 -quality 0 -install C:/tmp/2274-modcopy -mods <59 folders of the copy's GameData except Squad>`,
`PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30 --audio-driver Dummy --log-file`, fresh `-saves`, `-content-settings` and `-game-settings`. The install is a
private robocopy of the shared read-only copy (`C:\tmp\2274-modcopy`, deleted at the end). The runs use the same mod list.

| Run | Binary | Exit | Mod exceptions (log lines) | Head |
|---|---|---|---|---|
| r1 (before) | origin/main code | 1 | ZipStorer 3, Kopernicus `No main menu object!` 4, ReStock missing Squad files 11, FAR NRE 3, B9TankSettings 3, KSPTextureLoader 1 | `ObjectDisposedException` in `Hud._Ready` and `load failed` NRE at `Boot.cs:1091` (the load failed) |
| r2 (after) | this branch | 0 | ZipStorer 0, Kopernicus 6, ReStock 11, FAR NRE 5, B9TankSettings 3, KSPTextureLoader 1 | none: the resumed flight built (`resume: 1 vessel(s)`), `Resume failed: no-such-save-point` is the scenario's own step |

Notes on the counts:

- The Kopernicus and FAR counts are not a regression: r2 went further (the resumed flight, the hub, more saves and a quit), so FAR's save and quit NREs and
  Kopernicus's lines repeat. The FAR NREs are the same two groups in both runs (the save's `MainThread` and the `VehicleExposure` destroy).
- The host's own count (`ModLogDigest`, 174 in plan 2099's note) is not in the harness report, as plan 2261 found; these are the lines in the log.
- A first run (`r0`) used the 58 folders plus `ModuleManager.4.2.3.dll` in `-mods`. The loader then refused the resume with "a choice dialog is waiting for a
  player (This game's mods are not the mods in use: missing [ModuleManager.4.2.3.dll])", exit 1. A `.dll` entry in `-mods` may not be
  what the loader expects; not investigated here (the 59-folder list is the one used).

## Remaining mod-start exceptions, by kind (r2, after)

| Count | Kind | Stand-in gap? |
|---|---|---|
| 11 | ReStock: `No files found matching url Squad/...` (its Squad `.dds` and part folders) | No. The mod's own data problem (the Squad files its list names); not ours to fix |
| 6 | Kopernicus: `No main menu object!` (`MainMenuFixer` Awake and Start) | Probably yes: the stock main-menu object the stand-in does not provide. Open (known-bugs P3) |
| 5 | NRE at FAR's save (`MainThread.StartCoroutine`, from `SaveConfigs`) and at its craft's `OnDestroy` (`Exposure.Renderer.ReleaseUnmanagedResources`), repeated per save and at quit | Not confirmed. Open (known-bugs P2) |
| 3 | B9TankSettings: "The tank type X already exists" (Xenon, LiquidFuel, LFO) | No. The mod registers its tank types again on a second load; harmless |
| 1 | KSPTextureLoader: `Failed to initialize DebugUIManager, skipping debug menu registration` | No. The mod skips its debug menu; harmless |

Fixed by this plan: the ZipStorer type initialiser (3 to 0), the HUD's load failure (the `ObjectDisposedException` and the load's NRE, 1 and 1 to 0).

## Checks

- Godot build (`dotnet build godot/Periapsis.Godot.csproj --no-incremental`): 0 warnings, 0 errors.
- Targeted: `dotnet test modhost/Tests --filter NativeHostStartupTests`: 2 passed.
- Harness `loading` with the modded install, before and after (r1, r2 above). The flight resume that failed in r1 runs in r2.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: see the task doc for the three `Passed!` lines.
- Not run: the `readouts` harness scenario (the panels are shown in the resumed flight in r2 only by the log). `ModFlightPanels` needs the Godot runtime, so it
  has no unit test.

## Open

- FAR: the save's `MainThread` NRE (settings not written into the save) and the exposure renderer's NRE at destroy (known-bugs P2). The next step is to find
  the addon that makes FAR's `MainThread` instance and whether it starts in the flow that saves.
- Kopernicus `No main menu object!` (known-bugs P3): a stand-in gap, its effect not checked.
- The `-mods` list with a `.dll` entry refuses a resume (r0).
- ReStock's missing Squad files: the mod's data, left as it is.

## Outcome

- The ZipStorer codepage is registered at the native host's start-up, with a test: 3 type-initialiser exceptions to 0.
- The load failure was a freed mod panel in a cached list, not the null layer: the registry, the Readouts head and the HUD build now recover from it, and the head logs what it skips.
- FAR's save NRE is not fixed; it is open with the evidence above.
