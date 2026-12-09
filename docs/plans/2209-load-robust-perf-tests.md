# Plan 2209: two perf tests that failed under machine load

**Branch:** `2209-load-robust-perf-tests`. No task doc (two test files, one stage).

## Problem

Two Sim tests failed in full-suite runs on a loaded machine, though each passed alone:

1. `LargeCraft401Tests.FrameProfiler_logs_a_slow_frame_with_its_largest_scopes_after_the_warm_up` (plan 401). The hitch threshold was 30 ms of wall time and was live for every frame in the test: the warm-up loop, the slow frame, and a quick frame after it. A 36 ms stall of a loaded machine in either of the quick frames logged a second hitch, and `Assert.Empty`/`Assert.Single` failed.
2. `RoboticsPerf469Tests.The_installs_6_robotics_crafts_cost_per_step_idle_moving_spinning_and_with_the_KAL_playing` (plan 469, 44 s). Its only cost bound was `KAL alone < 0.1 ms` as an absolute wall-clock figure. Measured here under load: 0.1085 ms on Butterfly Rover, whose step core was 10.2 ms (the KAL is about 1 % of the step).

## Change

**Profiler test (1).** The threshold is out of reach (1e9 ms) for every frame except the one the test makes slow:

- the warm-up loop runs at the unreachable threshold, so no warm-up frame can log;
- the threshold drops to 30 ms only for the slow frame, `Thread.Sleep(80)` plus 70 ms of added scope time, so its wall time is at least 80 ms by construction and must be logged (the largest-first order is still asserted);
- the frame after it runs at the unreachable threshold again and must not add a hitch.

The assertion of the test is unchanged in meaning: a frame over the threshold is logged with its largest scopes first, after the warm-up. What is no longer asserted is how long an ordinary frame takes on this machine.

**Robotics cost test (2).** The absolute KAL bound is replaced by a share of the same run's step core, read from the same profile (`rob.kals` over `sim.stepcore`, both per step, both measured in one `Profile` window). Load slows both alike. Bound: the KAL is under 5 % of the step core. A KAL that rebuilt the craft or scanned its parts every step would cost milliseconds, several percent of a 10 ms step, and fail. The bound is about four to five times the measured share (0.3 to 1.3 % in the runs below), so it does not trip on noise. It is also guarded: the test fails if no `sim.stepcore` scope was recorded, so a renamed scope cannot make the share read as zero.

What this does not catch: a KAL regression below about 5 % of a step (a 0.3 ms overhead on a 6 ms step is missed). That size is visible in the printed profile line (`KAL alone ... of a ... step core`) and is for a reviewer to read, not for the assertion.

The other asserts of the two classes (zero-work and cache-equality checks, the 20-hinge and rotor bounds) are unchanged. They were not among the failures and the plan does not widen them.

## Outcome

Build: `dotnet build Periapsis.sln --no-incremental`, 0 warnings, 0 errors.

Targeted runs (`RoboticsPerf469Tests` and `LargeCraft401Tests`, install-backed, `PERIAPSIS_KSP_INSTALL` set to the stock install), 13 tests per run:

| Run | Result | KAL share of step core, five KAL scenarios |
|---|---|---|
| 1 | 13 passed | 0.3 %, 0.8 %, 1.0 %, 1.1 %, 0.8 % |
| 2 | 13 passed | 0.4 %, 0.8 %, 0.9 %, 1.3 %, 0.7 % |

The baseline (before the change, same machine and load class) failed the robotics test at `KAL 0.1085 ms` against the 0.1 ms bound, and passed the profiler test in its run; the profiler failure was a load-dependent stall that the run did not hit, so its before/after is by construction, not by a captured failure.

Quick tier: see the result line in the hand-back report.

## Test-run notes

Machine load during the runs: other agents' test hosts and Godot runs on the same machine. The step core itself ranged 1.8 to 20 ms across scenarios and runs, which is the reason for a ratio.
