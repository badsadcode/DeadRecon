# Vehicles: the plan

Sage's pick for the next big thing (29 Nov 2026), Tom agreed: the region is 8 km across with 32 km of roads, and
walking home after every job gets long. A vehicle is a trade: fast, but loud. Everyone hears an engine.

## Phase 1: a jeep you can steal (done, 29 Nov)

Built: `game/Vehicles/` (Jeep.cs, VehicleSaves.cs, glass.gdshader). ~70 km/h on a road; off the road the jungle is
too dense for anything but short hops. Trees are solid via a pool of collision cylinders that follows the moving
jeep. Parked jeeps that find themselves inside something (rocks stream in late) move to clear ground. Tom's
additions: a real glass windscreen (sky reflections; mud when wet, dust when dry, washed by rain; drops; wipers
clearing two arcs) and **V** for a third-person chase camera (the mouse swings it round).

- **One vehicle: an open military jeep**, built in code (blocky, olive) until there's a model. Physics with four
  wheels (Godot's VehicleBody3D): grips on roads, slides and bogs a little in the jungle, can't climb cliffs.
- **Trees are solid** (trunks push it back and stop it), rocks and buildings already are.
- **F** at the driver's door: get in. WASD drive, Space handbrake, F get out. First-person from the driver's seat;
  the view turns with the jeep and you can still look around. No shooting while driving.
- **Loud**: guards hear an engine from 120 m (more when it revs). Driving up to a camp is announcing yourself.
- **Where jeeps are**: parked at checkpoints and at some enemy camps. Take one. A jeep you drove stays where you left
  it (saved with home), so it can be your ride for the next job.
- Engine sound, made by the synthesiser like everything else.

## Phase 2: the road gets busy

- Enemy jeeps driving the roads (a patrol with wheels), convoys, the Colonel's car (it can stop breaking down).
- Passengers: your squad rides along (up to three seats).
- Damage: shoot the tyres, the engine smokes and dies, it burns.

## Phase 3 (maybe)

- A truck (cargo: supplies, prisoners, the whole squad), river boats, a real model from Tom.
- Steal-the-truck mission. Ambushes on the road that involve something other than walking.
