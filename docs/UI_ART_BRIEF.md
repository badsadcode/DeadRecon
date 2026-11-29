# UI art brief

*For whoever paints the interface (Codex, a human, a future Sage). Written from the code as it stands on
29 Nov 2026, so the sizes and colours below are the real ones. Tom has the final say on look.*

> **Status, 30 Nov 2026:** the set came back from Codex (assets/ui, 169 pieces at @1x and @2x, `asset_list.md` has
> sizes and insets) and is wired in through `game/UI/UiArt.cs`: kit screen, gunsmith, map markers, field radio (paper
> operation cards with op icons, build pictures), HUD status icons, health segments, squad order icons, dialogs, talk
> history, the pause menu and briefing (a Godot theme), cursors. Every screen falls back to flat colour if a file is
> missing. Not used yet: HUD hit marker, detection arcs, alert icons, compass markers, keycaps, settlement map icons,
> the vignette. Fonts are still Bahnschrift (the OFL replacements in section 3 aren't in the project yet).


Dead Recon is a single-player jungle tactics and stealth sandbox (Godot 4.7, C#): blocky low-poly people, lush
green jungle, red dirt roads, rain and fog, a home camp you build, operations that come over a field radio. The
feel is borrowed from the war-in-the-jungle era of the late sixties: field kit, canvas, paper and radios. The
sides are **fictional**.

Today every screen is drawn in code with flat rectangles and one font. This brief asks for graphics that slot into
that code: frames, panels, buttons, slots, icons and markers. **No text in any image**: the game draws all
words itself (localisation and mods).

---

## 1. Theme and mood

**The jungle is the star.** The HUD is a few quiet marks around the edge of a bright green (or pitch-black,
rain-soaked) screen. Full-screen pages (kit, radio, map) can carry more texture because the game is paused under
them.

Materials to borrow from, lightly:

| Material | Where it fits |
|---|---|
| Olive drab canvas, webbing, stitched edges | panel frames, the kit screen, tabs |
| Khaki or manila paper, typed orders, carbon copies | operation cards, briefing, dialogs, tooltips |
| Worn paper map, fold creases, grease-pencil marks | the map frame, map markers, waypoint |
| Field-radio hardware: bakelite knobs, brass screws, a dial window | the radio screen frame, radio-log panel |
| Ammo-crate wood, stencilled (blank) panels | build list, supply crate, primary buttons |
| Brass and gunmetal | slot corners, button rims, small rivets |
| Red dirt / rust | rare accent: danger, the selected tab underline could stay amber |

**Restraint rules**

- Subtle wear (scuffed edges, a faint stain, soft fold lines), never noise or heavy grunge. It has to look good
  tiled and stretched.
- HUD pieces are thin, dark, semi-transparent and flat-ish. No chunky bezels over the play view.
- Full-screen pages: dark olive base so the existing light "Ink" text stays readable.
- **Original designs only.** Do not copy any existing game's UI. No real military insignia, unit patches, flags,
  national stars, ranks, real-world unit names or real place names. If something needs an emblem, invent a simple
  fictional one (and keep it out of the core set unless Tom asks).
- Light comes from the **top-left**, softly. Shadows fall down-right, 1-2 px at @1x.

---

## 2. Palette

### 2.1 Colours the code uses now (`game/UI/UiStyle.cs` unless noted)

| Name | Value in code | Hex | Used for |
|---|---|---|---|
| Ink | (.93, .91, .84) | `#EDE8D6` | all main text, health fill, compass ticks |
| Dim | Ink at 50% (HUD: 45%) | `#EDE8D6` @ 50% | secondary text, key hints |
| Faint | Ink at 14% | `#EDE8D6` @ 14% | dividers, outlines, empty bars |
| Amber | (1, .78, .3) | `#FFC74D` | headings, selected tab underline, objective, toasts, "N" on the compass |
| Danger | (1, .3, .22); HUD (1, .25, .2) | `#FF4D38` / `#FF4033` | low health, empty mag, alert, damage arcs, kill hit marker |
| Good / JobColour | (.55, .85, .45) | `#8CD973` | better stats, village job line and marker, "fits" drop target |
| Panel | (.045, .06, .045, .9) | `#0C0F0B` @ 90% | details panel, op cards, build rows, radio log |
| Cell | (.12, .14, .11, .85) | `#1F241C` @ 85% | inventory grid cells |
| Olive | (.42, .47, .28) | `#6B7847` | primary buttons, selected tab, squad-picked rows |
| Screen dim (kit / radio) | (.02, .03, .02, .82-.84) | `#050805` @ 82% | full-screen backdrop |
| Pause backdrop (`PauseMenu.cs`) | (.03, .05, .03, .78) | `#080D08` @ 78% | |
| Briefing panel (`Mission.cs`) | (.05, .07, .05, .82) | `#0D120D` @ 82% | |
| Hurt vignette (`Main.cs`) | (.6, 0, 0, a) | `#990000` | full-screen red flash / pulsing when down |

Item backing tint by kind (`UiStyle.KindColour`):

| Kind | Hex |
|---|---|
| Magazine | `#4D5438` |
| Medical | `#6B3833` |
| Attachment | `#3D474F` |
| Intel, Cargo (default) | `#735C29` |

Talk log, by speaker (`TalkLog.Colour`): Enemy `#FF9E8C`, Squad `#9EF29E`, Villager `#FFDB8C`, Radio `#99CCFF`.
Squad rows on the HUD `#B3F2B3` @ 85%; picked row Amber; down Danger; dead Ink @ 30%.

World-space labels: guard "?" `#FFD940` (alpha grows with suspicion), "!" `#FF4033`; objective marker
`#FFEB8C`; comrade speech `#CCFFCC`, name tag `#99E699` @ 80%; villager speech `#FFF2D1`; building progress
`#99D9FF`; plan ghost OK `#66CCFF`, blocked `#FF594D`.

Map (`MapView.cs`, `MapPainter.cs`): paper `#CCC2A3`, unseen-fog `#D6CCAD` @ 55%, ink `#382E1F`, main road
`#C75C33`, track `#B87A4D` (casing `#59331F` @ 55%), objective / checkpoint / hostile red `#BF261A`, LZ green
`#338C40`, home `#337333`, your pack `#99401A`, village support rings: Hostile `#BF261A`, Wary `#8C8066`,
Friendly `#408C40`, Loyal `#2673B3`; map tooltip `#1A1A14` @ 85%.

### 2.2 Material palette for the art

Stay near these so the art sits with the text colours above (the devlog `site/style.css` uses the same family).

| Material | Base | Shadow | Highlight |
|---|---|---|---|
| Olive canvas | `#4A5233` | `#2C311E` | `#6B7847` |
| Dark field canvas (panel fill) | `#161B12` | `#0C0F0B` | `#252C1D` |
| Khaki paper | `#C9B98A` | `#A8976A` | `#EFE6CC` |
| Red dirt / rust accent | `#9C4A2A` | `#6B2E18` | `#C75C33` |
| Brass | `#A88A45` | `#6E5A2A` | `#E2C37A` |
| Gunmetal | `#3A3E40` | `#1F2224` | `#6A7073` |
| Crate wood | `#7A5B36` | `#4E3A22` | `#A07D50` |
| Stamp red (sparingly) | `#B3362B` | | |

Keep saturated colour for meaning (amber, danger, good, talk kinds). Frames and panels are desaturated.

---

## 3. Typography

**Now:** one face everywhere, `SystemFont` asking for **Bahnschrift** (a DIN-style sans that ships with Windows),
falling back to DIN Alternate, Segoe UI, Arial; weights 400 and 700. Text has a 1-1.5 px black drop shadow. The
pause menu and the briefing panel use Godot's default theme font instead.

**Proposed pairing** (all free to bundle):

| Role | Font | Licence | Notes |
|---|---|---|---|
| Body, numbers, HUD | **Barlow** / **Barlow Semi Condensed** | OFL | closest free relative of Bahnschrift's DIN look; replaces a font we can't ship |
| Typed papers (briefing, op cards, radio log) | **Special Elite** | Apache 2.0 | typewriter; the devlog already uses it |
| Headers, sparingly (KIT, FIELD RADIO, DOWN, title cards) | **Stardos Stencil** or **Allerta Stencil** | OFL | stencil only at 24 px and up, never for body text |

The fonts are loaded by code; they are **not** part of the art. Never bake lettering into a frame or button.

---

## 4. Every UI surface today

Reference frame is **1600 x 900**. Two scaling rules exist in the code:

- **HUD** (`Hud.cs`, `Main.cs` labels): raw pixels, anchored to screen edges and centre, **not scaled**
  (`project.godot` sets only `aspect="expand"`, no stretch mode). At 1280 x 720 it is the same pixel size.
- **Kit, radio, map pages**: drawn in a 1600 x 900 frame scaled uniformly to fit the window and centred
  (`_scale = min(w/1600, h/900)`). At 1280 x 720 everything is 0.8x.

So HUD art must work at exactly @1x pixel size; page art must survive 0.8x-2.4x scaling (use @2x and 9-slice).

### 4.1 HUD (in play)

| Element | Where (1600 x 900) | What's on it | Graphics wanted |
|---|---|---|---|
| Compass strip | centred, top: 560 x 30 at y 20-50 | N/NE/E... letters, 15-degree ticks, amber heading notch above; objective diamond (amber), waypoint diamond (ink) and job dot (green) below, each with "123 m" | thin 9-slice backing strip (now black @ 28%), heading notch, three marker glyphs (objective, waypoint, job) ~16 px |
| Objective line | centred, y 122 | mission objective, 18 px Ink | none (text only); optional faint backing |
| Job line | centred, y 146 | "JOB: Find Lan's goat   230 m", green | none |
| Health | bottom-left: 10 segments of 22 x 9, 3 px gaps, at (30, 848) | fill Ink, Danger under 35% | segment empty / full images (tintable) |
| Status line | (30, 836) | "CROUCHED · RAIN · 06:40", 14 px Dim | stance, weather, time-of-day icons (16 px) could precede the words |
| Dressings / key hints | (30, 878) | "H DRESSINGS x3", "TAB KIT", "Y TALK"; "VENOM!" in red | small key-cap 9-slice (letter drawn by game), dressing icon, venom icon |
| Squad rows | above health, 20 px apart | "F1 Okafor following · weapons free"; picked Amber; DOWN red; KIA faded; order help line | order icons: follow, hold, move, weapons free, hold fire, down, KIA (16 px) |
| Ammo | bottom-right, right edge x 1570 | big round count (44 px), "/ 20", "+3 MAGS · AUTO", tags SUPPRESSED / LIGHT ON / LASER ON, RELOADING / R TO RELOAD / OUT OF AMMO | magazine pip icon, fire-mode icons (semi, auto), suppressor, light, laser icons (16 px) |
| Rifle picture | bottom-right, 66 px tall, at about y 724 | live photo of the fitted rifle (`IconBaker`), 80% alpha | none (stays a photo) |
| Talk log | bottom-left, x 30, bottom line y 685, 470 wide | last 5 lines said within earshot, coloured by speaker, fading after 7 s | none while fading |
| Talk history (Y) | same column, grows up to y 150; panel 494 wide | "WHAT YOU OVERHEARD", clock + speaker lines, "Y / ESC close" | 9-slice dark panel (now black @ 55%), optional small header strip |
| Interaction prompt | centred, y 558 | "F   Talk to Hoa, headman of Ban Lim" | key-cap 9-slice for the leading key |
| Toasts | centred, from y 306, 22 px apart, max 4 | amber one-liners, fade after 6 s | none (keep pure text) |
| Title card | centred, y 216 + subtitle | "Home" / "the radio is up..." fades in and out | optional thin rule or brush-stroke under the title |
| Village dialog | centred, 760 wide, top y 522 | headman name and support level (Amber), body, options, "F: done" | 9-slice paper or dark panel with a 2 px amber top edge |
| Take-intel ring | centre + 70 px, radius 18 | progress ring filling amber, "Hold F: take the codebook" | ring track + fill (or leave in code) |
| Breath bar | 120 x 5 at (740, 720) when scoped | fill Ink / Amber holding / Danger spent | 3-slice track and fill |
| Crosshair | screen centre | a "·" label (`Main.cs`), hidden when aiming | crosshair dot 8 px |
| Hit marker | centre, 9-19 px | four diagonal ticks; red on a kill | hit-marker image 32 px, white (tinted) |
| Detection arcs | ring radius 112 round the centre | one arc per suspicious guard, white to amber to red, chevron pointing at him | arc segment + chevron, white (tinted), or keep in code |
| Damage arcs | radius 150 | red arc toward the shooter | arc segment, white (tinted) |
| Hurt / down vignette | full screen | flat red overlay (`Main.cs`) | soft-edged vignette 512 x 288, stretched, white or red |
| DOWN screen | centred from y 342 | "DOWN" 46 px red, wound line, "Bleeding out: 23 s", what you can do, who's coming | optional ragged stencil rule; keep text |
| Debug text (F3/F8) | top-left | developer info | none |

### 4.2 Kit screen (`KitScreen.cs`, Tab; M opens it on the map page)

Game paused, screen dimmed, 1600 x 900 frame.

- **Header**: "KIT" (34 px bold) at (70, 78); tabs "1 BACKPACK" (170, 50, 170 x 38), "2 RIFLE" (350, 50, 150 x 38),
  "3 MAP" (510, 50, 140 x 38): selected tab Olive with a 3 px amber underline, hover Faint. Health bar
  340 x 10 at (1180, 60), "HEALTH 82" and "7.4 KG CARRIED" under it. Divider at y 108 from x 70 to 1530.
- **Backpack page**: vest grid 6 x 2 at (70, 170), backpack grid 8 x 6 at (70, 340). **Cell = 58 px** (56 px
  drawn, 1 px gap). Labels "VEST" / "BACKPACK" in Amber above. Items cover W x H cells, drawn 3 px inset with a
  kind tint, a 1 px light outline (brighter when hovered or selected) and the icon 5 px further in. Corner text:
  rounds on magazines, "30" on long mags, "x3" on stacks. Dragging shows a green / red drop rectangle.
- **Details panel**: 880 x 640 at (640, 140), Panel colour, 2 px amber top edge. Picture box 380 x 220; name
  (26 px), kind line, description, a rounds bar; buttons **USE** (200 x 42), **FIT TO RIFLE** (240 x 42),
  **OPEN GUNSMITH** (220 x 42); "ON THE RIFLE" block with a 520 x 195 rifle photo and the four slots.
- **Rifle page (gunsmith)**: a live 3D rifle in an 860 x 560 box at (60, 130) with a Faint outline. Right column
  from x 960: per slot (OPTIC, MUZZLE, SIDE RAIL, UNDERBARREL) up to four **choice cards 140 x 74** (current:
  Olive fill, 2 px amber border), each with a photo and a short name. **Paint swatches 54 x 34** (current: 3 px
  amber border). Stat bars at the bottom (ZOOM, RECOIL, NOISE, STEADINESS): label, 8 px bar, value.
- **Message line** y 820 (amber, fades), **help line** y 868 (Dim).

Graphics wanted: full-screen backdrop texture, tab set, button set (normal and primary), grid frame, cell,
greyscale item backing (the code tints it by kind), selection / hover outline, drop OK / drop blocked overlays,
details panel frame, picture-box frame, choice-card set, swatch frame, stat-bar track, item icons (section 6.3).

### 4.3 Map (`MapView.cs`, page 3 of the kit screen)

1480 x 680 at (60, 125). Painted khaki paper base with contours, water, fields; roads as vector lines; 1 km grid
lettered A.. and numbered 1..; unseen ground faded to paper. On top: objective (red X) or LZ (green ring) with a
label, job rings, HOME (green pentagon), YOUR PACK (rust square), waypoint (white diamond, "450 m"), you (amber
arrow), checkpoints (red triangles), villages and towns with support rings, hamlet dots, a 500 m scale bar, the grid
reference of the cursor, and a hover tooltip (dark box: name, support, distance). "Unfolding the map..." while it
paints.

Graphics wanted: map frame (folded-map border, 9-slice), paper grain overlay (tileable, very subtle), marker set
(section 6.5), tooltip 9-slice, scale-bar end caps (optional).

### 4.4 Field radio (`Base/RadioScreen.cs`, F at the radio at home)

Same 1600 x 900 frame. "FIELD RADIO" title; four tabs 190 x 38 from x 330, 200 apart: **1 OPERATIONS, 2 BUILD,
3 RADIO LOG, 4 SOLDIERS**; "BUILDING SUPPLIES: 12 · OPERATIONS DONE: 3" right-aligned; divider y 108.

- **Operations**: three **operation cards 460 x 560** at x 70 / 560 / 1050, y 190. Name ("SOGGY MANGO"), kind
  line in Amber (chain name and "PART 2 OF 3" when chained), the radio blurb, SETS OFF / WHERE / PAY / EXPECT /
  BONUS lines, and a primary button **TAKE THIS ONE** (412 x 46) at the bottom. These want to look like typed
  orders on paper, or a dark canvas card with a paper insert.
- **Build**: rows 715 x 104 in two columns (x 70 and 805, 120 apart): name, what it does, cost, count at camp,
  primary **PLAN** button 195 x 40. Seven buildings: tent, sandbag wall, watchtower, supply crate, shelter,
  campfire, lamp post. A small picture per building would help (section 6.6).
- **Radio log**: one panel 1460 x 640 at (70, 140): clock, speaker (Amber), line; 42 px rows, newest first.
- **Soldiers**: rows 1460 x 66 (picked rows tinted Olive): name, toggle **COMING WITH YOU / STAYS AT CAMP**
  (240 x 40), **JOB: REST / GUARD / BUILD** (220 x 40), **GUN: SCOPED BATTLE RIFLE** (420 x 40).

Graphics wanted: radio-hardware frame or header plate for the screen, operation card, build row, log panel,
soldier row (normal and picked), the same tabs and buttons as the kit screen.

### 4.5 Briefing / result panel (`Mission.cs`)

A dark box **760 x 360**, fixed pixels, centred, Godot `Label` with the default font at 19 px. Shows the briefing
("SOGGY MANGO · STEAL INTEL ... Press any key to begin."), the result ("COMPLETE", time, shots, guards down,
bonus checklist, verdict) or "FAILED". Wants: a typed-orders paper or field-folder frame (9-slice), optional
blank stamp shape (the game would write COMPLETE / FAILED over it).

### 4.6 Pause menu (`PauseMenu.cs`, Esc)

Godot controls on the **default theme**, centred column 440 wide: "PAUSED" (36 px), buttons Resume, New
operation, Quit to desktop (40 px tall); OptionButtons (Difficulty, Soldier style); HSliders (Volume, Jungle
sounds, Mouse sensitivity); CheckBoxes (Invert mouse Y, Bullet tracers, Light shafts, Show debug info);
HSeparators; a help paragraph. Wants a **Godot Theme**: button, option button (with arrow), checkbox
(checked / unchecked), slider track / grabber, separator, popup menu panel, focus outline, panel behind the column.

### 4.7 World-space labels (`Label3D`, billboards)

Guard "?" / "!" over heads; speech lines over guards, comrades and villagers (wrapped, outlined); comrade name tag
("Okafor  DOWN  23 s"); objective marker "PATROL  29 m" (labels in use: AMBUSH, CACHE, CAGE, CHARGE, CRASH,
CRATE, ENEMY, EXTRACT, FUEL, HOME, INTEL, KEYS, LZ, MAP CASE, MARKET, MAST, OFFICER, ORDERS, PATROL, PHOTO,
PRISONER, RADIO, ROAD, TRADER, VILLAGE, WRECK); building progress "TENT 40%". These are text with an outline
and stay text. Optional art: "?" and "!" alert glyphs (64 px, white, tinted in code), a small downward pointer
under the objective marker.

### 4.8 Not yet in the game

No main menu, title screen, loading screen or separate death screen (death shows the FAILED briefing panel; the
`Main.cs` death label is never shown). No custom mouse cursor (the OS arrow). No tooltips except on the map.

---

## 5. Planned surfaces (later)

| Surface | Source | Notes for the art |
|---|---|---|
| Co-op chat box | `docs/IDEAS.md`, `TalkLog.cs` | lives in the talk-log column: a text-entry field (9-slice, focus state), a player-name colour, a send hint key-cap |
| Radio chatter in the talk log | `TalkLog.Who.Radio` | a tiny radio glyph before radio lines (12-16 px) |
| Village / faction standing | `docs/LIVING_JUNGLE.md` | four support badges: Hostile, Wary, Friendly, Loyal (shape differs per level, not just colour); later sides that hold sites: invent simple **fictional** faction marks |
| Vehicle HUD | `docs/VEHICLES_PLAN.md` | speed readout backing, engine state (ok, smoking, dead, burning), tyre diagram (4 tyres, flat state), seat diagram (driver, passenger, two bench, cargo bed), "engine is loud" noise cue |
| Truck, boats, convoys | VEHICLES_PLAN phase 3 | reuse the vehicle set |
| Friendly camps, firebases, towns on the map | LIVING_JUNGLE | extra map markers: friendly camp, firebase, market town, provincial town |
| Intro sequence, main menu | LIVING_JUNGLE | title backdrop, menu button set (reuse 6.1) |
| Operation kind icons | `Mission.Op` | one per kind: radio, intel, cache, officer, prisoner, recon, eavesdrop, mast, fuel, capture, ambush, pilot, drop, trader, defend |

---

## 6. Asset list

Format for everything: **PNG, RGBA, straight (not premultiplied) alpha, sRGB**. Sizes are **@1x**; also deliver
**@2x** (double every dimension and every 9-slice margin) with the same name plus `@2x`. Margins are given
as **left / top / right / bottom** in @1x pixels.

### 6.1 Frames, panels, buttons (`assets/ui/frames/`)

| Done | File | Size | 9-slice margins | States / notes |
|---|---|---|---|---|
| [ ] | `screen_backdrop.png` | 512 x 512 | tileable | dark olive canvas weave for kit/radio pages, used at low opacity |
| [ ] | `panel_canvas.png` | 96 x 96 | 24 / 24 / 24 / 24 | main dark panel (details, build rows, log, soldier rows); fill near `#161B12`, 90% opaque centre |
| [ ] | `panel_canvas_accent.png` | 96 x 96 | 24 / 24 / 24 / 24 | same with an amber 2 px top edge (dialogs, details panel) |
| [ ] | `panel_paper.png` | 128 x 128 | 32 / 32 / 32 / 32 | khaki typed-orders paper (op cards, briefing); dark text will sit on it, so keep the centre plain |
| [ ] | `panel_hud.png` | 32 x 32 | 10 / 10 / 10 / 10 | HUD backing (talk history, compass, tooltip): near-black, soft edge, 55% alpha |
| [ ] | `tooltip.png` | 32 x 32 | 8 / 8 / 8 / 8 | map hover box |
| [ ] | `map_frame.png` | 192 x 192 | 48 / 48 / 48 / 48 | folded-map border; centre transparent |
| [ ] | `radio_header.png` | 64 x 96 | 24 / 0 / 24 / 0 (3-slice horizontal) | radio-hardware plate behind the radio screen header, 96 tall |
| [ ] | `divider.png` | 64 x 4 | 16 / 0 / 16 / 0 | 1 px line with tapered ends |
| [ ] | `tab_{normal,hover,selected}.png` | 48 x 38 | 12 / 10 / 12 / 10 | selected has a 3 px amber bottom edge; tabs stretch to 140-200 wide |
| [ ] | `button_{normal,hover,pressed,disabled}.png` | 48 x 42 | 12 / 12 / 12 / 12 | secondary buttons; stretch from 195 to 420 wide |
| [ ] | `button_primary_{normal,hover,pressed,disabled}.png` | 48 x 42 | 12 / 12 / 12 / 12 | olive canvas `#6B7847`, a touch of brass at the corners |
| [ ] | `keycap.png` | 24 x 24 | 8 / 8 / 8 / 8 | key hint plate ("F", "TAB", "F1"); the game writes the key |
| [ ] | `bar_track.png`, `bar_fill.png` | 32 x 8 | 4 / 0 / 4 / 0 | stat and rounds bars; fill white (tinted in code) |
| [ ] | `breath_track.png`, `breath_fill.png` | 16 x 5 | 3 / 0 / 3 / 0 | scope breath bar |
| [ ] | `health_seg_empty.png`, `health_seg_full.png` | 22 x 9 | none | full is white (tinted Ink / Danger) |
| [ ] | `op_card.png` | 115 x 140 | 36 / 48 / 36 / 36 | operation card (shown at 460 x 560); paper on canvas or a manila folder |
| [ ] | `stamp_frame.png` | 160 x 64 | 16 / 16 / 16 / 16 | blank rubber-stamp outline, white (tinted); game writes COMPLETE / FAILED |

### 6.2 Inventory pieces (`assets/ui/kit/`)

| Done | File | Size | 9-slice | Notes |
|---|---|---|---|---|
| [ ] | `cell.png` | 58 x 58 | none | one empty grid cell (56 px plate inside a 1 px gap) |
| [ ] | `grid_frame.png` | 32 x 32 | 10 / 10 / 10 / 10 | frame around the vest and backpack grids (webbing / stitched edge) |
| [ ] | `item_back.png` | 32 x 32 | 8 / 8 / 8 / 8 | **greyscale**, the code tints it by kind; covers 1x1 up to 3x2 items |
| [ ] | `item_outline_{normal,hot}.png` | 32 x 32 | 8 / 8 / 8 / 8 | hover / selected outline |
| [ ] | `drop_ok.png`, `drop_blocked.png` | 32 x 32 | 8 / 8 / 8 / 8 | white, tinted; **blocked has diagonal hatching** so it reads without colour |
| [ ] | `picture_box.png` | 64 x 64 | 16 / 16 / 16 / 16 | frame for the 380 x 220 item picture |
| [ ] | `choice_card_{normal,hover,current}.png` | 48 x 74 | 12 / 12 / 12 / 12 | gunsmith choices, 140 x 74 |
| [ ] | `swatch_frame_{normal,current}.png` | 54 x 34 | 6 / 6 / 6 / 6 | paint swatch border; centre transparent |

### 6.3 Item icons (`assets/ui/icons/items/`)

One per item id in `game/Gear/Items.cs` (mods can add ids, so the code will look up `<id>.png` and fall back to
today's drawing). **Canvas = footprint x 58 px at @1x**, art inside an 8 px margin, transparent background,
drawn in the item's **unrotated** footprint (the code turns it when the player rotates the item). Side view,
muzzle to the right, like the flat orthographic side view the 3D photos use.

| Done | Id | Item | Footprint | Canvas @1x |
|---|---|---|---|---|
| [ ] | `mag20` | 20-round magazine | 1 x 2 | 58 x 116 |
| [ ] | `mag30` | 30-round magazine (longer) | 1 x 2 | 58 x 116 |
| [ ] | `bandage` | Field dressing | 1 x 1 | 58 x 58 |
| [ ] | `rice` | Sticky rice parcel (banana leaf) | 1 x 1 | 58 x 58 |
| [ ] | `optic_stock` | 6x field scope | 3 x 1 | 174 x 58 |
| [ ] | `optic_scope` | 4x combat scope | 3 x 1 | 174 x 58 |
| [ ] | `optic_reddot` | Red dot sight | 2 x 1 | 116 x 58 |
| [ ] | `optic_holo` | Holographic sight | 2 x 1 | 116 x 58 |
| [ ] | `muzzle_stock` | Flash hider | 1 x 1 | 58 x 58 |
| [ ] | `muzzle_suppressor` | Suppressor | 2 x 1 | 116 x 58 |
| [ ] | `muzzle_compensator` | Compensator | 1 x 1 | 58 x 58 |
| [ ] | `side_flashlight` | Weapon light | 2 x 1 | 116 x 58 |
| [ ] | `side_laser` | Laser pointer | 1 x 1 | 58 x 58 |
| [ ] | `grip_vgrip` | Vertical foregrip | 1 x 1 | 58 x 58 |
| [ ] | `rice_sacks` | Sack of rice (20 kg) | 2 x 2 | 116 x 116 |
| [ ] | `field_radio` | Field radio (backpack set) | 2 x 2 | 116 x 116 |
| [ ] | `supplies` | Building supplies (planks, sandbag, tin, rope) | 1 x 1 | 58 x 58 |
| [ ] | `intel` | Intel (folder of papers, **no lettering**) | 2 x 2 | 116 x 116 |

Priority: the six with no 3D model (bandage, rice, rice_sacks, field_radio, supplies, intel) are hand-drawn
shapes today. Attachments and magazines are currently photographed from their 3D models at runtime; painted
versions are welcome but must match each other.

Weapon silhouettes (`assets/ui/icons/weapons/`, 256 x 80, muzzle right; armory, soldier rows, later HUD):
`rifle_97232` scoped battle rifle, `rifle_4121` black rifle, `smg_3310` wire-stock SMG, `shotgun_5507` pump
shotgun, `sniper_6633` suppressed marksman rifle, `lmg_7741` light machine gun, `dmr_8812` wooden marksman rifle.
Optional; the fitted rifle on the HUD stays a live photo.

### 6.4 HUD icons (`assets/ui/icons/hud/`, 16 x 16 @1x, white on transparent, tinted in code)

| Group | Files |
|---|---|
| Stance | `stance_standing`, `stance_crouched`, `stance_running` |
| Weather (`Weather.Describe`) | `weather_clear`, `weather_clear_wet`, `weather_drizzle`, `weather_rain`, `weather_storm` |
| Time (`TimeOfDay.Describe`) | `time_dawn`, `time_morning`, `time_midday`, `time_afternoon`, `time_dusk`, `time_night` |
| Squad | `order_follow`, `order_hold`, `order_move`, `order_weapons_free`, `order_hold_fire`, `squad_down`, `squad_kia` |
| Weapon | `mode_semi`, `mode_auto`, `mag_pip`, `tag_suppressed`, `tag_light`, `tag_laser`, `reload` |
| Health | `dressing`, `venom`, `bleeding` |
| Compass (20 x 20) | `compass_notch`, `marker_objective`, `marker_waypoint`, `marker_job` |
| Centre | `crosshair_dot` (8 x 8), `hitmarker` (32 x 32), `detect_chevron` (16 x 16), `arc_segment` (64 x 16, a curved bar segment), `intel_ring` (48 x 48 track) |
| World | `alert_query`, `alert_bang` (64 x 64), `objective_pointer` (24 x 24) |
| Overlay | `vignette.png` (512 x 288, soft dark-to-transparent; tinted red for hurt) |
| Talk log | `talk_radio` (12 x 12) |

### 6.5 Map markers (`assets/ui/map/`, 24 x 24 @1x unless noted; grease-pencil / ink look)

`player_arrow` (amber, points up), `waypoint`, `objective_x`, `lz_ring`, `home`, `your_pack`, `job_ring`,
`checkpoint`, `hamlet_dot` (8 x 8), `village`, `town`, and support badges `support_hostile`, `support_wary`,
`support_friendly`, `support_loyal` (each a **different shape**, e.g. crossed / open / single ring / double
ring, plus its colour). Later: `friendly_camp`, `firebase`, `market_town`, `provincial_town`.
Also `paper_grain.png` (256 x 256, tileable, multiply, very faint) and `scale_cap.png` (4 x 12).

### 6.6 Radio and build (`assets/ui/radio/`)

Building pictures, 96 x 64, small isometric-ish drawings in the game's blocky style: `build_tent`,
`build_sandbags`, `build_tower`, `build_crate`, `build_shelter`, `build_fire`, `build_lamp`.
Later: operation kind icons, 32 x 32: `op_radio`, `op_intel`, `op_cache`, `op_officer`, `op_prisoner`,
`op_recon`, `op_eavesdrop`, `op_mast`, `op_fuel`, `op_capture`, `op_ambush`, `op_pilot`, `op_drop`,
`op_trader`, `op_defend`.

### 6.7 Pause menu theme pieces (`assets/ui/theme/`)

`check_on.png`, `check_off.png` (20 x 20), `slider_track.png` (32 x 6, 6 / 0 / 6 / 0), `slider_grabber.png`
and `slider_grabber_hover.png` (16 x 20), `option_arrow.png` (12 x 8), `popup_panel.png` (32 x 32,
8 / 8 / 8 / 8), `focus.png` (32 x 32, 8 / 8 / 8 / 8, a 2 px amber outline), plus the button set from 6.1.

### 6.8 Cursor (`assets/ui/cursor/`)

`cursor_pointer.png` 32 x 32 (hotspot 2, 2), `cursor_grab.png` and `cursor_drag.png` 32 x 32 (hotspot 16, 16),
`cursor_map.png` 32 x 32 crosshair (hotspot 16, 16). Ink with a light 1 px edge so it shows on paper and canvas.

---

## 7. Technical rules

1. **PNG with straight alpha**, sRGB, no premultiplication, no colour profile tricks. Godot imports them as is.
2. **Power-of-two is not required.** Use the sizes above exactly.
3. **@1x and @2x** for everything (`name.png`, `name@2x.png`). HUD icons are used at @1x pixel size; pages scale
   0.8x to 2.4x, so the @2x versions matter there.
4. **9-slice**: corners keep their size, edges and centre stretch (Godot `StyleBoxTexture` / `NinePatchRect`,
   axis stretch "tile fit" for textured edges). Keep stitching, rivets and wear **inside the corners**; edges
   and centre must stretch or tile without visible repeats or smeared detail. State the margins in the file
   list; @2x margins are double.
5. **No text in images.** No letters, numbers, stencilled words, "SECRET" or "RICE" on icons. The game draws
   words (translation, mods, accessibility).
6. **Tintable pieces are white or greyscale** (marked above): the code multiplies them by the palette colour.
7. **Same light** everywhere: soft, from the top-left. Same line weight across an icon set (1.5 px at @1x for
   HUD icons, 2 px for item icons).
8. **Legible at 1280 x 720**: HUD icons must read at 16 px; avoid detail under 2 px; give white HUD glyphs a soft
   1 px dark edge or shadow so they show over bright jungle and rain.
9. **Colour-blind safe**: never rely on red vs green alone. Drop blocked = hatching, support levels = shapes,
   squad down / KIA = distinct icons, detection = arc length as well as colour.
10. **Subtle wear, not noise**: no film grain, no JPEG-looking dirt, no full-image scratches. Check each frame
    stretched to 4x its size.
11. **Edges**: panels with soft alpha edges need 1-2 px of transparent padding so filtering doesn't clip them.
12. **Folders**:

        assets/ui/
          frames/   kit/   map/   radio/   theme/   cursor/
          icons/items/   icons/weapons/   icons/hud/

13. **Names**: lower-case `snake_case`, item and weapon icons named by their **id** from the code
    (`mag20.png`, `rifle_4121.png`), states as a suffix (`button_hover.png`), scale as `@2x`.
14. Deliver a contact sheet (`assets/ui/_preview.png`) showing every piece on dark green and on khaki paper.

---

## 8. Sample prompts for Codex

Each prompt is self-contained: paste it as is.

### 8.1 Panel frame set

> Create UI panel textures for a 3D jungle tactics game set in a fictional late-1960s war. Style: olive drab
> canvas and webbing, restrained and clean, subtle wear only (scuffed edges, faint stitching), no grunge noise,
> no text, no insignia, no flags. Soft light from the top-left.
> Make PNGs with straight (non-premultiplied) alpha, each at @1x and @2x (double size, `@2x` suffix):
> 1. `panel_canvas.png` 96 x 96: dark field-canvas fill (`#161B12`, about 90% opaque in the centre), a stitched
>    olive (`#4A5233`) border; 9-slice margins 24 px on every side (all detail inside the corners, edges must
>    stretch cleanly).
> 2. `panel_canvas_accent.png`: the same with a 2 px amber (`#FFC74D`) line along the top edge.
> 3. `panel_paper.png` 128 x 128: worn khaki paper (`#C9B98A`, highlight `#EFE6CC`), faint fold line, plain
>    centre for dark typed text; 9-slice 32 px.
> 4. `panel_hud.png` 32 x 32: near-black, soft-edged, 55% alpha; 9-slice 10 px.
> Leave 1 px transparent padding round soft edges. Also give a preview of each stretched to 600 x 300.

### 8.2 Button and tab set

> Create a button and tab set for a jungle-war tactics game UI (fictional sides, no text, no insignia). Material:
> olive canvas with small brass corner rivets, gunmetal edges, subtle wear. Light from the top-left. PNG, straight
> alpha, @1x and @2x.
> - Secondary buttons `button_{normal,hover,pressed,disabled}.png`, 48 x 42, 9-slice 12 px all sides: dark
>   translucent canvas; hover slightly lighter; pressed darker and shifted 1 px down; disabled flat and faded.
> - Primary buttons `button_primary_{normal,hover,pressed,disabled}.png`, 48 x 42, 9-slice 12 px: olive
>   `#6B7847` canvas, brass `#A88A45` corner rivets.
> - Tabs `tab_{normal,hover,selected}.png`, 48 x 38, 9-slice 12 / 10 / 12 / 10: normal transparent with a faint
>   outline; hover a faint light fill; selected olive fill with a 3 px amber `#FFC74D` bottom edge.
> - `keycap.png` 24 x 24, 9-slice 8 px: a small worn key plate, light top face.
> The game draws all labels; the centre must stay plain enough for light text (`#EDE8D6`) at 15-16 px. Buttons
> stretch to 195-420 px wide: check they look right stretched.

### 8.3 Item icon sheet

> Paint inventory item icons for a jungle tactics game with blocky low-poly art, late-1960s field equipment,
> fictional sides. Flat side view, muzzle or front to the right, soft light from the top-left, 2 px dark outline,
> muted military colours (olive `#4A5233`, gunmetal `#3A3E40`, khaki `#C9B98A`, wood `#7A5B36`), transparent
> background, no text or markings of any kind. Each icon sits inside an 8 px margin on a canvas sized by its grid
> footprint (58 px per cell at @1x); also export @2x. Straight-alpha PNG, file named by id:
> `mag20` 58 x 116 (steel box magazine, upright), `mag30` 58 x 116 (longer, curved), `bandage` 58 x 58 (field
> dressing roll in a wrapper), `rice` 58 x 58 (sticky rice parcel tied in banana leaf), `optic_stock` 174 x 58
> (long 6x scope), `optic_scope` 174 x 58 (shorter, wider 4x scope), `optic_reddot` 116 x 58, `optic_holo`
> 116 x 58, `muzzle_stock` 58 x 58 (flash hider), `muzzle_suppressor` 116 x 58, `muzzle_compensator` 58 x 58,
> `side_flashlight` 116 x 58, `side_laser` 58 x 58, `grip_vgrip` 58 x 58, `rice_sacks` 116 x 116 (bulging
> hessian sack), `field_radio` 116 x 116 (olive backpack radio with handset and whip antenna), `supplies` 58 x 58
> (planks, a sandbag, rope), `intel` 116 x 116 (manila folder with papers and a plain red band, no lettering).
> Same line weight and lighting on all of them. Also make a contact sheet on dark green `#161B12`.
