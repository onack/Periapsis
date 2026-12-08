# Plan 2187: the dark line at longitude 0 on small bodies' ground

Owner request, 2026-12-08. The known-bugs entry "A straight dark line on small bodies' ground at longitude 0" (plan 1664, and 1662 on the pack's 6 km moon).

## Problem

Plan 1664: `-harness bodylook -look-heights 2,1000,40000 -look-lat 0 -look-lon 0 -look-sun 80` on the stock small moon (body id 4, Gilly, radius 13 km) drew a thin black vertical line down the ground at 2 m (`look-4-2m.png`). The suspected cause was a terrain chunk or texture seam at the longitude wrap.

The seam is at longitude 0 by construction: `EquirectMap.UOffset` is 0, so `u = lon / 2π` and the texture wrap (u = 0 / 1) is exactly longitude 0. `TerrainChunk.UnwrapU` keeps each chunk's U continuous across the wrap, so the suspect path was the wrap itself.

## Diagnosis (this plan)

Run on `origin/main` (`af0760c`, built `--no-incremental`) with the owner's command, HUD off (`PERIAPSIS_HUD=off`), 30 fps cap:

- `-look-body 4 -look-heights 2`, default heading: the ground below the horizon is a smooth grey, the luminance of every column within 0.02 of its neighbours (the darkest column, x = 40, is 0.02 below its neighbours' mean). Sky rows are black above the horizon; the earlier count of "dark pixels" was sky, not ground.
- `-look-heading 0` (north, along the meridian the line would run on) and `-look-heading 90`: the same, no column deviates by more than 0.02.
- The HUD picture of the owner's command (the earlier run, HUD on) has the same ground. Its only dark columns are the edges of the SAS panel at x 162 to 173, not the centre.

The home body (id 5, Kerbin) at lon 0, 2 m and 1000 m: no dark column (the largest deviation, 0.67 at x 809 at 2 m, is grass texture; 0.15 at 1000 m). The picture is dark overall; its cause was not looked into, and it is not a seam.

Conclusion: the line does not reproduce on this build with this command. No code is changed. The seam at longitude 0 is still the first suspect for the original picture, but nothing in the current pictures shows it.

## Change

None. No code, shader or test change: there is no reproduction to fix. The known-bugs entry is narrowed to the open question (what build made `look-4-2m.png`), with this diagnosis.

## Outcome

Pictures (all `-harness bodylook`, `--max-fps 30`, `PERIAPSIS_HUD=off` unless noted; run folders under `C:/tmp`, outside the repo):

- Gilly at 2 m, default heading, HUD off: `C:/tmp/w2187-run-before2/look-4-nohud-2m.png`
- Gilly at 2 m, heading 0: `C:/tmp/w2187-run-head0/look-4-head0-2m.png`
- Gilly at 2 m, heading 90: `C:/tmp/w2187-run-head90/look-4-head90-2m.png`
- Gilly at 2 m and 1000 m, HUD on (the owner's command as written): `C:/tmp/w2187-run-before/look-4-before-2m.png` and `look-4-before-1000m.png`
- Home body (Kerbin, id 5) at lon 0, 2 m and 1000 m: `C:/tmp/w2187-run-home/look-5-home-2m.png` and `look-5-home-1000m.png`

Before and after are the same, because nothing changed. The check was a column scan of each picture's ground (rows 300 to 600, each column against the mean of its two neighbours on each side) plus a look at each picture. The runs exited 0; their exit output shows only the engine's leaked-RID messages. Build: `dotnet build godot/Periapsis.Godot.csproj --no-incremental`, 0 warnings, 0 errors.

## Fixes

None. The known-bugs entry stays open, narrowed.
