# Plan 2267: crew mass against the owner's reference

**Status:** branch `2267-crew-mass` (from `origin/main`), committed on the branch, not pushed or merged. Test added; no sim change, because the sim already matches the install and the owner's reference wherever the EVA person can be measured.

## Owner observation (2026-12-10)

Reference from the original game's wiki, given by the owner:

- A crew member in an EVA suit without jetpack or parachute weighs **45.0 kg**.
- With parachute and jetpack, **94 kg**.
- Seated in a command pod, a crew cabin or the science lab, the crew member **adds mass to that part**.

## What the install says

`Physics.cfg` (install root, keys read by `data/Physics/PhysicsConfig.cs`):

| Key | Value | Comment in the file |
|---|---|---|
| `kerbalCrewMass` | 0.045 t (45 kg) | "The mass of a kerbal when in a part (pod, lander can, etc). Independent of Kerbal EVA mass, not used on EVA." |
| `perSeatReduction` | 0.045 t (45 kg) | "per available seat and includes just the kerbal" |
| `perCommandSeatReduction` | 0.094 t (94 kg) | "per available seat and includes the kerbal, parachute and jetpack" |

So the owner's 45 and 94 are the install's `kerbalCrewMass` and `perCommandSeatReduction`, and the jetpack and parachute together are 94 - 45 = 49 kg (derived, [P]: the install gives no separate jetpack or chute mass).

## What Periapsis does

- **Seated person.** `DemoFreePlaySession.CrewMass.cs` and `godot/Scripts/Editor/VesselEditor.cs` (`CrewMassKgByEntry`): each person adds `kerbalCrewMass` (45 kg); every seat takes `perSeatReduction` (45 kg) off the part's config mass, filled or not (plan 475). A full part therefore weighs its config mass, and each person adds 45 kg over an empty seat. `perCommandSeatReduction` is not used on parts (plan 475: the owner's Munsplorer reading, 6,820 m/s with its command seat filled, needs a net 0).
- **EVA person.** `sim/Physics/EvaMotion.cs` `DryMassKg` = 94.0 (plan 2236), the install's `perCommandSeatReduction`. The jetpack's propellant is on top: `PropellantCapacityUnits` 5 times `PropellantKgPerUnit` 5 = 25 kg when full. Nothing in the sim removes the jetpack or the parachute: the parachute has a stowed state (`ParachuteState`) with no mass of its own.
- **Readouts.** The editor's launch mass and dry mass add `CrewMassTonnes` (signed, as above); the flight's physics mass and inventory dry mass are changed by the same `CrewMassKg` (`SyncCrewMass`, `LiveMassRefresh`). KIS's window reads `KerbalEvaMassTonnes` = `EvaMotion.DryMassKg` (plan 2236).

## Comparison

Expected is the owner's reference or the install value. "Before" and "after" are the same because the sim was not changed (see the note on case 1).

| Case | Expected | Ours before | Ours after | Result |
|---|---|---|---|---|
| 1. EVA person, no jetpack, no parachute | 45 kg | 94 kg dry (no way to take the jetpack or chute off) | 94 kg dry | **Differs, not representable.** 49 kg too heavy. Needs a removable-pack feature, not a mass fix. Open. |
| 2. EVA person, jetpack and parachute | 94 kg | 94 kg dry; 119 kg with a full jetpack tank (94 + 25) | 94 kg dry; 119 kg full tank | Dry matches. The full-tank total is 27 % over 94: whether the 94 includes the jetpack's fuel is not in the install ([P]). Open for the owner. |
| 3a. Seated in a command pod (Mark1Cockpit, mk1-3pod) | +45 kg per person over empty; full = config | +45 kg per person (`CrewMass471Tests`, Kerbal X); full = config | same | Matches. |
| 3b. Seated in a crew cabin (Hitchhiker `crewCabin`, 4 seats) | +45 kg per person; full = config | +45 kg per person (generic rule; now asserted for this part) | same | Matches. |
| 3c. Seated in the science lab (`Large_Crewed_Lab`, 2 seats) | +45 kg per person; full = config | +45 kg per person (now asserted) | same | Matches. |
| 4. Editor and flight readouts, crewed vs empty craft | Crewed = empty + 45 kg per person | Editor: `CrewMassTonnes` added to launch and dry mass; flight: `SyncCrewMass`. Delta-v test on Kerbal X and Munsplorer (`CrewMass471Tests`) | same | Matches in code and in the sim tests. Not measured on the editor's readout text in the Godot head (no harness run in this plan). |

## Case 1 in detail

The EVA person always carries the jetpack and its propellant tank, and the parachute. To reach 45 kg the sim would need an EVA state without them (no jetpack thrust, no chute), which is a gameplay feature with its own design questions (where the pack is stored, whether a person without one can still fly). It is not a mass fix, so it is not done here. Recorded as an open item in the plan's Outcome and in the owner test list.

## Tests

- `tests/Periapsis.Sim.Tests/KerbalMassReferenceTests.cs` (install-backed, `Tier=Install`): reads `Physics.cfg` and asserts 45 kg `kerbalCrewMass`, 94 kg `perCommandSeatReduction`, 49 kg between them, and `EvaMotion.DryMassKg` = 94; and for `Mark1Cockpit`, `mk1-3pod`, `crewCabin` and `Large_Crewed_Lab` reads the seats and config mass and asserts a full part weighs its config mass and each person adds 45 kg.
- Existing: `CrewMass471Tests` (seated person, saved vessel, editor delta-v, Kerbal X and Munsplorer), `EvaMotionTests`: all pass.

## Owner checks

See `docs/plans/owner-test-list.md`, item "Crew mass against the reference (plan 2267)".
