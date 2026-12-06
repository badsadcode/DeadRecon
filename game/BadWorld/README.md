# BadWORLD link

Lets Tom see and edit DeadRecon's generated world in [BadWORLD](https://github.com/badsadcode/BadWORLD) and hands
his changes back to the game. How it works: BadWORLD's `docs/GAME_ROUNDTRIP.md`.

- `Bridge/` and `Kit/`: **copies** of BadWORLD's `BadWorld.Bridge` and its Godot kit (generic: overrides,
  placed objects, export helpers). Don't edit them here; update with BadWORLD's `integrations/godot/install.ps1`.
- `BadWorldLink.cs`: DeadRecon's ids and which models it can place.
- `BadWorldExport.cs`: `--badworld-export=<dir> [--badworld-region=x0,z0,x1,z1]` writes the foundation.
- `BadWorldTest.cs`: `--badworldtest=x,z` stands there and prints which changes were applied.

Hooks: `TreeScatter.Plant` (trees), `Landmarks.ApplyBadWorld` (landmarks), `Villages.Settlement` (houses),
`Main` (load, export, placed objects).
Open `deadrecon.badworld-game.json` in BadWORLD. Run the game with `--nooverrides` to play the world as generated.

Ids: trees `deadrecon:tree/<layer>/<ax>_<az>` (the same key felled trees use), landmarks
`deadrecon:landmark/<spot id>`, houses `deadrecon:village/<site>/house/<n>` (the n-th house built, the numbering
burnt houses use). A changed house still takes the random draws it always took (built nowhere), so every other
house in its village stays exactly as it was; villages without changes are byte-identical to before. Changing a tree layer's spacing or salt, or the landmark rules, changes ids: Tom's
edits there become conflicts (skipped and logged), never misapplied.

Villages themselves (plaza, well, stalls, fields) are view-only: their layout comes from the settle pass.
Not yet: the garrison, roads and terrain edits.
