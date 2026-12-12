# Plan 2310: KAS links carry the joint's twist limit and the craft's live inertia

**Branch:** `2310-kas-twist-and-live-inertia` (from `origin/main`), committed on the branch, not pushed.
**Fixes:** the known-bugs KAS entry's sentences "A joint's twist limit (its angular X axis, limited) is not simulated: ... and the cone takes the twist free",
and "read when the link is made (a craft that burns fuel or loses parts keeps the inertia it had)". The entry keeps the scalar-inertia caveat (one scalar, not a
tensor), the same-craft joint, the drive springs and the winch cable.

## Goal (owner approval 2026-12-12: "implement it as close as you can" to how KAS links behave in the original game)

1. **Twist limit.** The joint's angular X limit (low and high, and its spring and damper when set) is enforced between two linked craft about the link axis, as the
   cone (Y and Z) and the locked axes are. A locked angular X locks the twist.
2. **Live inertia.** Each craft's spin inertia follows its current mass and parts (fuel burned, parts lost), read through the session's mass caches, not summed per part
   every step.
3. **Coupling mode.** Check whether KAS's coupling (the docked link mode) merges the two craft into one vessel as the original does, and if not, make it or record what is missing.

Out of scope: flexing joints inside one craft (the craft is one rigid body; the design decision of plan 2302 stands).

## 1. Twist limit: what was there and what is new

Before this plan the link's angular solver (`sim/Physics/VesselAngularLink.cs`, plan 2305) held the cone and the locked axes. A locked angular X was already a locked
axis (`AngularOf` adds the X axis when `angularXMotion` is Locked), so a locked twist was held before this plan. What was missing is a limited X (`Limited` with
`lowAngularXLimit` and `highAngularXLimit`).

Approach:

- The twist is the swing-twist angle of the relative rotation since the link was made (`RestRelative`), about the link's direction. The direction is the bisector of the
  two ends' link axes (at rest both are the link's direction, so the bisector is the joint's X).
- Past the high bound, or below the low bound, a one-sided couple (the same `Couple` the cone uses) brings the excursion back within the tick. Hard by default.
- A spring (N m/rad) and damper (N m s/rad) make it soft: only past the bound, with the implicit solve of the outward rate
  `v' = (v - w·dt·k·x) / (1 + w·dt·(c + dt·k))`, the same form as `VesselTether`'s soft link.
- Joints read it in `TwistOf` (`modhost/Runtime/NativeModuleProvider.Joints.cs`): a limit exists only when X is `Limited` and the bounds are not both zero (as a zero cone is
  none). A bridge (KAS's telescopic joint, a connector between two parts) takes the looser bounds of its two joints when both limit X.

The probe table of plan 2302 (KAS 1.12) has `KAS_TJ2` with X free, `KAS_TJ1` with every axis locked, and `KAS_PCB1` and `KAS_RTS1` free in angle. So no KAS joint
probed has a limited X: the twist limit reads as none for every KAS joint. The limit is therefore for other mods' joints, and it is tested on the sim fixture and checked on
the KAS joints for "no twist limit" (not a new hold).

**Unit assumption [H].** The spring's unit is taken as torque per radian (N m/rad, N m s/rad). Unity's soft joint limit units are not probed; no KAS joint sets one.

## 2. Live inertia

Before: `SetLinkAngular` read `MomentOfInertia.Compute` once and stored it on the link (`InertiaA`, `InertiaB`); a craft that burned fuel kept the old value.

After: `DemoFreePlaySession.LinkInertiaOf(index)` reads the inertia each tick at the vessel's current parts:

- the primary vessel: `MassOf(parts).Inertia` (plan 476's held sums, which follow the fuel burn and the lost parts; the same scalar attitude dynamics use);
- another vessel: `MomentOfInertia.Compute` once per part list, kept in a `ConditionalWeakTable` keyed by the list. A changed mass replaces the list (the flight's rule), so the
  sum is taken again only then.

The floor of 0.1 kg m² is kept as before. `LinkAngularEnd` reads it per tick (O(1) when nothing changed).

## 3. Coupling mode (KAS "docked" link)

Checked in the KAS 1.12 DLL (`KAS.dll` strings, and the modhost tests that already exist):

- The link mode button `ToggleVesselsDockModeEvent` shows "Link mode: DOCKED" or "UNDOCKED" (`KasFromDllTests.AttachByClick`). In DOCKED mode the two craft are one vessel.
- `Kas_eva_docked_attach_is_restored_when_the_flight_is_resumed` (plan 2254/2257 resume tests) asserts that the docked attach is one vessel of five parts, saved and resumed.
- The merge goes through the stand-in's `Part.Couple` (`PeriapsisCoupled`, plan 2120), which the flight already answers by merging the vessels.

So item 3 already holds: KAS's docked mode merges the craft into one vessel, as the original's docking does. Nothing was changed for it. Undocked links stay two vessels joined
by the link (plans 2126 and 2305).

## Changes

| File | Change |
|---|---|
| `sim/Physics/VesselAngularLink.cs` | Twist limit (`Twist`, `LimitTwist`, `TwistLowRadians`, `TwistHighRadians`, `TwistSpring`, `TwistDamping`, `HasTwistLimit`); constructor takes the twist as optional parameters |
| `sim/World/ExternalModules.cs` | `IExternalVesselLinks.SetLinkAngular` takes the twist bounds, spring and damper (defaults: none) |
| `sim/Presentation/DemoFreePlaySession.VesselLinks.cs` | `SetLinkAngular` builds the twist; `InertiaA`/`InertiaB` removed; `LinkInertiaOf` (public, live); `LinkAngularEnd` reads the inertia per tick |
| `modhost/Runtime/NativeModuleProvider.VesselLinks.cs` | `LinkSpec` carries the twist; `SameSpec` compares it; `SyncVesselLinks` passes it; `WithBridgeCone` takes the twist of a bridge |
| `modhost/Runtime/NativeModuleProvider.Joints.cs` | `TwistOf` (X limit, spring, damper); `WithAngular` adds it |
| `tests/Periapsis.Sim.Tests/VesselAngularLinkTests.cs` | 6 new: twist held (high side, low side), locked twist holds, stiff soft limit = hard, soft limit goes further past than hard |
| `tests/Periapsis.Sim.Tests/VesselLinkTests.cs` | 1 new: the link's inertia doubles when the linked craft's mass doubles |
| `modhost/Tests/KasFromDllTests.Joints.cs` | the strut (locked X) and the telescopic joint (X free) assert `HasTwistLimit` is false |
| `docs/plans/known-bugs.md` | the KAS entry: the solved sentences deleted, the heading names plan 2310 |

## Tests

- Sim, targeted: `VesselAngularLinkTests`, `VesselLinkTests`, `VesselTetherTests` 40 of 40 pass (the 7 new tests among them).
- ModHost, targeted: `KasFromDllTests` with `VesselLinkBridgeTests` 53 of 53 pass against a private copy of the modded install (no skips).
- Quick tier: Data 1067 of 1067; Sim 5524 of 5524; ModHost.Native 759 of 759 (0 skipped). Three `Passed!` lines from the solution run and the native project.
- Godot head: `dotnet build godot/Periapsis.Godot.csproj --no-incremental`, 0 warnings, 0 errors.

Test debugging note: the first version of the twist tests had the sign of the spin backwards (a body spinning +X twists the relative rotation negative). The solver was right; the test was fixed to choose the spin that drives each bound.

## Outcome

- Twist limit: a limited angular X is held between two craft about the link axis, hard by default and soft with a spring. Tested on the sim fixture (high and low bound, a stiff soft limit equals the hard one, a soft limit lets the twist go further past than a hard one). A locked X holds the twist at rest (within one tick's turn, against 4 rad that an unlocked spin would reach in 60 ticks).
- KAS joints: none of the probed joints sets a limited X (`KAS_TJ1` locks it, `KAS_TJ2` and the others leave it free), so for KAS the twist is unchanged in practice; the limit matters for other mods' joints. Not measured in a flight.
- Live inertia: a linked craft's inertia doubles when its mass doubles (test: ratio within 1e-6 of 2). The primary reads its held sums, a neighbour its part list's sum cached by list.
- Coupling mode: already merges the craft (KAS DOCKED mode, one vessel of five parts, resume test), through `Part.Couple`. Nothing changed.
- Open, recorded in the known-bugs entry: the twist spring's unit (torque per radian) is assumed, and no KAS joint sets one.
- Not verified: a dynamic KAS swing with a real twist limit (no probed KAS joint has one); a harness flight run; the spring unit against Unity.
