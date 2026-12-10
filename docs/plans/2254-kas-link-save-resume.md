# 2254: a KAS link comes back when a save is resumed

**Status:** two fixes in, the tow bar at a 1.2 m port restores in the head; the tow bar at a 2.0 m port and the orbit winch pair differ (see Outcome). Branch `2254-kas-link-save-resume`, committed on the branch, not pushed.
**Fixes:** the known-bugs KAS entry's "a resumed flight restores a KAS link between two loaded parts" sentence (the resume of a linked pair is restored at 1.2 m and in orbit; the open 2.0 m case stays in the entry).

## Goal

A KAS link saved in a flight comes back on resume: the sim's link (`VesselLinks`), the host joints and the peer states, and the link holds at its saved length with
the separation the save had.

## Problem

Before this plan a resumed tow bar or winch cable was not restored. Two causes were found and fixed:

- **A. Stand-ins of the vessels a resume removes kept their flight ids.** `FlightResume.Apply` removes the default vessels first, but their stand-in host parts (`_externalHosts`)
  still held the flight ids. The saved parts were given new ids, so the saved links named parts that no longer existed. Fix: before the creation loop,
  `DemoFreePlaySession.ExternalModules.cs` builds the set of loaded external vessels and disposes the stand-ins that are gone (`DisposeGoneExternalHosts`).
- **B. A disposed part kept its flight-id entry.** `NativePart.Dispose` (`modhost/Runtime/NativeModuleProvider.cs`) removed the part from `_parts` but not from `_flightParts`,
  so a later part with the saved id could not claim it cleanly. Fix: the dispose also removes `_flightParts` entries whose part is the disposed host part.

## Measurements

All runs: `-harness kas-cable`, `-mods KAS`, `-install C:/tmp/ksp-modtest-copy`, `PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30`, a fresh temp `-saves` per launch.
The save and resume launches share the same saves folder copied once (`saves/sandbox/quicksave.sfs`).

| Case | Save (before the save) | Resume (restored) | Strut check | Warnings |
|---|---|---|---|---|
| Tow bar, port 1.2 m (`PERIAPSIS_KAS_STRUT_PORT=1.2`), r6 | links 1 (rest 1.268 m), host joints 3 | links 1, host joints 3, flight ids TB60 3, JS1 5 | **HOLDS**: apart 1.836 m, rest 1.268 m, links 1 | 0 `Cannot create joint` |
| Tow bar, port 2.0 m, r9/r10 | links 1 (rest 2.000 m), host joints 3 | links 0, host joints 0 | FAILS: apart 3.000 m, rest NaN, links 0 | 1 `Cannot create joint` (TB60, id F3) |
| Winch pair in orbit (`PERIAPSIS_KAS_ORBIT=1`), r7/r8 | links 1 (rest 4.190 m), host joints 1 | links 1 (rest 4.190 m), host joints 1 | held through t 18 s (apart 4.000 m) | 0 |
| Tow bar, 2.0 m, earlier head run (r5, after fixes A and B, save from r1) | links 1 at save | links 0 | FAILS: apart 3.000 m, rest NaN | 1 |

In-process (`KasFromDllTests.Resume.cs`, the `Kas_tow_bar_*` and `Kas_*` resume tests, all `[KasCorpusFact]`):

- Six `Kas_tow_bar_is_restored_*` tests pass (`C:/tmp/w2254-test-resume.txt`), including a resume over a pad craft that carries a tow bar (flight id 2 is single).
- `Kas_tow_bar_is_restored_when_a_head_resumes_before_its_first_step` passes.
- A diagnostic at 1.2 m and 2.0 m (since removed): 1.2 m saves linked with rest 1.180 m and resumes with links 1 and peers Linked/Locked; 2.0 m does not link in the test
  harness at save (`linked False`, saved `persistedLinkState = Available`), so the 2.0 m in-process case is not measured as a restore. The head saves linked at 2.0 m (r1, r9),
  so the in-process and head results disagree at 2.0 m; the difference is not yet explained.

Before the fix (plan's baseline, earlier runs r1 to r4 in `C:/tmp/w2254-r*`): a tow bar pair resumed with `session links 0`, `host joints 0`, `Cannot create joint`, and the strut check FAILS.

## Harness case

`-harness kas-cable` gained a save and resume mode (`godot/Scripts/Harness/Flight/KasCableCheck.SaveResume.cs`):

- `PERIAPSIS_KAS_SAVE=1` links the pair, waits `SaveAfterLinkSeconds` (1 s), writes `FlightSaveService.Quicksave` to the temp `-saves` (`SavesFolder`, set in `Boot.cs`), then ends.
- `PERIAPSIS_KAS_RESUME=1` starts resumed (`StartResumed`) and logs every provider part with its flight id and vessel (`LogResumed`, the `kas-resume:` lines).
- Combined with `PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60 PERIAPSIS_KAS_STRUT_PORT=<m>` for the tow bar, or `PERIAPSIS_KAS_ORBIT=1` for the winch pair (`-site orbit`).

## Open

- The tow bar at a 2.0 m port: `Cannot create joint` at the first step on resume, no sim link, no host joint. The same save at 1.2 m restores.
  Measured since (second pass, run r11): the log hook is not dropping text. KAS calls `HostedDebugLog.Error(part, "Cannot create joint:")` with no
  arguments, so the warning has nothing after the colon, and `RuntimeLogHandler.LogFormat` formats its arguments correctly. The saved
  `persistedLinkLength` is 1.453 m (the 1.2 m save: 0.868 m), inside the tow bar's range, so the refusal is not a plain length check. At save the pair
  was 2.284 m apart (1.268 m in the working case). The strut check's FAILS line names no KAS reason: on resume it makes no link attempt, so KAS's
  `CheckBasicLinkConditions`/`CheckCanLinkTo` are never read. Next: on the resume path call those checks on the restored source and port (the `Call(...)`
  block of the "refused by KAS" log in `KasCableCheck.cs`) and log their reasons; then compare the restored ends' facing (up/forward) with the save's.
- A save written before the flight id was kept: not measured (no such save exists in the workshop); the known-bugs sentence stays.

## Checks

- Quick tier: see the report (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`).
- `godot/Periapsis.Godot.csproj`: 0 errors, 0 warnings (`--no-incremental`).
- `modhost/Tests/Periapsis.ModHost.Native.Tests.csproj`: builds, 0 errors.
- The temporary diagnostic tests were removed before the commit.
