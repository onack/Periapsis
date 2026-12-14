# Plan 2349: the hub check's sun-button bound uses the home body's day, not the stock one

**Status:** implemented, not committed to main (see Outcome).

## Problem

With a Real Solar System mod set loaded, `-harness hub` fails:
"the sun button must pass less than a solar day of time, it passed 78194 s" (run `C:\tmp\2332o-out-2`).

## Diagnosis

Not a game bug. The same run's JSON has `morningText = "08:00"`: the sun button reached the next local morning
exactly as designed. The fresh world started at UT 79142 with the sun 30 degrees up (about 10:00 local), so the next
08:00 is about 22 h later on a 24 h home body: 78194 s is less than one solar day (about 86400 s).

The failing line is the harness assertion, which hard-codes the stock day:
`godot/Scripts/Harness/Hub/HubCheck.cs:225`

```
Check(passed > 0 && passed <= 21700.0, ...)
```

21700 is the stock home body's 21600 s solar day plus margin. The game side (`DemoFreePlaySession.HubClock.cs`,
`SiteDaylight.NextUtWithSolarDayFraction`) already reads the pad body's own rotation period, so it is right for any day length.

## Fix

1. `sim/Presentation/DemoFreePlaySession.HubClock.cs`: add
   ```csharp
   /// <summary>Plan 2349: the pad body's rotation period in seconds (sidereal; the solar day is within a fraction of a percent of it), or null when it does not rotate.</summary>
   public double? PadRotationPeriodSeconds => World.Bodies.FirstOrDefault(b => b.Id == PadBodyId)?.RotationPeriod;
   ```
   (add `using System.Linq;` if needed; `BodyRecord.RotationPeriod` is `double?`).
2. `godot/Scripts/Harness/Hub/HubCheck.cs:225`: replace `21700.0` with a bound from the body:
   `var dayBound = (session.PadRotationPeriodSeconds ?? 21600.0) * 1.05;` and
   `Check(passed > 0 && passed <= dayBound, $"the sun button must pass less than a solar day of time ({dayBound:F0} s), it passed {passed:F0} s");`
   Also write `_report["morningDayBoundSeconds"] = dayBound;`.
   Stock: 21549.4 x 1.05 = 22627 s (old bound 21700; a solar day is 21600). RSS: 86164 x 1.05 = 90472 s.

## Tests

- `tests/Periapsis.Sim.Tests`: add to the existing hub-clock test class (search `NextPadMorningUniversalTime` in tests) one fast test:
  a session on `TestCraftHelper.TestBodiesText` with a home body given `rotPeriod` 86164 (a 24 h day): `PadRotationPeriodSeconds`
  is 86164 (epsilon compare), and `NextPadMorningUniversalTime() - UniversalTime` is in (0, 86164 x 1.05].
- Harness: `-harness hub` on stock (must still pass) and on an RSS copy (must pass now).

## Outcome

- Stock `-harness hub`: passed. `morningPassedSeconds` 21596.9, `morningDayBoundSeconds` 22626.9 (21549.4 x 1.05), `morningText` 07:59, no failures.
- RSS `-harness hub` (`PERIAPSIS_MODHOST_NATIVE=1`, private copy of the RSS install, mods from `2332o-mods.txt`): the morning check passes. `morningPassedSeconds` 78194.0, `morningDayBoundSeconds` 90472.3 (86164 x 1.05), `morningText` 08:00, and no "sun button" failure.
- The RSS hub run still fails later, on the same reason in both attempts: "launch refused before loading: Kerbal X ... Missing parts: liquidEngine2, liquidEngine2-2_v2". The pad pick, the flight hand-off and the runway picker then fail. That is not part of this plan.
- A first RSS attempt ended with exit 127 after the same refusal and wrote no JSON; the rerun with a fresh folder exited 1 and wrote the JSON above.
- Test: `The_sun_button_morning_is_within_one_day_of_a_24_hour_home_body` in `TimeOfDayLoad366Tests` (the hub-clock tests live there; no test class named for the hub clock exists). Quick tier: three `Passed!` lines. Build of `Periapsis.sln` and `godot/Periapsis.Godot.csproj`: 0 warnings.
