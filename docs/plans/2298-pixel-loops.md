# Plan 2298: the stub's two per-pixel texture loops are bulk copies

**Status:** branch `2298-pixel-loops` (from `origin/main` 77159695). Shipped as a product change in the stand-in only (`modhost/`); not pushed.

**Fixes:** the known-bugs cold-start entry's open sentence on the two stub pixel loops (`Texture2D.GetPixels32`, the stub's per-pixel
`Materialise`). The sentence is deleted from the entry; the entry stays open for the rest of the modded cold start.

## Question

Plan 2295's trace put about 3 s on `Texture2D.Materialise` (`modhost/Stubs/UnityEngine.CoreModule/Rendering.cs`) and about 3 s on
`Texture2D.GetPixels32`, inside the planetary system's start. Asked: make both cheaper with bit-identical output, with unit tests that compare the
new output with the old per-pixel rule on several sizes and formats, and a measured planetary unit and load time.

## What the trace was measuring

`GetPixels32` returned `(Color32[])_pixels.Clone()`, and reading `_pixels` runs `Materialise()` first. So on a texture's first read the
`GetPixels32` inclusive time contains the `Materialise` time (2295: 3,008 ms inclusive, 2,901 ms of it `Materialise`). The copy itself was already a
bulk copy. The per-pixel work was the decode of the RGBA bytes into `Color32` pixels, one `new Color32(...)` per texel.

## Change (`modhost/Stubs/UnityEngine.CoreModule/Rendering.cs`)

- `Materialise` fills the pixels with `CopyRgbaToColours`: a span copy of the RGBA bytes into the `Color32` array (`MemoryMarshal.AsBytes`), taking
  `n = min(pixels, bytes / 4)` pixels, the same count the per-pixel loop took (a partial last pixel is dropped; pixels past the bytes stay clear).
- Layout guard: `Color32IsRgbaBytes`, checked once (size 4 and the bytes of `new Color32(1, 2, 3, 4)` are `1 2 3 4`). When it fails, the per-pixel
  loop runs instead, so the output never depends on the struct layout.
- Large arrays (262,144 pixels or more, `ColourParallelPixels`) are copied in blocks of 65,536 pixels on the thread pool, the same thresholds as
  `BundleTextures` format 3 (plan 2291). Each element is written by one block, so the bytes are the serial copy's.
- `GetPixels32` returns a new array (a mod may change it) filled by `CopyColours`: `Array.Copy` for a normal image, the same blocks for a large one.
  The copy count and allocation are unchanged (each call still allocates the array; a mod that reads the pixels fifteen times still makes
  fifteen copies, as before).
- `PeriapsisLoadRgba`, `GetPixel`, `SetPixels`, `GetPixels`, `PeriapsisRgbaTopDown` and `PeriapsisHasVisiblePixels` keep their per-pixel code.
  They are not in the planetary start's trace; changing them is not part of this plan.

## Not changed, and why

- The lazy decode itself (`ConvertFromTextureJob`'s source, `Lz4` in `UnityFsContainer`, about 1.3 s of the step in the 2295 trace) is in `data/`
  and the bundle reader, not in the stub. It is not touched.
- The block copies are not measured on their own: the harness step below includes them with everything else. Whether the parallel blocks beat one
  `Array.Copy` for a large image is not separately measured; they follow the existing `BundleTextures` pattern and their output is the serial copy's.

## Tests

`modhost/Tests/TexturePixelCopyTests.cs` (new; no shared static state, so no collection):

- `Adopted_pixels_equal_the_per_pixel_rule` (theory, 8 sizes: 0x0, 1x1, 3x2, 7x5, 1x1000, 513x511 odd, 600x600 on the block path, 511x1025 odd and on
  the block path): the decoded pixels of `GetPixels32` equal a copy of the old per-pixel loop, element by element.
- `Adopted_pixels_equal_the_per_pixel_rule_for_each_format` (theory, RGBA32, ARGB32, RGB24, BGRA32, DXT5): the same, and the format is kept.
- `Byte_count_that_is_not_the_pixel_count_takes_whole_pixels_only` (theory, 7 byte counts: short, not a multiple of four, longer, zero).
- `Get_pixels_copy_equals_the_pixels_and_is_a_fresh_array` (theory, 7 sizes including 511x1025 and 1x300000 on the block path): the copy equals the
  per-pixel rule; a change to the returned array does not change the texture.
- `A_texture_made_from_code_reads_back_clear_pixels_in_bulk`: a 600x500 texture made from code reads back as all clear.

`dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter "FullyQualifiedName~TexturePixelCopyTests"`: 27 passed.

## Measurement

`-harness loading -loading-menu-wait 10`, one launch at a time, alternating baseline (`origin/main`, detached worktree, no change) and branch,
no frame cap, `--audio-driver Dummy`, `--log-file` in each run folder, fresh `-saves`, `-content-settings` and `-game-settings` per run,
`PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MENU_SCENE=on`, `PERIAPSIS_QUALITY=0`, `PERIAPSIS_MOD_START_UNITS=1`, the 59-folder set of plan 2274
from a private copy (`C:\tmp\2298-modcopy`, byte-identical to the source copy, 9,960,381,339 bytes). Never `-foreground`.

The planetary unit is the log line `mod start: unit Starting the planetary system`; the load is the `Starting Loading harness` line.
"Emit frames" counts the stack-trace frames of `NativeModuleProvider.Emit` in the log; warnings counts `WARNING` lines.

| Run | Build | Planetary unit (ms) | `Starting Loading harness` ready (ms) | Warnings | Emit frames |
|---|---|---|---|---|---|
| B1 | baseline | 8,919.9 | 80,392 | 26 | 16 |
| X1 | branch | 5,288.0 | 54,267 | 26 | 16 |
| B2 | baseline | 8,835.2 | 75,765 | 26 | 16 |
| X2 | branch | 5,799.4 | 55,912 | 26 | 16 |
| B3 | baseline | 6,569.5 | 51,219 | 26 | 16 |
| X3 | branch | 6,750.2 | 62,307 | 26 | 16 |

Planetary unit: baseline mean 8,108 ms (6.6 to 8.9 s), branch mean 5,946 ms (5.3 to 6.8 s): 2,162 ms (27 %) less on average. The ranges
overlap (B3 and X3 are 6.6 and 6.8 s), so one pair of runs is not separable from noise; the direction matches the 2295 trace, where the two loops
were about 3 s each. The baseline here is faster than the 14 s baseline of plan 2297 on the same machine, so the two plans' numbers are not
comparable with each other. Load: the `Starting Loading harness` step is 51 to 80 s on the baseline and 54 to 62 s on the branch; that step has
other large parts (the mod start steps, the space centre) and the runs are too few to read a load-time change from it. Warnings and emit frames
are identical in all six runs (26 and 16).

## Checks

- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines. Data 1,067; ModHost.Native 750 passed,
  9 skipped (27 of them new); Sim 5,484. None failed.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors, on the branch and on the baseline.

## Open

- The modded cold start is still 31 to 35 s in the owner's measurement (known-bugs). The planetary unit is now about 5.9 s on this machine (the
  baseline measured 8.1 s here); the rest of the step is not this plan's.
- `PeriapsisLoadRgba` and the other per-pixel methods listed above are the same kind of loop; none is in the planetary start's trace.
