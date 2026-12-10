# Task 2272: runway craft settle at spawn

Plan: `2272-runway-craft-settle.md`.

1. `sim/Physics/GearSeating.cs`: add `Lowest(points)`, the seat at pitch zero with the deepest foot on the surface.
   `Solve` stays unchanged.
2. `sim/Presentation/DemoFreePlaySession.cs` `SeatOnGear`: `GearSeating.Solve(...) ?? GearSeating.Lowest(points)`.
   Doc comment states the plan 2272 reason.
3. `tests/Periapsis.Sim.Tests/RunwaySeatFallbackTests.cs`: unit tests of `Lowest` and `Solve` on the ESTOC,
   Satellite and Thunderbird wheel layouts. No install needed.
4. `tests/Periapsis.Sim.Tests/PadSettleSweepTests.cs`: CSV gains final pitch, roll, wheel count and wheels
   touching. Upright rule per the plan.
5. Docs: plan, this task doc, `known-bugs.md` (solved spawn-rise part deleted, tail rest kept),
   `owner-test-list.md` (item narrowed to ESTOC and Zephyr).

Done when the quick tier passes, the install-filtered tests pass with the install set, the godot build has zero
warnings, and the sweep before and after is recorded in the plan.
