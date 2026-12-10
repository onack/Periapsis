# 2257: a KAS tow bar at a 2.0 m port restores on resume

**Status:** fixed on branch `2257-kas-towbar-resume-2m`, committed on the branch, not pushed. Closes the open item of plan 2254 (the tow bar at a 2.0 m port).
**Fixes:** the known-bugs KAS entry's sentence "A tow bar resumed with its port 2.0 m away logs `Cannot create joint`..." (deleted; the 2.0 m case restores).

## Goal

A tow bar (`KAS_TB60`) linked to a port 2.0 m away comes back linked when its flight is resumed, with the same length it had, as the 1.2 m tow bar and the orbit winch pair do.

## Problem

Plan 2254 measured the resume of a tow bar at a 2.0 m port: the save holds the link (session rest 2.000 m), the resume restores no link (session links 0, host joints 0), and
KAS logs `Cannot create joint:` at the first step. Plan 2254 ruled out the placement: the restored ends are where the save had them.

The refused condition (this plan, from KAS's own checks run on the restored source and port, `KasCableCheck.KasRefusalReasons`, logged by `LogLinkEnds`):
on the restored pair, the check that passes for the 1.2 m pair (no flag set) fails for the 2.0 m pair. The two ends are 1.995 m apart on resume, and the tow bar's
range is 0.78 to 1.68 m. The 2.0 m pair was 1.655 m apart when it was linked (accepted), and was 1.995 m apart at the save. The ends were pulled apart while linked.

Cause (`sim/Presentation/DemoFreePlaySession.VesselLinks.cs`, `IExternalVesselLinks.Link`): a rigid link tied to parts with no rest length given takes its rest from
`LinkVessels`, the distance between the two vessels' centres of mass (`TryVesselInertialPosition`). The solver (`VesselTether.Solve`) holds the two part anchors (the centre
plus each part's offset, `LinkAnchorOffset`) at that rest. The centres of the 2.0 m pair were 2.000 m apart, but the tow bar's ends were 1.655 m apart, so the solver
pulled the ends out to 2.000 m. KAS accepted the link at 1.655 m and refused the joint at 1.995 m on resume. The 1.2 m pair had the same error (rest 1.200 m, ends 1.07 m),
and its ends went to 1.23 m (the save) and resumed inside the range.

## Solution

- A rigid link tied to parts (both part ids given) with a rest length of zero or less takes as its rest the distance between its two anchors now, not between the
  vessels' centres. `AnchoredDistance` computes it from the same centres and part offsets the solver uses. Only `TetherKind.Rigid`: a rope keeps the centres (its winch
  case passes its cable length, and no rope symptom was measured).
- Saves written after the fix carry the bar's real length (2.0 m pair: rest 1.671 m; 1.2 m pair: rest 1.085 m). A save written before it still holds the centres' rest and
  restores as it did (no save compatibility is kept, per the owner's note).
- The KAS checks and their log stay in the harness (`KasCableCheck.KasRefusalReasons`, shared by the strut refusal and the new `kas-ends` lines at save and resume).

## File Changes Summary

| File | Change | Rationale |
|------|--------|-----------|
| `sim/Presentation/DemoFreePlaySession.VesselLinks.cs` | Modify | Rigid part-tied link with no rest takes the anchors' distance (`AnchoredDistance`) |
| `godot/Scripts/Harness/Flight/KasCableCheck.cs` | Modify | The KAS check block moved into `KasRefusalReasons` (instance method, shared) |
| `godot/Scripts/Harness/Flight/KasCableCheck.SaveResume.cs` | Modify | `LogLinkEnds` at the save and the resume: both ends' places and KAS's checks |

## Implementation Order

1. Log the KAS checks and the ends at the save and at the resume (harness only). Run the 2.0 m pair: the restored ends equal the save's; the refusal is the ends' distance.
2. Measure the drift: the 2.0 m pair's ends 1.655 m apart at the link, 1.995 m at the save; the link's rest 2.000 m is the vessels' centres.
3. Measure the link's rest against the anchor distance; fix the rigid case.
4. Repeat the three cases.

## Verification

Harness, `-harness kas-cable` with `-mods KAS -install C:/tmp/ksp-modtest-copy`, `PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30`, a fresh `-saves` per launch
(the resume copies the save's `saves` folder). Save with `PERIAPSIS_KAS_SAVE=1`, resume with `PERIAPSIS_KAS_RESUME=1`.

| Case | Before (plan 2254) | After this plan |
|---|---|---|
| Tow bar, port 2.0 m (`PERIAPSIS_KAS_STRUT_PORT=2.0`) | links 0 on resume, host joints 0, `Cannot create joint` | links 1 (rest 1.671 m), host joints 3, 0 `Cannot create joint`, strut HOLDS (apart 2.179 m, rest 1.671 m, yanked to 3.0 m, links 1) |
| Tow bar, port 1.2 m | restores, rest 1.268 m | restores, links 1, host joints 3, rest 1.085 m, strut HOLDS (apart 1.689 m) |
| Winch pair in orbit (`-site orbit`, `PERIAPSIS_KAS_ORBIT=1`) | restores, rest 4.190 m, host joints 1 | restores, rest 4.190 m, host joints 1, apart 4.000 m (unchanged: a rope) |

Tests: quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: Data 1064, Sim 5471, ModHost 690 (8 skipped), all three `Passed!`.
The install-backed KAS tests (`FullyQualifiedName~KasFromDllTests`, against the shared copy) are the run in the report.

## Open

- A save written before this fix keeps its centre-measured rest (the 2.0 m pair restores there only if its ends stayed inside the range; no such save is measured).
- A rope between two parts with no rest given still measures its rest between the centres. No symptom was measured; it is not changed here.
