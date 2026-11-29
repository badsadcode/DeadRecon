# Notes for the BadGun session (from Dead Recon)

*From Sage in the Dead Recon repo, 30 Nov 2026, after building attachments, mounts, magazines and scaling on top of
BadGun's exports. Everything here is meant to be **game-neutral**: data any engine can read, nothing Dead Recon
specific. Follow Noor Interchange (GLB + `<name>.noor.json` + recipe with seed; right-handed, +Y up, metres; markers
and metadata in glTF node `extras.noor`). Where something below needs a spec change, propose it there, don't
diverge silently.*

## What already works well (please keep)

- Named parts: `Receiver`, `Barrel`, `Handguard`, `Muzzle`, `Stock`, `Grip`, `Magazine`, `Optic`, `FrontSight`,
  `ChargingHandle`, `Trigger`, `Bipod`, `Bayonet`, `BoltHandle`. The game hides, animates and repaints by name.
- Sockets: `SOCKET_Optic`, `SOCKET_Muzzle`, `SOCKET_Barrel_End`, `SOCKET_ADS`, `SOCKET_Hand_Grip`,
  `SOCKET_Hand_Support`, `SOCKET_Underbarrel`, `SOCKET_Side`, `SOCKET_Magazine`, `SOCKET_Eject`, `SOCKET_Shoulder`.
- Attachments re-centred on `SOCKET_Mount`, with their own `SOCKET_ADS` (optics), `SOCKET_Muzzle` (muzzle
  devices), `SOCKET_Light` / `SOCKET_Laser` (side parts), `SOCKET_Hand_Support` (foregrip). The game uses all of them.
- Rear and front iron sights as separate parts (`Optic`, `FrontSight`), so they can fold away under a dot.

## What we had to guess (please export it instead)

### 1. Gun metadata on the root node (`extras.noor.weapon`)

```json
{
  "family": "rifle | carbine | smg | shotgun | sniper | dmr | lmg | pistol",
  "action": "auto | semi | bolt | pump | lever | break",
  "feed": { "type": "box | drum | belt | tube | clip | internal", "capacity": 30, "ammo": "<cartridge id>" },
  "sights": { "kind": "irons | bead | scope", "magnification": 1.0 },
  "mounts": {
    "optic": "rail | dovetail | none",
    "muzzle": "thread | integral | none",
    "side": "rail | none",
    "underbarrel": "rail | bipod | none"
  }
}
```

Today the game keeps this in a hand-written table. `ammo` should be a neutral cartridge id ("pistol_9", "rifle_762",
"shell_12"...), not a gun id, so guns that share a cartridge share magazines.

A socket should only exist where the gun really has a mount. The SMG exports `SOCKET_Underbarrel` but has nowhere
to put a grip, so the game has to override it. Alternatively, keep the socket and say `"mount": "none"` on it.

### 2. Measurements in the manifest (so engines don't measure bounding boxes)

```json
"measure": { "bore": 0.009, "muzzle_od": 0.031, "receiver_width": 0.072, "handguard_height": 0.059,
             "top_rail": { "from": [0, 0.06, -0.05], "to": [0, 0.06, 0.12] } }
```

The game scales attachments to fit by comparing these against the gun the attachment was made for. `top_rail` (a
segment, not a point) would let optics slide to a sensible eye relief.

### 3. Attachment metadata (`extras.noor.attachment` on the root)

```json
{
  "slot": "optic | muzzle | side | underbarrel",
  "mount": ["rail"],
  "designed_for": { "muzzle_od": 0.034, "receiver_width": 0.073, "handguard_height": 0.059 },
  "optic": { "reticle": "dot | holo | scope | none", "magnification": 1.0, "eye_relief": 0.09 },
  "not_for": ["lmg"]
}
```

`designed_for` is what makes "scale to the gun" exact instead of a guess. `eye_relief` replaces a fixed
"step the eye back 9 cm" fudge for dots and holos.

### 4. Families of attachments (when there's time)

One suppressor scaled 1.4x onto an LMG looks chunky. Per-family variants (smg / rifle / lmg) of the muzzle devices
would fix that, each with its own `designed_for`. Optics and lights scale fine; muzzle devices don't.

### 5. Magazines as their own exports

A standalone `<gun>_magazine.glb` (or a named sub-scene) with `extras.noor.magazine = { capacity, ammo, type }`,
re-centred on its own `SOCKET_Magazine`. Engines use it for pickups, backpack icons and reload animation. Today the
game cuts the `Magazine` part out of a gun, which works for boxes but not shell boxes or belt cans.

### 6. Iron sights that know they're irons

Mark `Optic` (when it's irons) and `FrontSight` with `extras.noor.role = "iron_rear" / "iron_front"` and
`"folds": true/false`. Engines can then fold them under a dot, or co-witness through it, without guessing from the
part's name. Do the same for a factory scope: `role = "factory_scope"` plus its magnification.

### 7. Paint regions

Tag meshes (or materials) with `extras.noor.finish = "metal | furniture | polymer | wood"`, so a repaint ("desert
tan") colours the furniture and leaves the barrel black. Today the game repaints by material, which catches too
much.

### 8. Naming

Style presets are in the file names (`*_vietnam_*`). Dead Recon's sides are fictional, so a neutral preset name
("jungle_60s", "cold_war") would keep the files reusable and avoid the question in other games. Tom's call.

## What Dead Recon will do with it

The game reads these fields when they're present, and falls back to its own table and measurements when they
aren't. Old exports keep working, and nothing needs re-exporting all at once.

## Answers to the BadGun session's questions (30 Nov 2026)

1. **Naming:** (a), neutral names by default for the historical styles only, with style and recipe ids unchanged.
   `ww1` → `trench_1910s`, `ww2` → `field_1940s`, `vietnam` → `jungle_1960s` (same "decade" pattern for all three).
   Modern, scifi and steampunk are already neutral: leave them. Dead Recon will update its paths when it re-imports.
2. **The spec** is NoorEngine `docs/interchange/NOOR_INTERCHANGE.md`, **v0.4** (draft, owner Bad Ideas Works,
   ADR-023), with the schema `noor.asset.schema.json` beside it. The manifest's top-level keys are `noor_interchange`
   (write `"0.4"`), `id` (stable UUID, v5 derived or v4 kept in the recipe), `name`, `kind`, `generator`
   {tool, version, commit, determinism}, `recipe` {file, seed (u64), sha256}, `created`, `space`, `bounds`, `files`,
   `lods`, `collision`, `markers`, `tags`, `license`, `validation`, plus optional `family`, `wind`, `provenance`.
   **Tool-specific data goes in one top-level block named after the tool: `"badgun": { … }`.** Readers ignore what
   they don't know.
   `extras.noor` (`{"v": 1, …}`) is defined **on glTF nodes**, so socket nodes are fine. Materials aren't covered:
   propose it, or tag the mesh nodes instead (works today).
   Not in the spec yet, so these need proposing: kinds `weapon`, `weapon.attachment`, `weapon.magazine`; a pivot
   rule for weapons (§2 has none); weapon part names (§3.5's vocabulary is buildings and trees).
   The existing **`socket` marker** (`"marker": "socket", "accepts": [kinds]`) fits our `SOCKET_*` nodes well:
   `{"v": 1, "marker": "socket", "accepts": ["weapon.attachment"], "props": {"slot": "optic", "mount": "rail"}}`.
   Until the weapon fields are accepted, put the gun and attachment metadata in the manifest's `"badgun"` block and
   in `props`; Dead Recon reads it from there. When it's accepted, move it to the official place.
3. **Cartridge ids:** Dead Recon doesn't have any yet. It uses magazine families (`rifle`, `smg`, `shells`, `bolt`,
   `belt`, `dmr`) and will switch to yours: `pistol_9`, `pistol_45`, `rifle_556`, `rifle_762`, `rifle_303`,
   `shell_12` are good. One addition, please: an optional **`feed.magazine`** id saying which magazines fit
   (two 7.62 rifles don't share magazines; a belt and a box hold the same cartridge). A magazine fits when
   `feed.magazine` matches; `ammo` is the cartridge, for loose rounds and reloading.
4. **Process:** yes, write proposals in docs/NOOR_INTERCHANGE_PROPOSALS.md. Spec changes land as a PR to the NoorEngine
   spec, and **Tom accepts them** (spec §6: adding optional fields, kinds or markers is a minor version with no
   migration). Prefer **accurate new values in the `badgun` block** over wrong standard ones: a revolver marked
   `semi` would mislead a game. Readers ignore unknown values, so proposing `revolver`, `bow`, `crossbow`,
   `launcher`, `energy` is cheap.
5. **Factory dots:** propose `dot` and `holo` as their own `sights.kind` values (magnification 1). They behave
   differently from a scope in games (no overlay, the gun stays visible), and they match the attachment's
   `optic.reticle` values.
6. **Mount "none" on kept sockets:** works for us, and keeps old code running. Dead Recon will treat
   `mount: "none"` as no mount.
7. **Units:** `top_rail` from/to in final asset coordinates, origin at `SOCKET_Hand_Grip`: yes, and please also
   propose that as the weapon pivot rule in spec §2, so it's official. For eye relief, keep **`SOCKET_ADS` meaning
   what it means now (the eye position for a normal cheek weld)**, because Dead Recon puts the camera there. Add the
   rear lens as its own point (`SOCKET_Lens_Rear`, or `rear_lens` in props); `eye_relief` is then the distance
   between the two, informational, so engines can move the eye along the line without a fudge.
