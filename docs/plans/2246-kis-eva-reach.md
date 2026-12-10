# Plan 2246: the KIS container window with the kerbal in reach (`-mods-kis-gui` layout)

**Status:** done on branch `2246-kis-eva-reach` (from `origin/main` ab05e9c8). Not pushed. The 7.6 m was the harness layout; the sim's EVA placement is correct.

## Problem

Plan 2243 found that KIS closes a container's window when no pick-up of the kerbal outside is within its 3 m reach of the container. In the `-mods-kis-gui` sweep the kerbal stood 7.6 m from the container. The question was whether that distance comes from the harness layout or from where our Go EVA puts the person (the original puts the person just outside the hatch, about 1 m off the hull).

## What was measured

All runs: `-harness editor-part-mods -install C:/tmp/ksp-modtest-copy -mods KIS -mods-part-sweep 1 -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench -mods-kis-gui -sun-elevation 70`, `PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_QUALITY=0`, `--max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, temporary `-saves`, `-content-settings`, `-game-settings`. Reports are in `C:\tmp\w2246-run\rN\out\harness-editor-part-mods.json`.

| Run | Layout | Person to hatch | Person to container centre | KIS reach (squared, limit 9) | Window |
|---|---|---|---|---|---|
| r1 | as main | (wrong pod read, see r5) | (same) | 56.54 (7.5 m to the collider) | 41 slots, passed |
| r2 | as main, read at the Go EVA instant | **0.13 m** | **10.02 m** | 56.54 | 41 slots, passed |
| r3, r4 | EVA pod turned and moved, ring copy still crewed | 0.13 m | 10.02 m | 56.5 | unchanged: the crewed pod was not the moved one |
| r5 | as r4, with pose logging | 0.13 m | 10.02 m | (not read) | the pose line: crewed pod at (5, 0, 0), container at (-5, 0, 0) |
| r6 | fixed layout (below) | **0.13 m** | **3.20 m** | **1.957 (1.40 m to the collider)** | 41 slots, passed |

1. The EVA placement is right. At the instant of Go EVA the person is 0.13 m from the hatch the sim computes (`HatchPoint`, the part's hatch of the airlock table). The person does not stand at the pod's far side.
2. The 10.02 m is the layout. The crewed pod was the ring's copy of `mk1pod_v2` (the sweep's first ring slot, 0 degrees, the one the launch seats), and the container was on the ring's other side (180 degrees, (-5, 0, 0)). Two parts on a 5 m ring are 10 m apart across the core. KIS measures the container's collider surface, 2.5 m nearer than its centre, at 7.5 m (the 7.6 m of plan 2243).
3. Earlier reads were wrong. The first version read the craft one second before the person was placed. The pad turns with the body (r1 showed 198 m), so the placement is read at the same instant now (`eva distances at Go EVA`).
4. The first fix attempt (r3, r4: the EVA pod moved to 225 degrees and turned) did nothing, because the launch seats the person in the ring copy, not the EVA pod. r5's pose line showed it.

## Change

- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`, the sweep's ring (`-mods-kis-gui` only): the ring copy of the EVA pod is not placed; its slot stays empty, so the EVA pod is the only pod with a seat.
- The EVA pod goes 45 degrees round the ring from the container (225 degrees; the container is at 180) and is turned 180 degrees about Y. With the turn the hatch's outward direction is (-0.39, 0.39, 0.84) in the assembly frame and the hatch lies 3.30 m from the container's centre (r6), so the person stands in reach.
- Read-only additions to the GUI flow: the layout and the person's distances at the Go EVA instant (`eva layout`, `eva distances at Go EVA`), and the screenshot `kis-container-window-eva.png` after the container window's check.
- No product code changed (`sim/`, `modhost/`, `godot/Scripts` outside the harness are untouched).

## Verification

- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors.
- r6 (above): the person 0.13 m from the hatch and 1.40 m from the container's collider (KIS's own reach rule, 1.957 against 9); the window draws 41 slot candidates; the run passed.
- Screenshot: `C:\tmp\w2246-run\r6\out\kis-container-window-eva.png`. The container window (ILC-18k Container, with the wrench in slot 0) and the kerbal's window (Tamon Glenton, Pilot, "Remove Helmet") are drawn; the person is outside.
- Quick tier: see the task doc's Check.

## Not covered

- The GUI flow still opens the container's window before Go EVA (plan 1962's diagnostic), so the window was open before the kerbal left and KIS's 0.5 s reach coroutine never started (it returns while the container's vessel is the active one). The reach is measured and is inside 3 m, so the picture is right, but the close rule is not exercised post-EVA. The owner's question (the original's distance) is still open.
- The ring's copy of the pod is no longer in the `-mods-kis-gui` sweep, so its own part presses (control from here, transfer, lights, rename, science, which plan 2232's full configuration pressed) do not run in that mode. Plan 2232's open backpack item may be affected; not measured.
