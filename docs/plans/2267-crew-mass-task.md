# Plan 2267 task: crew mass against the owner's reference

Plan: `docs/plans/2267-crew-mass.md`.

## Files

- `tests/Periapsis.Sim.Tests/KerbalMassReferenceTests.cs`: new, install-backed (`Tier=Install`). Asserts the install's `kerbalCrewMass` (45 kg), `perCommandSeatReduction` (94 kg) and `EvaMotion.DryMassKg` (94 kg), and the seated rule for Mark1Cockpit, mk1-3pod, crewCabin and Large_Crewed_Lab.
- `docs/plans/2267-crew-mass.md`, this file, `docs/plans/owner-test-list.md` (one item).

## Steps done

1. Read AGENTS.md and plan 2236; read `Physics.cfg` keys (`kerbalCrewMass`, `perSeatReduction`, `perCommandSeatReduction`).
2. Traced the sim's crew mass (`DemoFreePlaySession.CrewMass.cs`, `VesselEditor.CrewMassKgByEntry`, `PartCrewCapacity`) and the EVA mass (`EvaMotion.DryMassKg`).
3. Checked the install's crewable parts (`CrewCapacity`): Mark1Cockpit 1, mk1-3pod 3, crewCabin 4, Large_Crewed_Lab 2.
4. Added the install test; ran `CrewMass471Tests`, `EvaMotionTests` and the new class: 14 passed.

## Left

- EVA without jetpack or parachute (45 kg): not representable (no removable pack). Needs a feature decision.
- Whether the 94 kg includes the jetpack's propellant (ours: no; full tank 119 kg). Owner test list.
- Editor and flight readout text not measured with the Godot harness.
