# Building textures brief

*For whoever paints the surfaces (Codex, a human, a future Sage). Written from the code on 29 Nov 2026: every
surface below is one the game draws today. Tom has the final say on look.*

> **Status, 30 Nov 2026:** all 16 came back from Codex and are in `assets/textures/buildings/`, wired through
> `game/World/Surfaces.cs` (villages, enemy camps, your home camp). The two overlays (grime, moss) aren't used yet.

Dead Recon's villages, checkpoints, watchtowers, enemy camps and your home camp are all built in code from boxes,
prisms and cylinders. Right now they wear small procedural stand-ins (64–128 px patterns made in
`game/World/Villages.cs`) or plain colours. This brief asks for real, tileable surface textures to replace them.

**Good news first: UVs don't matter.** Building materials use **world-space triplanar mapping**: the texture is
projected along X, Y and Z in world metres, and each face picks the best projection. Nothing needs unwrapping. A
texture only has to:

1. tile seamlessly in both directions, and
2. say how many metres one tile covers, so a plank looks plank-sized.

The ground textures already in `assets/textures/` (laterite mud, leaf litter, mossy limestone, `bamboo_wall.png`
and the others) are the reference for quality and feel. Match them.

---

## 1. Look and mood

- **Place:** a humid, fictional South-East-Asian-style jungle valley, late-sixties era. Stilt houses of timber and
  bamboo with thatched roofs, rice paddies, a dirt road, an army garrison with sandbags, tin roofs, canvas and
  crates.
- **Weathered, not ruined.** Sun-bleached and rain-darkened wood, a little green mould, old rust, frayed straw.
  Everything is lived in and repaired by hand.
- **Realistic but calm.** Photographic detail at the level of `bamboo_wall.png`, but with no single feature that
  jumps out and gives away the tiling (no one huge knot, no one bright nail, no lone patch of moss).
- **Dry state.** Paint the surfaces dry. The game darkens and glosses them itself when it rains (see
  `TreeScatter.RegisterWet`).
- **Fictional sides.** No text, letters, numbers, stencils, logos, insignia, flags or real unit markings anywhere.
  Crate faces and painted metal stay blank.

---

## 2. Technical rules (all textures)

| Rule | Value |
|---|---|
| Format | PNG, RGB 8-bit, sRGB colour |
| Size | **1024 × 1024** (cloth and clay may be 512 × 512) |
| Tiling | Seamless in X **and** Y. Check by tiling it 3 × 3: no seams, no obvious repeat |
| Lighting | Flat and even, like a scanned surface. No baked sun direction, no cast shadows, no specular highlights. Soft ambient occlusion in deep cracks is fine |
| Perspective | Straight-on (orthographic). No camera angle, no vignette, no frame |
| Orientation | Where a texture has a direction (grain, poles, corrugation, straw), it runs **up-down in the image**. The image's top is world-up on walls |
| Name | `snake_case.png`, exactly the names in section 3 |
| Folder | `assets/textures/buildings/` |

**Optional extra maps** (welcome, never required; the albedo alone is enough):

- `<name>_normal.png`: tangent-space normal map in **OpenGL convention (green = +Y up)**, the same size as the albedo.
- `<name>_rough.png`: greyscale roughness (white = matte, black = glossy), the same size as the albedo.

**Tint textures.** Some surfaces are painted in several colours by the game (cloth, checkpoint paint, canvas).
These must be **near-neutral and light**: low saturation, average brightness about 70 %. The game multiplies them
by a colour. Each one is marked *tinted* in the table.

---

## 3. The texture list

`m/tile` is how many metres one copy of the texture covers in the world. Paint details at that scale: for
example, at 1.5 m/tile a 15 cm plank is about 100 px wide.

### 3.1 Villages (`game/World/Villages.cs`)

| # | File | m/tile | Replaces | Used on | What it is |
|---|---|---|---|---|---|
| 1 | `woven_bamboo_wall.png` | 1.0 | `Weave()` on `_bamboo` | stilt-house and hut walls | Split-bamboo strips woven in a diagonal twill or checker (*sawali*). Pale straw to honey, a few darker weathered strips, slight gaps showing shadow behind |
| 2 | `thatch_roof.png` | 2.0 | `Thatch()` on `_thatch` | roofs, the well roof | Overlapping rows of dried palm-leaf / grass thatch. Rows are horizontal bands about 25 cm apart; the straw inside each band hangs **downward**. Grey-brown weathered top, golden where fresher, frayed ends |
| 3 | `weathered_planks.png` | 1.5 | `Grain()` on `_wood` | floors, posts, rails, stairs, beams, crates, logs | Rough sawn tropical hardwood. Grain runs **vertically**; boards about 15–20 cm wide with thin dark gaps between them. Grey-brown, sun-bleached, a few nail holes, faint mould in the gaps |
| 4 | `corrugated_tin.png` | 1.5 | `Rust()` on `_tin` | garrison hut roofs, the watchtower roof | Galvanised corrugated iron. Ridges run **vertically**, about 7.5 cm apart. Grey zinc with orange-brown rust bleeding from the ridges and the overlap seams, a few drip streaks. Moderately metallic |
| 5 | `fieldstone.png` | 1.0 | plain grey `_stone` | well wall, campfire ring | Rounded river and field stones, fist to head size, grey-brown with lichen. Read as stone at a glance; individual stones aren't 3D, so keep it fairly flat |
| 6 | `burlap_sandbag.png` | 0.5 | `Weave()` on `_sandbag` | each sandbag (one box per bag) | Coarse hessian / burlap weave, khaki-tan, dusty, a few darker damp patches and one or two loose threads. Cloth only, not a stack of bags: each bag is its own box |
| 7 | `woven_floor_mat.png` | 1.0 | `Weave()` on `_mat` | sleeping mats inside houses | Woven pandan / rush mat, tight square weave, warm straw colour, a faint stripe of darker strands |
| 8 | `fired_clay.png` | 0.5 | plain `_clay` | water jars and cooking pots | Unglazed terracotta, red-brown, faint wheel rings running **horizontally**, soot and scuffs |
| 9 | `painted_wood.png` *(tinted)* | 1.0 | plain `_red` / `_white` | the striped checkpoint pole | Wooden board under old chipped paint. Paint is off-white; grey wood shows through the chips. The game tints it red or white |
| 10 | `cotton_cloth.png` *(tinted)* | 0.5 | five plain `_cloth` colours | market awnings, laundry on lines | Plain-weave cotton, light and nearly white, soft creases and faint fading. The game tints it five colours |

### 3.2 Army camps and your home camp (`game/Mission/Mission.cs`, `game/Base/Structures.cs`)

| # | File | m/tile | Replaces | Used on | What it is |
|---|---|---|---|---|---|
| 11 | `canvas_tent.png` *(tinted)* | 1.5 | plain canvas colours | tents, awnings, tarps | Heavy cotton duck canvas, light olive-grey, visible weave, a seam line, water stains. The game tints it toward olive or khaki |
| 12 | `crate_slats.png` | 1.0 | plain crate colour | ammo and supply crates | Rough pine slats, grain **vertical**, slats about 10 cm wide, darker gaps, a few nail heads in a row. **No stencils** |
| 13 | `olive_paint_metal.png` | 1.0 | plain olive | radio boxes, jerrycans, metal chests (later the jeep) | Flat olive-drab paint on steel. Small chips showing dark primer and bare metal, dust, a few scratches. **No markings** |
| 14 | `rough_bamboo_poles.png` | 1.5 | plain bamboo colour | fences, the prisoner cage, camp frames | Like `bamboo_wall.png` but drier and more yellow-tan, poles thinner (4–6 cm). Poles run vertically. *(If time is short, skip it: the existing `bamboo_wall.png` will do)* |

### 3.3 Overlays (optional, second pass)

These are **greyscale** and get laid on top of other textures to break up repetition. White = no effect.

| # | File | m/tile | What it is |
|---|---|---|---|
| 15 | `grime_streaks.png` | 3.0 | Vertical rain streaks and water stains running down from the top. Sparse; mostly white |
| 16 | `moss_creep.png` | 2.0 | Patchy dark blotches where mould and moss gather. Used near the ground and on roof edges. Mostly white |

---

## 4. How it gets wired in (for Sage)

So whoever paints these knows what happens to them:

- `Villages.M(...)` already builds triplanar world-space materials. The procedural texture is swapped for
  `res://assets/textures/buildings/<file>.png` when that file exists, and `Uv1Scale` is set to `1 / (m/tile)`.
  `AlbedoColor` goes to white for full textures and stays as the tint colour for *tinted* ones.
- Optional `_normal` and `_rough` maps are attached when present (`NormalEnabled`, `RoughnessTexture`).
- Camp and home-camp materials (`Mission.Mat`, `Structures.M`) move to the same helper, so they also become
  triplanar.
- **Every texture is optional.** A missing file keeps today's procedural pattern or plain colour, the same way
  the ground and the UI already fall back.
- `.gitignore` ignores `/assets/*` (the trees are large). `assets/textures/buildings/` gets its own exception,
  like `assets/ui/`.

---

## 5. Checklist

- [ ] 1 `woven_bamboo_wall.png`
- [ ] 2 `thatch_roof.png`
- [ ] 3 `weathered_planks.png`
- [ ] 4 `corrugated_tin.png`
- [ ] 5 `fieldstone.png`
- [ ] 6 `burlap_sandbag.png`
- [ ] 7 `woven_floor_mat.png`
- [ ] 8 `fired_clay.png`
- [ ] 9 `painted_wood.png` *(tinted)*
- [ ] 10 `cotton_cloth.png` *(tinted)*
- [ ] 11 `canvas_tent.png` *(tinted)*
- [ ] 12 `crate_slats.png`
- [ ] 13 `olive_paint_metal.png`
- [ ] 14 `rough_bamboo_poles.png` *(optional)*
- [ ] 15 `grime_streaks.png` *(optional overlay)*
- [ ] 16 `moss_creep.png` *(optional overlay)*

Items 1–6 matter most: they cover nearly everything you see in a village. If only some arrive, start there.

---

## 6. Prompts for Codex

Put this shared block in front of every prompt:

> Seamless tileable texture, 1024×1024, photographic surface scan, straight-on orthographic view, flat even
> lighting with no shadows, no highlights and no vignette. Tiles invisibly in both directions with no single
> standout feature. Humid tropical jungle setting, late 1960s, weathered and hand-made. No text, letters,
> numbers, logos, stencils or markings.

Then add one of these:

1. **woven_bamboo_wall:** "Woven split-bamboo wall panel (sawali), diagonal twill weave of flat strips about 3 cm
   wide, pale straw and honey colours with some grey weathered strips, tiny dark gaps. One tile covers 1 m."
2. **thatch_roof:** "Dried palm-leaf thatch roof seen from outside, overlapping horizontal rows about 25 cm apart,
   straw hanging downward in each row, grey-brown weathered surface with golden fresher patches and frayed ends.
   One tile covers 2 m."
3. **weathered_planks:** "Rough sawn tropical hardwood planks, grain running vertically, boards 15–20 cm wide with
   thin dark gaps, sun-bleached grey-brown, a few nail holes, faint green mould in the gaps. One tile covers 1.5 m."
4. **corrugated_tin:** "Old galvanised corrugated iron sheet, ridges running vertically about 7.5 cm apart, grey
   zinc with orange-brown rust along the ridges and an overlap seam, light rust drip streaks. One tile covers 1.5 m."
5. **fieldstone:** "Wall of rounded grey-brown river and field stones packed together, fist to head size, patches of
   pale lichen, dark soil in the joints. One tile covers 1 m."
6. **burlap_sandbag:** "Close-up of coarse hessian burlap sack cloth, khaki-tan, loose open weave, dusty, a few
   darker damp patches and loose threads. One tile covers 0.5 m."
7. **woven_floor_mat:** "Woven pandan rush floor mat, tight square weave of narrow strands, warm straw colour with a
   faint stripe of darker strands. One tile covers 1 m."
8. **fired_clay:** "Unglazed terracotta pottery surface, red-brown fired clay, faint horizontal wheel rings, soot
   smudges and small scuffs. One tile covers 0.5 m."
9. **painted_wood:** "Wooden board under old chipped off-white paint, grey weathered wood showing through the chips,
   light and nearly colourless overall. One tile covers 1 m."
10. **cotton_cloth:** "Plain-weave cotton fabric, almost white, soft creases and gentle fading, very low saturation.
    One tile covers 0.5 m."
11. **canvas_tent:** "Heavy cotton duck tent canvas, light olive-grey, visible weave, one stitched seam line, faint
    water stains, low saturation. One tile covers 1.5 m."
12. **crate_slats:** "Rough pine crate slats, grain running vertically, slats 10 cm wide with dark gaps, a row of nail
    heads, plain unmarked wood. One tile covers 1 m."
13. **olive_paint_metal:** "Flat olive-drab painted steel, small paint chips showing dark primer and bare metal, light
    dust and scratches, no markings. One tile covers 1 m."
14. **rough_bamboo_poles:** "Row of thin dry bamboo poles 4–6 cm thick standing vertically side by side, yellow-tan,
    visible nodes, weathered. One tile covers 1.5 m."
15. **grime_streaks:** "Greyscale mask, mostly white, with sparse vertical grey rain streaks and water stains running
    down from the top. Seamless."
16. **moss_creep:** "Greyscale mask, mostly white, with soft irregular dark blotches like creeping mould and moss.
    Seamless."

Optional normal and roughness maps: "Matching tangent-space normal map, OpenGL convention (green up)" and
"matching greyscale roughness map, white is matte", for the same texture.
