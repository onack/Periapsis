# Request to side A: the launch pad's and runway's collision surface

**Asked by:** Periapsis (owner, 2026-12-10), for plan 2266 (pad settle sweep).
**Status:** open, no answer yet.

## Question

In the original, what shape does the launch pad's collision surface have, and what shape does the runway's have?

1. **One flat surface**: a single box or plane at deck height, which craft rest on.
2. **The detailed mesh**: the visible pad model's own geometry (steps, edges, flame trench and so on) used for collision.
3. **Something else**: several boxes, or a simplified mesh.

For each, please give the deck height relative to the site's origin and the surface's extent, with a confidence label
(`[C]`, `[P]` or `[H]`) and how it was found from the shipped data.

## Why it matters

Several stock craft bounce and tip over after spawning on our pad. "Kerbal 1" ends up lying at an 88° tilt, while
"Kerbal X" stands upright. The owner believes the original rests craft on one flat surface, while Periapsis collides
with a more detailed surface. Plan 2266 measures every stock craft both ways in Periapsis.

Side A's answer decides which surface becomes the default:

- **Flat:** Periapsis keeps the flat surface as the default, and the `[H]` label on it becomes `[C]`.
- **Detailed:** the tipping has another cause, and the flat surface stays only as a test switch.

## Answer

(side A fills in)
