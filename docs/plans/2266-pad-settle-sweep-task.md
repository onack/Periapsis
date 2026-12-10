# 2266 task: sweep every stock craft on the pad and runway

1. Test: `tests/Periapsis.Sim.Tests/PadSettleSweepTests.cs` (install-backed, `Tier=Install`). Spawns each `Ships/VAB` craft on the pad and each
   `Ships/SPH` craft on the runway through `FlightSessionBootstrap.Create`, attaches the launch-site collision world as the head does (pad
   tier 3), steps 30 s at 30 Hz with no input, and writes one CSV row per craft to `PERIAPSIS_PAD_SWEEP_OUT`. Optional:
   `PERIAPSIS_PAD_SWEEP_ONLY` (comma-separated craft names) and `PERIAPSIS_PAD_SWEEP_TRACE=1` (a line every second).
2. Run: `PERIAPSIS_KSP_INSTALL=<stock install> PERIAPSIS_PAD_SWEEP_OUT=<fresh folder>/sweep.csv dotnet test ... --filter PadSettleSweepTests`.
3. Result and cause: `2266-pad-settle-sweep.md`.
4. Product: unchanged. The flat-pad switch tried for the control was removed again.
5. Known bugs: the open tip-over entry (P2) in `docs/plans/known-bugs.md`.
