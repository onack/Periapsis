# Plan 2287: KIS portrait visor (the face shows through the glass)

**Status:** branch `2287-kis-portrait-visor` (from `origin/main`), committed, not pushed or merged.

## Problem

The owner's check (2026-12-11): the person's inventory portrait in KIS shows only the helmet. The original shows the face through a
partly transparent visor. Size and framing are right (plan 2239).

## Cause

The install's visor is the Standard shader in Transparent mode, read from `visor` of the walking figure (`CrewFigureReader`, a
throwaway install-backed dump, removed before the commit):

- `_Mode` 3, `_SrcBlend` 1 (One), `_DstBlend` 10 (OneMinusSrcAlpha), `_ZWrite` 0;
- `_Color` (1, 1, 1, 1), so the see-through comes from the main texture's alpha. Both the male and the female figure agree.

The portrait is not drawn by Unity. It is drawn by `CameraRaster`, the mod host's software rasteriser, and its figure materials are
all `KSP/Bumped`. The rasteriser wrote every textured pixel with alpha 255 and wrote depth, so the visor's glass was an opaque
surface in front of the face. The depth test then hid the face: the face was drawn, and the glass in front of it won the depth test
(the picture before the fix is a dark helmet with no face).

The flight EVA kerbal is a different path (`godot/Scripts/CrewFigureLibrary.cs`, `standardBlended`: alpha transparency for the same
material), and it already shows the face. So the bug was in the portrait path only, not shared with flight.

## Change

- `modhost/Stubs/UnityEngine.CoreModule/CameraRaster.cs`:
  - a material in the transparent render queue (`TransparentQueue` = 3000) is drawn after the opaque renderers (`OpaqueFirst`);
  - a transparent surface is tested against the opaque depth, does not write depth, and is blended over the picture by its alpha
    (`BlendOver`: colour times alpha over what is behind, the picture's alpha accumulates);
  - opaque surfaces are drawn exactly as before.
- `modhost/Runtime/NativeModuleProvider.KerbalFigure.cs`: a figure node whose install material is the Standard shader with `_Mode` 2 or
  more gets render queue 3000 (`IsTransparentFigureNode`). Its colour and texture are the install's own, unchanged.
- `modhost/Tests/CameraRasterTests.cs`: two tests. A transparent surface in front lets the opaque one behind show through; an opaque one
  in front hides a transparent one behind it.

## Verification

Harness, `editor-part-mods` with KIS (`-mods KIS -mods-kis-gui -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench`),
`PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30 --audio-driver Dummy`, fresh temp `-saves`, `-content-settings`, `-game-settings`, a private copy
of the modded install (`C:/tmp/2287-modcopy`, deleted at the end). Sun: the portrait is drawn by the rasteriser with its own light, so the
sun does not change it.

- Before: `C:/tmp/2287-run/base/out/kis-wrench-in-backpack.png`, the portrait is a dark helmet with no face.
- After: `C:/tmp/2287-run/after/out/kis-wrench-in-backpack.png`, the portrait shows the face through the glass (eyes, mouth, a dark tint).
- Enlarged portrait crops (x4): `C:/tmp/2287-run/shots/portrait-base-x4.png` and `C:/tmp/2287-run/shots/portrait-after-x4.png`.
- Flight EVA close-up, sun 80 degrees (`-harness eva -site pad -eva-script ground`, `PERIAPSIS_EVA_CLOSE=1`, `PERIAPSIS_EVA_RADIUS=0.7`):
  `C:/tmp/2287-run/eva2/out/eva-fig-idle.png`. The visor is see-through and the face shows. The flight path is in the Godot head, which this
  branch does not change, so no before run was taken for it; it is the same code as `origin/main`.

Checks:

- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): three `Passed!` lines: ModHost.Native 696 passed, 9 skipped;
  Data 1067 passed; Sim 5475 passed, 0 failed.
- Targeted: `CameraRasterTests` and the figure tests, 15 passed, 2 skipped (install-backed) without the install variable. With
  `PERIAPSIS_KSP_INSTALL` set to the private copy the same filter (KerbalFigure, CameraRaster, Kis) gave 26 passed, 42 skipped, 0 failed; a run
  with `PERIAPSIS_MOD_CORPUS` as well did not finish (about 45 minutes, no output) and was stopped, so the mod-corpus tests are not verified.
- Builds: `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.

## Not done

- The harness EVA run exits 1 at `eva packFlagTexture: FAILED patchFound=False` (before the picture steps). It is a flag-texture patch
  check, not a visual step, and this branch does not touch that path; it was not compared with a baseline.
- The portrait is an ambient-lit rasteriser picture, not Unity's lighting. The visor is a single surface, so a second transparent layer
  behind another would be drawn in renderer order, not sorted.
- `docs/plans/known-bugs.md`: the visor entry is deleted (solved).
