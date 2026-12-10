# 2245: a KAS winch pair in orbit, through a rails trip

**Status:** diagnosis and harness case done; the link's rails trip is measured, and what it shows is a sim gap (a linked neighbour in orbit does not
pull), not a link fault. Branch `2245-kas-link-real-rails`, uncommitted until the owner asks; not pushed.
**Fixes:** the known-bugs KAS entry's "no harness scenario reaches that path" sentence (plan 2244's open item): a harness case now reaches the
rails path with a linked pair. The entry is narrowed to the three open findings below (its old sentence is deleted).

## Goal

A KAS link (here the winch's cable) between two craft in one orbit goes through a rails warp and back with its state intact: the link stays, its host
joints stay, nothing breaks, the separation is what the orbit gives, and the parts get the pack messages the original gives.

## Problem

Plan 2244 added `OnPartPack`/`OnPartUnpack` for a vessel that goes on rails inside the load range, but its round trip used a landed pad craft, which is
held under warp and never goes on rails. Nothing measured a link across a rails trip.

## Harness case (`-harness kas-cable`, `PERIAPSIS_KAS_ORBIT=1`, `PERIAPSIS_KAS_ROUNDTRIP=1`)

- The controlled craft is a probe core with a winch (`KAS_W1`) hung 1 m below it (`WriteOrbitWinchCraft`), started with `-site orbit` (100 km).
- The port (a probe core with `KAS_JS1`) is added in the same orbit 4.0 m ahead along the track (`AddOrbitPort`: its mean anomaly is the controlled
  craft's now plus 4 m of arc, same semi-major axis), so the pair keeps 4.0 m on Kepler motion.
- The link is made at 6 s (`LinkToTarget`, KAS's own API, the cable target).
- The round trip: rails warp at 100x (clamp grants 50x) for 60 game seconds, back to 1x, then 15 s more at 1x (`kas-roundtrip` lines).
- The drift: the port's elements move it to 12 m apart after the round trip (`DriftPortInOrbit`, replacing its record; the rope is 4.19 m, so it is
  stretched), and the state is logged every 0.5 s (`kas-drift`).
- The pad's yank and the scripted pulls are skipped in orbit (their held point is a pad point).

## Measurements

Runs 6 and 7 (`C:/tmp/w2245-run6`, `C:/tmp/w2245-run7`, each with `godot.log` and `harness-kas-cable.json`; run 5 is the same case without
the pack-change diagnostics, run 4 the strut's refusal in orbit):

| Phase | Session links | Rest | Host joints | Broken | Apart | Pack / unpack sent |
|---|---|---|---|---|---|---|
| Linked at 6 s | 1 | 4.190 m | 1 | 0 | 4.000 m | 1 / 0 |
| Rails warp 100x (50x granted), 60 game s on rails | 1 | 4.190 m | 1 | 0 | 4.000 m | 1 / 0 |
| 15 s at 1x after the warp | 1 | 4.190 m | 1 | 0 | 4.000 m | 1 / 0 |
| Drifted to 12 m, 26 s after | 1 | 4.190 m | 1 | 0 | 12.000 m | 1 / 0 |

- Both craft were on rails from the start in orbit at 1x (the controlled craft too: `mode Rails` at 8 s), so the "trip" is a rails-to-rails
  pass: the pair's separation is exact Kepler (4.000 m held through 60 game seconds).
- Nothing broke, no joint was lost, and the link stayed in the session's list through the warp.
- After the drift (12 m against a 4.19 m rope) the controlled craft stayed on rails and the pair did not move together (12.000 m at every sample to
  t 49.8 s). Nothing pulled the pair.
- Pack messages: run 7's log names the one message: `067343 OnPartPack parts 1` (the port's pack, at its first step). The controlled craft's winch
  got no pack message in the run.
- Control (run 3, on the pad, no orbit): the strut craft (`KAS_TJ1` hung under a probe core) with the port 1.3 m east links at 2 s and holds
  (`kas-strut: HOLDS`, apart 1.286 m, rest 1.300 m). The winch pair was not run on the pad.
- Strut in orbit: `KAS_TJ1` with the port 1.3 m along track is refused (`LinkToTarget` False). KAS's own check for the strut target gives an empty
  reason list and `CheckCanLinkTo` False (no reason string), so the refusal is the strut's angle check against an along-track port, not a link type
  (its cable and hose targets say "Incompatible target link type", which is the port's other two target modules).

## Cause of the orbit pair not pulling

- `DemoFreePlaySession.ApplyVesselLinks` solves a link only when both ends are free (in physics) or held on the ground; a rails end is skipped
  (`TryLinkEnd` false, `continue`). A neighbour is on rails unless it is in `_unpacked`, which crash, debris, drops and EVA set, not a linked craft.
  So in orbit a linked pair never has a force on it.
- The rails-to-physics entry for a stretched link (`VesselLinkStretchedFor`, `StepPowered`) puts the controlled craft in physics, but a coasting
  physics craft hands straight back to rails (`TryHandoffToRails`, which ignores the stretch), and the port is still rails, so the pull cannot act.
- The original keeps a pair within the loaded range unpacked and pulls it together [P: the owner's game is not run here]. Fixing it means the sim
  unpacks a neighbour linked to a physics vessel: a change to the sim's neighbour model, not to the link or the pack messages. Left open.

## Changes

| File | Change | Why |
|---|---|---|
| `godot/Scripts/Harness/Flight/KasCableCheck.cs` | `OrbitMode`, `WriteOrbitWinchCraft`, `AddOrbitPort`, `DriftPortInOrbit`, the orbit link time (6 s), the scripted pulls skipped in orbit, the round trip for orbit too, the 1x physics wait (`RoundTripPhysicsWaitSeconds`), the drift log, the refusal log's link types and held flags | the harness case and its measurements |
| `godot/Scripts/Boot.cs` | the orbit craft is written when `OrbitMode` | the controlled craft is the winch craft |
| `modhost/Runtime/NativeModuleProvider.PackState.cs` | `PackMessagesSent`, `UnpackMessagesSent`, `PackChangeLog`; a change for a vessel with no parts is reported again next step (`ReportAgain`) | the counts the harness reads; a part made after its vessel's change gets the message at the next step, as plan 2244 intended |
| `modhost/Tests/PackStateTests.cs` | `A_change_with_no_parts_to_send_to_is_reported_again_next_step` | the protocol of `ReportAgain` |

The `ReportAgain` change is not shown to matter in the harness: the port's pack was sent at its first step (one part existed then). It stays because
it is the rule plan 2244 states; it is not measured here.

## Verification

- `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter PackStateTests`: 6 passed (the new test included).
- Harness: runs 5 to 7 (`PERIAPSIS_KAS_ORBIT=1 PERIAPSIS_KAS_ROUNDTRIP=1 -site orbit -mods KAS`, the mod set `C:/tmp/ksp-modtest-copy`), numbers above.
- Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1406 passed; ModHost.Native 688 passed, 8 skipped; Sim 6384
  passed, 1 skipped; 0 failed.

## Not done

- The save-and-resume case of the known-bugs KAS entry: not cheap to set up (a save of an orbit pair), not run.
- Any sim change to the neighbour's physics (the cause above).
- The controlled craft's pack path: the provider did not see its state change in the run (the views for the controlled craft in rails frames, see
  known-bugs). Not diagnosed further.
- Strut in orbit: needs the port placed on the strut's axis (a radial or normal offset), not along the track. Not tried.
