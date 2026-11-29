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

## Phase 2: the road gets busy (done, 29 Nov)

Built: `Jeep.Damage.cs`, `Jeep.Seats.cs`, motor patrols in `Patrols.cs`. Test: `--jeep2test=<dir>`.

- **Enemy jeeps**: about a third of road patrols drive. An AI driver follows the road, slows for bends, turns
  round at the end (out of sight). A shot, an alarm, a rider spotting something or someone in the road: it brakes
  and everyone gets out and goes to look. Guards ignore the sound of their own jeeps.
- **Passengers**: your squad climbs in when you drive (passenger + two on the back bench), gets out when you stop
  and get out. Private Sausage rides in the cargo bed.
- **Damage**: shoot the tyres flat; the engine smokes, dies, burns and blows up into a wreck. Crashing hurts.
- **Convoys**: some motor patrols are 5-7 men in two jeeps, one behind the other (`Jeep.Follow`/`Convoy`): the one
  behind keeps 14-22 m back, the one in front waits if it drops behind, one halts and all halt.
- **The Colonel's car** (The Colonel, part 3): a dark staff car with red pennants behind an escort jeep (and a second
  jeep at the back if you were spotted stealing the papers). Ambush spots are now picked on drivable road: 150 m
  run-in, no stretch steeper than ~25 degrees, no switchbacks, no river to ford. Test: `--convoytest=<dir> [--spotted=1]`.
- Driving fixes found on the way: jeeps are placed by the height under all four wheels (they rolled over spawning on
  hillside roads); a low gear (help equal to the slope below 8 m/s: it could barely climb 18 degrees); enemy drivers
  don't circle back to a waypoint they passed, back up when stuck, and heave a jeep on its side back over.
- Roads cross rivers with no bridge: nothing on wheels can get across yet (NoorBridges).

## Phase 3 (maybe)

- A truck (cargo: supplies, prisoners, the whole squad), river boats, a real model from Tom.
- Steal-the-truck mission. Ambushes on the road that involve something other than walking.
