# Request to side A: the launch pad's and runway's collision surface

**Asked by:** Periapsis (owner, 2026-12-10), for plan 2266 (pad settle sweep).
**Status:** answered 2026-12-10 (below).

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

**Derived from:** the bytes of the shipped `KSP_x64_Data/sharedassets9.assets` only (the tier prefabs of `17` §5–§8).
No decompiled source was read and no game was run.
**Instrument:** `analysis-tools/decalfit`, mode `collide` (`decalfit/Collide.cs`):
`dotnet run --project docs/analysis-tools/decalfit -- <KSP_x64_Data> collide`.

### Short answer

**It is case 1 for the spot where a craft stands, but the surface is not a box or a plane.** Each tier has a
**simplified `MeshCollider` mesh**, separate from the detailed visible model, and it is flat under the spawn
marker. The visible steps, trench and edges are not what the craft touches. The one exception is the
middle pad tier (`LaunchPadLevel2`): its top grid is a single flat quad with its own collider, set **7.4 cm below**
the deck collider around it. `[C]` for what the bytes hold; `[P]` that this is what the original's physics
rests a craft on, because that is a runtime behaviour no data file states.

### Which mesh a `MeshCollider` uses `[C]`

All 1,015 `MeshCollider` components in `sharedassets9.assets` are 48 bytes, with `m_Mesh` as the last PPtr.
**997 of 1,015** point at the same mesh as the `MeshFilter` on their GameObject. **18 of 1,015** have no `MeshFilter`
(collider-only nodes), and **0** point at a mesh different from their own node's drawn mesh. So "the node's
drawn mesh" is the collider mesh whenever a node has both. The simplification lies in *which nodes* carry a
collider, not in a hidden second mesh.

### Launch pad, per tier: the surface under `LaunchPad_spawn` `[C]`

Heights are the top collision surface minus the spawn marker's height, sampled on a 1 m grid in discs around the
marker. Every sampled point hit a collider.

| Tier | Mesh the craft stands on | Kind | Top surface − spawn y | Extent relative to spawn (x, z) |
|---|---|---|---|---|
| `LaunchPadLevel1` | `collider` (995 verts) | collider-only | −0.135 at every point out to 10 m; −0.137…−0.128 at 20 m (n = 1,257) | large slab, much wider than 20 m |
| `LaunchPadLevel2` | `LP_barsAlpha` (**4 verts, 2 tris**: one quad) | drawn + `MeshCollider` | −0.197 | x ±4.5, z −4.5…+4.6 (9.0 × 9.1 m) |
|  | surrounded by `LP_main` (671 verts) | drawn + `MeshCollider`, and a collider-only copy | −0.123 (**0.074 m above the grid**) | x ±10.2, z −49.9…+8.8 |
|  | then `LP_ground` | drawn + `MeshCollider` | −2.42 beyond the deck | site ground |
| `LaunchPadLevel4` | `Launch Pad` (161 verts, 80 tris) | collider-only | −0.119 at every point out to 10 m (n = 317, spread 0.000) | x −20.0…+20.0, z −59.2…+23.2 |

The top tier's surface reaches past 10 m only in some directions. In the 20 m disc, 1,005 of 1,257 points
are still on `Launch Pad` at −0.119. The rest land on `launchpad_shoulders` and on
`model_launchpad_ground_collider_v46`, down to −4.90.

The **spawn marker sits 0.12–0.20 m above the surface** in every tier, so a craft is placed with that much clearance.

**The top grid where the rocket sits:** in tiers 1 and 4 the grid is not a separate collider. The craft
stands on one flat collider-only mesh, flat to the millimetre across a 10 m radius. In tier 2 the grid *is* a
separate collider: a single flat 9 × 9 m quad, 7.4 cm lower than the deck around it. A craft wider than about
9 m across its base sits partly on the deck, and one narrower sits on the quad alone.

### Runway, per tier: the surface under each `SpawnPoint` `[C]`

| Tier | Mesh under the markers | Kind | Top surface − spawn y, r ≤ 20 m |
|---|---|---|---|
| `RunwayLevel1` | `runway_lev1_v2` (4,094 verts) | drawn + `MeshCollider` | −0.135…−0.103 and −0.206…−0.174 at the two ends (a gentle slope, 3 cm over 20 m) |
| `RunwayLevel2` | `runway_collider` (140 verts) | collider-only | −0.109 at every point, both ends |
| `RunwayLevel3` | `End09_Mesh` / `End27_Mesh` (drawn + `MeshCollider`); `runway_collider` also present | both | −0.140 and −0.062, flat to the millimetre |

The upgraded runways use a simplified flat collider. The first tier collides with its drawn mesh, which is
smooth but not level.

### What this means for plan 2266, and what it does not settle

- **Flat is right where the craft stands**, so the flat default matches the original there. But the flat
  surface does not explain the tipping: the original's mesh is also flat under the spawn point, so a correct
  import of these meshes should behave like a flat plane, except on the tier-2 grid's 7.4 cm step. Look for
  the tipping's cause elsewhere.
- That the original's physics rests a craft on exactly these meshes, with nothing added at runtime (for example a
  temporary support at spawn), is `[P]`. An owner check in the shipped game can settle it: spawn a narrow craft
  on the tier-2 pad and see whether it sits 7 cm lower than a wide one.
