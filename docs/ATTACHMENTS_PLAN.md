# Attachments and the gunsmith: making it make sense

*Design draft, 30 Nov 2026. Sage, from Tom's play-test ("sometimes it doesn't make any sense what can be placed on
the weapon", and the SMG's front sight post sitting in the middle of the holo window). For Tom (and Noor) to mark up.*

> **Status, 30 Nov 2026: step 1 (mounts and fits) is in.** Guns carry `family` and `optic_mount` /
> `muzzle_mount` / `side_mount` / `under_mount` / `stock_optic` (content/game/weapons.json; the table below as
> written); attachments carry `mount` and optional `not_on` + `not_on_why` (items.json). `WeaponDef.Refuses(item)`
> gives the reason; `Kit.Fit` enforces it; factory parts (irons, own scope, flash hider) stay on the gun and are
> named per gun; changing guns takes off what doesn't fit into the bag (`Kit.Conform`, also on load). The gunsmith
> shows each slot's mount, crosses out what won't fit and says why on hover/click; item details say whether a part
> fits your gun. Test: `--fittest=<dir>`.
>
> **Step 2 (magazines per gun) is in.** Guns name their `ammo` (rifle, smg, shells, bolt, belt, dmr); magazines
> too (new: 32-round SMG magazine, box of 12 shells, 5-round clip, 100-round belt box, 20-round marksman magazine).
> A gun loads only its own; the HUD counts mags / boxes / clips / shells; the shotgun loads shell by shell (about
> half a second each); guards carry spares for *their* gun (so taking it is a choice); restocks and rewards give
> your gun's ammo; the backpack says what each magazine is for. Old saves holding a non-rifle gun with only rifle
> magazines get them converted once. Test: `--magtest=<dir>`.
>
> **Step 3 (option b, scaling) is in.** `RifleBuilder.Scales`: muzzle devices scale by the gun's muzzle diameter,
> optics by its receiver's width, rail parts by its handguard's height, each against the battle rifle (clamped:
> muzzle .8-1.4, optic .85-1.2, rail .8-1.25). SMG ≈ .85 all round, LMG ≈ 1.2-1.4. Aim points come from each
> optic's own `SOCKET_ADS` (scaled with it); the light and laser shine from their `SOCKET_Light` / `SOCKET_Laser`.
> Test: `--sizetest=<dir>` (every gun kitted out, the gunsmith and an aimed view each). Per-family suppressor models
> (option a) can come later from BadGun.
>
> **BadGun's data is in (30 Nov 2026).** The seven guns were re-exported from their embedded recipes with the new
> BadGun (style `jungle_1960s`, `--magazine`), plus the game's attachments (muzzle devices per family: smg / rifle /
> lmg). Each GLB has a `.noor.json`; `game/Gear/Interchange.cs` reads its `badgun` block. Facts now come from the
> data: family, mounts (all optics are on scope rings now, LMG and sniper have bipods), capacity, feed type, the
> magazine family (`rifle_762_box_20`, `pistol_9_box_23`, `shell_12`, `rifle_762_belt_200`...), attachment `mount`,
> `not_for` and `designed_for` sizes (exact scaling), paint regions (`finishByMaterial`), each gun's own magazine model.
> The tables in weapons.json / items.json stay for gameplay numbers and as the fallback. Old exports are in
> `assets/weapons/old` (local only).

## Where it stands (before step 1)

The code is `game/Gear/Items.cs` (the attachments), `Kit.Fit` (the only rule), `RifleBuilder` (puts the model
together) and `Weapons.cs` (seven guns).

- **One rule:** an attachment goes in its slot (optic, muzzle, side, underbarrel). Any gun, any attachment.
- **Every attachment was made for one rifle** (`*_vietnam_97232`, the scoped battle rifle). On the others it's
  placed at their sockets but sized for that rifle.
- **"Stock" items are confused.** `optic_stock` is called "6x field scope" whatever the gun; on the iron-sighted guns
  it means their irons. `muzzle_stock` is "Flash hider" on everything, including the sniper's built-in suppressor.
- **Magazines are universal:** a 20 and a 30, used by every gun, even the 100-round LMG and the shotgun.

What that allows today, which it shouldn't:

| Gun | Nonsense allowed now |
|---|---|
| Pump shotgun | suppressor, compensator, 4x scope |
| Suppressed marksman rifle (bolt) | compensator or flash hider *replacing* its built-in suppressor; red dot instead of its 9x scope |
| Light machine gun | 30-round rifle magazines; vertical grip under the bipod |
| Wire-stock SMG | 6x scope ("stock") on an SMG with irons; rifle magazines |
| Wooden marksman rifle | no handguard, but takes a foregrip and a side light anyway |

**Fixed today:** a dot or holo on an iron-sighted gun now hides the front sight post (the `FrontSight` part) as well
as the rear sight.

## The proposal: mounts, not slots

Each gun says **what it can take, where**. Each attachment says **what mount it needs**. The gunsmith shows only what
fits, and greys out the rest with the reason ("needs a rail: this one has a dovetail").

### 1. Guns get a mount list

Add it to each gun's entry in `weapons.json`:

```json
"mounts": {
  "optic":       { "type": "rail",   "stock": "irons" },
  "muzzle":      { "type": "thread", "stock": "flash_hider" },
  "side":        { "type": "rail" },
  "underbarrel": { "type": "rail" },
  "magazine":    { "type": "smg_32" }
}
```

- **type:** what fits there: `rail` (anything for a rail), `dovetail` (old-style scope rings only), `thread`
  (muzzle devices), `integral` (built in, can't change), `none` (no mount at all).
- **stock:** what the gun comes with and goes back to when you take an attachment off: its irons, its own scope, its
  own suppressor. Each gun names its stock parts properly ("iron sights", "9x scope", "integral suppressor").

First pass for the seven guns (Tom to check):

| Gun | Optic | Muzzle | Side | Underbarrel | Magazine |
|---|---|---|---|---|---|
| Scoped battle rifle | dovetail (6x stock; 4x fits) | thread | rail | rail | rifle 20/30 |
| Black rifle | rail (irons; dots, holo, 4x) | thread | rail | rail | rifle 20/30 |
| Wire-stock SMG | rail (irons; dot, holo) | thread (suppressor only: compensator pointless) | rail | none | SMG 32 |
| Pump shotgun | none (irons) | none | rail (light only) | none | tube (6 shells, loaded one by one) |
| Suppressed marksman | dovetail (9x stock; 4x fits) | integral | none | none (bipod) | bolt 5 |
| Light machine gun | rail (irons; dot, holo, 4x) | thread (flash hider, compensator) | rail | none (bipod) | belt box 100 |
| Wooden marksman | dovetail (4x stock) | thread | none | none | DMR 20 |

### 2. Attachments get a mount type and a size class

```json
{ "id": "optic_reddot", "mount": "rail", "fits": ["rifle", "smg", "lmg"] }
```

`fits` is optional: by default anything with the right mount takes it. It's there for "the compensator is pointless
on an SMG".

### 3. Models: one per size class, not one per gun

BadGun attachments sized for "rifle" look wrong on the SMG. Two ways out, Tom's call:

- **(a) BadGun makes attachments per gun family** (rifle / SMG / LMG): three sizes of suppressor and so on. Most
  correct; three times the models.
- **(b) The game scales one model** to the mount (the socket's rail length, the barrel's diameter from the model's
  bounds). Cheaper; looks fine for optics and lights, can look odd for suppressors on very thin or thick barrels.

My suggestion: **(b) now**, and (a) for suppressors only when BadGun gets there. Per Noor Interchange, whatever BadGun
exports carries its mount type in `extras.noor` on the attachment's root node (`"mount": "rail"`), so the game reads
it instead of us typing it in.

### 4. Sights that behave

- With a dot or holo on a gun with irons: rear sight and front post fold away (done), *or* co-witness: keep the irons
  and lower the eye so they line up through the window. Folding is simpler and clearer; co-witness is more "real".
- Each optic's aim point comes from its own `SOCKET_ADS` (most already have one). Optics without it use a measured
  window centre.
- Magnified optics (4x, 6x, 9x) on the sniper/DMR: the scope overlay as now. On rails a 4x behaves the same.

### 5. Magazines per gun

Magazines name their type (`rifle_20`, `rifle_30`, `smg_32`, `lmg_box_100`, `dmr_20`, `bolt_5`); a gun takes only
its type. Picking up a dropped gun gives you its magazines as loot (guards carry spares for their own gun). The
shotgun reloads shell by shell from a box of loose shells (a "magazine" of 1, stack 25). This is the biggest change
for the game, because ammo becomes a reason to keep a gun or switch.

### 6. The gunsmith

- Slots show only the mounts the gun has (no underbarrel on the SMG, nothing at all on the shotgun's optic).
- Dragging an attachment over a slot: green if it fits, red with the reason if not.
- Stats panel shows what changes: recoil, noise, sway, aim speed, weight, and (new) **aim-down-sights speed** that
  heavier optics slow down.
- The "Vietnam-pattern" wording waits on Tom's call (fictional sides).

## Build order

1. **Mounts and fits** (data plus `Kit.Fit` plus greyed-out slots in the gunsmith). Stock parts named per gun. No new
   models. *About a day.*
2. **Magazines per gun** and ammo from guards' guns. *A day or two; touches the kit, loot, the HUD.*
3. **Scaling attachments to the mount** (option b) and the optic aim-point cleanup.
4. **New attachments**, if wanted: a bayonet (the black rifle has a socket), a bipod you can deploy prone, a
   period-correct 3x scope, a tape-wrapped "jungle" mag pair. BadGun first.

## Questions for Tom

- **Era:** red dots and holos are anachronistic for a late-sixties setting. Keep them (fun), make them rare, or swap
  them for period kit (aperture sights, a 3x "starlight-ish" night scope)?
- **Co-witness or fold** the irons under a dot?
- **(a) or (b)** for attachment models?
- **Magazines per gun:** yes now, or after the living world steps?
