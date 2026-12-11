# Plan 2292: the planetary system's start in the modded load (attribution; no product change)

**Status:** branch `2292-planetary-start` (from `origin/main` 3ed5c7d8). Attribution done; **no product fix** (the frame is one mod call that
the head cannot split, and the cost is in the mod's own code, not in our stand-ins). Not pushed.

**Fixes:** none. The known-bugs entry "A modded cold start" keeps the planetary-start bullet, now with its cause located (the Kopernicus
Injector's Awake) and the unattributed part named.

## Question

Plan 2291 found that `Starting the planetary system` is one unit of 23 to 30 s on the main thread, the longest frame of the modded load.
Asked: what does that unit do, and can it be made cheaper, split into `StagedWork` units, or moved to a worker without changing the mods'
message order.

## Answer: what the unit is

The unit is the `PlanetarySystem` step with index 2 of 3 (`NativeModuleProvider.SpawnPSystemSteps`, `modhost/Runtime/NativeModuleProvider.cs`):
`_loader.StartAddons(KSPAddon.Startup.PSystemSpawn)`, then `StartNow` of those addons, then `KopernicusStarLight.AdoptLoaderSun`, then
`PSystemManager.Instance.OnPSystemReady.Fire()`, then the first `AdvanceRoutinesOf`. Measured with probes (below): the whole unit is
`StartAddons`, and `StartAddons` is the Awake of one addon, `Kopernicus.Injector`. The other addon in that startup (ContractConfigurator)
takes 0.2 ms. `StartNow`, the sun adoption and `OnPSystemReady` together take 0.4 to 0.5 s (p2 to p4).

So the candidate named in the brief, Kopernicus body set-up, is right, and it is one mod call: the `Injector` component's Awake runs when
`AddComponent` creates it. It cannot be sliced by `StagedWork` (one call), and it cannot move to a worker (it calls the engine API on the main
thread).

## Attribution (probes, temporary, never committed)

Probes were added to `StartAddons` (per addon, PSystemSpawn only), to the stages of `SpawnPSystemSteps`, to `Texture2D.GetPixels`,
`GetPixels32`, `SetPixels`, `GetPixel`, `GetPixelBilinear`, to the `Object.Instantiate` clone helper, to `Object.FindAll`,
`Object.FindObjectsOfType<T>` and `GameObject.AddComponent` (by type name), and a GC probe (pause time, collection counts) over the stage.
The counters were in a temporary `Probe2292` class; they were removed by reverting the files and deleting the class.

| Run | Injector Awake (ms) | Allocated on main thread (MB) | What the probes show |
|---|---|---|---|
| p2 | 30,244 | 3,429 | `GetPixels32` n=15, 3,015 ms, 1,800 MB; `Instantiate` n=99 31 ms; `SetPixels` n=1 |
| p3 | 28,962 | 3,431 | `GetPixels32` n=15, 2,631 ms; `GetPixel` and `GetPixelBilinear` never called |
| p4 | 28,203 | 3,434 | `AddComponent` n=3,651, 29,436 ms and 3,501 MB, inclusive (it includes the Injector's own Awake); `Object.FindAll` n=13, 20 ms; `GetPixels32` 2,505 ms |
| p5 | 27,583 | 3,431 | per type (inclusive): `Injector` 27,583 ms; `Part` n=1,485 56 ms; `GlobalEVEManager` 232 ms; every other type under 100 ms |
| p6 | 24,694 | 3,433 | GC over the stage: pause 43 ms, gen0 9, gen1 3, gen2 2, managed heap 3,370 MB |

What each line rules out:

- **The 3.4 GB is not the collector.** GC pauses over the whole stage are 43 ms with two gen-2 collections (p6).
- **The components are not the cost.** The Injector adds 3,651 components; apart from the Injector itself, every type totals under 0.3 s
  (p5). `Object.Instantiate` is 30 ms (99 clones) and the search calls are 20 ms.
- **Pixel copies are a real but small share.** The fifteen `GetPixels32` copies take 2.5 to 3.0 s and 1.8 GB (the mod holds the arrays it
  copies, so the copy cannot be avoided by us). `GetPixel` and `GetPixelBilinear` are never called in this path.
- **The rest is unattributed.** About 22 to 25 s of the Injector's Awake is managed work in the mod's own code, outside every stand-in probed
  above. It is not a per-texel read, not a per-component cost, not a scan of the engine's objects, and not GC.

## The step's timing over seven runs (the same product code: `origin/main` 3ed5c7d8, with the probes)

`-harness loading -loading-menu-wait 10`, the 58-mod set (`C:/tmp/w2292-runs/mods.txt`, the mod list of the 2291 seed), `PERIAPSIS_MODHOST_NATIVE=1`,
`PERIAPSIS_MENU_SCENE=on`, `PERIAPSIS_QUALITY=0`, `PERIAPSIS_MOD_START_UNITS=1` (every unit logged). `--audio-driver Dummy`, `--log-file` in each run folder,
fresh `-saves`, `-content-settings`, `-game-settings` per run. No `--max-fps` cap. One launch at a time; plan 2290 ran alternately.

| Run | Build | Planetary unit (ms) | Load ready (ms) | Longest frame (ms) |
|---|---|---|---|---|
| b1 | baseline (`origin/main` detached, early probe) | 27,643 | 110,534 | 27,660 |
| p1 | branch (probes) | 28,980 | 112,816 | 32,719 |
| p2 | branch (probes; exit code 1, harness `passed: true`, cause not found) | 32,525 | 112,503 | 32,533 |
| p3 | branch (probes) | 30,593 | 114,443 | 30,602 |
| p4 | branch (probes) | 29,884 | 109,939 | 29,895 |
| p5 | branch (probes) | 29,071 | 110,610 | 29,077 |
| p6 | branch (probes, GC) | 26,168 | 101,968 | 28,044 |

Mean of the seven planetary units: 29,266 ms (range 26.2 to 32.5 s, a spread of about 24 % of the mean). Mean load ready: 110,402 ms (range
102.0 to 114.4 s). Both spreads are wider than the 15 % noise line, so single runs do not show a 15 % change.

## Changes

None in product code. The branch's diff is the two docs (this file, its task doc) and the known-bugs entry. The probes were removed by
reverting the four `modhost`/stub files and deleting the temporary `Probe2292.cs` (no residue; `git status` clean before the docs).

## Why no A/B

Plan 2292 asks for three alternating baseline and branch runs of a change. There is no change: the branch is `origin/main` with the docs. A
measurement of the same code would show the noise band (above), which the seven runs already give. The frame cannot be cut from the head:
the cost is in the mod's code, and the fixes that would move it (a different order of the mods' calls, or a Kopernicus change) break the
rule "keep the mods' message order unchanged" or are outside this repo.

## What would reduce it (not done)

- Find the unattributed 22 to 25 s. The next probe is a sampler, not a counter: an EventPipe CPU trace of the editor process during the
  step (`dotnet-trace` is not installed here). A stub-level probe is the fallback: `ConfigNode` (`Assembly-CSharp/ConfigNode.cs`) and the
  `Transform` and `Mesh` getters are the next suspects, not measured.
- The 15 `GetPixels32` copies: 2.5 to 3.0 s. They are the mod's own reads of the colour maps; a cheaper copy would need the mod not to hold
  its arrays, which we cannot change. Not worth a change at 9 % of the step.

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental` on the branch: 0 warnings, 0 errors.
- Quick tier: see the task doc (three `Passed!` lines are required).
- No test added: there is no behaviour change to test.

## Open

- The unattributed 22 to 25 s of `Kopernicus.Injector`'s Awake (above). The planetary start is still the longest frame of the modded load.
- The exit code 1 of run p2 (the harness JSON says `passed: true`; the godot log has no error at the end). Not investigated.
- Plan 2291's open items (the 5 s after the hub, the scene's Start pass) are unchanged.
