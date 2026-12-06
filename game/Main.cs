using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DeadRecon.AI;
using DeadRecon.Combat;
using DeadRecon.Missions;
using DeadRecon.Player;
using DeadRecon.World;
using Godot;

namespace DeadRecon;

/// <summary>
/// Milestone-0 test scene: load the baked world, stream terrain and trees around a first-person walker.
/// User args (after "--"): --world=&lt;name&gt; (default jungle), --shots=&lt;dir&gt; to save a few screenshots and quit.
/// </summary>
public partial class Main : Node3D
{
	private BakedWorld _world = null!;
	private TerrainStreamer _terrain = null!;
	private TreeScatter _trees = null!;
	private GroundCover _cover = null!;
	private Weapon _weapon = null!;
	private Label _crosshair = null!;
	private Walker _walker = null!;
	private Label _hud = null!;
	private Guard _guard = null!;
	private readonly System.Collections.Generic.List<Guard> _guards = new();
	private Mission _mission = null!;
	private Weather _weather = null!;
	private TimeOfDay _time = null!;
	private static Vector3? _continueFrom;
	private static float _continueYaw;
	private static bool _carryOn;
	private static float? _lastHour;
	/// <summary>Set when a finished operation hands over to the next one right here (no saved operation to load).</summary>
	private static bool _carryOnOp;
	private Settlements _towns = null!;
	private Villages _villages = null!;
	private Rocks? _rocks;
	private DeadRecon.People.Squad? _squadNode;
	private DeadRecon.People.Wildlife? _wildlife;
	private DeadRecon.Gear.Kit _kit = null!;
	private DeadRecon.UI.KitScreen _kitScreen = null!;
	private DeadRecon.AI.Patrols? _patrols;
	private DeadRecon.People.VillageLife _life = null!;
	private DeadRecon.UI.PauseMenu _menu = null!;
	private ColorRect _hurt = null!;
	private Label _deathText = null!;
	private (Vector3 position, float yaw) _spawn;
	private bool _waitingForGround = true;

	public override void _Notification(int what)
	{
		// Closing the window mid-operation: save it if it's safe (otherwise the last safe save stays).
		if (what == NotificationWMCloseRequest) Mission.Current?.SaveIfSafe();
	}

	public override void _Ready()
	{
		var args = OS.GetCmdlineUserArgs();
		string Arg(string name, string fallback) =>
			args.FirstOrDefault(a => a.StartsWith($"--{name}="))?.Split('=', 2)[1] ?? fallback;

		DeadRecon.UI.Settings.Load();
		DeadRecon.UI.Settings.ApplyVideo(this);
		DeadRecon.Audio.Ambience.SetupBuses();
		_hud = new Label { Position = new Vector2(12, 10) };
		_hud.AddThemeColorOverride("font_shadow_color", Colors.Black);
		var layer = new CanvasLayer();
		layer.AddChild(_hud);
		AddChild(layer);

		// The baked world: the project's world/ folder when run from the project, or world/ next to the EXE.
		string dir = OS.HasFeature("editor") || OS.HasFeature("template") == false
			? ProjectSettings.GlobalizePath($"res://world/{Arg("world", "jungle")}")
			: Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath())!, "world", Arg("world", "jungle"));
		if (!File.Exists(Path.Combine(dir, "world.json")))
		{
			_hud.Text = $"No baked world at {dir}\nBake it first:\n  dotnet run -c Release --project tools/WorldBaker -- content/world/jungle.world.json";
			return;
		}
		_world = BakedWorld.Load(dir);
		// Tom's changes from BadWORLD (content/world/<world>.overrides.json). Not when exporting for BadWORLD:
		// it must see the world exactly as the code generates it. His sculpting goes into the ground before anything
		// (settlements, trees, the terrain mesh, collision) reads a height.
		var badworldExport = global::BadWorld.Godot.BadWorldExporter.FromCommandLine();
		if (badworldExport == null) { DeadRecon.BadWorld.BadWorldLink.Load(_world.Name); DeadRecon.BadWorld.BadWorldLink.ApplyHeights(_world); }
		_towns = Settlements.Load(dir, _world);
		bool testing = args.Any(a => a.StartsWith("--shots") || a.StartsWith("--aitest") || a.StartsWith("--treetest") || a.StartsWith("--raintest") || a.StartsWith("--missiontest") || a.StartsWith("--squadtest") || a.StartsWith("--hudtest") || a.StartsWith("--chartest") || a.StartsWith("--ragdolltest") || a.StartsWith("--movetest") || a.StartsWith("--guntest") || a.StartsWith("--rangetest") || a.StartsWith("--daytest") || a.StartsWith("--villagetest") || a.StartsWith("--lifetest") || a.StartsWith("--kittest") || a.StartsWith("--patroltest") || a.StartsWith("--jobtest") || a.StartsWith("--basetest") || a.StartsWith("--optest") || a.StartsWith("--squadbasetest") || a.StartsWith("--risktest") || a.StartsWith("--zootest") || a.StartsWith("--snaketest") || a.StartsWith("--rocktest") || a.StartsWith("--resumetest") || a.StartsWith("--downtest") || a.StartsWith("--meleetest") || a.StartsWith("--rivertest") || a.StartsWith("--moraletest") || a.StartsWith("--windtest") || a.StartsWith("--dogtest") || a.StartsWith("--tacticstest") || a.StartsWith("--chaintest") || a.StartsWith("--jeeptest") || a.StartsWith("--handlingtest") || a.StartsWith("--jeep2test") || a.StartsWith("--talktest") || a.StartsWith("--convoytest") || a.StartsWith("--uitest") || a.StartsWith("--regiontest") || a.StartsWith("--acttest") || a.StartsWith("--eventtest") || a.StartsWith("--handstest") || a.StartsWith("--fittest") || a.StartsWith("--magtest") || a.StartsWith("--sizetest") || a.StartsWith("--menutest") || a.StartsWith("--propview") || a.StartsWith("--calltest") || a.StartsWith("--poitest") || a.StartsWith("--slottest") || a.StartsWith("--garrisontest") || a.StartsWith("--gopstest") || a.StartsWith("--settingtest") || a.StartsWith("--boattest") || a.StartsWith("--exportmodels") || a.StartsWith("--packtest") || a.StartsWith("--misttest") || a.StartsWith("--perftest") || a.StartsWith("--lookat") || a.StartsWith("--badworld-export") || a.StartsWith("--badworldtest"));
		DeadRecon.World.Region.Persist = !testing;   // tests neither read nor write your saved valley
		DeadRecon.World.Region.Load(_world.Name, _towns);
		Foliage.Clear(); // static registry: a fresh run (new operation) re-registers what it plants

		var worldEnv = MakeEnvironment();
		AddChild(worldEnv);
		var sun = new DirectionalLight3D
		{
			RotationDegrees = new Vector3(-42, 35, 0), ShadowEnabled = true, LightEnergy = 1.3f,
			LightColor = new Color(1f, .93f, .80f), DirectionalShadowMaxDistance = 200,
		};
		AddChild(sun);
		var moon = new DirectionalLight3D { LightColor = new Color(.62f, .72f, 1f), LightEnergy = 0, DirectionalShadowMaxDistance = 120, ShadowBlur = 2 };
		AddChild(moon);

		_walker = new Walker { ProcessMode = ProcessModeEnum.Disabled };
		AddChild(_walker);
		var spawn = FindSpawn();
		GD.Print($"[start] a new game starts at {spawn.position.X:0.0},{spawn.position.Y:0.0},{spawn.position.Z:0.0} (by the water nearest the middle)");
		// After a finished operation the next one starts where you were standing.
		if (_continueFrom is { } here)
		{
			spawn = (here with { Y = _world.HeightAt(here.X, here.Z) + .2f }, _continueYaw);
			_continueFrom = null;
		}
		// With a home, you start there (unless you're carrying on from where an operation ended).
		DeadRecon.Base.HomeBase.Persist = !testing;
		if (!testing && !_carryOn && DeadRecon.Base.HomeBase.Saved is { } homeState)
		{
			var hb = new Basis(Vector3.Up, homeState.Yaw);
			var at = new Vector3(homeState.X, 0, homeState.Z) + hb * new Vector3(1.5f, 0, 2.5f);
			spawn = (at with { Y = _world.HeightAt(at.X, at.Z) + .3f }, Mathf.RadToDeg(homeState.Yaw));
		}
		_carryOn = false;
		DeadRecon.Gear.Kit.ClearLoot();
		Ladders.Clear();
		_spawn = spawn;
		_walker.GlobalPosition = spawn.position;
		_walker.Look(spawn.yaw, -4);
		DeadRecon.Gear.Kit.Persist = !testing;
		_kit = new DeadRecon.Gear.Kit { Player = _walker };
		AddChild(_kit);
		AddChild(new DeadRecon.Gear.IconBaker());
		_weapon = new Weapon { Walker = _walker };
		_walker.Camera.AddChild(_weapon);
		_crosshair = new Label { Text = "·", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		_crosshair.AddThemeFontSizeOverride("font_size", 34);
		_crosshair.SetAnchorsPreset(Control.LayoutPreset.Center);
		layer.AddChild(_crosshair);
		_hurt = new ColorRect { Color = new Color(.6f, 0, 0, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
		_hurt.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		layer.AddChild(_hurt);
		_deathText = new Label
		{
			HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visible = false,
			Text = "",
		};
		_deathText.AddThemeFontSizeOverride("font_size", 34);
		_deathText.AddThemeColorOverride("font_shadow_color", Colors.Black);
		_deathText.SetAnchorsPreset(Control.LayoutPreset.FullRect);
		layer.AddChild(_deathText);

		// The operation: picked before planting so the camp and landing zone are clearings.
		int seed = int.TryParse(Arg("seed", ""), out int fixedSeed) ? fixedSeed : (int)(Time.GetUnixTimeFromSystem() * 1000 % int.MaxValue);
		_mission = new Mission { World = _world, Player = _walker, Rifle = _weapon, SkipBriefing = testing };
		// Which operation: what the radio picked; otherwise (no home yet) go and steal a radio; at home, none.
		var op = Mission.Op.Intel;
		// An operation you quit in the middle of comes back first (tests: only the one they hand over).
		OperationSave.Persist = !testing;
		OperationSave? resume = OperationSave.Pending ?? (Mission.Next == null && !_carryOnOp ? OperationSave.Load() : null);
		OperationSave.Pending = null;
		var planFrom = spawn.position;
		if (Mission.Next is { } next)
		{
			op = next.Kind; seed = next.Seed; Mission.Next = null; OperationSave.Clear();
			if (Mission.NextChain is { } nc) { _mission.ChainId = nc.Id; _mission.ChainPart = nc.Part; }
			Mission.NextChain = null;
			_mission.Event = Mission.NextEvent; Mission.NextEvent = null;
		}
		else if (resume != null && Enum.TryParse<Mission.Op>(resume.Kind, out var resumeOp) && resumeOp != Mission.Op.None)
		{
			op = resumeOp; seed = resume.Seed;
			if (resume.ChainId != "") { _mission.ChainId = resume.ChainId; _mission.ChainPart = resume.ChainPart; }
			_mission.Event = resume.Event;
			planFrom = new Vector3(resume.PlannedX, resume.PlannedY, resume.PlannedZ);
			spawn = (new Vector3(resume.X, Math.Max(resume.Y, _world.HeightAt(resume.X, resume.Z)) + .2f, resume.Z), Mathf.RadToDeg(resume.Yaw));
			_spawn = spawn;
			_walker.GlobalPosition = spawn.position;
			_walker.Look(spawn.yaw, -4);
			_mission.SkipBriefing = true;
		}
		else { resume = null; if (!testing) op = DeadRecon.Base.HomeBase.Saved != null ? Mission.Op.None : Mission.Op.Radio; }
		_carryOnOp = false;
		if (Arg("op", "") is { Length: > 0 } opArg && Enum.TryParse<Mission.Op>(opArg, true, out var forced)) op = forced;
		// Tests: a garrison job without the radio (--op=Garrison --garrisonjob=motorpool|mast|papers|prisoners).
		if (op == Mission.Op.Garrison && Arg("garrisonjob", "") is { Length: > 0 } job)
			_mission.Event = new DeadRecon.Missions.EventOps.EventOp { What = DeadRecon.Missions.EventOps.GarrisonOp, Detail = job };
		if (Arg("gopstest", "") != "")
		{
			// The valley for this test: its own file, a couple of villagers in the garrison's cage.
			string rf = Path.Combine(Arg("gopstest", ""), "region_test.json");
			Directory.CreateDirectory(Arg("gopstest", ""));
			if (File.Exists(rf)) File.Delete(rf);
			DeadRecon.World.Region.TestFile = rf;
			DeadRecon.World.Region.Load(_world.Name, _towns);
			DeadRecon.World.Region.TestGarrisonPrisoner("Young Kiet of Bobai");
			DeadRecon.World.Region.TestGarrisonPrisoner("Sister Lan of Maekai");
		}
		if (Arg("setting", "") is { Length: > 0 } forcedSetting) Mission.ForceSetting = forcedSetting;
		else if (testing) Mission.ForceSetting = "";   // (tests are written against the usual places)
		_mission.Plan(seed, planFrom, op);
		Mission.ForceSetting = null;
		_mission.StartHour = resume != null ? resume.Hour
			: op == Mission.Op.None ? (TimeOfDay.Current?.Hour ?? _lastHour ?? TimeOfDay.StartHourFor(seed)) : _mission.Mods.Hour;
		if (DeadRecon.Base.HomeBase.Position is { } homePos) TreeScatter.Clearings.Add((new Vector2(homePos.X, homePos.Z), DeadRecon.Base.HomeBase.Radius + 4));
		Landmarks.Place(_world, _towns);   // points of interest (their clearings, before the trees plant)
		Garrison.Place(_world, _towns);    // the army's big camp (likewise)

		_terrain = new TerrainStreamer { World = _world, Viewer = _walker };
		_trees = new TreeScatter { World = _world, Viewer = _walker };
		_cover = new GroundCover { World = _world, Viewer = _walker };
		AddChild(_terrain);
		AddChild(new RiverRibbons { World = _world, Material = _terrain.WaterMaterial });
		AddChild(_trees);
		if (badworldExport != null)
		{
			DeadRecon.BadWorld.BadWorldExport.Run(badworldExport, this, _world, _towns, _trees, dir);
			SetProcess(false);          // the rest of _Ready didn't run: no frame may touch it before Quit
			SetPhysicsProcess(false);
			GetTree().Quit();
			return;
		}
		if (DeadRecon.BadWorld.BadWorldLink.Active) AddChild(DeadRecon.BadWorld.BadWorldLink.MakePlacedNode());
		AddChild(_cover);
		_villages = new Villages { World = _world, Towns = _towns, Viewer = _walker };
		AddChild(_villages);
		AddChild(new DeadRecon.Base.HomeBase { Player = _walker, World = _world });
		_squadNode = new DeadRecon.People.Squad { Player = _walker, World = _world, OnOperation = op != Mission.Op.None };
		AddChild(_squadNode);
		_wildlife = new DeadRecon.People.Wildlife { Player = _walker, World = _world, Towns = _towns };
		AddChild(_wildlife);
		AddChild(new DeadRecon.Base.Structures { Player = _walker, World = _world });
		_rocks = new Rocks { World = _world, Viewer = _walker };
		AddChild(_rocks);

		// The camp's guards: a grumpy patroller and a grumpier sentry by the radio desk.
		Guard AddGuard(Vector3 home, bool sentry)
		{
			home.Y = _world.HeightAt(home.X, home.Z) + .2f;
			var g = new Guard { WeaponId = DeadRecon.Gear.WeaponDef.ForGuard(new RandomNumberGenerator { Seed = (ulong)(home.X * 7919 + home.Z * 104729 + 3) }).Id, Target = _walker, Terrain = _terrain, World = _world, Home = home, Sentry = sentry, PatrolMin = 16, PatrolMax = 26 };
			AddChild(g);
			g.GlobalPosition = home;
			_guards.Add(g);
			_mission.Guards.Add(g);
			g.Edgy = _mission.Mods.Jumpy;
			return g;
		}
		if (_mission.Camped)
		{
		_guard = AddGuard(_mission.Camp + new Vector3(0, 0, -2), sentry: false);
		var sentryGuard = AddGuard(_mission.Desk + new Vector3(-.8f, 0, 1.6f), sentry: true);
		if (op is Mission.Op.Officer or Mission.Op.Capture) _mission.Officer = sentryGuard;
		sentryGuard.Leader = true;
		// Most camps keep a dog (Recruit: some; Veteran: all).
		if ((_mission.Mods.Dog && !testing) || Arg("dogtest", "") != "") _wildlife!.CampDog(_mission.Camp + new Vector3(-3, 0, 4), seed);
		_mission.RadioOperator = sentryGuard;
		if (op == Mission.Op.Prisoner) _mission.KeyHolder = sentryGuard;
		// Bigger camps than before: a second patroller always, and a pair roving round the edge.
		var g2 = AddGuard(_mission.Camp + new Vector3(4, 0, 5), sentry: false);
		if (!testing || op == Mission.Op.Intel && Arg("squadbasetest", "") != "")
		{
			var r1 = AddGuard(_mission.Camp + new Vector3(-20, 0, 0), sentry: false); r1.PatrolMin = 32; r1.PatrolMax = 45;
			var r2 = AddGuard(_mission.Camp + new Vector3(-22, 0, 3), sentry: false); r2.PatrolMin = 32; r2.PatrolMax = 45;
		}
		// The garrison (the operation's twists: light, normal, heavy; difficulty's in there): extra patrollers.
		var extra = new RandomNumberGenerator { Seed = (ulong)seed * 31 + 7 };
		int extras = testing ? 0 : _mission.Mods.ExtraGuards;
		for (int k = 0; k < extras; k++)
		{
			float a = extra.Randf() * MathF.Tau;
			var g = AddGuard(_mission.Camp + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 12, sentry: false);
			g.PatrolMin = 24; g.PatrolMax = 38;
		}
		}
		_mission.SpawnGuard = (home, sentry, setup) =>
		{
			home.Y = _world.HeightAt(home.X, home.Z) + .2f;
			var g = new Guard { WeaponId = DeadRecon.Gear.WeaponDef.ForGuard(new RandomNumberGenerator { Seed = (ulong)(home.X * 31 + home.Z * 17) }).Id, Target = _walker, Terrain = _terrain, World = _world, Home = _mission.Camp, Sentry = false, PatrolMin = 10, PatrolMax = 25 };
			setup?.Invoke(g);
			AddChild(g);
			g.GlobalPosition = home;
			_guards.Add(g);
			return g;
		};
		_mission.Trees = _trees;
		AddChild(_mission);
		// Jeeps (docs/VEHICLES_PLAN.md): yours where you left them, one at each checkpoint, maybe one at the camp.
		var jeeps = new Node3D { Name = "Jeeps" };
		AddChild(jeeps);
		DeadRecon.Vehicles.VehicleSaves.Spawn(jeeps, _walker, _world, _terrain, _towns, _mission.Camped && !testing ? _mission.Camp : null, seed);
		if (resume != null) _mission.Resume(resume);
		// Village people. Guards they ask you to deal with (checkpoints) are spawned through here.
		_life = new DeadRecon.People.VillageLife
		{
			Villages = _villages, Towns = _towns, Player = _walker, World = _world, Mission = _mission,
			SpawnGuard = (home, sentry) =>
			{
				home.Y = _world.HeightAt(home.X, home.Z) + .2f;
				var g = new Guard { WeaponId = DeadRecon.Gear.WeaponDef.ForGuard(new RandomNumberGenerator { Seed = (ulong)(home.X * 7919 + home.Z * 104729 + 3) }).Id, Target = _walker, Terrain = _terrain, World = _world, Home = home, Sentry = sentry, PatrolMin = 8, PatrolMax = 16 };
				AddChild(g);
				g.GlobalPosition = home;
				_guards.Add(g);
				return g;
			},
		};
		AddChild(_life);
		AddChild(new DeadRecon.People.JobBoard { Towns = _towns, Player = _walker, World = _world, Life = _life, SpawnGuard = _life.SpawnGuard });
		// Checkpoint garrisons and road patrols. Off in scripted tests (they'd wander into them), except their own.
		bool badworldTesting = Arg("badworldtest", "") != "";   // (it checks Tom's guard posts and patrols: they must spawn)
		if (!testing || Arg("patroltest", "") != "" || Arg("jobtest", "") != "" || Arg("acttest", "") != "" || badworldTesting)
		{
			_patrols = new DeadRecon.AI.Patrols
			{
				Towns = _towns, Player = _walker, World = _world,
				Spawn = (home, sentry, setup) =>
				{
					home.Y = _world.HeightAt(home.X, home.Z) + .2f;
					var g = new Guard { WeaponId = DeadRecon.Gear.WeaponDef.ForGuard(new RandomNumberGenerator { Seed = (ulong)(home.X * 7919 + home.Z * 104729 + 3) }).Id, Target = _walker, Terrain = _terrain, World = _world, Home = home, Sentry = sentry };
					setup?.Invoke(g);
					AddChild(g);
					g.GlobalPosition = home;
					_guards.Add(g);
					return g;
				},
				Despawn = g => { _guards.Remove(g); g.QueueFree(); },
			};
			AddChild(_patrols);
		}
		AddChild(new Garrison
		{
			World = _world, Viewer = _walker, Terrain = _terrain, Player = _walker,
			Spawn = testing && Arg("garrisontest", "") == "" && !badworldTesting ? null : (home, sentry, setup) =>
			{
				home.Y = _world.HeightAt(home.X, home.Z) + .2f;
				var g = new Guard { WeaponId = DeadRecon.Gear.WeaponDef.ForGuard(new RandomNumberGenerator { Seed = (ulong)(home.X * 7919 + home.Z * 104729 + 9) }).Id, Target = _walker, Terrain = _terrain, World = _world, Home = home, Sentry = sentry };
				setup?.Invoke(g);
				AddChild(g);
				g.GlobalPosition = g.Home;
				_guards.Add(g);
				return g;
			},
			Despawn = g => { _guards.Remove(g); g.QueueFree(); },
		});
		// The Boatmen (docs/LIVING_WORLD_PLAN.md step 4): landings, captains, trade boats on the rivers.
		AddChild(new Boatmen { World = _world, Towns = _towns, Player = _walker });
		AddChild(new Landmarks
		{
			World = _world, Towns = _towns, Viewer = _walker,
			Spawn = testing && Arg("poitest", "") == "" && !badworldTesting ? null : (home, setup) =>
			{
				home.Y = _world.HeightAt(home.X, home.Z) + .2f;
				var g = new Guard { WeaponId = DeadRecon.Gear.WeaponDef.ForGuard(new RandomNumberGenerator { Seed = (ulong)(home.X * 7919 + home.Z * 104729 + 5) }).Id, Target = _walker, Terrain = _terrain, World = _world, Home = home };
				setup?.Invoke(g);
				AddChild(g);
				g.GlobalPosition = home;
				_guards.Add(g);
				return g;
			},
			Despawn = g => { _guards.Remove(g); g.QueueFree(); },
		});

		_weather = new Weather { Camera = _walker.Camera, Environment = worldEnv.Environment, Sun = sun, Terrain = _terrain, Trees = _trees, Cover = _cover };
		AddChild(_weather);
		// The operation's weather (it still changes as the evening goes on).
		if (op != Mission.Op.None && !testing) _weather.SetNow(_mission.Mods.Weather);
		_time = new TimeOfDay
		{
			Environment = worldEnv.Environment, Sun = sun, Moon = moon, Sky = (ShaderMaterial)worldEnv.Environment.Sky.SkyMaterial,
			Hour = _mission.StartHour,
		};
		AddChild(_time);
		AddChild(new DeadRecon.World.RegionClock { Name = "RegionClock", Player = _walker });
		AddChild(new Fireflies { Camera = _walker.Camera, World = _world });
		AddChild(new Atmosphere { Camera = _walker.Camera, World = _world });
		if (Arg("nomist", "") == "") AddChild(new MistBanks { World = _world, Viewer = _walker });   // valley mist, in patches (Tom's photos)
		AddChild(new DeadRecon.Audio.Ambience { Camera = _walker.Camera });
		AddChild(new DeadRecon.Combat.Ballistics());
		_walker.SurfaceAt = p =>
		{
			var (gx, gz) = _world.ToSample(p.X, p.Z);
			if (_world.IsWet((int)gx, (int)gz) || (_towns.FieldAt(p.X, p.Z) > .9f && p.Y < _world.HeightAt(p.X, p.Z) + .3f)) return DeadRecon.Audio.Synth.Surface.Water;
			if (p.Y > _world.HeightAt(p.X, p.Z) + .6f) return DeadRecon.Audio.Synth.Surface.Wood;   // floors, verandas, stairs
			if (_towns.RoadAt(p.X, p.Z) > .4f || _towns.YardAt(p.X, p.Z) > .5f)
				return _weather.Wetness > .45f ? DeadRecon.Audio.Synth.Surface.Mud : DeadRecon.Audio.Synth.Surface.Dirt;
			return _weather.Wetness > .45f ? DeadRecon.Audio.Synth.Surface.Mud : DeadRecon.Audio.Synth.Surface.Leaves;
		};

		// Player HUD (the debug text above is F3) and the Esc menu.
		// (--clean=1: photo runs for the devlog, no HUD or debug text)
		layer.AddChild(new DeadRecon.UI.Hud { Player = _walker, Rifle = _weapon, Mission = _mission, Weather = _weather, Visible = Arg("clean", "") == "" });
		// Tab: the kit screen (backpack and gunsmith), above the HUD.
		var kitLayer = new CanvasLayer { Layer = 5 };
		AddChild(kitLayer);
		DeadRecon.UI.MapMemory.Persist = !testing;
		AddChild(new DeadRecon.UI.MapMemory { Player = _walker, World = _world });
		DeadRecon.UI.MapPainter.Warm(_world, _towns);   // paints in the background; ready long before you press M
		kitLayer.AddChild(new DeadRecon.Base.RadioScreen
		{
			Player = _walker,
			StartOperation = (kind, opSeed) =>
			{
				Mission.Next = (kind, opSeed);
				Mission.NextChain = DeadRecon.Missions.Chains.OfferFor(opSeed);
				Mission.NextEvent = DeadRecon.Missions.EventOps.For(opSeed);
				_lastHour = null;
				GetTree().ReloadCurrentScene();
			},
		});
		_kitScreen = new DeadRecon.UI.KitScreen { Kit = _kit, Player = _walker, World = _world, Towns = _towns, Mission = _mission };
		kitLayer.AddChild(_kitScreen);
		_menu = new DeadRecon.UI.PauseMenu { Walker = _walker };
		_menu.Changed += () => _hud.Visible = DeadRecon.UI.Settings.ShowDebug;
		AddChild(_menu);
		// The title screen: once at start (and after "Quit to title"); never in tests or with --notitle.
		if (!testing && DeadRecon.UI.TitleScreen.ShowNext && Arg("notitle", "") == "" && Arg("menutest", "") == "")
			AddChild(new DeadRecon.UI.TitleScreen { Walker = _walker, Ready = () => !_waitingForGround && _terrain.Settled });
		else DeadRecon.UI.TitleScreen.ShowNext = false;
		_hud.Visible = (DeadRecon.UI.Settings.ShowDebug || testing) && Arg("clean", "") == "";

		string shots = Arg("shots", "");
		if (shots != "") _ = TakeShots(shots);
		string aiTest = Arg("aitest", "");
		if (aiTest != "") _ = RunAiTest(aiTest);
		if (Arg("badworldtest", "") is { Length: > 0 } badworldTest) _ = DeadRecon.BadWorld.BadWorldTest.Run(this, _walker, _world, badworldTest);
		string treeTest = Arg("treetest", "");
		if (treeTest != "") _ = RunTreeTest(treeTest);
		string rainTest = Arg("raintest", "");
		if (rainTest != "") _ = RunRainTest(rainTest);
		string missionTest = Arg("missiontest", "");
		if (missionTest != "") _ = RunMissionTest(missionTest);
		string viewModel = Arg("viewmodel", "");
		if (viewModel != "") { _viewOnly = true; _ = ViewModel(viewModel, Arg("out", "user://view")); return; }
		if (Arg("twists", "") != "")
		{
			foreach (var kind in Mission.Info.Keys.Where(k => k is not (Mission.Op.None or Mission.Op.Radio)))
				for (int sd = 1; sd <= 2; sd++)
				{
					var tw = Mission.TwistsFor(kind, sd * 7919 + (int)kind);
					GD.Print($"[twists] {Mission.Describe(kind),-24} {string.Join(", ", tw.Lines()),-70} bonus: {string.Join("; ", tw.Bonuses.Select(Mission.Describe))}");
				}
			GetTree().Quit();
			return;
		}
		string dumpContent = Arg("dumpcontent", "");
		if (dumpContent != "")
		{
			// Every editable section, written out as the starting point for content/game (and for modders).
			_ = DeadRecon.Gear.ItemDef.All; _ = DeadRecon.Gear.WeaponDef.All;
			DeadRecon.Data.Content.LineSets("guard_lines", Guard.Lines);
			DeadRecon.Data.Content.Get("guard_chats", Guard.Chats.Select(c => new[] { c.A, c.B }).ToArray());
			DeadRecon.Data.Content.LineSets("villager_lines", DeadRecon.People.Villager.Lines);
			DeadRecon.Data.Content.Strings("operation_adjectives", Mission.Adjectives);
			DeadRecon.Data.Content.Strings("operation_nouns", Mission.Nouns);
			DeadRecon.Data.Content.Get("intel", Array.ConvertAll(Mission.Intel, i => new Mission.IntelDef(i.Item, i.Why)));
			DeadRecon.Data.Content.Strings("soldier_names", Mission.Prisoners);
			DeadRecon.Data.Content.Get("radio_banter", DeadRecon.Base.Chatter.Banter.Select(b => new DeadRecon.Base.Chatter.Line(b.Who, b.Text)).ToArray());
			DeadRecon.Data.Content.Strings("lost_villager_names", new[] { "Old Bao", "Uncle Tam", "Young Kiet", "Grandpa Lum", "Cousin Vinh", "Brother Hoa" });
			GD.Print($"[content] mods: {string.Join(", ", DeadRecon.Data.Content.Loaded)}; black rifle damage {DeadRecon.Gear.WeaponDef.Get("rifle_4121").Damage}; nouns {DeadRecon.Data.Content.Strings("operation_nouns", Mission.Nouns).Length}; mutter lines {DeadRecon.Data.Content.LineSets("guard_lines", Guard.Lines)["mutter"].Length}");
			DeadRecon.Data.Content.Dump(dumpContent, new()
			{
				["items.json"] = new[] { "items" }, ["weapons.json"] = new[] { "weapons" },
				["names.json"] = new[] { "operation_adjectives", "operation_nouns", "intel", "soldier_names", "lost_villager_names" },
				["lines.json"] = new[] { "guard_lines", "guard_chats", "villager_lines", "radio_banter" },
			});
			GetTree().Quit();
			return;
		}
		string soundTest = Arg("soundtest", "");
		if (soundTest != "")
		{
			// Export every synthesised sound as a WAV file, then quit.
			Directory.CreateDirectory(soundTest);
			void Save(string name, AudioStreamWav w) => w.SaveToWav(Path.Combine(soundTest, name + ".wav"));
			foreach (var surf in Enum.GetValues<DeadRecon.Audio.Synth.Surface>()) for (int v = 0; v < 3; v++) Save($"step_{surf}_{v}", DeadRecon.Audio.Synth.Step(surf, v));
			Save("voice_grumble", DeadRecon.Audio.Synth.Voice("Twelve hours. In the rain. Again.", 105, 1));
			Save("voice_shout", DeadRecon.Audio.Synth.Voice("THERE you are!", 105, 1));
			Save("voice_high", DeadRecon.Audio.Synth.Voice("Hello? Monkey?", 130, 7));
			Save("cicadas_loop", DeadRecon.Audio.Synth.Cicadas());
			Save("jungle_bed_loop", DeadRecon.Audio.Synth.JungleBed());
			for (int k = 0; k < 4; k++) Save($"bird_{k}", DeadRecon.Audio.Synth.Bird(k, 1));
			Save("shot_echo", DeadRecon.Audio.Synth.ShotEcho());
			Save("gunshot", DeadRecon.Combat.Effects.Gunshot());
			GD.Print($"[sound] saved to {soundTest}");
			GetTree().Quit();
			return;
		}
		string moveTest = Arg("movetest", "");
		if (moveTest != "") _ = RunMoveTest(moveTest);
		string rangeTest = Arg("rangetest", "");
		if (rangeTest != "") _ = RunRangeTest(rangeTest);
		string gunTest = Arg("guntest", "");
		if (gunTest != "") _ = RunGunTest(gunTest);
		string baseTest = Arg("basetest", "");
		if (baseTest != "") _ = RunBaseTest(baseTest);
		if (Arg("risktest", "") != "") _ = RunRiskTest();
		if (Arg("zootest", "") != "") _ = RunZooTest(Arg("zootest", ""));
		if (Arg("calltest", "") != "") _ = RunCallTest();
		if (Arg("poitest", "") != "") _ = RunPoiTest(Arg("poitest", ""));
		if (Arg("slottest", "") != "") _ = RunSlotTest(Arg("slottest", ""));
		if (Arg("garrisontest", "") != "") _ = RunGarrisonTest(Arg("garrisontest", ""));
		if (Arg("gopstest", "") != "") _ = RunGarrisonOpTest(Arg("gopstest", ""));
		if (Arg("boattest", "") != "") _ = RunBoatTest(Arg("boattest", ""));
		if (Arg("perftest", "") != "") _ = RunPerfTest(Arg("perftest", ""));
		if (Arg("lookat", "") != "") _ = LookAt(Arg("lookat", ""));
		if (Arg("misttest", "") != "") _ = RunMistTest(Arg("misttest", ""));
		if (Arg("packtest", "") != "") _ = RunPackTest(Arg("packtest", ""));
		if (Arg("exportmodels", "") != "") _ = RunExportModels(Arg("exportmodels", ""));
		if (Arg("settingtest", "") != "") _ = RunSettingTest(Arg("settingtest", ""));
		if (Arg("snaketest", "") != "") _ = RunSnakeTest(Arg("snaketest", ""));
		if (Arg("rocktest", "") != "") _ = RunRockTest(Arg("rocktest", ""));
		if (Arg("resumetest", "") != "") _ = RunResumeTest(Arg("resumetest", ""));
		if (Arg("downtest", "") != "") _ = RunDownTest(Arg("downtest", ""));
		if (Arg("meleetest", "") != "") _ = RunMeleeTest(Arg("meleetest", ""));
		if (Arg("rivertest", "") != "") _ = RunRiverTest(Arg("rivertest", ""));
		if (Arg("moraletest", "") != "") _ = RunMoraleTest(Arg("moraletest", ""));
		if (Arg("windtest", "") != "") _ = RunWindTest(Arg("windtest", ""));
		if (Arg("dogtest", "") != "") _ = RunDogTest(Arg("dogtest", ""));
		if (Arg("tacticstest", "") != "") _ = RunTacticsTest(Arg("tacticstest", ""));
		if (Arg("chaintest", "") != "") _ = RunChainTest(Arg("chaintest", ""));
		if (Arg("jeeptest", "") != "") _ = RunJeepTest(Arg("jeeptest", ""));
		if (Arg("handlingtest", "") != "") _ = RunHandlingTest(Arg("handlingtest", ""));
		if (Arg("jeep2test", "") != "") _ = RunJeep2Test(Arg("jeep2test", ""));
		if (Arg("talktest", "") != "") _ = RunTalkTest(Arg("talktest", ""));
		if (Arg("regiontest", "") != "") _ = RunRegionTest(Arg("regiontest", ""));
		if (Arg("acttest", "") != "") _ = RunActTest(Arg("acttest", ""));
		if (Arg("eventtest", "") != "") _ = RunEventTest(Arg("eventtest", ""));
		if (Arg("handstest", "") != "") _ = RunHandsTest(Arg("handstest", ""));
		if (Arg("fittest", "") != "") _ = RunFitTest(Arg("fittest", ""));
		if (Arg("magtest", "") != "") _ = RunMagTest(Arg("magtest", ""));
		if (Arg("sizetest", "") != "") _ = RunSizeTest(Arg("sizetest", ""));
		if (Arg("menutest", "") != "") _ = RunMenuTest(Arg("menutest", ""));
		if (Arg("propview", "") != "") _ = RunPropView(Arg("propview", ""), Arg("props", ""));
		if (Arg("uitest", "") != "") _ = RunUiTest(Arg("uitest", ""));
		if (Arg("convoytest", "") != "") _ = RunConvoyTest(Arg("convoytest", ""), Arg("spotted", "") != "");
		string sbTest = Arg("squadbasetest", "");
		if (sbTest != "") _ = RunSquadBaseTest(sbTest);
		string opTest = Arg("optest", "");
		if (opTest != "") _ = RunOpTest(opTest);
		string jobTest = Arg("jobtest", "");
		if (jobTest != "") _ = RunJobTest(jobTest);
		string patrolTest = Arg("patroltest", "");
		if (patrolTest != "") _ = RunPatrolTest(patrolTest);
		string kitTest = Arg("kittest", "");
		if (kitTest != "") _ = RunKitTest(kitTest);
		string lifeTest = Arg("lifetest", "");
		if (lifeTest != "") _ = RunLifeTest(lifeTest);
		string villageTest = Arg("villagetest", "");
		if (villageTest != "") _ = RunVillageTest(villageTest);
		string dayTest = Arg("daytest", "");
		if (dayTest != "") _ = RunDayTest(dayTest);
		string ragTest = Arg("ragdolltest", "");
		if (ragTest != "") _ = RunRagdollTest(ragTest);
		string charTest = Arg("chartest", "");
		if (charTest != "") _ = RunCharTest(charTest);
		string hudTest = Arg("hudtest", "");
		if (hudTest != "") _ = RunHudTest(hudTest);
		string squadTest = Arg("squadtest", "");
		if (squadTest != "") _ = RunSquadTest(squadTest);
	}

	private bool _viewOnly;

	public override void _Process(double delta)
	{
		if (_viewOnly) return;
		if (_terrain == null) return;
		if (_waitingForGround && _terrain.HasCollisionAt(_walker.GlobalPosition))
		{
			_waitingForGround = false;
			_walker.ProcessMode = ProcessModeEnum.Inherit;
		}
		var p = _walker.GlobalPosition;
		_hud.Text =
			$"DEAD RECON - terrain test   {Engine.GetFramesPerSecond()} fps\n" +
			$"pos {p.X:0} {p.Y:0} {p.Z:0}   ground {_world.HeightAt(p.X, p.Z):0} m   {(_walker.Flying ? "FLYING" : "walking")}\n" +
			$"trees {_trees.TreesShown:N0} ({_trees.VariantCount} kinds)   undergrowth {_cover.PlantsShown:N0}   ground: {(_terrain.TextureMix > .5f ? "textured" : "painted")}\n" +
			(_weapon.Loaded ? $"rifle {_weapon.Ammo}/20{(_weapon.Reloading ? "  reloading..." : "")}\n" : "") +
			$"{_mission.Objective()}\n" +
			$"health {_walker.Health:0}   nearest guard: {GuardStatus()}\n" +
			$"{CoverStatus()}\n" +
			$"weather: {_weather.Describe()}  (rain {_weather.Intensity * 100:0}%, wet {_weather.Wetness * 100:0}%, canopy overhead {_weather.UnderCanopy * 100:0}%)" +
			(_weather.Intensity > .05f ? $"   footsteps carry {Hearing.Carry(Hearing.RunningSteps):0}/{Hearing.RunningSteps:0} m, guard sees {_weather.SightFactor * 100:0}% as far\n" : "\n") +
			(_waitingForGround ? "loading ground...\n" : "") +
			"click: grab mouse   WASD/Shift/Space  C crouch (hold) / Alt toggle  Q/E lean   LMB fire  RMB aim  R reload  X sling/draw   F: take/talk/search  Tab: kit  M: map  H: dressing  L: light  F10: fly (Space/Ctrl up/down)   N: weather  K: +2 hours   T: textured/painted ground   Esc: release mouse";
		_hurt.Color = new Color(.6f, 0, 0, _walker.Down ? .22f + .12f * MathF.Sin((float)Time.GetTicksMsec() * .004f) + _walker.HurtFlash * .3f
			: _walker.Dead ? .35f : _walker.HurtFlash * .45f);
		_deathText.Visible = false; // the mission panel says it
		_crosshair.Visible = _weapon.AimAmount < .5f;
	}

	public override void _UnhandledInput(InputEvent e)
	{
		if (_viewOnly) return;
		// F9: a debug dump for Sage (a screenshot and where you are, what you see) in %APPDATA%\DeadRecon\debug.
		if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F9 } && _walker != null) _ = DebugDump();
		if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F8 } && _hud != null)
		{
			DeadRecon.UI.Settings.ShowDebug = !DeadRecon.UI.Settings.ShowDebug;
			DeadRecon.UI.Settings.Save();
			_hud.Visible = DeadRecon.UI.Settings.ShowDebug;
		}
		if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.K } && _time != null)
			_time.Hour = (_time.Hour + 2) % 24;   // debug: skip ahead two hours
		if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.N } && _weather != null)
			_weather.Cycle();
		if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.T } && _terrain != null)
			_terrain.TextureMix = _terrain.TextureMix > .5f ? 0 : 1;
		// Dead or done: Enter starts a new operation (same jungle, new camp; felled trees stay felled).
		if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Enter or Key.KpEnter } && _mission != null
			&& (_walker.Gone || _mission.State == Mission.Phase.Failed || (_mission.State == Mission.Phase.Complete && DeadRecon.Base.HomeBase.Saved == null)))
		{
			// No home yet: the next operation starts where you're standing. With a home (or after dying), back home.
			if (!_walker.Dead && !_walker.Flying && DeadRecon.Base.HomeBase.Saved == null)
			{
				_continueFrom = _walker.GlobalPosition; _continueYaw = Mathf.RadToDeg(_walker.Rotation.Y); _carryOn = true;
			}
			GetTree().ReloadCurrentScene();
		}
	}

	/// <summary>
	/// Automated guard check: stand in front of him, let him notice, get shot at, shoot back. Screenshots + log, then quit.
	/// </summary>
	private async Task RunAiTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}: player health {_walker.Health:0}, guard {GuardStatus()}");
		}
		// A photo of him from 4.5 m: fly there (he ignores a flying player), snap, come back.
		async Task CloseUp(string name)
		{
			var back = _walker.GlobalPosition;
			_walker.SetFlying(true);
			var f = -_guard.GlobalTransform.Basis.Z; f.Y = 0; f = f.Normalized();
			var side = f.Cross(Vector3.Up);
			var eye = _guard.GlobalPosition + f * 4 + side * 1.5f;
			eye.Y = _world.HeightAt(eye.X, eye.Z) + .3f;
			_walker.GlobalPosition = eye;
			LookAt(_guard.GlobalPosition + Vector3.Up * (_guard.State == Guard.Mood.Dead ? .3f : 1.1f));
			await Frames(4);
			await Shot(name);
			_walker.GlobalPosition = back;
			_walker.SetFlying(false);
			await Frames(2);
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}

		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.HasCollisionAt(_guard.GlobalPosition) || _trees.Pending > 0); f++) await Frames(1);
		await Seconds(2); // let him take a few patrol steps
		GD.Print($"[test] start: guard {GuardStatus()}");
		MeasureCover();
		await CloseUp("0_guard");

		// 1. Stand still 28 m in front of him, facing him.
		var g = _guard.GlobalPosition;
		var fwd = -_guard.GlobalTransform.Basis.Z; fwd.Y = 0; fwd = fwd.Normalized();
		var stand = g + fwd * 28;
		stand.Y = _world.HeightAt(stand.X, stand.Z) + .2f;
		_walker.GlobalPosition = stand;
		LookAt(_guard.GlobalPosition + Vector3.Up * 1.4f);
		double t0 = Time.GetTicksMsec() / 1000.0;
		double lastMove = t0;
		while (_guard.State != Guard.Mood.Alert && Time.GetTicksMsec() / 1000.0 - t0 < 25)
		{
			// Until he has noticed something, keep stepping back into his view (he patrols, so he turns away).
			double now = Time.GetTicksMsec() / 1000.0;
			if (_guard.Suspicion < .3f && now - lastMove > 3)
			{
				// The most visible spot 20-30 m in front of him (plants hide many spots now).
				lastMove = now;
				var f2 = -_guard.GlobalTransform.Basis.Z; f2.Y = 0; f2 = f2.Normalized();
				var eye = _guard.GlobalPosition + Vector3.Up * 1.6f;
				Vector3 best = Vector3.Zero; float bestT = -1;
				for (int c = 0; c < 32; c++)
				{
					float ang = (c % 8 - 3.5f) * .12f, r = 20 + c / 8 * 3.3f;
					var along = f2.Rotated(Vector3.Up, ang);
					var p2 = _guard.GlobalPosition + along * r;
					p2.Y = _world.HeightAt(p2.X, p2.Z) + .2f;
					float tr = Foliage.Transmission(eye, p2 + Vector3.Up * 1.3f);
					if (tr > bestT) { bestT = tr; best = p2; }
				}
				_walker.GlobalPosition = best;
				GD.Print($"[test] standing in the open-ish: plants let {bestT * 100:0}% through, {best.DistanceTo(_guard.GlobalPosition):0} m");
			}
			LookAt(_guard.GlobalPosition + Vector3.Up * 1.4f);
			await Frames(1);
		}
		GD.Print($"[test] alerted after {Time.GetTicksMsec() / 1000.0 - t0:0.0} s");
		await Seconds(.4);
		_weapon.ForceAim(true); // through the scope, so the picture shows him
		LookAt(_guard.GlobalPosition + Vector3.Up * 1.3f);
		await Frames(3);
		await Shot("a_spotted");
		_weapon.ForceAim(false);

		// 2. Get shot at for a bit.
		double h0 = _walker.Health;
		for (int f = 0; f < 150; f++) { LookAt(_guard.GlobalPosition + Vector3.Up * 1.4f); await Frames(1); }
		GD.Print($"[test] under fire: health {h0:0} -> {_walker.Health:0}");
		await Shot("b_under_fire");

		// 3. Shoot back (aimed), body shots until he goes down.
		_weapon.ForceAim(true);
		for (int k = 0; k < 8 && _guard.State != Guard.Mood.Dead && !_walker.Dead; k++)
		{
			LookAt(_guard.GlobalPosition + Vector3.Up * 1.15f);
			await Frames(2);
			_weapon.TestFire();
			await Seconds(.2);
		}
		await Seconds(1.2);
		LookAt(_guard.GlobalPosition + Vector3.Up * .5f);
		await Frames(3);
		await Shot("c_result");
		_weapon.ForceAim(false);
		await CloseUp("d_down");
		GD.Print($"[test] done: player {(_walker.Dead ? "dead" : $"alive ({_walker.Health:0})")}, guard {_guard.State}");
		GetTree().Quit();
	}

	/// <summary>Shooting range: a still guard at several distances, scope on his chest, 10 shots each; logs every hit.</summary>
	private async Task RunRangeTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false;
		_walker.Invulnerable = true;
		var g = _guards.First(x => !x.Sentry);
		// Stand still. Not ProcessMode.Disabled: that also removes a body from physics, and bullets pass through.
		foreach (var x in _guards) { x.SetPhysicsProcess(false); x.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0); f++) await Frames(1);
		_walker.SetFlying(true);
		_walker.GlobalPosition = g.GlobalPosition + Vector3.Up * 30;
		for (int f = 0; f < 600 && !_terrain.HasCollisionAt(g.GlobalPosition); f++) await Frames(1);
		await Seconds(1);
		var chest = g.GlobalPosition + Vector3.Up * 1.0f;   // belly: a stray headshot would kill him and spoil the count
		foreach (float dist in new[] { 25f, 50f, 80f, 120f, 200f, 300f })
		{
			// Find a spot at this distance with no trunk in the way (fly, at standing eye height above the ground).
			Vector3 eye = Vector3.Zero; bool found = false;
			for (int k = 0; k < 64 && !found; k++)
			{
				var c = g.GlobalPosition + new Vector3(MathF.Cos(k * .39f) * dist, 0, MathF.Sin(k * .39f) * dist);
				c.Y = _world.HeightAt(c.X, c.Z) + 1.65f;
				if (Foliage.RaycastTrunk(c, chest) != null) continue;
				var q = PhysicsRayQueryParameters3D.Create(c, chest);
				q.Exclude = new Godot.Collections.Array<Rid> { _walker.GetRid() };
				var h = GetWorld3D().DirectSpaceState.IntersectRay(q);
				if (h.Count > 0 && h["collider"].AsGodotObject() != g) continue;    // terrain in the way
				// Check from where the camera will really be.
				_walker.GlobalPosition = c - Vector3.Up * 1.65f;
				await Frames(1);
				var cam0 = _walker.Camera.GlobalPosition;
				var q2 = PhysicsRayQueryParameters3D.Create(cam0, chest);
				q2.Exclude = new Godot.Collections.Array<Rid> { _walker.GetRid() };
				var h2 = GetWorld3D().DirectSpaceState.IntersectRay(q2);
				if (h2.Count > 0 && h2["collider"].AsGodotObject() != g) continue;
				if (_guards.Any(o => o != g && o.GlobalPosition.DistanceTo(cam0) < dist + 2 && (o.GlobalPosition + Vector3.Up - cam0).Normalized().Dot((chest - cam0).Normalized()) > .995f)) continue; // the other guard in the way
				if (Foliage.RaycastTrunk(cam0, chest) != null) continue;
				eye = c; found = true;
			}
			if (!found) { GD.Print($"[range] {dist} m: no clear line"); continue; }
			_weapon.ForceAim(true);
			int hits = 0;
			var log = new System.Collections.Generic.Dictionary<string, int>();
			for (int k = 0; k < 10; k++)
			{
				LookAt(chest);
				await Frames(2);
				float hp = g.Health;
				_weapon.TestReload();
				_weapon.TestFire();
				await Seconds(.15 + dist / 700);   // bullets fly now: wait for it to arrive
				string what = _weapon.LastHit;
				string key = what.Contains("Character") ? (g.Health < hp ? "target" : "OTHER guard") : what.Split(" at ")[0];
				log[key] = (log.TryGetValue(key, out var cnt) ? cnt : 0) + 1;
				if (g.Health < hp) hits++;
				g.SetHealthForTest(100);
				await Seconds(.25);
			}
			if (dist == 80)
			{
				_weapon.ForceAim(false);
				await Seconds(.4);
				LookAt(chest + Vector3.Up * .3f);
				await Frames(2);
				_weapon.TestReload();
				var shooterEye = _walker.Camera.GlobalPosition;
				_weapon.TestFire();
				// Watch from the side: 6 m to the right of the line, 20 m along it, looking across.
				var lineDir = (chest - shooterEye).Normalized();
				var right = lineDir.Cross(Vector3.Up).Normalized();
				var watch = shooterEye + lineDir * 22 + right * 7 + Vector3.Up * .5f;
				_walker.GlobalPosition = watch - Vector3.Up * 1.65f;
				LookAt(shooterEye + lineDir * 34);
				_weapon.ForceAim(false); _weapon.Visible = false;
				await Seconds(.045);   // the comet is mid-flight (~34 m out)
				await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
				GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "tracer_80m.png"));
				await Seconds(.17);   // arriving: the spark
				await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
				GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "tracer_80m_impact.png"));
				_weapon.Visible = true;
				_weapon.ForceAim(true);
			}
			GD.Print($"[range] {dist} m: {hits}/10 hits on the chest; bullets hit: {string.Join(", ", log.Select(kv => $"{kv.Key} x{kv.Value}"))}; sway now {Mathf.RadToDeg(_walker.AimOffset.Length()) * 60:0.0}'");
		}
		GetTree().Quit();
	}

	/// <summary>Gun feel check: scope sway standing / crouched / holding breath, recoil recovery, casings.</summary>
	private async Task RunGunTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		async Task<float> SwayFor(double seconds)
		{
			float max = 0; double end = Time.GetTicksMsec() / 1000.0 + seconds;
			while (Time.GetTicksMsec() / 1000.0 < end) { max = Math.Max(max, _walker.AimOffset.Length()); await Frames(1); }
			return Mathf.RadToDeg(max) * 60; // arc-minutes
		}
		_weather.AutoChange = false;
		foreach (var g in _guards) g.ProcessMode = ProcessModeEnum.Disabled;
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0); f++) await Frames(1);
		_weapon.ForceAim(true);
		await Seconds(1);
		GD.Print($"[gun] sway standing: {await SwayFor(3):0.0} arcmin");
		Key(Godot.Key.C, true); await Seconds(.6);
		GD.Print($"[gun] sway crouched: {await SwayFor(3):0.0} arcmin");
		Key(Godot.Key.C, false);
		await Seconds(.6);
		Key(Godot.Key.Shift, true); await Seconds(.4);
		GD.Print($"[gun] holding breath: {await SwayFor(2):0.0} arcmin, breath {_weapon.Breath:0.00}");
		for (int k = 0; k < 4; k++) { await Seconds(.5); GD.Print($"[gun]   +{(k + 1) * .5:0.0}s breath {_weapon.Breath:0.00} holding {_weapon.HoldingBreath} scoped {_weapon.Scoped} shift {Input.IsPhysicalKeyPressed(Godot.Key.Shift)}"); }
		GD.Print($"[gun] after 4.4 s held: breath {_weapon.Breath:0.00}, holding {_weapon.HoldingBreath}; gasping sway {await SwayFor(1):0.0} arcmin");
		Key(Godot.Key.Shift, false);
		await Shot("1_scope_breath");
		// Recoil: fire 5, measure how much of the climb stays.
		_weapon.ForceAim(false);
		await Seconds(1.5);
		float pitch0 = _walker.Camera.GlobalRotation.X;
		for (int k = 0; k < 5; k++) { _weapon.TestFire(); await Seconds(.1); }
		float peak = _walker.Camera.GlobalRotation.X;
		await Frames(3);
		await Shot("2_casings_flying");
		await Seconds(.6);
		float settled = _walker.Camera.GlobalRotation.X;
		GD.Print($"[gun] recoil over 5 shots: {Mathf.RadToDeg(peak - pitch0):0.0} deg at the end of the burst, {Mathf.RadToDeg(settled - pitch0):0.0} deg left after 0.6 s");
		var casings = GetTree().CurrentScene.GetChildren().OfType<MeshInstance3D>().Where(b => b.Mesh is CylinderMesh { Height: < .05f }).ToList();
		GD.Print($"[gun] casings: {casings.Count}, heights above ground: {string.Join(", ", casings.Select(c => (c.GlobalPosition.Y - _world.HeightAt(c.GlobalPosition.X, c.GlobalPosition.Z)).ToString("0.00")))}");
		_walker.Look(Mathf.RadToDeg(_walker.Rotation.Y) - 60, -50);
		await Frames(3);
		await Shot("3_casings_ground");
		GetTree().Quit();
	}

	/// <summary>Movement check with real key presses: sprint, slide, lean in the open and against a trunk.</summary>
	private async Task RunMoveTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}");
		}
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		_hud.Visible = false;
		_weather.AutoChange = false;
		foreach (var g in _guards) g.ProcessMode = ProcessModeEnum.Disabled;
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		await Seconds(.5);

		// Sprint 1.2 s, then C.
		var p0 = _walker.GlobalPosition;
		Key(Godot.Key.Shift, true); Key(Godot.Key.W, true);
		await Seconds(1.2);
		var p1 = _walker.GlobalPosition;
		GD.Print($"[move] sprint: {new Vector2(p1.X - p0.X, p1.Z - p0.Z).Length() / 1.2f:0.0} m/s, running {_walker.Running}");
		Key(Godot.Key.C, true); await Frames(1); Key(Godot.Key.C, false);
		await Frames(12);
		await Shot("1_sliding");
		await Seconds(1);
		var p2 = _walker.GlobalPosition;
		GD.Print($"[move] slide: {new Vector2(p2.X - p1.X, p2.Z - p1.Z).Length():0.0} m in ~1.2 s, now crouched {_walker.Crouching}, sliding {_walker.Sliding}");
		Key(Godot.Key.Shift, false); Key(Godot.Key.W, false);
		Key(Godot.Key.C, true); await Frames(1); Key(Godot.Key.C, false); // stand up
		await Seconds(.5);
		GD.Print($"[move] after C again: crouched {_walker.Crouching}");

		// Lean right in the open.
		Key(Godot.Key.E, true); await Seconds(.6);
		GD.Print($"[move] lean right in the open: {_walker.Lean:0.00}");
		await Shot("2_lean_right");
		Key(Godot.Key.E, false); Key(Godot.Key.Q, true); await Seconds(.8);
		GD.Print($"[move] lean left in the open: {_walker.Lean:0.00}");
		await Shot("3_lean_left");
		Key(Godot.Key.Q, false); await Seconds(.4);

		// Stand with a trunk right at our right shoulder, lean into it.
		var near = Foliage.TrunksNear(_walker.GlobalPosition, 30).OrderBy(t => new Vector2(t.X - _walker.GlobalPosition.X, t.Z - _walker.GlobalPosition.Z).Length()).FirstOrDefault(t => t.TrunkRadius > .2f);
		var fwd = -_walker.GlobalTransform.Basis.Z; fwd.Y = 0; fwd = fwd.Normalized();
		var right = fwd.Cross(Vector3.Up) * -1;
		right = _walker.GlobalTransform.Basis.X; right.Y = 0; right = right.Normalized();
		var spot = new Vector3(near.X, 0, near.Z) - right * (near.TrunkRadius + .45f);
		_walker.GlobalPosition = new Vector3(spot.X, _world.HeightAt(spot.X, spot.Z) + .1f, spot.Z);
		await Seconds(.3);
		Key(Godot.Key.E, true); await Seconds(.6);
		GD.Print($"[move] lean right into a trunk (r {near.TrunkRadius:0.00}): {_walker.Lean:0.00}");
		Key(Godot.Key.E, false); Key(Godot.Key.Q, true); await Seconds(.6);
		GD.Print($"[move] lean left away from it: {_walker.Lean:0.00}, camera roll {Mathf.RadToDeg(MathF.Asin(_walker.Camera.GlobalTransform.Basis.X.Y)):0} deg, eye offset {_walker.Camera.Position.X:0.00} m");
		await Shot("4_peek_from_trunk");
		Key(Godot.Key.Q, false);

		// Walk straight into trunks of different sizes; how close to the axis do we get?
		foreach (float minR in new[] { .25f, .5f, .8f })
		{
			var t = Foliage.TrunksNear(_walker.GlobalPosition, 60).Where(x => x.TrunkRadius >= minR)
				.OrderBy(x => new Vector2(x.X - _walker.GlobalPosition.X, x.Z - _walker.GlobalPosition.Z).Length()).FirstOrDefault();
			if (t.TrunkRadius <= 0) { GD.Print($"[move] no trunk >= {minR}"); continue; }
			var axis = new Vector3(t.X, 0, t.Z);
			var start = axis + new Vector3(3, 0, 0);
			_walker.GlobalPosition = new Vector3(start.X, _world.HeightAt(start.X, start.Z) + .2f, start.Z);
			_walker.Look(90, 0); // face -X, toward the trunk
			await Frames(3);
			float closest = 99;
			Key(Godot.Key.W, true);
			for (int f = 0; f < 120; f++)
			{
				await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
				closest = Math.Min(closest, new Vector2(_walker.GlobalPosition.X - t.X, _walker.GlobalPosition.Z - t.Z).Length());
			}
			Key(Godot.Key.W, false);
			GD.Print($"[move] walked into trunk r {t.TrunkRadius:0.00} (base y {t.BaseY:0.0}, top {t.TrunkTop:0.0}, me y {_walker.GlobalPosition.Y:0.0}): closest {closest:0.00} m from the axis (want >= {t.TrunkRadius + .35f:0.00})");
		}
		GetTree().Quit();
	}

	/// <summary>Atmosphere check: the same two views at seven times of day (clear weather), plus a rainy dusk.</summary>
	/// <summary>Home: steal the radio (--op=radio), set it up, build everything, look at it by day and night, and the
	/// radio screen's three pages.</summary>
	private async Task RunBaseTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[base] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		GD.Print($"[base] operation: {_mission.Kind}, {_mission.Objective()}");
		_mission.TestTakeIntel();
		GD.Print($"[base] radio in the kit: {_kit.AllItems.Any(i => i.Def == DeadRecon.Gear.ItemDef.FieldRadio)}; {_mission.Objective()}");
		// Somewhere quiet: 320 m from the camp, the other side from it.
		var away = (_spawn.position - _mission.Camp) with { Y = 0 };
		var at = _mission.Camp + away.Normalized() * 330;
		string? why = "";
		for (int k = 0; k < 24 && why != null; k++)
		{
			var tryAt = _mission.Camp + away.Normalized().Rotated(Vector3.Up, k * .5f) * (330 + k * 10);
			tryAt.Y = _world.HeightAt(tryAt.X, tryAt.Z);
			why = DeadRecon.Base.HomeBase.Establish(tryAt, 0, _world);
			if (why == null) at = tryAt; else GD.Print($"[base] not there: {why}");
		}
		var radioItem = _kit.AllItems.FirstOrDefault(i => i.Def == DeadRecon.Gear.ItemDef.FieldRadio);
		if (radioItem != null) _kit.Remove(radioItem);
		await Seconds(1);
		GD.Print($"[base] home at {DeadRecon.Base.HomeBase.Position}: mission {_mission.State}; supplies {_kit.AllItems.Where(i => i.Def == DeadRecon.Gear.ItemDef.Supplies).Sum(i => i.Count)}");
		_kit.Add(DeadRecon.Gear.ItemDef.Supplies, 40, quiet: true);
		foreach (var b in DeadRecon.Base.HomeBase.Catalogue) DeadRecon.Base.HomeBase.Build(b.Id);
		var home = DeadRecon.Base.HomeBase.Position!.Value with { Y = _world.HeightAt(at.X, at.Z) };
		foreach (var h in FindChildren("*", nameof(ColorRect), true, false)) if (h is ColorRect cr && cr.Size == new Vector2(760, 360)) cr.Visible = false;   // the debrief
		_walker.SetFlying(true);
		_walker.GlobalPosition = home + new Vector3(9, 26, 9);
		for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		await Seconds(1);
		LookAt(home);
		await Shot("1_home_from_above");
		_walker.GlobalPosition = home + new Vector3(4, 1.7f, 6);
		LookAt(home + Vector3.Up * .8f);
		await Frames(20);
		await Shot("2_home_ground");
		_time.Hour = 22;
		await Frames(30);
		await Shot("3_home_night");
		_time.Hour = 10;
		for (int k = 0; k < 6; k++) { var (who, text) = DeadRecon.Base.Chatter.Next(home); DeadRecon.Base.Chatter.Add(who, text); GD.Print($"[base] radio: {who}: {text}"); }
		// Climb the watchtower's ladder.
		var ladder = DeadRecon.Base.HomeBase.Current is { } hbNode ? Ladders.Of(hbNode) : null;
		if (ladder != null)
		{
			_walker.SetFlying(false);
			_walker.GlobalPosition = ladder.Bottom + ladder.Out * 1.1f + Vector3.Up * .3f;
			var face = -ladder.Out;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-face.X, -face.Z)), 10);
			await Frames(20);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.W, Keycode = Godot.Key.W, Pressed = true });
			bool climbed = false;
			for (int f = 0; f < 360; f++) { await Frames(1); if (_walker.Climbing) climbed = true; if (f == 90) await Shot("5_on_the_ladder"); }
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.W, Keycode = Godot.Key.W, Pressed = false });
			await Frames(30);
			GD.Print($"[base] ladder: climbed {climbed}, feet {_walker.GlobalPosition.Y:0.0} (top {ladder.Top.Y:0.0}), still on it {_walker.Climbing}");
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(face.X, face.Z)), -20);
			await Frames(10);
			await Shot("6_from_the_tower");
			// And back down: walk to the ladder edge (facing out), then S.
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-ladder.Out.X, -ladder.Out.Z)), -30);
			await Frames(5);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.W, Keycode = Godot.Key.W, Pressed = true });
			for (int f = 0; f < 60 && !_walker.Climbing; f++) await Frames(1);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.W, Keycode = Godot.Key.W, Pressed = false });
			bool grabbed = _walker.Climbing;
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.S, Keycode = Godot.Key.S, Pressed = true });
			for (int f = 0; f < 400 && _walker.Climbing; f++) await Frames(1);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.S, Keycode = Godot.Key.S, Pressed = false });
			await Frames(30);
			float groundHere = _world.HeightAt(_walker.GlobalPosition.X, _walker.GlobalPosition.Z);
			GD.Print($"[base] ladder down: grabbed at the top {grabbed}, now {_walker.GlobalPosition.Y - groundHere:0.0} m above the ground, health {_walker.Health:0}");
		}
		var radio = DeadRecon.Base.RadioScreen.Current!;
		for (int page = 0; page < 3; page++) { radio.Open(page); await Frames(5); await Shot($"4_radio_page{page + 1}"); }
		radio.Close();
		foreach (var (kind, opSeed) in DeadRecon.Base.RadioScreen.Offers()) GD.Print($"[base] offer: {Mission.NameFor(opSeed)}: {Mission.Describe(kind)}");
		GetTree().Quit();
	}

	/// <summary>Photograph a model from four sides on a plain background (--viewmodel=res://... --out=dir).</summary>
	private async Task ViewModel(string path, string dir)
	{
		Directory.CreateDirectory(dir);
		var vp = new SubViewport { Size = new Vector2I(900, 700), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
		AddChild(vp);
		vp.AddChild(new WorldEnvironment { Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(.55f, .58f, .6f), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White, AmbientLightEnergy = .6f } });
		vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-45, -35, 0), LightEnergy = 1.3f });
		var model = ResourceLoader.Load<PackedScene>(path).Instantiate<Node3D>();
		vp.AddChild(model);
		var box = DeadRecon.Gear.RifleBuilder.Bounds(model);
		GD.Print($"[view] {path}: size {box.Size}, from {box.Position}");
		foreach (var n in DeadRecon.Gear.RifleBuilder.FindAll<MeshInstance3D>(model)) GD.Print($"[view]   {n.Name}: {DeadRecon.Gear.RifleBuilder.InModel(model, n) * n.Mesh.GetAabb()}");
		var cam = new Camera3D { Fov = 40 };
		vp.AddChild(cam);
		float r = box.Size.Length() * 1.4f;
		var c = box.GetCenter();
		int k = 0;
		foreach (var side in new[] { new Vector3(1, .5f, 1), new Vector3(-1, .4f, .3f), new Vector3(0, .3f, -1), new Vector3(.2f, 1.6f, .3f) })
		{
			cam.LookAtFromPosition(c + side.Normalized() * r, c, Vector3.Up);
			for (int f = 0; f < 4; f++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			vp.GetTexture().GetImage().SavePng(Path.Combine(dir, $"view{k++}.png"));
		}
		GetTree().Quit();
	}

	/// <summary>Animals: the nearest village's dogs and livestock, then wildlife beside you, then a gunshot.</summary>
	/// <summary>Going down: a light wound (shoot, dress it yourself), a critical one with your squad near (they come),
	/// a bad one in a friendly village after shouting (a villager comes), and bleeding out alone (the operation fails).</summary>
	private async Task RunDownTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		async Task PressF()
		{
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.F, Keycode = Godot.Key.F, Pressed = true });
			await Frames(3);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.F, Keycode = Godot.Key.F, Pressed = false });
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		Input.MouseMode = Input.MouseModeEnum.Captured;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		_walker.Invulnerable = false;

		// 1. Light: one hit that only just puts you down.
		_walker.TakeHit(85, _walker.Chest, _walker.Chest + Vector3.Forward);
		_walker.TakeHit(30, _walker.Chest, _walker.Chest + Vector3.Forward);
		GD.Print($"[downtest] 1: down {_walker.Down}, wound {_walker.Wound}, bleed {_walker.BleedLeft:0} s, can shoot {_walker.CanShoot}, spottable {_walker.Spottable}");
		_walker.SinceShot = 0;
		GD.Print($"[downtest] 1: after firing, spottable {_walker.Spottable}");
		await Seconds(1);
		await Shot("1_light");
		_kit.UseMedical(null);
		GD.Print($"[downtest] 1: dressing it yourself: {_walker.SelfDressing}");
		await Seconds(7.5);
		GD.Print($"[downtest] 1: after the dressing: down {_walker.Down}, health {_walker.Health:0}, bleed {_walker.BleedLeft:0}");
		if (_walker.Down) _walker.Revive(60);

		// 2. Critical, with the squad near.
		var faces = DeadRecon.AI.SoldierBody.Catalogue();
		var awayFromCamp = (_spawn.position - _mission.Camp) with { Y = 0 };
		for (int k = 0; k < 24; k++)
		{
			var at = _mission.Camp + awayFromCamp.Normalized().Rotated(Vector3.Up, k * .5f) * (300 + k * 10);
			at.Y = _world.HeightAt(at.X, at.Z);
			if (DeadRecon.Base.HomeBase.Establish(at, 0, _world) == null) break;
		}
		foreach (var n in new[] { "Sergeant Okafor", "Private Santos" }) DeadRecon.Base.HomeBase.AddSoldier(n, faces[Math.Abs(n.GetHashCode()) % faces.Count]);
		_squadNode!.OnOperation = true;
		_squadNode.Muster();
		await Seconds(3);
		_walker.SetHealth(100);
		_walker.TakeHit(170, _walker.Chest, _walker.Chest + Vector3.Forward);
		GD.Print($"[downtest] 2: down {_walker.Down}, wound {_walker.Wound}, squad {_squadNode.Team.Count}, can crawl {_walker.CanCrawl}");
		await Seconds(2.5);
		var cam = new Camera3D { Fov = 60 };
		AddChild(cam);
		cam.GlobalPosition = _walker.GlobalPosition + new Vector3(3, 2.2f, 3);
		cam.LookAt(_walker.GlobalPosition + Vector3.Up * .4f);
		cam.MakeCurrent();
		await Shot("2_squad_coming");
		_walker.Camera.MakeCurrent();
		await Shot("2b_your_view");
		double t0 = Time.GetTicksMsec();
		for (int f = 0; f < 1500 && _walker.Down; f++) await Frames(1);
		GD.Print($"[downtest] 2: down {_walker.Down} after {(Time.GetTicksMsec() - t0) / 1000:0.0} s, health {_walker.Health:0}");

		// 3. Bad, in a village that likes you, after shouting. (Squad sent home first.)
		_squadNode.StandDown();
		var village = _towns.Sites.Where(s => s.Kind == "village").OrderBy(s => s.Centre.DistanceTo(_walker.GlobalPosition)).First();
		DeadRecon.People.Support.Change(village.Index, 80, "test");
		var vAt = village.Centre + new Vector3(6, 0, 6);
		_walker.SetFlying(true);
		_walker.GlobalPosition = vAt + Vector3.Up * 20;
		for (int f = 0; f < 2400 && (_life.Population == 0 || !_terrain.Settled || !_terrain.HasCollisionAt(vAt)); f++) await Frames(1);
		_walker.SetFlying(false);
		_walker.GlobalPosition = vAt with { Y = _world.HeightAt(vAt.X, vAt.Z) + .3f };
		await Seconds(2);
		_walker.SetHealth(100);
		_walker.TakeHit(140, _walker.Chest, _walker.Chest + Vector3.Forward);
		GD.Print($"[downtest] 3: in {village.Name} ({DeadRecon.People.Support.LevelAt(village.Index)}): down {_walker.Down}, wound {_walker.Wound}");
		await PressF();
		await Seconds(1);
		GD.Print($"[downtest] 3: shouted; someone coming: {DeadRecon.People.Villager.Coming}");
		await Seconds(4);
		cam.GlobalPosition = _walker.GlobalPosition + new Vector3(3, 2.2f, 3);
		cam.LookAt(_walker.GlobalPosition + Vector3.Up * .4f);
		cam.MakeCurrent();
		await Shot("3_villager_coming");
		for (int f = 0; f < 2400 && _walker.Down; f++) await Frames(1);
		GD.Print($"[downtest] 3: down {_walker.Down}, health {_walker.Health:0}");
		_walker.Camera.MakeCurrent();

		// 4. Alone: hit while down until it's over. The operation fails.
		_walker.SetHealth(100);
		_walker.GlobalPosition = _spawn.position;
		_walker.TakeHit(140, _walker.Chest, _walker.Chest + Vector3.Forward);
		_walker.TakeHit(10, _walker.Chest, _walker.Chest + Vector3.Forward);
		GD.Print($"[downtest] 4: hit again: {_walker.Wound}, bleed {_walker.BleedLeft:0}");
		_walker.TakeHit(10, _walker.Chest, _walker.Chest + Vector3.Forward);
		await Seconds(.5);
		GD.Print($"[downtest] 4: gone {_walker.Gone}; mission {_mission.State}");
		GetTree().Quit();
	}

	/// <summary>Melee: sneak up behind a guard, G (knocked out), F (cuffed); a guard who's fighting you just gets hurt;
	/// on a capture job, knock the officer out and F gets him up as your prisoner.</summary>
	private async Task RunMeleeTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		async Task Press(Godot.Key key)
		{
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true });
			await Frames(3);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });
		}
		void Behind(Guard g)
		{
			var back = g.GlobalTransform.Basis.Z with { Y = 0 };   // behind him
			var at = g.GlobalPosition + back.Normalized() * 1.4f;
			_walker.GlobalPosition = at with { Y = _world.HeightAt(at.X, at.Z) + .1f };
			var d = g.GlobalPosition + Vector3.Up * 1.2f - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		Input.MouseMode = Input.MouseModeEnum.Captured;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var camp = _mission.Camp;
		_walker.SetFlying(true);
		_walker.GlobalPosition = camp + new Vector3(0, 20, 0);
		for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(camp)); f++) await Frames(1);
		_walker.SetFlying(false);
		foreach (var g in _guards) { g.SetPhysicsProcess(false); }
		var a = _mission.Guards[0];
		a.SetPhysicsProcess(true);
		Behind(a);
		await Frames(5);
		GD.Print($"[melee] guard A: {a.State}, {a.GlobalPosition.DistanceTo(_walker.GlobalPosition):0.0} m");
		await Press(Godot.Key.G);
		await Seconds(.4);
		await Shot("1_swing");
		await Seconds(.4);
		GD.Print($"[melee] after G: guard A {a.State}");
		await Press(Godot.Key.F);
		await Seconds(.3);
		GD.Print($"[melee] after F: guard A {a.State}");
		var cam = new Camera3D { Fov = 55 };
		AddChild(cam);
		cam.GlobalPosition = a.GlobalPosition + new Vector3(2.5f, 1.8f, 2.5f);
		cam.LookAt(a.GlobalPosition + Vector3.Up * .3f);
		cam.MakeCurrent();
		await Shot("2_cuffed");
		_walker.Camera.MakeCurrent();
		// A guard who's fighting you: just hurt.
		var b = _mission.Guards[2];
		b.SetPhysicsProcess(true);
		b.Respond(_walker.GlobalPosition);
		b.SetHealthForTest(100);
		Behind(b);
		await Frames(2);
		GD.Print($"[melee] guard B before: {b.State}");
		var bState = b.State;
		await Press(Godot.Key.G);
		await Seconds(.8);
		GD.Print($"[melee] guard B ({bState}) after G: {b.State}");
		GetTree().Quit();
	}

	/// <summary>Rivers: the nearest wide water, from the bank, low over it, at golden hour and in the rain.</summary>
	private async Task RunRiverTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[river] shot {name}");
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		// The nearest sample with water at least ~10 m across (wet 4 samples each way). --near=x,z: near there instead.
		var start = _walker.GlobalPosition;
		if ((OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--near="))?.Split("=", 2)[1] ?? "").Split(',') is { Length: 2 } nearArg && float.TryParse(nearArg[0], System.Globalization.CultureInfo.InvariantCulture, out float nx)
			&& float.TryParse(nearArg[1], System.Globalization.CultureInfo.InvariantCulture, out float nz)) start = new Vector3(nx, 0, nz);
		Vector3? found = null;
		for (int r = 10; r < 1500 && found == null; r += 6)
			for (int k = 0; k < 64 && found == null; k++)
			{
				float a = k / 64f * MathF.Tau;
				float x = start.X + MathF.Cos(a) * r, z = start.Z + MathF.Sin(a) * r;
				var (fx, fz) = _world.ToSample(x, z);
				int gx = (int)fx, gz = (int)fz;
				if (!_world.IsWet(gx, gz)) continue;
				bool wide = _world.IsWet(gx + 4, gz) && _world.IsWet(gx - 4, gz) || _world.IsWet(gx, gz + 4) && _world.IsWet(gx, gz - 4);
				if (wide) found = new Vector3(x, _world.Water(gx, gz), z);
			}
		// A river line nearby beats any old wet sample (the ribbons are what we're looking at).
		Vector3? lineDir = null;
		float bestLine = 2000;
		foreach (var rl in RiverRibbons.Lines)
			for (int i = 1; i < rl.X.Length - 1; i++)
			{
				float d = new Vector2(rl.X[i] - start.X, rl.Z[i] - start.Z).Length();
				if (d >= bestLine) continue;
				bestLine = d;
				found = new Vector3(rl.X[i], rl.S[i], rl.Z[i]);
				lineDir = new Vector3(rl.X[i + 1] - rl.X[i - 1], 0, rl.Z[i + 1] - rl.Z[i - 1]).Normalized();
			}
		if (found is not { } w) { GD.Print("[river] no river near"); GetTree().Quit(); return; }
		GD.Print($"[river] river {w.DistanceTo(start):0} m away at {w}");
		// Which way does it run? Fit the water's slope the way the streamer does, and find the bank.
		var (sx, sz) = _world.ToSample(w.X, w.Z);
		float hx = _world.Water((int)sx + 6, (int)sz) - _world.Water((int)sx - 6, (int)sz), hz = _world.Water((int)sx, (int)sz + 6) - _world.Water((int)sx, (int)sz - 6);
		GD.Print($"[river] surface drop over 24 m: x {hx:0.00} m, z {hz:0.00} m; depth {w.Y - _world.Ground((int)sx, (int)sz):0.0} m");
		Vector3 bank = w;
		for (int r = 2; r < 60; r += 2)
			foreach (var d in new[] { Vector3.Right, Vector3.Left, Vector3.Forward, Vector3.Back })
			{
				var p = w + d * r;
				var (bx, bz) = _world.ToSample(p.X, p.Z);
				if (!_world.IsWet((int)bx, (int)bz)) { bank = p; r = 99; break; }
			}
		bank.Y = _world.HeightAt(bank.X, bank.Z);
		var cam = new Camera3D { Fov = 65, Near = .05f, Far = 4000 };
		AddChild(cam);
		void Frame(Vector3 from, Vector3 at) { cam.GlobalPosition = from; cam.LookAt(at); cam.MakeCurrent(); }
		_walker.SetFlying(true);
		_walker.GlobalPosition = bank + Vector3.Up * 2;
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		await Seconds(3);
		var across = (w - bank) with { Y = 0 };
		across = across.LengthSquared() > .1f ? across.Normalized() : Vector3.Forward;
		if (lineDir is { } ld)
		{
			// On a river line: the bank is 8 m to its side, looking along the river.
			across = new Vector3(ld.Z, 0, -ld.X);
			bank = w - across * 8; bank.Y = _world.HeightAt(bank.X, bank.Z);
		}
		var along = new Vector3(-across.Z, 0, across.X);
		// --fromdump=<dir1;dir2>: Tom's F9 dumps, from exactly where he stood, looking where he looked, at his hour.
		string dumps = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--fromdump="))?.Split("=", 2)[1] ?? "";
		if (dumps != "")
		{
			int k = 0;
			foreach (var d in dumps.Split(';'))
			{
				using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(d, "info.json")));
				var r = doc.RootElement;
				Vector3 V(string key) { var a = r.GetProperty(key); return new Vector3(a[0].GetSingle(), a[1].GetSingle(), a[2].GetSingle()); }
				var eye = V("camera"); var look = V("looking");
				_walker.SetFlying(true);
				_walker.GlobalPosition = eye;
				_time.Hour = r.GetProperty("hour").GetSingle();
				for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(eye)); f++) await Frames(1);
				await Seconds(2.5);
				Frame(eye, eye + look * 10);
				cam.Fov = r.GetProperty("fov").GetSingle();
				await Shot($"dump_{k++}");
			}
			GetTree().Quit();
			return;
		}
		Frame(bank + Vector3.Up * 2.2f - across * 2, w + along * 25 + across * 4);
		await Shot("1_bank_morning");
		Frame(w with { Y = w.Y + .9f } - across * 3, w + along * 40 + Vector3.Down * .5f);
		await Shot("2_low_over_water");
		Frame(bank + Vector3.Up * 18 - across * 10, w + along * 10);
		await Shot("3_from_above");
		_time.Hour = 17.6f;
		await Seconds(1.5);
		Frame(bank + Vector3.Up * 2.2f - across * 2, w + along * 25 + across * 4);
		await Shot("4_golden_hour");
		_time.Hour = 13;
		_weather.SetNow(Weather.Kind.Storm);
		await Seconds(3);
		Frame(bank + Vector3.Up * 2.2f - across * 2, w + along * 12 + across * 3);
		await Shot("5_rain");
		GetTree().Quit();
	}

	/// <summary>
	/// F9: save what you're looking at, for Sage to inspect: shot.png (exactly your screen) and info.json (position,
	/// view direction, time, weather, operation, and the ground and water samples around you), in
	/// %APPDATA%\DeadRecon\debug\&lt;date-time&gt;\. Taken before the toast, so the toast isn't in the picture.
	/// </summary>
	private async Task DebugDump()
	{
		string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
		string dir = Path.Combine(ProjectSettings.GlobalizePath("user://debug"), stamp);
		Directory.CreateDirectory(dir);
		await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
		GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "shot.png"));
		var p = _walker.GlobalPosition;
		var cam = _walker.Camera.GlobalTransform;
		var (fx, fz) = _world.ToSample(p.X, p.Z);
		int gx = (int)MathF.Round(fx), gz = (int)MathF.Round(fz);
		// 21 x 21 samples (40 m square) round you: ground and water (null = dry).
		var ground = new float[21][]; var water = new float?[21][];
		for (int j = 0; j < 21; j++)
		{
			ground[j] = new float[21]; water[j] = new float?[21];
			for (int i = 0; i < 21; i++)
			{
				ground[j][i] = MathF.Round(_world.Ground(gx + i - 10, gz + j - 10) * 100) / 100;
				float w = _world.Water(gx + i - 10, gz + j - 10);
				water[j][i] = float.IsNaN(w) ? null : MathF.Round(w * 100) / 100;
			}
		}
		var fwd = -cam.Basis.Z;
		var info = new
		{
			when = stamp,
			position = new[] { p.X, p.Y, p.Z },
			camera = new[] { cam.Origin.X, cam.Origin.Y, cam.Origin.Z },
			looking = new[] { fwd.X, fwd.Y, fwd.Z },
			yaw_deg = Mathf.RadToDeg(_walker.Rotation.Y),
			fov = _walker.Camera.Fov,
			hour = _time.Hour,
			weather = _weather.Describe(),
			wetness = _weather.Wetness,
			fps = Engine.GetFramesPerSecond(),
			health = _walker.Health,
			flying = _walker.Flying,
			operation = _mission.Kind.ToString(),
			objective = _mission.Objective(),
			nearest_guard = GuardStatus(),
			sample = new[] { gx, gz },
			grid_note = "21x21 samples, 2 m apart, centred on you; rows run north to south (+z), columns west to east (+x)",
			ground,
			water,
		};
		File.WriteAllText(Path.Combine(dir, "info.json"), System.Text.Json.JsonSerializer.Serialize(info, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
		GD.Print($"[debug] dump saved to {dir}");
		DeadRecon.UI.Hud.Toast($"Debug dump saved ({stamp}). Tell Sage!");
	}

	/// <summary>Morale and surrender: a radio check misses a man; "hands up" from behind; a firefight where the leader
	/// and a friend fall and the last man, wounded, falls back and gives up; cuff him, search him; the call for help.</summary>
	private async Task RunMoraleTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		async Task PressF()
		{
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.F, Keycode = Godot.Key.F, Pressed = true });
			await Frames(4);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.F, Keycode = Godot.Key.F, Pressed = false });
			await Frames(2);
		}
		void Kill(Guard g) => g.TakeHit(1000, g.GlobalPosition + Vector3.Up, g.GlobalPosition + Vector3.Right);
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		Input.MouseMode = Input.MouseModeEnum.Captured;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var camp = _mission.Camp;
		_walker.SetFlying(true);
		_walker.GlobalPosition = camp + new Vector3(0, 25, 0);
		for (int f = 0; f < 1200 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(camp)); f++) await Frames(1);
		var gs = _mission.Guards.ToList();
		var op = _mission.RadioOperator!;
		GD.Print($"[morale] camp of {gs.Count}; radio operator is guard {gs.IndexOf(op)}, leader {op.Leader}");
		// 1. Hands up from behind, while the camp is calm (the others frozen, so nobody turns round).
		var hu = gs.First(g => g != op);
		foreach (var g in gs) g.SetPhysicsProcess(g == hu);
		var back = hu.GlobalTransform.Basis.Z with { Y = 0 };
		var at = hu.GlobalPosition + back.Normalized() * 1.5f;
		_walker.SetFlying(false);
		_walker.GlobalPosition = at with { Y = _world.HeightAt(at.X, at.Z) + .1f };
		LookAt(hu.GlobalPosition + Vector3.Up * 1.2f);
		GD.Print($"[morale] behind him: {hu.GlobalPosition.DistanceTo(_walker.GlobalPosition):0.0} m, he sees {hu.Exposure:0.00}, {hu.State}");
		await PressF();
		GD.Print($"[morale] hands up from behind: {hu.State}");
		await Seconds(.8);
		await Shot("1_hands_up");
		int magsBefore = _kit.AllItems.Where(i => i.Def.Kind == DeadRecon.Gear.ItemKind.Magazine).Sum(i => i.Count);
		await PressF();
		GD.Print($"[morale] after F: {hu.State}");
		await Seconds(.4);
		await PressF();
		int magsAfter = _kit.AllItems.Where(i => i.Def.Kind == DeadRecon.Gear.ItemKind.Magazine).Sum(i => i.Count);
		GD.Print($"[morale] searched his pockets: magazines {magsBefore} -> {magsAfter}; dropped guns: {GetTree().GetNodesInGroup("dropped_weapon").Count}");
		await Shot("2_cuffed");
		// 2. You leave; a radio check finds him missing.
		_walker.SetFlying(true);
		_walker.GlobalPosition = camp + new Vector3(0, 60, 0);
		foreach (var g in gs) g.SetPhysicsProcess(true);
		_mission.TestRadioCheck();
		await Seconds(9);
		GD.Print($"[morale] after the radio check: {string.Join(", ", gs.Select(g => g.State))}");
		// 3. A fresh squad of three with the radio operator; you 14 m off, fighting. The leader and one fall, the last is hit.
		var squad = new System.Collections.Generic.List<Guard>();
		for (int k = 0; k < 3; k++) { var g = _mission.SpawnGuard!(op.GlobalPosition + new Vector3(3 + k * 2, 0, 2), false, null); _mission.Guards.Add(g); squad.Add(g); }
		await Frames(5);
		var last = squad[2];
		var spot = last.GlobalPosition + new Vector3(10, 0, 9);
		_walker.SetFlying(false);
		_walker.GlobalPosition = spot with { Y = _world.HeightAt(spot.X, spot.Z) + .2f };
		foreach (var g in squad.Append(op)) g.Respond(_walker.GlobalPosition);
		await Seconds(3);
		GD.Print($"[morale] fighting: {string.Join(", ", squad.Append(op).Select(g => $"{g.State} {g.Morale:0.00}"))}");
		Kill(op); await Seconds(.3); Kill(squad[0]); await Seconds(.3); Kill(squad[1]); await Seconds(.3);
		GD.Print($"[morale] leader and two friends down; last man morale {last.Morale:0.00}");
		last.TakeHit(12, last.GlobalPosition + Vector3.Up, _walker.GlobalPosition);
		await Seconds(1.5);
		GD.Print($"[morale] last man hit: {last.State}, morale {last.Morale:0.00}");
		await Seconds(5);
		last.TakeHit(12, last.GlobalPosition + Vector3.Up, _walker.GlobalPosition);
		for (int k = 0; k < 40 && last.State != Guard.Mood.Surrendered; k++)
		{
			var to = last.GlobalPosition + (_walker.GlobalPosition - last.GlobalPosition).Normalized() * 10;
			_walker.GlobalPosition = to with { Y = _world.HeightAt(to.X, to.Z) + .2f };
			LookAt(last.GlobalPosition + Vector3.Up);
			await Seconds(.25);
		}
		GD.Print($"[morale] last man: {last.State}, morale {last.Morale:0.00}");
		var close = last.GlobalPosition + (_walker.GlobalPosition - last.GlobalPosition).Normalized() * 2.5f;
		_walker.GlobalPosition = close with { Y = _world.HeightAt(close.X, close.Z) + .1f };
		LookAt(last.GlobalPosition + Vector3.Up);
		await Seconds(.6);
		await Shot("3_surrendered");
		await Seconds(3);
		GD.Print($"[morale] reinforcements: {_mission.Reinforcements}");
		GetTree().Quit();
	}

	/// <summary>Trees: the same canopy twice, 0.7 s apart (is it moving?), in a breeze and in a storm; and looking up
	/// toward a low sun (light through the leaves).</summary>
	private async Task RunWindTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[wind] shot {name}");
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 11;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 2400 && (_waitingForGround || !_terrain.Settled || _trees.Pending > 0); f++) await Frames(1);
		await Seconds(2);
		var cam = new Camera3D { Fov = 60, Near = .05f };
		AddChild(cam);
		var eye = _walker.GlobalPosition + Vector3.Up * 1.6f;
		cam.GlobalPosition = eye;
		cam.LookAt(eye + new Vector3(0, .35f, -1));
		cam.MakeCurrent();
		await Seconds(1);
		await Shot("1_breeze_a"); await Seconds(.7); await Shot("1_breeze_b");
		// Flicker probe: two frames 1/20 s apart, with the sun's shadows on and off, wind on and off.
		var sunL = GetTree().Root.FindChildren("*", nameof(DirectionalLight3D), true, false).OfType<DirectionalLight3D>().First();
		foreach (var (tag, shadows, still) in new[] { ("shadow_wind", true, false), ("noshadow_wind", false, false), ("shadow_still", true, true) })
		{
			sunL.ShadowEnabled = shadows;
			_trees.SetWind(still ? 0 : .6f);
			_trees.SetPhaseFrozen(still);
			await Seconds(.6);
			await Shot($"f_{tag}_a"); await Seconds(.05); await Shot($"f_{tag}_b");
		}
		// Still trees, one effect off at a time.
		var env = GetTree().Root.FindChildren("*", nameof(WorldEnvironment), true, false).OfType<WorldEnvironment>().First().Environment;
		var post = GetTree().Root.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>()
			.FirstOrDefault(m => m.MaterialOverride is ShaderMaterial sm && sm.Shader?.ResourcePath.EndsWith("post.gdshader") == true);
		_trees.SetPhaseFrozen(true);
		foreach (var tag in new[] { "still_base", "still_nofog", "still_nopost", "still_nossao", "still_noglow", "still_noall" })
		{
			env.VolumetricFogEnabled = tag is not ("still_nofog" or "still_noall");
			if (post != null) post.Visible = tag is not ("still_nopost" or "still_noall");
			env.SsaoEnabled = tag is not ("still_nossao" or "still_noall");
			env.SsilEnabled = env.SsilEnabled && tag != "still_noall";
			env.GlowEnabled = tag is not ("still_noglow" or "still_noall");
			await Seconds(.8);
			await Shot($"f_{tag}_a"); await Seconds(.05); await Shot($"f_{tag}_b");
		}
		GD.Print($"[wind] post pass found: {post != null}; ssil {env.SsilEnabled}; sdfgi {env.SdfgiEnabled}");
		env.VolumetricFogEnabled = DeadRecon.UI.Settings.LightShafts; env.SsaoEnabled = true; env.GlowEnabled = true; if (post != null) post.Visible = true;
		sunL.ShadowEnabled = true; _trees.SetPhaseFrozen(false);
		_weather.SetNow(Weather.Kind.Storm);
		await Seconds(3);
		await Shot("2_storm_a"); await Seconds(.7); await Shot("2_storm_b");
		_weather.SetNow(Weather.Kind.Clear);
		// Low sun: find where it is, look up toward it through the canopy.
		_time.Hour = 17.3f;
		await Seconds(2);
		var sun = GetTree().Root.FindChildren("*", nameof(DirectionalLight3D), true, false).OfType<DirectionalLight3D>().First();
		var toSun = sun.GlobalTransform.Basis.Z;   // a directional light shines along -Z
		cam.LookAt(eye + (toSun with { Y = Math.Max(toSun.Y, .45f) }).Normalized());
		await Seconds(1);
		await Shot("3_into_the_sun");
		cam.LookAt(eye - (toSun with { Y = -.3f }).Normalized() * 3 + Vector3.Up * 1.5f);
		await Shot("4_sun_behind_you");
		GetTree().Quit();
	}

	/// <summary>Dogs: the camp dog smells you walking by and barks the guards over; you walk off, the camp searches,
	/// the dog follows your trail; the trail crosses water and he loses it; Private Sausage growls at a guard.</summary>
	private async Task RunDogTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		// Walk (really: step every frame, so the scent trail is laid) from where you are toward a point.
		async Task Walk(Vector3 to, float speed)
		{
			for (int f = 0; f < 3000; f++)
			{
				var p = _walker.GlobalPosition; var d = (to - p) with { Y = 0 };
				if (d.Length() < .5f) break;
				var next = p + d.Normalized() * Math.Min(d.Length(), speed / 60f);
				_walker.GlobalPosition = next with { Y = _world.HeightAt(next.X, next.Z) + .05f };
				await Frames(1);
			}
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var dog = DeadRecon.People.Animal.All.FirstOrDefault(a => a.Def.Role == "army");
		if (dog == null) { GD.Print("[dogtest] no camp dog"); GetTree().Quit(); return; }
		var camp = _mission.Camp;
		_walker.SetFlying(true); _walker.GlobalPosition = camp + Vector3.Up * 20;
		for (int f = 0; f < 1500 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(camp)); f++) await Frames(1);
		_walker.SetFlying(false);
		// 1. Walk past at 40 m, then cut in to 14 m.
		var start = camp + new Vector3(40, 0, -10); _walker.GlobalPosition = start with { Y = _world.HeightAt(start.X, start.Z) + .1f };
		await Seconds(1);
		GD.Print($"[dogtest] at 40 m: dog {dog.DogState}");
		await Walk(dog.GlobalPosition + new Vector3(14, 0, 0), 4);
		await Seconds(1.5);
		int alerted = _mission.Guards.Count(g => g.State is Guard.Mood.Investigate or Guard.Mood.Alert or Guard.Mood.Search);
		GD.Print($"[dogtest] at 14 m walking: dog {dog.DogState}, {dog.GlobalPosition.DistanceTo(_walker.GlobalPosition):0} m from you; guards coming: {alerted}/{_mission.Guards.Count}");
		var cam = new Camera3D { Fov = 55 }; AddChild(cam);
		cam.GlobalPosition = _walker.GlobalPosition + new Vector3(0, 1.6f, 0); cam.LookAt(dog.GlobalPosition + Vector3.Up * .5f); cam.MakeCurrent();
		await Shot("1_dog");
		_walker.Camera.MakeCurrent();
		// 2. Walk away (a long, bending trail) out of his nose's reach; the camp searches; does he follow the trail?
		var away = (_walker.GlobalPosition - camp) with { Y = 0 }; away = away.Normalized();
		var side = new Vector3(-away.Z, 0, away.X);
		var w1 = _walker.GlobalPosition + away * 35; var w2 = w1 + side * 30 + away * 15;
		dog.SetProcess(false);   // he's busy barking at a tree; you slip away
		await Walk(w1, 5); await Walk(w2, 5);
		dog.SetProcess(true);
		foreach (var g in _mission.Guards) g.Respond(_walker.GlobalPosition - away * 40);
		await Seconds(1);
		GD.Print($"[dogtest] you're {dog.GlobalPosition.DistanceTo(_walker.GlobalPosition):0} m off: dog {dog.DogState}; trail {DeadRecon.People.Scent.Marks.Count} marks");
		float startD = dog.GlobalPosition.DistanceTo(_walker.GlobalPosition);
		for (int k = 0; k < 30 && dog.DogState != "Alarm"; k++) await Seconds(1);
		GD.Print($"[dogtest] after following: dog {dog.DogState}, {startD:0} m -> {dog.GlobalPosition.DistanceTo(_walker.GlobalPosition):0} m from you");
		// 3. Again, but the trail crosses water.
		var w3 = _walker.GlobalPosition + side * 45;
		dog.SetProcess(false);
		await Walk(w3, 7);
		int mid = DeadRecon.People.Scent.Marks.Count - 12;
		for (int k = mid; k < mid + 3; k++) DeadRecon.People.Scent.Marks[k].Water = true;
		await Walk(w3 + side * 25, 7);
		dog.SetProcess(true);
		await Seconds(1.5);
		GD.Print($"[dogtest] (dog now {dog.DogState})");
		for (int k = 0; k < 40 && dog.DogState != "Lost" && dog.GlobalPosition.DistanceTo(_walker.GlobalPosition) > 15; k++) await Seconds(1);
		GD.Print($"[dogtest] trail through water: dog {dog.DogState}, {dog.GlobalPosition.DistanceTo(_walker.GlobalPosition):0} m from you");
		// 4. Private Sausage: a guard 25 m off.
		var pet = _wildlife!.SpawnPet(_walker.GlobalPosition + new Vector3(2, 0, 2));
		var guard = _mission.Guards.First(g => g.State != Guard.Mood.Dead);
		guard.SetPhysicsProcess(false);
		var gp = _walker.GlobalPosition + side * 25; guard.GlobalPosition = gp with { Y = _world.HeightAt(gp.X, gp.Z) };
		dog.SetProcess(false);
		await Seconds(7);
		GD.Print($"[dogtest] Sausage {pet?.GlobalPosition.DistanceTo(_walker.GlobalPosition):0.0} m from you");
		cam.GlobalPosition = _walker.GlobalPosition + new Vector3(0, 1.4f, 0) - side * 2.5f; cam.LookAt(pet!.GlobalPosition + Vector3.Up * .3f); cam.MakeCurrent();
		await Shot("2_sausage");
		GetTree().Quit();
	}

	/// <summary>Enemy upgrade 2: a fight at ~45 m (do they move up in turns?), your shots cracking past one (pinned?),
	/// you vanish (do they search in a line?), night (torches, a flare), a dog walking with its handler.</summary>
	private async Task RunTacticsTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var camp = _mission.Camp;
		_walker.SetFlying(true); _walker.GlobalPosition = camp + Vector3.Up * 20;
		for (int f = 0; f < 1500 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(camp)); f++) await Frames(1);
		// A bigger camp for this: three more.
		for (int k = 0; k < 3; k++) { var g = _mission.SpawnGuard!(camp + new Vector3(-4 + k * 3, 0, -3), false, null); _mission.Guards.Add(g); }
		await Frames(10);
		var gs = _mission.Guards.ToList();
		// 1. A fight from 45 m: everyone alerted at you.
		var you = camp + new Vector3(45, 0, 6);
		_walker.SetFlying(false); _walker.GlobalPosition = you with { Y = _world.HeightAt(you.X, you.Z) + .2f };
		foreach (var g in gs) g.Respond(_walker.GlobalPosition);
		await Seconds(3);
		float before = gs.Average(g => g.GlobalPosition.DistanceTo(_walker.GlobalPosition));
		await Seconds(22);
		float after = gs.Where(g => g.State != Guard.Mood.Dead).Average(g => g.GlobalPosition.DistanceTo(_walker.GlobalPosition));
		GD.Print($"[tactics] 25 s of fighting: average distance {before:0} -> {after:0} m; states {string.Join(", ", gs.Select(g => g.State))}");
		// 2. Pin one: shots cracking past him, two a second for 4 s.
		var target = gs.Where(g => g.State == Guard.Mood.Alert).OrderBy(g => g.GlobalPosition.DistanceTo(_walker.GlobalPosition)).First();
		for (int k = 0; k < 8; k++)
		{
			var eye = _walker.Camera.GlobalPosition; var aim = target.GlobalPosition + Vector3.Up * 1.2f + new Vector3(1.4f, .5f, 0);
			Guard.ShotPassed(eye, (aim - eye).Normalized());
			await Seconds(.5);
		}
		GD.Print($"[tactics] pinned? suppressed {target.Suppressed:0.00}, morale {target.Morale:0.00}");
		await Seconds(8);
		GD.Print($"[tactics] 8 s later: suppressed {target.Suppressed:0.00}");
		// 3. You vanish: do they search in a line?
		_walker.SetFlying(true); _walker.GlobalPosition = _walker.GlobalPosition + new Vector3(0, 60, 0);
		await Seconds(14);
		GD.Print($"[tactics] after you vanish: {string.Join(", ", gs.Select(g => g.State))}");
		// 4. Night: torches, and a fresh contact sends up a flare.
		_time.Hour = 23;
		foreach (var g in gs) g.Forget();
		_walker.SetFlying(false);
		var near = camp + new Vector3(20, 0, 20); _walker.GlobalPosition = near with { Y = _world.HeightAt(near.X, near.Z) + .2f };
		await Seconds(2);
		gs.First(g => g.State != Guard.Mood.Dead).Respond(_walker.GlobalPosition);
		await Seconds(4);
		var cam = new Camera3D { Fov = 65 }; AddChild(cam);
		var eyeN = near + (near - camp).Normalized() * 6; eyeN.Y = _world.HeightAt(eyeN.X, eyeN.Z) + 1.7f;
		cam.GlobalPosition = eyeN; var lookAt = camp; lookAt.Y = _world.HeightAt(camp.X, camp.Z) + .5f; cam.LookAt(new Vector3(lookAt.X, Math.Min(lookAt.Y, eyeN.Y - 1), lookAt.Z)); cam.MakeCurrent();
		await Shot("night");
		var torches = GetTree().Root.FindChildren("*", nameof(SpotLight3D), true, false).OfType<SpotLight3D>().Count(l => l.IsVisibleInTree());
		var flares = GetTree().Root.FindChildren("*", nameof(OmniLight3D), true, false).OfType<OmniLight3D>().Where(l => l.OmniRange >= 70).Select(l => $"{l.LightEnergy:0.0} at {l.GlobalPosition.Y - _world.HeightAt(l.GlobalPosition.X, l.GlobalPosition.Z):0} m up");
		GD.Print($"[tactics] night: darkness {TimeOfDay.Current?.Darkness:0.00}; torches lit {torches}; flare burning {Guard.FlareLeft:0} s ({string.Join(", ", flares)})");
		_walker.Camera.MakeCurrent();
		// 5. A dog walking with its handler.
		_time.Hour = 10;
		var handler = gs.First(g => g.State != Guard.Mood.Dead);
		handler.Forget();
		var dog = _wildlife!.CampDog(handler.GlobalPosition + new Vector3(3, 0, 0), 99)!;
		dog.Handler = handler;
		_walker.SetFlying(true); _walker.GlobalPosition = camp + new Vector3(0, 80, 0);
		await Seconds(10);
		GD.Print($"[tactics] the dog is {dog.GlobalPosition.DistanceTo(handler.GlobalPosition):0.0} m from its handler (who walked {handler.GlobalPosition.DistanceTo(camp):0} m from camp)");
		GetTree().Quit();
	}

	/// <summary>The jeep: a checkpoint's jeep, get in, drive down the road, steer, drive into the trees, a guard hears
	/// it, get out. Photos from outside and from the driver's seat.</summary>
	/// <summary>Handling, measured: 0-50 km/h, top speed, a hard turn at speed and a slalom (lean, rollover?), people
	/// and a dog walking into it (does it move?), a deliberate rollover and pushing it back.</summary>
	/// <summary>Vehicles phase 2: shooting a jeep (tyre, engine, fire), your squad riding along, an enemy jeep patrol
	/// that drives the road and stops and gets out when it hears a shot.</summary>
	/// <summary>The talk log: lines said nearby land on the HUD and fade; far away ones don't; Y opens the history.</summary>
	/// <summary>The painted interface (assets/ui): every screen once, for a look.</summary>
	/// <summary>The region core (docs/LIVING_WORLD_PLAN.md, step 1): a checkpoint cleared stays cleared, moods wear
	/// off, the army comes back after two days, a short garrison fills up, and it all survives a save and load.</summary>
	/// <summary>Living world step 2: the Garrison's acts. A rice tax you stop (soldiers in the village, killed: the
	/// rice stays), an arrest off-screen (a prisoner at the checkpoint), a reprisal you let happen (a burnt house), a
	/// convoy that re-mans an empty checkpoint, and the Garrison planning a tax by itself.</summary>
	/// <summary>Living world step 3: operations from events. An arrest leaves a prisoner, a tax and a reprisal are on
	/// their way; the radio offers cards for them; each one plans at the event's place; winning writes back.</summary>
	/// <summary>Tom's list: the rifle slung (X) and drawn by a click that doesn't shoot; placing a blueprint doesn't
	/// shoot either; blueprints you can see; building one yourself (hold F); recon photos need you close.
	/// Run with --op=Recon.</summary>
	/// <summary>Attachments that make sense (docs/ATTACHMENTS_PLAN.md, step 1): each gun's mounts decide what fits;
	/// changing guns takes off what the new one can't carry; the gunsmith greys out the rest.</summary>
	/// <summary>Magazines per gun (docs/ATTACHMENTS_PLAN.md, step 2): a gun only loads its own kind; shells go in one
	/// at a time; the HUD counts the right thing; the backpack says what each magazine is for.</summary>
	/// <summary>Every gun with everything it takes fitted: the gunsmith picture and an aimed view, plus the part sizes
	/// the attachments are scaled from (docs/ATTACHMENTS_PLAN.md, step 3).</summary>
	/// <summary>The title screen and the options (every tab), the new-game question, credits, the pause menu.</summary>
	/// <summary>A look at some models (--props=res://a.glb,res://b.glb): in a row in front of you, from two sides,
	/// with their sizes as they arrive (before any re-centring).</summary>
	private async Task RunPropView(string dir, string list)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			_time.Frozen = true; _time.Hour = 11;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			_walker.Invulnerable = true; _walker.Holstered = true;
			var paths = list.Split(',', StringSplitOptions.RemoveEmptyEntries);
			// Somewhere dry and fairly flat, away from the landing zone's smoke.
			var eye = _walker.GlobalPosition;
			for (int k = 0; k < 60; k++)
			{
				var c = eye + new Vector3(MathF.Cos(k * 1.7f), 0, MathF.Sin(k * 1.7f)) * (40 + k * 4);
				var (gx, gz) = _world.ToSample(c.X, c.Z);
				float slope = Math.Abs(_world.HeightAt(c.X + 4, c.Z) - _world.HeightAt(c.X - 4, c.Z)) + Math.Abs(_world.HeightAt(c.X, c.Z + 4) - _world.HeightAt(c.X, c.Z - 4));
				if (!_world.NearWater((int)gx, (int)gz, 4) && slope < 1.2f) { eye = c with { Y = _world.HeightAt(c.X, c.Z) + .2f }; break; }
			}
			_walker.GlobalPosition = eye;
			await Frames(60);
			var fwd = -_walker.GlobalTransform.Basis.Z with { Y = 0 }; fwd = fwd.Normalized();
			var right = fwd.Cross(Vector3.Up);
			for (int i = 0; i < paths.Length; i++)
			{
				var node = ResourceLoader.Load<PackedScene>(paths[i]).Instantiate<Node3D>();
				var at = eye + fwd * 5 + right * ((i - (paths.Length - 1) / 2f) * 2.8f);
				at.Y = _world.HeightAt(at.X, at.Z);
				AddChild(node);
				node.GlobalPosition = at;
				node.Rotation = new Vector3(0, MathF.Atan2(fwd.X, fwd.Z), 0);
				var box = DeadRecon.Gear.RifleBuilder.Bounds(node);
				GD.Print($"[propview] {paths[i]}: bounds {box.Position} size {box.Size}");
			}
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-fwd.X, -fwd.Z)), -18);
			await Frames(30);
			await Shot("1_front");
			_walker.GlobalPosition = eye + fwd * 9 + right * 3 + Vector3.Up * 1.5f;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(fwd.X + right.X * .5f, fwd.Z + right.Z * .5f)), -25);
			await Frames(30);
			await Shot("2_back");
		}
		catch (Exception e) { GD.PrintErr($"[propview] FAILED: {e}"); }
		GetTree().Quit();
	}

	private async Task RunMenuTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			_time.Frozen = true; _time.Hour = 9.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			var title = new DeadRecon.UI.TitleScreen { Walker = _walker, Ready = () => !_waitingForGround && _terrain.Settled };
			AddChild(title);
			for (int f = 0; f < 1800 && !GetTree().Paused; f++) await Frames(1);
			await Frames(30);
			await Shot("1_title");
			T FindIn<T>(Node n) where T : Node { foreach (var c in n.FindChildren("*", "", true, false)) if (c is T t) return t; return null!; }
			Button ButtonNamed(string text) { foreach (var c in title.FindChildren("*", "Button", true, false)) if (c is Button b && b.Text == text) return b; return null!; }
			ButtonNamed("Options").EmitSignal(BaseButton.SignalName.Pressed);
			var tabs = FindIn<TabContainer>(title);
			for (int t = 0; t < tabs.GetTabCount(); t++) { tabs.CurrentTab = t; await Shot($"2_options_{t + 1}_{tabs.GetTabTitle(t).ToLower()}"); }
			ButtonNamed("Back").EmitSignal(BaseButton.SignalName.Pressed);
			if (ButtonNamed("New game") is { Visible: true } ng) { ng.EmitSignal(BaseButton.SignalName.Pressed); await Shot("3_new_game"); ButtonNamed("Keep my game").EmitSignal(BaseButton.SignalName.Pressed); }
			ButtonNamed("Credits").EmitSignal(BaseButton.SignalName.Pressed);
			await Shot("4_credits");
			FindIn<Button>(title).GetTree();
			foreach (var c in title.FindChildren("*", "Button", true, false)) if (c is Button b && b.Text == "Back" && b.IsVisibleInTree()) { b.EmitSignal(BaseButton.SignalName.Pressed); break; }
			GD.Print($"[menutest] continue enabled: {!ButtonNamed(DeadRecon.UI.Saves.Exist() ? "Continue" : "Begin").Disabled}, paused {GetTree().Paused}");
			ButtonNamed(DeadRecon.UI.Saves.Exist() ? "Continue" : "Begin").EmitSignal(BaseButton.SignalName.Pressed);
			await Frames(20);
			GD.Print($"[menutest] after continue: title open {DeadRecon.UI.TitleScreen.IsOpen}, paused {GetTree().Paused}");
			_menu.Show();
			await Shot("5_pause");
			GD.Print("[menutest] done");
		}
		catch (Exception e) { GD.PrintErr($"[menutest] FAILED: {e}"); }
		GetTree().Paused = false;
		GetTree().Quit();
	}

	private async Task RunSizeTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(3); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			_walker.Invulnerable = true;
			_time.Frozen = true; _time.Hour = 11;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			// Away from the landing zone's smoke, looking along a slope.
			var spot = _walker.GlobalPosition + new Vector3(40, 0, 40); spot.Y = _world.HeightAt(spot.X, spot.Z) + .2f;
			_walker.GlobalPosition = spot; _walker.Look(200, -3);
			var k = _kit;
			foreach (var id in new[] { "optic_reddot", "optic_holo", "optic_scope", "muzzle_suppressor", "muzzle_compensator", "side_flashlight", "side_laser", "grip_vgrip" })
				k.Add(DeadRecon.Gear.ItemDef.All[id], 1, quiet: true);
			foreach (var w in DeadRecon.Gear.WeaponDef.All.Values)
			{
				k.SwapWeapon(w.Id, w.Capacity);
				foreach (var sl in new[] { DeadRecon.Gear.Slot.Optic, DeadRecon.Gear.Slot.Muzzle, DeadRecon.Gear.Slot.Side, DeadRecon.Gear.Slot.Underbarrel }) k.Fit(sl, null);
				// Everything this gun takes: a dot (or the 4x on scope rings), a suppressor (or compensator), a light, a grip.
				foreach (var id in new[] { "optic_holo", "optic_scope", "muzzle_suppressor", "muzzle_compensator", "side_flashlight", "grip_vgrip" })
				{
					var item = k.AllItems.FirstOrDefault(i => i.Def.Id == id);
					if (item == null || w.Refuses(item.Def) != null) continue;
					if (k.Loadout.In(item.Def.Slot) is { } cur && !DeadRecon.Gear.Kit.Factory(cur)) continue;
					k.Fit(item.Def.Slot, item);
				}
				var built = DeadRecon.Gear.RifleBuilder.Build(k.Loadout, lights: false);
				if (built != null)
				{
					var m = built.Model;
					string Size(string part) => m.FindChild(part, true, false) is Node3D n ? $"{(DeadRecon.Gear.RifleBuilder.InModel(m, n) * DeadRecon.Gear.RifleBuilder.Bounds(n)).Size}" : "-";
					var sc = DeadRecon.Gear.RifleBuilder.Scales(m);
					GD.Print($"[sizetest] {w.Id}: scales muzzle {sc.Muzzle:0.00} optic {sc.Optic:0.00} rail {sc.Rail:0.00}; barrel {Size("Barrel")}, muzzle {Size("Muzzle")}, receiver {Size("Receiver")}, handguard {Size("Handguard")}; {k.Loadout.Optic}/{k.Loadout.Muzzle}/{k.Loadout.Side}/{k.Loadout.Underbarrel}");
					m.Free();
				}
				_kitScreen.Open(1); _kitScreen.TestShow(null, 1);
				await Frames(45);
				await Shot($"{w.Id}_kit");
				_kitScreen.Close();
				await Frames(10);
				_weapon.ForceAim(true);
				await Frames(30);
				await Shot($"{w.Id}_aim");
				_weapon.ForceAim(false);
			}
		}
		catch (Exception e) { GD.PrintErr($"[sizetest] FAILED: {e}"); }
		GetTree().Quit();
	}

	private async Task RunMagTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
			async Task Shot(string name) { await Frames(3); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			void Key(Godot.Key key, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = down });
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			Input.MouseMode = Input.MouseModeEnum.Captured;
			_walker.Invulnerable = true;
			var k = _kit;
			string State() => $"{k.Weapon.Id}: loaded {k.Loaded}/{k.Capacity}, its magazines {k.Magazines}, spare rounds {k.SpareRounds}";
			GD.Print($"[magtest] start {State()}");
			k.SwapWeapon("smg_3310", 6);
			GD.Print($"[magtest] picked up the SMG: {State()}; reload works: {k.Reload()}");
			k.Add(DeadRecon.Gear.ItemDef.All["mag_smg32"], 2, quiet: true);
			GD.Print($"[magtest] +2 SMG magazines: {State()}; reload works: {k.Reload()} -> {State()}");
			k.SwapWeapon("shotgun_5507", 1);
			k.Add(DeadRecon.Gear.ItemDef.All["shells12"], 1, quiet: true);
			await Frames(10);
			GD.Print($"[magtest] shotgun: {State()}");
			// Time a reload: five shells.
			double t0 = Time.GetTicksMsec() / 1000.0;
			Key(Godot.Key.R, true); await Frames(3); Key(Godot.Key.R, false);
			for (int f = 0; f < 900 && (_weapon.Reloading || k.Loaded == 1); f++) await Frames(1);
			GD.Print($"[magtest] shotgun reload of {k.Capacity - 1} shells took {Time.GetTicksMsec() / 1000.0 - t0:0.0} s: {State()}");
			k.SwapWeapon("lmg_7741", 0);
			k.Add(DeadRecon.Gear.ItemDef.All["box_belt100"], 1, quiet: true);
			k.Add(DeadRecon.Gear.ItemDef.All["clip_bolt5"], 3, quiet: true);
			k.Add(DeadRecon.Gear.ItemDef.All["mag_dmr20"], 1, quiet: true);
			await Frames(30);
			GD.Print($"[magtest] LMG: {State()}");
			await Shot("1_hud_lmg");
			k.SwapWeapon("sniper_6633", 0);
			await Frames(30);
			GD.Print($"[magtest] sniper: {State()}; reload works: {k.Reload()} -> {State()}");
			_kitScreen.Open(0);
			_kitScreen.TestShow(k.AllItems.FirstOrDefault(i => i.Def.Id == "box_belt100"), 0);
			await Frames(60);
			await Shot("2_backpack_ammo");
			_kitScreen.Close();
		}
		catch (Exception e) { GD.PrintErr($"[magtest] FAILED: {e}"); }
		GetTree().Quit();
	}

	private async Task RunFitTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(3); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			var k = _kit;
			foreach (var id in new[] { "optic_reddot", "optic_holo", "optic_scope", "muzzle_suppressor", "muzzle_compensator", "side_flashlight", "side_laser", "grip_vgrip" })
				k.Add(DeadRecon.Gear.ItemDef.All[id], 1, quiet: true);
			string Try(string id)
			{
				var item = k.AllItems.FirstOrDefault(i => i.Def.Id == id);
				return item == null ? "(not in the bag)" : k.Fit(item.Def.Slot, item) ?? "fitted";
			}
			string On() => $"optic {k.Loadout.Optic}, muzzle {k.Loadout.Muzzle}, side {k.Loadout.Side ?? "-"}, under {k.Loadout.Underbarrel ?? "-"}";
			GD.Print($"[fittest] {k.Loadout.Weapon}: red dot -> {Try("optic_reddot")}");
			GD.Print($"[fittest] {k.Loadout.Weapon}: 4x scope -> {Try("optic_scope")}");
			GD.Print($"[fittest] {k.Loadout.Weapon}: suppressor -> {Try("muzzle_suppressor")}; grip -> {Try("grip_vgrip")}; light -> {Try("side_flashlight")}");
			GD.Print($"[fittest]   on: {On()}");
			foreach (var gun in new[] { "smg_3310", "shotgun_5507", "sniper_6633", "lmg_7741", "dmr_8812", "rifle_4121" })
			{
				k.SwapWeapon(gun, 5);
				GD.Print($"[fittest] -> {gun}: {On()}");
				foreach (var id in new[] { "optic_holo", "optic_scope", "muzzle_suppressor", "muzzle_compensator", "side_laser", "grip_vgrip" })
				{
					var item = k.AllItems.FirstOrDefault(i => i.Def.Id == id);
					string? why = item != null ? DeadRecon.Gear.WeaponDef.Get(gun).Refuses(item.Def) : "(on the gun)";
					GD.Print($"[fittest]     {id}: {why ?? "fits"}");
				}
				if (gun == "smg_3310")
				{
					Try("optic_holo"); Try("muzzle_compensator");
					GD.Print($"[fittest]   smg after trying holo + compensator: {On()}");
					_kitScreen.Open(1);
					_kitScreen.TestShow(null, 1);
					await Frames(40);
					await Shot("1_gunsmith_smg");
					_kitScreen.Close();
				}
				if (gun == "shotgun_5507")
				{
					_kitScreen.Open(1);
					_kitScreen.TestShow(null, 1);
					await Frames(40);
					await Shot("2_gunsmith_shotgun");
					_kitScreen.Close();
				}
			}
			var back = k.AllItems.FirstOrDefault(i => i.Def.Id == "optic_reddot");
			GD.Print($"[fittest] factory parts in the bags: {k.AllItems.Count(i => DeadRecon.Gear.Kit.Factory(i.Def.Id))}");
		}
		catch (Exception e) { GD.PrintErr($"[fittest] FAILED: {e}"); }
		GetTree().Quit();
	}

	private async Task RunHandsTest(string dir)
	{
		try { await HandsTestBody(dir); }
		catch (Exception e) { GD.PrintErr($"[handstest] FAILED: {e}"); }
		GetTree().Quit();
	}

	private async Task HandsTestBody(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name) { await Frames(3); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		void Click(bool down) => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = GetViewport().GetVisibleRect().Size / 2 });
		void LookAt(Vector3 target) { var d = target - _walker.Camera.GlobalPosition; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()))); }
		void Put(Vector3 at) { at.Y = _world.HeightAt(at.X, at.Z) + .1f; _walker.GlobalPosition = at; _walker.Velocity = Vector3.Zero; }
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		Input.MouseMode = Input.MouseModeEnum.Captured;
		GD.Print($"[handstest] operation {_mission.Kind}: {_mission.Objective()}");
		var away = (_spawn.position - _mission.Camp) with { Y = 0 };
		for (int k = 0; k < 24 && DeadRecon.Base.HomeBase.Saved == null; k++)
		{
			var tryAt = _mission.Camp + away.Normalized().Rotated(Vector3.Up, k * .5f) * (330 + k * 10);
			tryAt.Y = _world.HeightAt(tryAt.X, tryAt.Z);
			DeadRecon.Base.HomeBase.Establish(tryAt, 0, _world);
		}
		var home = DeadRecon.Base.HomeBase.Position!.Value;
		_kit.Add(DeadRecon.Gear.ItemDef.Supplies, 30, quiet: true);
		Put(home + new Vector3(6, 0, 6));
		await Seconds(1.5);

		// 1. Sling it, click: no shot, rifle back.
		int ammo = _weapon.Ammo;
		Key(Godot.Key.X, true); await Frames(2); Key(Godot.Key.X, false); await Frames(5);
		GD.Print($"[handstest] after X: holstered {_walker.Holstered}, rifle visible {_weapon.Visible}");
		Click(true); await Frames(4); Click(false); await Frames(4);
		GD.Print($"[handstest] after a click: holstered {_walker.Holstered}, shots fired {ammo - _weapon.Ammo}");
		Click(true); await Frames(4); Click(false); await Frames(4);
		GD.Print($"[handstest] another click (drawn): shots fired {ammo - _weapon.Ammo}");
		ammo = _weapon.Ammo;

		// 2. Plan a tent, click to place it: a blueprint, no shot.
		DeadRecon.Base.Structures.Current!.Plan("tent");
		var spot = home + new Vector3(-6, 0, 5); spot.Y = _world.HeightAt(spot.X, spot.Z);
		Put(spot + new Vector3(0, 0, 8)); await Frames(5);
		LookAt(spot); await Frames(10);
		GD.Print($"[handstest] planning: rifle visible {_weapon.Visible}");
		Click(true); await Frames(4); Click(false); await Frames(4);
		var tent = DeadRecon.Base.Structures.All.LastOrDefault(p => p.Id == "tent");
		GD.Print($"[handstest] placed: {tent != null} at {(tent != null ? new Vector3(tent.X, 0, tent.Z).DistanceTo(spot with { Y = 0 }) : -1):0.0} m from the aim; shots fired {ammo - _weapon.Ammo}");
		Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true }); await Frames(3);
		Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false }); await Frames(5);
		Input.MouseMode = Input.MouseModeEnum.Captured;
		GD.Print($"[handstest] stopped planning: {!DeadRecon.Base.Structures.Current.Planning}, rifle visible {_weapon.Visible}");
		await Seconds(.5);
		await Shot("1_blueprint");

		// 3. Build it yourself: hold F beside it.
		if (tent != null)
		{
			Put(new Vector3(tent.X + 1.5f, 0, tent.Z + 1.5f)); await Frames(5);
			Key(Godot.Key.F, true);
			for (int s = 0; s < 4; s++) { await Seconds(5); GD.Print($"[handstest] building by hand: {tent.Progress * 100:0}%, holstered {_walker.Holstered}"); }
			for (int s = 0; s < 30 && tent.Progress < 1; s++) await Seconds(2);
			Key(Godot.Key.F, false);
			GD.Print($"[handstest] tent {tent.Progress * 100:0}%, holstered after {_walker.Holstered}");
			Put(new Vector3(tent.X, 0, tent.Z + 8)); await Frames(5); LookAt(new Vector3(tent.X, _world.HeightAt(tent.X, tent.Z) + 1, tent.Z)); await Seconds(.5);
			await Shot("2_tent_built");
		}

		// 4. Recon photos: from 50 m it's too far; from 12 m it counts.
		if (_mission.Kind == Mission.Op.Recon)
		{
			var desk = _mission.Desk + Vector3.Up * .6f;
			var side = (_spawn.position - _mission.Camp) with { Y = 0 };
			side = side.Normalized();
			Put(_mission.Camp + side * 50); await Frames(10); LookAt(desk); await Frames(5);
			Key(Godot.Key.F, true); await Seconds(2.5); Key(Godot.Key.F, false); await Frames(3);
			GD.Print($"[handstest] from 50 m: {_mission.Objective()}");
			await Shot("3_photo_far");
			Put(_mission.Desk + side * 11); await Frames(10); LookAt(desk); await Frames(5);
			Key(Godot.Key.F, true); await Seconds(2.5); Key(Godot.Key.F, false); await Frames(3);
			GD.Print($"[handstest] from 11 m: {_mission.Objective()}");
			var cam = _walker.Camera.GlobalTransform; var tod = (_mission.Desk + Vector3.Up * .6f) - cam.Origin;
			GD.Print($"[handstest] aim dot {-cam.Basis.Z.Dot(tod.Normalized()):0.0000}, dist {tod.Length():0.0}, speed {_walker.Velocity.Length():0.00}, mouse {Input.MouseMode}");
		}
	}

	private async Task RunEventTest(string dir)
	{
		try { await EventTestBody(dir); }
		catch (Exception e) { GD.PrintErr($"[eventtest] FAILED: {e}"); }
		DeadRecon.World.Region.TestFile = null;
		GetTree().Quit();
	}

	private async Task EventTestBody(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
		string file = Path.Combine(dir, "region_test.json");
		if (File.Exists(file)) File.Delete(file);
		DeadRecon.World.Region.TestFile = file;
		DeadRecon.World.Region.Load(_world.Name, _towns);
		_walker.Invulnerable = true;
		_time.Frozen = true; _time.Hour = 9.1f;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		await Frames(5);
		var me = _walker.GlobalPosition;
		var at0 = me + new Vector3(30, 0, 0); at0.Y = _world.HeightAt(at0.X, at0.Z);
		for (int k = 0; k < 20 && DeadRecon.Base.HomeBase.Saved == null; k++) { var why = DeadRecon.Base.HomeBase.Establish(at0 + new Vector3(k * 15, 0, 0), 0, _world); if (k == 0 && why != null) GD.Print($"[eventtest] home: {why}"); }
		var home = DeadRecon.Base.HomeBase.Position ?? me;
		GD.Print($"[eventtest] home {(DeadRecon.Base.HomeBase.Position != null ? "set" : "missing (using where you stand)")}");
		float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
		var villages = _towns.Sites.Where(s => s.IsSettlement && s.Kind != "town").OrderBy(s => Flat(s.Centre - home)).ToList();
		var outposts = _towns.Sites.Where(s => s.Kind == "outpost").ToList();
		Settlements.Site Cp(Vector3 at) => outposts.OrderBy(s => Flat(s.Centre - at)).First();
		async Task Hours(int n) { for (int k = 0; k < n; k++) { _time.Hour = ((int)_time.Hour + 1) % 24 + .1f; await Frames(2); } }

		// The events: an arrest (done: a prisoner), a tax and a reprisal still to come.
		var arrestAt = villages[1];
		DeadRecon.World.Region.TestPlan(DeadRecon.World.Region.ActKind.Arrest, arrestAt.Index, Cp(arrestAt.Centre).Index, 1, 3, "Young Kiet");
		await Hours(2);
		var taxAt = villages[0];
		var tax = DeadRecon.World.Region.TestPlan(DeadRecon.World.Region.ActKind.Tax, taxAt.Index, Cp(taxAt.Centre).Index, 3, 3, "", inHours: 4);
		var repAt = villages[2];
		var rep = DeadRecon.World.Region.TestPlan(DeadRecon.World.Region.ActKind.Reprisal, repAt.Index, Cp(repAt.Centre).Index, 2, 5, "for what happened at the checkpoint", inHours: 8);
		GD.Print($"[eventtest] prisoners at {Cp(arrestAt.Centre).Name}: {string.Join(", ", DeadRecon.World.Region.At(Cp(arrestAt.Centre).Index)!.Prisoners)}");

		// What the radio offers now.
		var offers = DeadRecon.Base.RadioScreen.Offers();
		foreach (var (kind, seed) in offers)
		{
			var e = DeadRecon.Missions.EventOps.For(seed);
			GD.Print($"[eventtest] card: {kind} {Mission.NameFor(seed)}{(e != null ? $" FROM THE VALLEY ({e.What}): {e.Radio}  WHERE {e.Where}" : " (HQ)")}");
		}
		var radio = DeadRecon.Base.RadioScreen.Current!;
		radio.Open(0); await Shot("1_radio_cards"); radio.Close();

		// Each event operation plans at its place.
		foreach (var (kind, seed) in offers)
		{
			if (DeadRecon.Missions.EventOps.For(seed) is not { } e) continue;
			var m = new Mission { World = _world, Player = _walker, Event = e };
			m.Plan(seed, home, kind);
			string where = e.What switch
			{
				"rescue" => $"camp {Flat(m.Camp - _towns.Sites[e.From].Centre):0} m from {_towns.Sites[e.From].Name}",
				"tax" => $"ambush {Flat(m.Camp - _towns.Sites[e.Site].Centre):0} m from {_towns.Sites[e.Site].Name}",
				_ => $"defend {Flat(m.Camp - _towns.Sites[e.Site].Centre):0} m from {_towns.Sites[e.Site].Name}",
			};
			GD.Print($"[eventtest] planned {kind} ({e.What}): {where}; {Flat(m.Camp - home):0} m from home; act claimed {DeadRecon.World.Region.Acts.FirstOrDefault(a => a.Id == e.Act)?.Claimed}");
			m.Free();
		}
		// A claimed act holds still: the tax doesn't start while you're on your way.
		var taxOffer = offers.Select(o => DeadRecon.Missions.EventOps.For(o.Seed)).FirstOrDefault(e => e?.What == "tax");
		if (taxOffer != null) DeadRecon.World.Region.Claim(taxOffer.Act);
		await Hours(6);
		GD.Print($"[eventtest] tax after 6 h, claimed: {tax.State} (claimed {tax.Claimed})");

		// Winning writes back.
		foreach (var (kind, seed) in offers)
		{
			if (DeadRecon.Missions.EventOps.For(seed) is not { } e) continue;
			DeadRecon.Missions.EventOps.Won(e);
			var v = e.Site >= 0 ? _towns.Sites[e.Site] : null;
			var p = v != null ? DeadRecon.World.Region.At(v.Index)! : null;
			GD.Print($"[eventtest] won {e.What}: {v?.Name} mood {p?.Mood} ({p?.Why}), supplies {p?.Supplies:0}, support {(v != null ? DeadRecon.People.Support.Get(v.Index) : 0):0}");
		}
		GD.Print($"[eventtest] prisoners left: {string.Join(", ", DeadRecon.World.Region.At(Cp(arrestAt.Centre).Index)!.Prisoners)}; tax {tax.State}; reprisal {rep.State}");
		foreach (var n in DeadRecon.World.Region.History) GD.Print($"[eventtest] log  {DeadRecon.World.Region.Clock(n)}  {n.Text}");
		var after = DeadRecon.Base.RadioScreen.Offers();
		GD.Print($"[eventtest] cards after: {string.Join(", ", after.Select(o => $"{o.Kind}{(DeadRecon.Missions.EventOps.For(o.Seed) != null ? "*" : "")}"))}");
		foreach (var (kind, seed) in after)
		{
			if (DeadRecon.Missions.EventOps.For(seed) is not { What: "rescue" } e) continue;
			var m = new Mission { World = _world, Player = _walker, Event = e };
			m.Plan(seed, home, kind);
			GD.Print($"[eventtest] planned rescue of {e.PrisonerName}: camp {Flat(m.Camp - _towns.Sites[e.From].Centre):0} m from {_towns.Sites[e.From].Name}, {Flat(m.Camp - home):0} m from home");
			m.Free();
			DeadRecon.Missions.EventOps.Won(e);
			GD.Print($"[eventtest] won rescue: prisoners left [{string.Join(", ", DeadRecon.World.Region.At(e.From)!.Prisoners)}], {_towns.Sites[e.Site].Name} {DeadRecon.World.Region.At(e.Site)!.Mood}, support {DeadRecon.People.Support.Get(e.Site):0}");
		}
		DeadRecon.World.Region.TestFile = null;
		GetTree().Quit();
	}

	private async Task RunActTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
		string file = Path.Combine(dir, "region_test.json");
		if (File.Exists(file)) File.Delete(file);
		DeadRecon.World.Region.TestFile = file;
		DeadRecon.World.Region.Load(_world.Name, _towns);
		_walker.Invulnerable = true;
		_time.Frozen = true; _time.Hour = 9.1f;
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		await Frames(10);
		var me = _walker.GlobalPosition;
		float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
		var villages = _towns.Sites.Where(s => s.IsSettlement && s.Kind != "town").OrderBy(s => Flat(s.Centre - me)).ToList();
		var home = villages[0];
		var outposts = _towns.Sites.Where(s => s.Kind == "outpost").ToList();
		Settlements.Site NearestCp(Vector3 at) => outposts.OrderBy(s => Flat(s.Centre - at)).First();
		async Task Hours(int n) { for (int k = 0; k < n; k++) { _time.Hour = ((int)_time.Hour + 1) % 24 + .1f; await Frames(3); } }
		string Place(Settlements.Site s) { var p = DeadRecon.World.Region.At(s.Index)!; return $"{s.Name}: mood {p.Mood} ({p.Why}), supplies {p.Supplies:0}, men {p.Men}, prisoners [{string.Join(", ", p.Prisoners)}], burnt {p.Burnt.Count}, support {DeadRecon.People.Support.Get(s.Index):0}"; }
		void Kill(System.Collections.Generic.IEnumerable<Guard> men) { foreach (var g in men.ToList()) if (IsInstanceValid(g)) g.TakeHit(1000, g.GlobalPosition + Vector3.Up, g.GlobalPosition + new Vector3(10, 1, 0)); }
		GD.Print($"[acttest] near {home.Name} ({Flat(home.Centre - me):0} m): {Place(home)}");

		// 1. A rice tax in the village you're standing near: soldiers come; you kill them; the rice stays.
		_walker.GlobalPosition = home.Centre with { Y = _world.HeightAt(home.Centre.X, home.Centre.Z) + 1 } + new Vector3(25, 0, 25);
		await Frames(60);
		var tax = DeadRecon.World.Region.TestPlan(DeadRecon.World.Region.ActKind.Tax, home.Index, NearestCp(home.Centre).Index, 3, 3);
		DeadRecon.World.Region.TestRunActs();
		System.Collections.Generic.IReadOnlyList<Guard> party = Array.Empty<Guard>();
		for (int f = 0; f < 120 && party.Count == 0; f++) { await Frames(2); party = _patrols!.PartyOf(tax.Id); }
		GD.Print($"[acttest] tax #{tax.Id} {tax.State}: party of {party.Count} in {home.Name}");
		await Frames(90);
		{ var dh = home.Centre - _walker.GlobalPosition; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-dh.X, -dh.Z)), -4); }
		await Shot("1_tax_party");
		GD.Print($"[acttest] during the tax: {Place(home)}");
		Kill(party);
		for (int f = 0; f < 60 && tax.State == DeadRecon.World.Region.ActState.Active; f++) await Frames(2);
		GD.Print($"[acttest] after the party died: tax {tax.State}; {Place(home)}");
		GD.Print($"[acttest] Garrison {DeadRecon.World.Region.Standing(DeadRecon.World.Region.Side.Garrison):0} ({DeadRecon.World.Region.StandingWhy(DeadRecon.World.Region.Side.Garrison)})");

		// 2. An arrest somewhere far away: it just happens.
		var far = villages.Last();
		var arrest = DeadRecon.World.Region.TestPlan(DeadRecon.World.Region.ActKind.Arrest, far.Index, NearestCp(far.Centre).Index, 2, 3, "Young Kiet");
		await Hours(3);
		GD.Print($"[acttest] arrest #{arrest.Id} {arrest.State}: {Place(far)} | {Place(NearestCp(far.Centre))}");

		// 3. A reprisal on the village you're in, and you let it happen.
		var rep = DeadRecon.World.Region.TestPlan(DeadRecon.World.Region.ActKind.Reprisal, home.Index, NearestCp(home.Centre).Index, 2, 5);
		DeadRecon.World.Region.TestRunActs();
		for (int f = 0; f < 120 && _patrols!.PartyOf(rep.Id).Count == 0; f++) await Frames(2);
		await Frames(200);
		int hiding = _life.PeopleOf(home.Index).Count(v => v.Activity == "hiding");
		GD.Print($"[acttest] reprisal #{rep.Id}: party {_patrols!.PartyOf(rep.Id).Count}, villagers hiding {hiding}/{_life.PeopleOf(home.Index).Count()}");
		await Hours(3);
		GD.Print($"[acttest] reprisal {rep.State}: {Place(home)}");
		_villages.Rebuild(home.Index);
		await Frames(30);
		var burnt = DeadRecon.World.Region.At(home.Index)!.Burnt[0];
		GD.Print($"[acttest] burnt house #{burnt.House} at {Villages.LastRuin}");
		_time.Hour = 15.1f; await Frames(3);
		if (Villages.LastRuin is { } ruin)
		{
			var eye = ruin + new Vector3(9, 0, 7); eye.Y = _world.HeightAt(eye.X, eye.Z) + 1;
			_walker.GlobalPosition = eye; await Frames(30);
			var dr = ruin - eye; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-dr.X, -dr.Z)), -8); await Frames(20);
			await Shot("2_burnt_house");
		}
		var mid = home.Centre + new Vector3(-14, 0, 10); mid.Y = _world.HeightAt(mid.X, mid.Z) + 1;
		_walker.GlobalPosition = mid; await Frames(30);
		var dm = home.Centre - mid; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-dm.X, -dm.Z)), -4); await Frames(20);
		await Shot("2b_village_textures");

		// 4. An empty checkpoint gets its men back by jeep after two days.
		var cp = outposts.OrderByDescending(s => Flat(s.Centre - me)).First();
		DeadRecon.World.Region.CheckpointCleared(cp.Index);
		await Hours(50);
		var convoy = DeadRecon.World.Region.Acts.FirstOrDefault(a => a.Kind == DeadRecon.World.Region.ActKind.Convoy && a.Site == cp.Index);
		GD.Print($"[acttest] convoy to {cp.Name}: {convoy?.State}, {Place(cp)}");

		foreach (var a in DeadRecon.World.Region.Acts) GD.Print($"[acttest] act #{a.Id} {a.Kind} at {_towns.Sites[a.Site].Name}: {a.State} (start {a.Start}, {a.Hours} h, {a.Men} men {a.Detail})");
		foreach (var n in DeadRecon.World.Region.History) GD.Print($"[acttest] log  {DeadRecon.World.Region.Clock(n)}  {n.Text}");
		var radio = DeadRecon.Base.RadioScreen.Current!;
		radio.Open(4); await Shot("3_valley"); radio.Close();
		DeadRecon.World.Region.TestFile = null;
		GetTree().Quit();
	}

	private async Task RunRegionTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		string file = Path.Combine(dir, "region_test.json");
		if (File.Exists(file)) File.Delete(file);
		DeadRecon.World.Region.TestFile = file;
		DeadRecon.World.Region.Load(_world.Name, _towns);
		_walker.Invulnerable = true;
		_time.Frozen = true;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var me = _walker.GlobalPosition;
		float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
		var outposts = _towns.Sites.Where(s => s.Kind == "outpost").OrderBy(s => Flat(s.Centre - me)).ToList();
		var cp = outposts.First(s => Flat(s.Centre - me) > 900);
		var village = _towns.Sites.Where(s => s.IsSettlement).OrderBy(s => Flat(s.Centre - cp.Centre)).First();
		var other = outposts.Where(s => s != cp).OrderBy(s => Flat(s.Centre - cp.Centre)).First();
		string Place(Settlements.Site s) { var p = DeadRecon.World.Region.At(s.Index)!; return $"{s.Name}: men {p.Men}, mood {p.Mood} ({p.Why}, {p.MoodHours:0} h), empty {p.EmptyHours:0} h"; }
		async Task Hours(int n) { for (int k = 0; k < n; k++) { _time.Hour = ((int)_time.Hour + 1) % 24 + .1f; await Frames(2); } }
		_time.Hour = 9.1f; await Frames(3);
		GD.Print($"[regiontest] start day {DeadRecon.World.Region.Day} {DeadRecon.World.Region.Hour}:00; {Place(cp)}; {Place(other)}; {village.Name} {Flat(village.Centre - cp.Centre):0} m from it");

		DeadRecon.World.Region.CheckpointCleared(cp.Index);
		GD.Print($"[regiontest] cleared: {Place(cp)} | {Place(other)} | {Place(village)}");
		GD.Print($"[regiontest] standing: Garrison {DeadRecon.World.Region.Standing(DeadRecon.World.Region.Side.Garrison):0} ({DeadRecon.World.Region.StandingWhy(DeadRecon.World.Region.Side.Garrison)}), Bands {DeadRecon.World.Region.Standing(DeadRecon.World.Region.Side.Bands):0}");
		DeadRecon.People.Support.Change(village.Index, 10, "test: you brought them rice");
		GD.Print($"[regiontest] support in region: {DeadRecon.World.Region.SupportOf(village.Index):0}, villages side {DeadRecon.World.Region.Standing(DeadRecon.World.Region.Side.Villages):0.0}");

		await Hours(10);
		GD.Print($"[regiontest] +10 h: {Place(cp)} | {Place(other)} | {Place(village)}");
		await Hours(14);
		GD.Print($"[regiontest] +24 h (day {DeadRecon.World.Region.Day}): {Place(cp)}");
		for (int k = 0; k < 6; k++) { var (who, text) = DeadRecon.Base.Chatter.Next(me); GD.Print($"[regiontest] radio: {who}: {text}"); }

		// Save and load again: it all comes back.
		DeadRecon.World.Region.Save();
		int notes = DeadRecon.World.Region.History.Count;
		DeadRecon.World.Region.Load(_world.Name, _towns);
		GD.Print($"[regiontest] reloaded: {Place(cp)}; notes {DeadRecon.World.Region.History.Count} (was {notes}); support {DeadRecon.World.Region.SupportOf(village.Index):0}");

		// Sleep through: one jump of hours.
		_time.Hour = (_time.Hour + 23.9f) % 24; await Frames(3);
		_time.Hour = (_time.Hour + 2) % 24; await Frames(3);
		GD.Print($"[regiontest] +50 h (day {DeadRecon.World.Region.Day}): {Place(cp)}");
		await Hours(24);
		GD.Print($"[regiontest] +74 h: {Place(cp)}");
		DeadRecon.World.Region.VillageShaken(village.Index, killed: true, hurt: true);
		GD.Print($"[regiontest] villager killed: {Place(village)}");
		foreach (var n in DeadRecon.World.Region.History) GD.Print($"[regiontest] log  {DeadRecon.World.Region.Clock(n)}  {n.Text}");

		var radio = DeadRecon.Base.RadioScreen.Current!;
		radio.Open(4);
		await Frames(4);
		await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
		GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "valley.png"));
		radio.Close();
		DeadRecon.World.Region.TestFile = null;
		GetTree().Quit();
	}

	private async Task RunUiTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Shot(string name)
		{
			await Frames(4);
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		_walker.Invulnerable = true;
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Drizzle);
		_time.Frozen = true; _time.Hour = 16.5f;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		await Shot("1_briefing");
		var at = _walker.GlobalPosition + new Vector3(30, 0, 0); at.Y = _world.HeightAt(at.X, at.Z);
		for (int k = 0; k < 20 && DeadRecon.Base.HomeBase.Saved == null; k++) DeadRecon.Base.HomeBase.Establish(at + new Vector3(k * 15, 0, 0), 0, _world);
		var faces = DeadRecon.AI.SoldierBody.Catalogue();
		foreach (var n in new[] { "Sergeant Okafor", "Private Santos" }) DeadRecon.Base.HomeBase.AddSoldier(n, faces[Math.Abs(n.GetHashCode()) % faces.Count]);
		_squadNode!.OnOperation = true; _squadNode.Muster();
		DeadRecon.Base.Chatter.Add("HQ", "All stations: rain moving in from the west. Keep your powder dry.");
		DeadRecon.Base.Chatter.Add("Echo Two", "Anyone seen my other boot?");
		DeadRecon.UI.TalkLog.Heard("Soldier", "Twelve hours. In the rain. Again.", DeadRecon.UI.TalkLog.Who.Enemy, _walker.GlobalPosition);
		DeadRecon.UI.TalkLog.Heard("Sergeant Okafor", "Two of them by the hut. I've got the left one.", DeadRecon.UI.TalkLog.Who.Squad, _walker.GlobalPosition);
		await Frames(20);
		await Shot("2_hud");
		DeadRecon.UI.TalkLog.Open = true; await Shot("3_talk_history"); DeadRecon.UI.TalkLog.Open = false;
		DeadRecon.UI.Hud.ShowDialog("Headman Lam, headman of Vitao  ·  Wary", "Soldier. We don't want trouble. Do you want something?", new[] { "1  News", "2  Help", "3  Work", "4  Goodbye" });
		await Shot("4_dialog");
		DeadRecon.UI.Hud.CloseDialog();
		var radio = DeadRecon.Base.RadioScreen.Current!;
		for (int page = 0; page < 4; page++) { radio.Open(page); await Shot($"5_radio_page{page + 1}"); }
		radio.Close();
		_menu.Show(); await Shot("6_pause");
		_menu.Close();
		GetTree().Quit();
	}

	private static int _convoyStage;

	/// <summary>The Colonel's convoy: escort jeep + staff car (+ a rear jeep if spotted) drive to the ambush, keep their
	/// gaps, and all stop and dismount at a shot.</summary>
	private async Task RunConvoyTest(string dir, bool spotted)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		_walker.Invulnerable = true;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		if (_convoyStage == 0)
		{
			var at = _mission.Camp + new Vector3(320, 0, 0); at.Y = _world.HeightAt(at.X, at.Z);
			for (int k = 0; k < 20 && DeadRecon.Base.HomeBase.Saved == null; k++) DeadRecon.Base.HomeBase.Establish(at + new Vector3(k * 15, 0, 0), 0, _world);
			var home = DeadRecon.Base.HomeBase.Saved!;
			home.ChainId = "colonel"; home.ChainPart = 2;
			if (spotted) home.ChainFlags.Add("colonel:spotted");
			Mission.Next = (Mission.Op.Ambush, 777); Mission.NextChain = ("colonel", 2);
			_convoyStage = 1; GetTree().ReloadCurrentScene(); return;
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_mission.TestSkipStep();   // in position: the convoy sets off
		await Seconds(.5);
		var jeeps = _mission.ConvoyJeeps;
		GD.Print($"[convoy] {jeeps.Count} vehicles: {string.Join(", ", jeeps.Select(j => $"{j.Name} ({j.Riders.Count()} aboard)"))}; Colonel in the staff car: {jeeps.FirstOrDefault(j => j.StaffCar)?.Riders.Any(r => r.Name == "Colonel_Vang")}");
		if (jeeps.Count == 0) { GetTree().Quit(); return; }
		var c = jeeps[0];
		_walker.SetFlying(true); _walker.GlobalPosition = c.GlobalPosition + new Vector3(0, 30, 0);
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(c.GlobalPosition)); f++) await Frames(1);
		var starts = jeeps.Select(j => j.GlobalPosition).ToList();
		var cam = new Camera3D { Fov = 55 }; AddChild(cam);
		for (int t = 0; t < 4; t++)
		{
			await Seconds(3);
			_walker.GlobalPosition = jeeps[0].GlobalPosition + new Vector3(0, 30, 0);
			GD.Print($"[convoy] t={3 * (t + 1)} s: moved {string.Join(", ", jeeps.Select((j, i) => $"{j.GlobalPosition.DistanceTo(starts[i]):0} m"))}; gaps {string.Join(", ", jeeps.Skip(1).Select(j => $"{j.GlobalPosition.DistanceTo(j.Follow!.GlobalPosition):0} m"))}; {jeeps[0].LinearVelocity.Length() * 3.6f:0} km/h; lead frozen {jeeps[0].Freeze}, halted {jeeps[0].Halted}, ai {jeeps[0].AiDriving}, route {jeeps[0].RouteIndex}/{jeeps[0].Route?.Count}; {jeeps[0].AiDebug}; tilt {Mathf.RadToDeg(jeeps[0].GlobalTransform.Basis.Y.AngleTo(Vector3.Up)):0}°, grade ahead {(jeeps[0].Route![Math.Min(jeeps[0].RouteIndex + 2, jeeps[0].Route.Count - 1)].Y - jeeps[0].GlobalPosition.Y):0.0} m");
		}
		cam.GlobalPosition = jeeps[0].GlobalPosition + jeeps[0].GlobalTransform.Basis * new Vector3(4, 0, 7) + Vector3.Up * 5; cam.LookAt(jeeps[0].GlobalPosition + Vector3.Up); cam.MakeCurrent();
		await Shot("0_lead");
		var mid = jeeps[jeeps.Count / 2];
		cam.GlobalPosition = mid.GlobalPosition + mid.GlobalTransform.Basis * new Vector3(10, 0, 8) + Vector3.Up * 12; cam.LookAt(mid.GlobalPosition + Vector3.Up); cam.MakeCurrent();
		await Shot("1_convoy");
		DeadRecon.Combat.Hearing.Make(jeeps[0].GlobalPosition + new Vector3(25, 0, 0), DeadRecon.Combat.Hearing.Gunshot, _walker);
		await Seconds(5);
		GD.Print($"[convoy] after a shot: halted {string.Join(", ", jeeps.Select(j => j.Halted))}; aboard {jeeps.Sum(j => j.Riders.Count())}; Colonel {(_mission.Guards.FirstOrDefault(g => g.Name == "Colonel_Vang") is { } v ? v.State.ToString() + (v.Riding != null ? " (still seated)" : "") : "missing")}");
		cam.GlobalPosition = mid.GlobalPosition + mid.GlobalTransform.Basis * new Vector3(10, 0, 8) + Vector3.Up * 12; cam.LookAt(mid.GlobalPosition + Vector3.Up);
		await Shot("2_dismounted");
		GetTree().Quit();
	}

	private async Task RunTalkTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		await Seconds(1);
		DeadRecon.UI.TalkLog.Clear();
		var near = _guards.OrderBy(g => g.GlobalPosition.DistanceTo(_walker.GlobalPosition)).First();
		_walker.GlobalPosition = near.GlobalPosition + new Vector3(12, .5f, 0);
		await Frames(5);
		near.Say("Did you hear that? ...No? Must be the rice.");
		DeadRecon.UI.TalkLog.Heard("Soldier", "This one is too far away to hear.", DeadRecon.UI.TalkLog.Who.Enemy, _walker.GlobalPosition + new Vector3(200, 0, 0));
		await Seconds(1);
		DeadRecon.UI.TalkLog.Heard("Sergeant Okafor", "Two of them by the hut. I've got the left one.", DeadRecon.UI.TalkLog.Who.Squad, _walker.GlobalPosition);
		await Seconds(.6);
		DeadRecon.UI.TalkLog.Heard("Villager", "Soldiers again. Hide the chickens.", DeadRecon.UI.TalkLog.Who.Villager, _walker.GlobalPosition);
		DeadRecon.UI.TalkLog.Heard("Villager", "Soldiers again. Hide the chickens.", DeadRecon.UI.TalkLog.Who.Villager, _walker.GlobalPosition);
		await Seconds(.5);
		GD.Print($"[talk] logged {DeadRecon.UI.TalkLog.Entries.Count}: {string.Join(" | ", DeadRecon.UI.TalkLog.Entries.Select(e => e.Speaker + ": " + e.Line))}");
		await Shot("1_recent");
		await Seconds(8);
		await Shot("2_faded");
		near.Say("Long line to check the wrapping in the history panel works properly when somebody rambles on about the weather, the food, and the Colonel's moustache.");
		Key(Godot.Key.Y, true); await Frames(2); Key(Godot.Key.Y, false); await Frames(3);
		GD.Print($"[talk] history open {DeadRecon.UI.TalkLog.Open}");
		await Shot("3_history");
		Key(Godot.Key.Escape, true); await Frames(2); Key(Godot.Key.Escape, false); await Frames(3);
		GD.Print($"[talk] after Esc: open {DeadRecon.UI.TalkLog.Open}, paused {GetTree().Paused}");
		GetTree().Quit();
	}

	private async Task RunJeep2Test(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		async Task Tap(Godot.Key k) { Key(k, true); await Frames(3); Key(k, false); await Frames(3); }
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		Input.MouseMode = Input.MouseModeEnum.Captured;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var jeeps = DeadRecon.Vehicles.Jeep.All.OrderBy(j => j.GlobalPosition.DistanceTo(_walker.GlobalPosition)).ToList();
		var a = jeeps[0];
		_walker.SetFlying(true); _walker.GlobalPosition = a.GlobalPosition + Vector3.Up * 15;
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(a.GlobalPosition)); f++) await Frames(1);
		await Seconds(2);
		_walker.SetFlying(false);
		// 1. Squad: home, two soldiers, they follow you to the jeep and climb in.
		var homeAt = a.GlobalPosition + new Vector3(300, 0, 0); homeAt.Y = _world.HeightAt(homeAt.X, homeAt.Z);
		for (int k = 0; k < 20 && DeadRecon.Base.HomeBase.Saved == null; k++) DeadRecon.Base.HomeBase.Establish(homeAt + new Vector3(k * 20, 0, 0), 0, _world);
		var faces = DeadRecon.AI.SoldierBody.Catalogue();
		foreach (var n in new[] { "Sergeant Okafor", "Private Santos" }) DeadRecon.Base.HomeBase.AddSoldier(n, faces[Math.Abs(n.GetHashCode()) % faces.Count]);
		_walker.GlobalPosition = a.GlobalPosition + a.GlobalTransform.Basis.X * 1.6f + Vector3.Up * .3f;
		_squadNode!.OnOperation = true; _squadNode.Muster();
		foreach (var c in _squadNode.Team) c.GlobalPosition = a.GlobalPosition - a.GlobalTransform.Basis.X * 2.5f + Vector3.Up * .3f;
		await Seconds(1);
		await Tap(Godot.Key.F);
		await Seconds(2);
		GD.Print($"[jeep2] driving {DeadRecon.Vehicles.Jeep.Driving == a}; riders {a.Riders.Count()} ({string.Join(", ", a.Riders.Select(r => r.Name))})");
		var s0 = a.GlobalPosition;
		Key(Godot.Key.W, true); await Seconds(3); Key(Godot.Key.W, false);
		Key(Godot.Key.Space, true); await Seconds(2.5f); Key(Godot.Key.Space, false);
		var rider = a.Riders.FirstOrDefault();
		GD.Print($"[jeep2] drove {s0.DistanceTo(a.GlobalPosition):0} m; a rider is {(rider != null ? rider.GlobalPosition.DistanceTo(a.GlobalPosition) : -1):0.0} m from the centre of the jeep");
		var cam = new Camera3D { Fov = 60 }; AddChild(cam);
		cam.GlobalPosition = a.GlobalPosition + a.GlobalTransform.Basis * new Vector3(4, 2.5f, -5); cam.LookAt(a.GlobalPosition + Vector3.Up); cam.MakeCurrent();
		await Shot("1_squad_aboard");
		_walker.Camera.MakeCurrent();
		await Tap(Godot.Key.F);
		await Seconds(1);
		GD.Print($"[jeep2] out: riders now {a.Riders.Count()}; squad {string.Join(", ", _squadNode.Team.Select(c => $"{c.GlobalPosition.DistanceTo(a.GlobalPosition):0.0} m"))}");
		_squadNode.StandDown();
		// 2. Shoot it: a tyre, then the engine until it burns.
		var w0 = a.ToGlobal(new Vector3(.78f, .42f, 1.25f));
		a.TakeHit(30, w0, w0 + a.GlobalTransform.Basis.X * 10);
		var front = a.ToGlobal(new Vector3(0, .9f, 1.4f));
		for (int k = 0; k < 6; k++) { a.TakeHit(20, front, front + a.GlobalTransform.Basis.Z * 10); }
		GD.Print($"[jeep2] after a tyre and six engine hits: engine {a.EngineHealth:0}, dead {a.EngineDead}, burning {a.Burning}");
		for (int k = 0; k < 4; k++) { a.TakeHit(20, front, front + a.GlobalTransform.Basis.Z * 10); }
		GD.Print($"[jeep2] four more: burning {a.Burning}");
		_walker.GlobalPosition = a.GlobalPosition + new Vector3(15, .3f, 0);
		cam.GlobalPosition = a.GlobalPosition + a.GlobalTransform.Basis * new Vector3(5, 2.5f, 6); cam.LookAt(a.GlobalPosition + Vector3.Up); cam.MakeCurrent();
		await Seconds(3);
		await Shot("2_burning");
		await Seconds(8);
		GD.Print($"[jeep2] wrecked {a.Wrecked}");
		await Shot("3_wreck");
		_walker.Camera.MakeCurrent();
		// 3. An enemy jeep patrol on the nearest road.
		var b = jeeps[1];
		var road = _towns.Roads.OrderBy(r => r.Points.Min(p => p.DistanceTo(b.GlobalPosition))).First();
		var route = new System.Collections.Generic.List<Vector3>();
		for (int k = 0; k < road.Points.Length; k += 4) route.Add(road.Points[k]);
		int at = route.Select((p, i) => (d: p.DistanceTo(b.GlobalPosition), i)).Min().i;
		b.GlobalPosition = route[at] with { Y = _world.HeightAt(route[at].X, route[at].Z) + .6f };
		var heading = route[Math.Min(at + 1, route.Count - 1)] - route[at];
		b.Rotation = new Vector3(0, MathF.Atan2(heading.X, heading.Z), 0);
		b.Route = route; b.RouteIndex = Math.Min(at + 1, route.Count - 1);
		_walker.SetFlying(true); _walker.GlobalPosition = b.GlobalPosition + Vector3.Up * 40;
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(b.GlobalPosition)); f++) await Frames(1);
		for (int k = 0; k < 2; k++) { var g = _mission.SpawnGuard!(b.GlobalPosition + Vector3.Up * 2, false, null); _mission.Guards.Add(g); b.Board(g, driver: k == 0); }
		for (int f = 0; f < 30; f++)
		{
			await Frames(1);
			if (f % 6 == 0) GD.Print($"[jeep2]   frame {f}: riders {string.Join(", ", _mission.Guards.TakeLast(2).Select(g => $"{g.State} susp {g.Suspicion:0.00}"))}; halted {b.Halted}");
		}
		var b0 = b.GlobalPosition;
		await Seconds(8);
		GD.Print($"[jeep2] enemy jeep: drove {b0.DistanceTo(b.GlobalPosition):0} m in 8 s ({b.LinearVelocity.Length() * 3.6f:0} km/h), riders {b.Riders.Count()}, on the road {_towns.RoadAt(b.GlobalPosition.X, b.GlobalPosition.Z) > .3f}");
		cam.GlobalPosition = b.GlobalPosition + b.GlobalTransform.Basis * new Vector3(4, 3, 10); cam.LookAt(b.GlobalPosition + Vector3.Up); cam.MakeCurrent();
		await Shot("4_enemy_jeep");
		DeadRecon.Combat.Hearing.Make(b.GlobalPosition + new Vector3(30, 0, 0), DeadRecon.Combat.Hearing.Gunshot, _walker);
		await Seconds(4);
		GD.Print($"[jeep2] after a gunshot: halted {b.Halted}, riders {b.Riders.Count()}, guards {string.Join(", ", _mission.Guards.TakeLast(2).Select(g => g.State))}");
		await Shot("5_dismounted");
		GetTree().Quit();
	}

	private async Task RunHandlingTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		async Task Tap(Godot.Key k) { Key(k, true); await Frames(3); Key(k, false); await Frames(3); }
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		Input.MouseMode = Input.MouseModeEnum.Captured;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var jeep = DeadRecon.Vehicles.Jeep.All.OrderBy(j => j.GlobalPosition.DistanceTo(_walker.GlobalPosition)).First();
		var jp = jeep.GlobalPosition;
		_walker.SetFlying(true); _walker.GlobalPosition = jp + Vector3.Up * 15;
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(jp)); f++) await Frames(1);
		await Seconds(2);
		_walker.SetFlying(false);
		// Nobody touching it, 2 s (does it creep?). Then people and a dog walk into it.
		var pBase = jeep.GlobalPosition; await Seconds(2);
		GD.Print($"[handling] left alone 2 s: moved {(jeep.GlobalPosition - pBase).Length():0.00} m");
		var p0 = jeep.GlobalPosition;
		var side = jeep.GlobalTransform.Basis.X;
		for (int f = 0; f < 120; f++) { _walker.Velocity = -side * 4; _walker.GlobalPosition = jeep.GlobalPosition + side * (1.1f - f * .01f) + Vector3.Up * .2f; await Frames(1); }
		var pet = _wildlife!.SpawnPet(jeep.GlobalPosition + side * 3);
		for (int f = 0; f < 120 && pet != null; f++) { pet.GlobalPosition = jeep.GlobalPosition + side * (1.2f - f * .01f); await Frames(1); }
		GD.Print($"[handling] pushed by you and the dog: the jeep moved {(jeep.GlobalPosition - p0).Length():0.00} m");
		pet?.QueueFree();
		// In; flat out.
		_walker.GlobalPosition = jeep.GlobalPosition + side * 1.5f + Vector3.Up * .3f;
		await Frames(3); await Tap(Godot.Key.F);
		float maxLean = 0, t50 = -1, top = 0; var t0 = Time.GetTicksMsec();
		Key(Godot.Key.W, true);
		for (int f = 0; f < 60 * 8; f++)
		{
			await Frames(1);
			float kmh = jeep.LinearVelocity.Length() * 3.6f; top = Math.Max(top, kmh);
			if (t50 < 0 && kmh >= 50) t50 = (Time.GetTicksMsec() - t0) / 1000f;
			if (f % 120 == 119) GD.Print($"[handling]   {(f + 1) / 60} s: {kmh:0} km/h, still on the road {(_towns.RoadAt(jeep.GlobalPosition.X, jeep.GlobalPosition.Z) > .3f)}");
		}
		GD.Print($"[handling] 0-50 km/h: {t50:0.0} s; top speed in 8 s: {top:0} km/h");
		// Hard left at speed, 2 s.
		Key(Godot.Key.A, true);
		for (int f = 0; f < 120; f++) { await Frames(1); maxLean = Math.Max(maxLean, Mathf.RadToDeg(MathF.Asin(Math.Clamp(Math.Abs(jeep.GlobalTransform.Basis.X.Y), 0, 1)))); }
		Key(Godot.Key.A, false);
		GD.Print($"[handling] hard turn at {top:0} km/h: max lean {maxLean:0} deg; on its wheels {jeep.GlobalTransform.Basis.Y.Y > .45f}");
		// Slalom: 6 s.
		maxLean = 0;
		for (int k = 0; k < 6; k++)
		{
			var key = k % 2 == 0 ? Godot.Key.D : Godot.Key.A;
			Key(key, true);
			for (int f = 0; f < 60; f++) { await Frames(1); maxLean = Math.Max(maxLean, Mathf.RadToDeg(MathF.Asin(Math.Clamp(Math.Abs(jeep.GlobalTransform.Basis.X.Y), 0, 1)))); }
			Key(key, false);
		}
		Key(Godot.Key.W, false);
		GD.Print($"[handling] slalom: max lean {maxLean:0} deg; on its wheels {jeep.GlobalTransform.Basis.Y.Y > .45f}; speed {jeep.LinearVelocity.Length() * 3.6f:0} km/h");
		Key(Godot.Key.Space, true); await Seconds(3); Key(Godot.Key.Space, false);
		await Tap(Godot.Key.F);
		// Roll it on purpose, then push it back over.
		var onSide = jeep.GlobalTransform; onSide.Basis = onSide.Basis.Rotated(onSide.Basis.Z.Normalized(), 1.6f); onSide.Origin += Vector3.Up * 1.2f;
		jeep.GlobalTransform = onSide; jeep.Sleeping = false;
		await Seconds(4);
		GD.Print($"[handling] rolled it: upright {jeep.GlobalTransform.Basis.Y.Y:0.00}");
		_walker.GlobalPosition = jeep.GlobalPosition + Vector3.Right * 2.5f + Vector3.Up * .3f;
		await Frames(5); await Tap(Godot.Key.F);
		await Seconds(2);
		GD.Print($"[handling] pushed back: upright {jeep.GlobalTransform.Basis.Y.Y:0.00}, frozen {jeep.Freeze}");
		GetTree().Quit();
	}

	private async Task RunJeepTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		async Task Tap(Godot.Key k) { Key(k, true); await Frames(3); Key(k, false); await Frames(3); }
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		Input.MouseMode = Input.MouseModeEnum.Captured;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var jeep = DeadRecon.Vehicles.Jeep.All.OrderBy(j => j.GlobalPosition.DistanceTo(_walker.GlobalPosition)).First();
		var jp = jeep.GlobalPosition;
		_walker.SetFlying(true); _walker.GlobalPosition = jp + Vector3.Up * 15;
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(jp)); f++) await Frames(1);
		await Seconds(2);
		var cam = new Camera3D { Fov = 60 }; AddChild(cam);
		cam.GlobalPosition = jeep.GlobalPosition + jeep.GlobalTransform.Basis * new Vector3(4, 2, 6); cam.LookAt(jeep.GlobalPosition + Vector3.Up); cam.MakeCurrent();
		await Shot("1_parked");
		_walker.SetFlying(false);
		_walker.GlobalPosition = jeep.GlobalPosition + jeep.GlobalTransform.Basis.X * 1.5f + Vector3.Up * .3f;
		_walker.Camera.MakeCurrent();
		await Frames(3);
		await Tap(Godot.Key.F);
		_walker.Look(Mathf.RadToDeg(jeep.Rotation.Y) + 180, -6);   // look ahead, through the windscreen
		var start = jeep.GlobalPosition;
		Key(Godot.Key.W, true); await Seconds(5); Key(Godot.Key.W, false);
		GD.Print($"[jeeptest] on the road, 5 s: {jeep.LinearVelocity.Length() * 3.6f:0} km/h, {start.DistanceTo(jeep.GlobalPosition):0} m; windscreen dirt {jeep.Dirt:0.00}");
		await Shot("2_driver_clean");
		// Mud and rain, wipers going.
		_weather.SetNow(Weather.Kind.Rain); jeep.TestDirt(.6f);
		Key(Godot.Key.W, true); await Seconds(2.5);
		await Shot("3_driver_mud_rain");
		await Tap(Godot.Key.V);
		await Seconds(1.5);
		await Shot("4_chase_camera");
		Key(Godot.Key.W, false);
		await Tap(Godot.Key.V);
		Key(Godot.Key.Space, true); await Seconds(3); Key(Godot.Key.Space, false);
		await Tap(Godot.Key.F);
		GD.Print($"[jeeptest] out: driving {DeadRecon.Vehicles.Jeep.Driving != null}, {_walker.GlobalPosition.DistanceTo(jeep.GlobalPosition):0.0} m from it; camera is yours {_walker.Camera.Current}");
		GetTree().Quit();
	}

	private static int _chainStage;

	/// <summary>Chains: the radio offers the Colonel's first part; finishing it spotted doubles his escort in the ambush;
	/// the Pilot's first part is an empty wreck; HQ tells the story in the radio log.</summary>
	private async Task RunChainTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		_walker.Invulnerable = true;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		switch (_chainStage)
		{
			case 0:
			{
				// A home, two operations done, the Colonel under way.
				var at = _mission.Camp + new Vector3(320, 0, 0); at.Y = _world.HeightAt(at.X, at.Z);
				for (int k = 0; k < 20 && DeadRecon.Base.HomeBase.Saved == null; k++) { DeadRecon.Base.HomeBase.Establish(at + new Vector3(k * 15, 0, 0), 0, _world); }
				var home = DeadRecon.Base.HomeBase.Saved!;
				home.Operations = 2; home.ChainId = "colonel"; home.ChainPart = 0;
				var offers = DeadRecon.Base.RadioScreen.Offers();
				var first = DeadRecon.Missions.Chains.OfferFor(offers[0].Seed);
				GD.Print($"[chaintest] radio offers: {string.Join(", ", offers.Select(o => o.Kind))}; first card is {first?.Id} part {first?.Part + 1}");
				// Do part 1 (this operation stands in for it), and get spotted doing it.
				_mission.ChainId = "colonel"; _mission.ChainPart = 0;
				var g = _mission.Guards[0]; g.TakeHit(1, g.GlobalPosition + Vector3.Up, g.GlobalPosition + Vector3.Right);
				GD.Print($"[chaintest] camp spotted you: {_mission.CampSpotted}");
				DeadRecon.Missions.Chains.PartDone(_mission);
				DeadRecon.Missions.Chains.PartDone(new Mission { ChainId = "colonel", ChainPart = 1 });
				GD.Print($"[chaintest] now: {home.ChainId} part {home.ChainPart + 1}; flags {string.Join(",", home.ChainFlags)}");
				GD.Print($"[chaintest] radio log: {string.Join(" | ", DeadRecon.Base.Chatter.Log.TakeLast(2).Select(l => l.Text))}");
				Mission.Next = (Mission.Op.Ambush, 777); Mission.NextChain = ("colonel", 2);
				_chainStage = 1; GetTree().ReloadCurrentScene(); return;
			}
			case 1:
			{
				GD.Print($"[chaintest] the ambush: chain {_mission.ChainId} part {_mission.ChainPart + 1}");
				_mission.TestTakeIntel();   // into position, and the escort sets off
				await Seconds(1);
				int escort = _mission.Guards.Count;
				GD.Print($"[chaintest] the Colonel's escort: {escort} men (spotted earlier: {DeadRecon.Missions.Chains.Flag("colonel", "spotted")}); leader {_mission.Guards.FirstOrDefault()?.Name}");
				foreach (var x in _mission.Guards.ToList()) x.TakeHit(1000, x.GlobalPosition + Vector3.Up, x.GlobalPosition + Vector3.Right);
				_mission.TestTakeIntel();
				var ex = _mission.Extraction; _walker.SetFlying(false); _walker.GlobalPosition = ex with { Y = _world.HeightAt(ex.X, ex.Z) + .5f };
				for (int f = 0; f < 900 && !_terrain.HasCollisionAt(ex); f++) await Frames(1);
				await Seconds(3);
				var home = DeadRecon.Base.HomeBase.Saved!;
				GD.Print($"[chaintest] after the ambush: {_mission.State}; chain now '{home.ChainId}', done: {string.Join(",", home.ChainsDone)}");
				GD.Print($"[chaintest] radio log: {DeadRecon.Base.Chatter.Log.Last().Text}");
				Mission.Next = (Mission.Op.Pilot, 555); Mission.NextChain = ("pilot", 0);
				_chainStage = 2; GetTree().ReloadCurrentScene(); return;
			}
			default:
			{
				GD.Print($"[chaintest] the Pilot, part 1: {_mission.Steps.Count} steps: {_mission.Objective()}; a pilot to find: {_mission.Escorts.Count}");
				_mission.TestTakeIntel();
				GD.Print($"[chaintest] after the wreck: {_mission.Objective()}");
				var ex = _mission.Extraction; _walker.SetFlying(false); _walker.GlobalPosition = ex with { Y = _world.HeightAt(ex.X, ex.Z) + .5f };
				for (int f = 0; f < 900 && !_terrain.HasCollisionAt(ex); f++) await Frames(1);
				await Seconds(3);
				var home = DeadRecon.Base.HomeBase.Saved!;
				GD.Print($"[chaintest] {_mission.State}; chain {home.ChainId} part {home.ChainPart + 1}; next card: {DeadRecon.Missions.Chains.Offer(home.Operations, new RandomNumberGenerator())?.Kind}");
				GD.Print($"[chaintest] radio log: {DeadRecon.Base.Chatter.Log.Last().Text}");
				GetTree().Quit(); return;
			}
		}
	}

	private static int _resumeStage;

	/// <summary>Save mid-operation and carry on: a prisoner rescue played to "he's following you", one guard shot,
	/// you walk off; saved; the scene reloads from the save; is everything where it was?</summary>
	private async Task RunResumeTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		Input.MouseMode = Input.MouseModeEnum.Captured;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		if (_resumeStage == 0)
		{
			GD.Print($"[resume] before: {_mission.Objective()}");
			_mission.TestTakeIntel();   // keys, then the lock
			var pr = _mission.Prisoner!;
			_walker.SetFlying(false);
			_walker.GlobalPosition = pr.GlobalPosition + new Vector3(0, .5f, 2.4f);
			for (int f = 0; f < 600 && !_terrain.HasCollisionAt(_walker.GlobalPosition); f++) await Frames(1);
			await Seconds(1);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.F, Keycode = Godot.Key.F, Pressed = true });
			await Frames(3);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.F, Keycode = Godot.Key.F, Pressed = false });
			await Seconds(1);
			var victim = _mission.Guards[0];
			victim.TakeHit(1000, victim.GlobalPosition + Vector3.Up, victim.GlobalPosition + Vector3.Right);
			// Walk off 40 m toward the way out.
			var away = (_mission.Extraction - _mission.Camp) with { Y = 0 };
			var at = _mission.Camp + away.Normalized() * 40;
			_walker.GlobalPosition = at with { Y = _world.HeightAt(at.X, at.Z) + .3f };
			_time.Hour = 15.25f;
			await Seconds(2);
			GD.Print($"[resume] saving: {_mission.Objective()}; safe {_mission.Safe}; prisoner following {pr.Following}; dead guard at {victim.GlobalPosition}");
			var save = _mission.Snapshot();
			GD.Print($"[resume] saved step {save.Step + 1}, {save.Dead.Count} dead, at ({save.X:0},{save.Z:0}), hour {save.Hour:0.00}");
			OperationSave.Pending = save;
			_resumeStage = 1;
			GetTree().ReloadCurrentScene();
			return;
		}
		await Seconds(3);
		var p2 = _mission.Prisoner!;
		GD.Print($"[resume] after loading: {_mission.Objective()}; state {_mission.State}; step {_mission.StepIndex + 1}");
		GD.Print($"[resume] you at ({_walker.GlobalPosition.X:0},{_walker.GlobalPosition.Z:0}), hour {_time.Hour:0.00}; prisoner following {p2.Following}, {p2.GlobalPosition.DistanceTo(_walker.GlobalPosition):0.0} m from you; guard 0 {_mission.Guards[0].State} at {_mission.Guards[0].GlobalPosition}; key {_mission.HasKey}");
		var cam = new Camera3D { Fov = 60 };
		AddChild(cam);
		cam.GlobalPosition = _walker.GlobalPosition + new Vector3(3, 2.5f, 3);
		cam.LookAt(p2.GlobalPosition + Vector3.Up);
		cam.MakeCurrent();
		await Shot("resumed");
		GetTree().Quit();
	}

	/// <summary>Photos: the jungle floor (is it green?), then Thornwake's rock formations, wherever the nearest ones are.</summary>
	private async Task RunRockTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[rocks] shot {name}");
		}
		async Task Settle(Vector3 at)
		{
			for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(at)); f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			await Seconds(2.5);
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10f;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		var cam = new Camera3D { Fov = 60, Near = .05f };
		AddChild(cam);
		void Frame(Vector3 from, Vector3 at, float fov) { cam.GlobalPosition = from; cam.LookAt(at); cam.Fov = fov; cam.MakeCurrent(); }
		float H(float x, float z) => _world.HeightAt(x, z);
		var start = _walker.GlobalPosition;
		await Settle(start);
		// The floor, looking along it and from a little above.
		Frame(start + new Vector3(0, 1.7f, 0), new Vector3(start.X + 10, H(start.X + 10, start.Z - 14), start.Z - 14), 60);
		await Shot("1_floor");
		Frame(start + new Vector3(0, 14, 10), new Vector3(start.X, H(start.X, start.Z - 25), start.Z - 25), 60);
		await Shot("2_floor_above");
		// Formations: the nearest few, searching further out until there are some.
		int shots = 0;
		var seen = new System.Collections.Generic.List<Vector3>();
		for (int ring = 0; ring < 10 && shots < 3; ring++)
		{
			var probe = start + new Vector3(MathF.Cos(ring * 1.3f) * ring * 220, 0, MathF.Sin(ring * 1.3f) * ring * 220);
			probe.Y = H(probe.X, probe.Z) + 2;
			_walker.SetFlying(true);
			_walker.GlobalPosition = probe;
			await Settle(probe);
			GD.Print($"[rocks] probe {ring}: {_rocks!.Formations} formations, {_rocks.Count} rocks nearby");
			if (_rocks.NearestFormation(probe) is not { } f || seen.Exists(v => v.DistanceTo(f) < 30)) continue;
			seen.Add(f);
			var from = f + new Vector3(9, 0, 11);
			from.Y = Math.Max(H(from.X, from.Z), f.Y) + 3.5f;
			_walker.GlobalPosition = from;
			await Settle(from);
			Frame(from, f + Vector3.Up * 1.5f, 60);
			await Shot($"{3 + shots}_formation");
			shots++;
		}
		GetTree().Quit();
	}

	private async Task RunSnakeTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[snake] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10f;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		var village = _towns.Sites.Where(s => s.Kind == "village").OrderBy(s => s.Centre.DistanceTo(_walker.GlobalPosition)).First();
		var spot = village.Centre + new Vector3(80, 0, -80);
		_walker.SetFlying(true);
		_walker.GlobalPosition = spot + new Vector3(0, 30, 0);
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(spot)); f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		_walker.SetFlying(false);
		_walker.GlobalPosition = spot with { Y = _world.HeightAt(spot.X, spot.Z) + 1 };
		await Seconds(1);
		// A line-up, resting (the python further back: it's long).
		var kinds = new[] { "cobra", "viper", "krait", "rat_snake", "python" };
		var line = new System.Collections.Generic.List<DeadRecon.People.Snake>();
		for (int i = 0; i < kinds.Length; i++)
			line.Add(_wildlife!.TestSnake(kinds[i], spot + new Vector3(-4f + i * 2f, 0, -7 - (kinds[i] == "python" ? 2 : 0)), MathF.PI * .5f));
		await Seconds(2);
		// A camera of our own, low down, for the photos.
		var cam = new Camera3D { Fov = 40, Near = .02f };
		AddChild(cam);
		void Frame(Vector3 from, Vector3 at, float fov) { cam.GlobalPosition = from; cam.LookAt(at); cam.Fov = fov; cam.MakeCurrent(); }
		float H(Vector3 v) => _world.HeightAt(v.X, v.Z);
		var mid = spot + new Vector3(0, 0, -7.5f); mid.Y = H(mid);
		Frame(mid + new Vector3(0, 1.3f, 3.2f), mid + Vector3.Up * .05f, 55);
		await Shot("1_lineup");
		var py = line[4].GlobalPosition;
		var fwd = line[4].GlobalTransform.Basis.Z.Normalized(); var right = line[4].GlobalTransform.Basis.X.Normalized();
		Frame(py + fwd * 1.3f + right * 1.1f + Vector3.Up * .8f, py - fwd * 1.2f, 50);
		await Shot("2_python");
		// Slithering.
		line[3].TestGo(line[3].GlobalPosition + new Vector3(0, 0, 6));
		line[4].TestGo(line[4].GlobalPosition + new Vector3(-3, 0, 6));
		await Seconds(2.5);
		var rs = line[3].GlobalPosition;
		Frame(rs + new Vector3(1.2f, 1.4f, 1.8f), rs + new Vector3(0, 0, -.8f), 50);
		await Shot("3_slither");
		var vp = line[1].GlobalPosition;
		var vf = line[1].GlobalTransform.Basis.Z.Normalized();
		Frame(vp + vf * .45f + line[1].GlobalTransform.Basis.X.Normalized() * .3f + Vector3.Up * .25f, vp - vf * .15f, 40);
		await Shot("3b_viper_head");
		// Walk up to the cobra: it rears, spreads its hood and hisses.
		foreach (var s in line.Where((s, i) => i != 0)) s.QueueFree();
		var cobra = line[0];
		var c = cobra.GlobalPosition;
		_walker.SetFlying(false);
		_walker.GlobalPosition = c + new Vector3(3.2f, 1, 0);
		await Seconds(2);
		Frame(c + new Vector3(1.2f, .7f, 1.6f), c + new Vector3(0, .35f, -.2f), 45);
		await Shot("4_cobra_warns");
		_walker.GlobalPosition = c + new Vector3(1.4f, 1, 0);
		for (int f = 0; f < 240 && (DeadRecon.Gear.Kit.Current?.Venom ?? 0) <= 0; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await Shot("5_strike");
		GD.Print($"[snake] cobra bite: venom {DeadRecon.Gear.Kit.Current?.Venom ?? -1:0.0}");
		_walker.GlobalPosition = c + new Vector3(8, 1, 0);
		await Seconds(1);
		cobra.TakeHit(999, cobra.GlobalPosition, _walker.GlobalPosition);
		GD.Print($"[snake] cobra dead: {cobra.Dead}; snakes spawned naturally will appear around you");
		await Seconds(1);
		GetTree().Quit();
	}

	/// <summary>Elephants spooked by you: how many trumpets in 20 seconds of standing among them (was ~30 a second).</summary>
	/// <summary>Points of interest: where they went, each one up close (built, found, its cache), and the rumours.</summary>
	/// <summary>Two long guns and a sidearm: switch with keys and the wheel, no shots during the swap, a picked-up
	/// shotgun goes into the empty slot, a third long gun swaps with the one in hand.</summary>
	/// <summary>The garrison: from above, the front gate, inside the headquarters, the night shift; then wiped out and
	/// what the valley makes of it.</summary>
	/// <summary>One garrison job (run with --op=Garrison --garrisonjob=...): the briefing, the target up close, the
	/// job done step by step (charges go off, the cage opens), and what the valley makes of it.</summary>
	/// <summary>One operation in one setting (--op=... --setting=...): where it went, a look at it, its steps done.</summary>
	private async Task RunSettingTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			_time.Frozen = true; _time.Hour = 10.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			_walker.Invulnerable = true; _walker.Holstered = true;
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			string name = $"{_mission.Kind}_{(_mission.Setting == "" ? "usual" : _mission.Setting)}";
			GD.Print($"[settingtest] {name}: camped {_mission.Camped}, {_mission.Steps.Count} steps, {_mission.Guards.Count} guards, target {new Vector2(_mission.Camp.X - _walker.GlobalPosition.X, _mission.Camp.Z - _walker.GlobalPosition.Z).Length():0} m away");
			GD.Print($"[settingtest] objective: {_mission.Objective()}");
			// Look at it from 14 m (the job's own men are frozen: this is a photo, not a fight).
			foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
			_walker.SetFlying(true);
			var eye = _mission.Camp + new Vector3(11, 0, 9); eye.Y = _world.HeightAt(eye.X, eye.Z) + 2.5f;
			_walker.GlobalPosition = eye;
			for (int f = 0; f < 600 && !_terrain.HasCollisionAt(eye); f++) await Frames(1);
			await Frames(90);
			var d = _mission.Camp + Vector3.Up - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
			await Frames(20);
			await Shot(name);
			for (int k = 0; k < _mission.Steps.Count + 1 && _mission.State is Mission.Phase.Intel or Mission.Phase.Extract; k++)
			{
				GD.Print($"[settingtest] step {k + 1}: {_mission.Objective()}");
				_mission.TestSkipStep(); await Frames(30);
			}
			GD.Print($"[settingtest] {name} ends {_mission.State}");
			_walker.SetFlying(false);
		}
		catch (Exception e) { GD.PrintErr($"[settingtest] FAILED: {e}"); }
		GetTree().Quit();
	}

	private async Task RunGarrisonOpTest(string dir)
	{
		try
		{
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			_time.Frozen = true; _time.Hour = 10.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			_walker.Invulnerable = true; _walker.Holstered = true;
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			string job = _mission.Event?.Detail ?? "?";
			GD.Print($"[gopstest] {job}: {_mission.Kind}, objective: {_mission.Objective()}");
			GD.Print($"[gopstest] target {_mission.IntelAt}, {new Vector2(_mission.IntelAt.X - _walker.GlobalPosition.X, _mission.IntelAt.Z - _walker.GlobalPosition.Z).Length():0} m away");
			// Go there (the compound builds as you come near; its men are off in tests).
			var basis = new Basis(Vector3.Up, Garrison.Site!.Value.Yaw);
			var eye = _mission.IntelAt + basis * new Vector3(0, 0, job == "desk" || job == "papers" ? 2.4f : 6);
			_walker.SetFlying(true);
			_walker.GlobalPosition = eye + Vector3.Up * (job == "papers" ? -.6f : .5f);
			for (int f = 0; f < 600 && !_terrain.HasCollisionAt(eye); f++) await Frames(1);
			await Frames(90);
			var d = _mission.IntelAt - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
			await Frames(20);
			await Shot($"{job}_1_target");
			int steps = _mission.Steps.Count;
			for (int k = 0; k < steps - 1; k++) { GD.Print($"[gopstest] step {k + 1}: {_mission.Objective()}"); _mission.TestSkipStep(); await Frames(40); }
			await Frames(60);
			await Shot($"{job}_2_done");
			_mission.TestSkipStep(); await Frames(30);
			if (_mission.State != Mission.Phase.Complete && _mission.Event != null) DeadRecon.Missions.EventOps.Won(_mission.Event);   // (home is 2 km away: skip the walk)
			GD.Print($"[gopstest] target now {_mission.IntelAt}; garrison at {Garrison.Site?.At}");
			GD.Print($"[gopstest] state {_mission.State}; grounded {DeadRecon.World.Region.Grounded}, mast down {DeadRecon.World.Region.MastDown}, plans known {DeadRecon.World.Region.PlansKnown}, prisoners {DeadRecon.World.Region.GarrisonPrisoners.Count}");
			foreach (var n in DeadRecon.World.Region.History.TakeLast(4)) GD.Print($"[gopstest] log {n.Text}");
			// Does it bite? 40 hours: no tax runs if the motor pool's burnt.
			int taxes = 0;
			for (int h = 0; h < 40; h++) { _time.Hour = ((int)_time.Hour + 1) % 24 + .1f; await Frames(2); }
			taxes = DeadRecon.World.Region.Acts.Count(a => a.Kind == DeadRecon.World.Region.ActKind.Tax);
			GD.Print($"[gopstest] taxes planned in 40 h: {taxes}");
			_walker.SetFlying(false);
		}
		catch (Exception e) { GD.PrintErr($"[gopstest] FAILED: {e}"); }
		DeadRecon.World.Region.TestFile = null;
		GetTree().Quit();
	}

	/// <summary>
	/// --lookat=x,z: play from a few metres off (x, z), facing it, to look at something (Tom's BadWORLD edits). Like a
	/// test, it never touches your saves; you can't be hurt. Nothing scripted after that: walk about, quit when done.
	/// </summary>
	private async Task LookAt(string at)
	{
		var inv = System.Globalization.CultureInfo.InvariantCulture;
		var p = at.Split(',');
		float x = float.Parse(p[0], inv), z = float.Parse(p[1], inv);
		for (int f = 0; f < 5; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		_walker.Invulnerable = true;
		var stand = new Vector3(x + 8, 0, z + 6);
		stand.Y = _world.HeightAt(stand.X, stand.Z) + .3f;
		_walker.GlobalPosition = stand; _walker.Velocity = Vector3.Zero;
		var d = new Vector3(x, _world.HeightAt(x, z) + 3, z) - (stand + Vector3.Up * 1.6f);
		_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		GD.Print($"[lookat] standing at {stand.X:0},{stand.Z:0}, looking at {x:0},{z:0}");
	}

	/// <summary>Frame rate (vsync off) at fixed spots: the start, a village, a bamboo grove, over the jungle. Run it with
	/// --nomist=1 / --skippools=... to see what each thing costs.</summary>
	private async Task RunPerfTest(string tag)
	{
		try
		{
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
			Engine.MaxFps = 0;
			_time.Frozen = true; _time.Hour = 18.3f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			_walker.Invulnerable = true;
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			void Look(Vector3 at) { var d = at - _walker.Camera.GlobalPosition; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()))); }
			var start = _walker.GlobalPosition;
			var village = _towns.Sites.First(s => s.Name == "Vitao");
			var grove = _trees.TestGrove(village.Centre) ?? village.Centre;
			var spots = new (string Name, Vector3 At, Vector3 Look, bool Fly)[]
			{
				("start", start + Vector3.Up * 1.7f, start + new Vector3(50, 2, 20), false),
				("village", village.Centre + new Vector3(village.Radius * 1.3f, 1.7f, 0), village.Centre, false),
				("grove", grove + new Vector3(30, 1.7f, 0), grove, false),
				("air", village.Centre + new Vector3(200, 120, 200), village.Centre, true),
				("start-again", start + Vector3.Up * 1.7f, start + new Vector3(50, 2, 20), false),   // the first is still baking cards
			};
			foreach (var (name, at0, look, fly) in spots)
			{
				var at = at0; if (!fly) at.Y = _world.HeightAt(at.X, at.Z) + 1.7f;
				_walker.SetFlying(fly); _walker.GlobalPosition = at; _walker.Velocity = Vector3.Zero;
				for (int f = 0; f < 900 && !_terrain.HasCollisionAt(at); f++) await Frames(1);
				await Frames(240);
				Look(look); await Frames(60);
				ulong t0 = Time.GetTicksUsec(); int n = 0; double worst = 0; ulong last = t0;
				while (n < 240) { await Frames(1); ulong now = Time.GetTicksUsec(); worst = Math.Max(worst, (now - last) / 1000.0); last = now; n++; }
				double ms = (Time.GetTicksUsec() - t0) / 1000.0 / n;
				var rs = RenderingServer.Singleton;
				GD.Print($"[perf] {tag} {name}: {1000 / ms:0} fps ({ms:0.0} ms, worst {worst:0} ms), {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} draws, {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame) / 1000} k tris");
			}
		}
		catch (Exception e) { GD.PrintErr($"[perf] FAILED: {e}"); }
		GetTree().Quit();
	}

	/// <summary>Mist banks: morning and noon, from a rise, from the valley floor, from the air.</summary>
	private async Task RunMistTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			_time.Frozen = true; _time.Hour = 7.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			_walker.Invulnerable = true; _walker.Holstered = true;
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			void Look(Vector3 at) { var d = at - _walker.Camera.GlobalPosition; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()))); }
			async Task Go(Vector3 at, Vector3 look, bool fly)
			{
				_walker.SetFlying(fly);
				_walker.GlobalPosition = at; _walker.Velocity = Vector3.Zero;
				for (int f = 0; f < 900 && !_terrain.HasCollisionAt(at); f++) await Frames(1);
				await Frames(120);
				Look(look); await Frames(20);
			}
			// The highest ground within 1.5 km of the start, looking over the lowland.
			var start = _walker.GlobalPosition;
			Vector3 hill = start;
			for (float dx = -1500; dx <= 1500; dx += 60) for (float dz = -1500; dz <= 1500; dz += 60)
			{
				float y = _world.HeightAt(start.X + dx, start.Z + dz);
				if (y > hill.Y) hill = new Vector3(start.X + dx, y, start.Z + dz);
			}
			await Frames(90);
			var bank = MistBanks.Current!.TestNearest(hill) ?? start;
			GD.Print($"[misttest] amount {MistBanks.Amount:0.00}, hill {hill}, bank {bank}");
			await Go(hill + new Vector3(0, 40, 0), bank, true);
			await Shot("1_morning_over_hill");
			await Go(hill + new Vector3(0, 140, 0), bank, true);
			await Shot("2_morning_from_air");
			var low = bank + new Vector3(160, 0, 60); low.Y = _world.HeightAt(low.X, low.Z) + 1.7f;
			await Go(low, bank + Vector3.Up * 10, false);
			await Shot("3_morning_on_ground");
			_time.Hour = 12.5f; await Frames(70);
			GD.Print($"[misttest] noon amount {MistBanks.Amount:0.00}");
			await Go(hill + new Vector3(0, 140, 0), bank, true);
			await Shot("4_noon_from_air");
			_walker.SetFlying(false);
		}
		catch (Exception e) { GD.PrintErr($"[misttest] FAILED: {e}"); }
		GetTree().Quit();
	}

	/// <summary>The second tree pack: a bamboo grove, palms round a village, and the valley from above.</summary>
	private async Task RunPackTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			_time.Frozen = true; _time.Hour = 9.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			_walker.Invulnerable = true; _walker.Holstered = true;
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			void Look(Vector3 at) { var d = at - _walker.Camera.GlobalPosition; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()))); }
			async Task Go(Vector3 at, Vector3 look, bool fly)
			{
				_walker.SetFlying(fly);
				_walker.GlobalPosition = at; _walker.Velocity = Vector3.Zero;
				for (int f = 0; f < 900 && !_terrain.HasCollisionAt(at); f++) await Frames(1);
				await Frames(150);
				Look(look); await Frames(20);
			}
			var village = _towns.Sites.First(s => s.Name == "Vitao");
			var grove = _trees.TestGrove(village.Centre);
			GD.Print($"[packtest] grove at {grove}");
			if (grove is { } g)
			{
				var edge = g + new Vector3(28, 0, 10); edge.Y = _world.HeightAt(edge.X, edge.Z) + 1.7f;
				await Go(edge, g + Vector3.Up * 4, false);
				await Shot("1_grove_edge");
				var inside = g with { Y = g.Y + 1.7f };
				await Go(inside, inside + new Vector3(10, 2, 3), false);
				await Shot("2_grove_inside");
				await Go(g + new Vector3(60, 45, 60), g, true);
				await Shot("3_grove_above");
			}
			var ring = village.Centre + new Vector3(village.Radius * 1.9f, 0, 0); ring.Y = _world.HeightAt(ring.X, ring.Z) + 1.7f;
			await Go(ring, village.Centre + Vector3.Up * 6, false);
			await Shot("4_village_palms");
			await Go(village.Centre + new Vector3(-90, 70, -90), village.Centre, true);
			await Shot("5_village_above");
			var high = village.Centre + new Vector3(300, 160, 300);
			await Go(high, village.Centre + new Vector3(-400, 0, -200), true);
			await Shot("6_valley");
			_walker.SetFlying(false);
		}
		catch (Exception e) { GD.PrintErr($"[packtest] FAILED: {e}"); }
		GetTree().Quit();
	}

	/// <summary>
	/// --exportmodels=&lt;dir&gt;: the game's built-from-code models as .glb files for Blender (Tom: "maybe I could tweak
	/// them a little bit"). Each is built on flat ground at the origin (BakedWorld.Flat), +Y up, metres, with
	/// collision, lights, particles and people stripped. Textures go along where the material has one.
	/// </summary>
	private async Task RunExportModels(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			await Frames(10);
			var pieces = new System.Collections.Generic.List<(string Name, Node3D Node)>();
			BakedWorld.Flat = true;
			var villages = GetTree().Root.FindChildren("*", nameof(Villages), true, false).OfType<Villages>().FirstOrDefault() ?? _villages;
			pieces.AddRange(villages.ExportPieces());
			if (Boatmen.Current is { } bm) pieces.AddRange(bm.ExportPieces());
			if (Garrison.Current is { } g) pieces.Add(("garrison_compound", g.ExportCompound()));
			BakedWorld.Flat = false;
			// Vehicles: the first jeep in the scene, as it looks.
			var jeep = GetTree().Root.FindChildren("*", nameof(DeadRecon.Vehicles.Jeep), true, false).OfType<Node3D>().FirstOrDefault();
			if (jeep != null)
			{
				var copy = new Node3D { Name = "jeep" };
				foreach (var mi in jeep.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
				{
					if (!mi.IsVisibleInTree() || mi.Mesh == null) continue;
					var c = new MeshInstance3D { Mesh = mi.Mesh, MaterialOverride = mi.MaterialOverride, Name = mi.Name };
					for (int s = 0; s < mi.GetSurfaceOverrideMaterialCount(); s++) c.SetSurfaceOverrideMaterial(s, mi.GetSurfaceOverrideMaterial(s));
					copy.AddChild(c);
					c.Transform = jeep.GlobalTransform.AffineInverse() * mi.GlobalTransform;
				}
				pieces.Add(("jeep", copy));
			}
			void Strip(Node n)
			{
				foreach (var c in n.GetChildren())
				{
					if (c is CollisionObject3D or CollisionShape3D or Light3D or GpuParticles3D or CpuParticles3D or SoldierBody or Camera3D) { n.RemoveChild(c); c.QueueFree(); continue; }
					Strip(c);
				}
			}
			foreach (var (name, node) in pieces)
			{
				Strip(node);
				// Hand the exporter plain materials: albedo, its texture and the tint, no shaders.
				foreach (var mi in node.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>())
				{
					if (mi.MaterialOverride is StandardMaterial3D om) mi.MaterialOverride = Plain(om);
					else if (mi.MaterialOverride != null) mi.MaterialOverride = null;
					if (mi.Mesh == null) continue;
					mi.Mesh = Unwrapped(mi);
					for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
					{
						var m = mi.GetSurfaceOverrideMaterial(s) ?? mi.Mesh.SurfaceGetMaterial(s);
						mi.SetSurfaceOverrideMaterial(s, m is StandardMaterial3D sm ? Plain(sm) : new StandardMaterial3D { AlbedoColor = new Color(.5f, .5f, .5f) });
					}
				}
				var doc = new GltfDocument();
				var state = new GltfState();
				var err = doc.AppendFromScene(node, state);
				if (err == Error.Ok) err = doc.WriteToFilesystem(state, Path.Combine(dir, name + ".glb"));
				int tris = node.FindChildren("*", nameof(MeshInstance3D), true, false).OfType<MeshInstance3D>().Sum(m => m.Mesh?.GetFaces().Length / 3 ?? 0);
				GD.Print($"[export] {name}.glb: {err}, {tris} triangles");
			}
		}
		catch (Exception e) { GD.PrintErr($"[export] FAILED: {e}"); }
		GetTree().Quit();
	}

	/// <summary>The game maps most textures triplanar (from position, no UVs). Blender can't, so give every vertex a
	/// UV from the same projection: the axis its normal points along picks the plane, scaled to the material's tiling.</summary>
	private static ArrayMesh Unwrapped(MeshInstance3D mi)
	{
		var src = mi.Mesh;
		var mesh = new ArrayMesh();
		for (int s = 0; s < src.GetSurfaceCount(); s++)
		{
			var arrays = src.SurfaceGetArrays(s);
			var mat = mi.GetSurfaceOverrideMaterial(s) ?? mi.MaterialOverride ?? src.SurfaceGetMaterial(s);
			if (mat is StandardMaterial3D sm && sm.Uv1Triplanar)
			{
				var v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
				var nrm = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
				float k = sm.Uv1Scale.X;
				var uv = new Vector2[v.Length];
				for (int i = 0; i < v.Length; i++)
				{
					var p = mi.Transform * v[i];
					var a = i < nrm.Length ? nrm[i].Abs() : Vector3.Up;
					uv[i] = (a.X >= a.Y && a.X >= a.Z ? new Vector2(p.Z, -p.Y) : a.Y >= a.Z ? new Vector2(p.X, p.Z) : new Vector2(p.X, -p.Y)) * k;
				}
				arrays[(int)Mesh.ArrayType.TexUV] = uv;
			}
			mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
			mesh.SurfaceSetMaterial(s, src.SurfaceGetMaterial(s));
		}
		return mesh;
	}

	private static readonly System.Collections.Generic.Dictionary<StandardMaterial3D, StandardMaterial3D> _plain = new();
	/// <summary>One plain copy per game material (so Blender sees "weathered_planks" once, not per box).</summary>
	private static StandardMaterial3D Plain(StandardMaterial3D m)
	{
		if (_plain.TryGetValue(m, out var done) || _plain.ContainsValue(m)) return done ?? m;
		return _plain[m] = MakePlain(m);
	}
	private static StandardMaterial3D MakePlain(StandardMaterial3D m) => new()
	{
		ResourceName = m.AlbedoTexture?.ResourcePath is { Length: > 0 } p ? Path.GetFileNameWithoutExtension(p)
			: m.ResourceName is { Length: > 0 } n ? n : $"paint_{m.AlbedoColor.ToHtml(false)}",
		AlbedoColor = m.AlbedoColor, AlbedoTexture = m.AlbedoTexture, Roughness = m.Roughness, Metallic = m.Metallic,
		Uv1Scale = Vector3.One, Transparency = m.Transparency, CullMode = m.CullMode,
	};

	/// <summary>The Boatmen: a landing from above and from its jetty, a ride down the river, a trade boat.</summary>
	private async Task RunBoatTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			string file = Path.Combine(dir, "region_test.json");
			if (File.Exists(file)) File.Delete(file);
			DeadRecon.World.Region.TestFile = file;
			DeadRecon.World.Region.Load(_world.Name, _towns);
			_time.Frozen = true; _time.Hour = 9.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			_walker.Invulnerable = true; _walker.Holstered = true;
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			var boats = Boatmen.Current!;
			foreach (var d in Boatmen.Docks) GD.Print($"[boattest] {d.Name}: net {d.Net}, line {d.Line} i{d.Index}, water {d.Water.X:0},{d.Water.Z:0} @ {d.Water.Y:0.0}, bank {d.Bank.Y:0.0}");
			var dock = Boatmen.Docks.First(d => Boatmen.Docks.Any(x => x != d && x.Net == d.Net));
			void Look(Vector3 at) { var d = at - _walker.Camera.GlobalPosition; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()))); }
			var inland = (dock.Bank - dock.Water) with { Y = 0 }; inland = inland.Normalized();
			var side = new Vector3(-inland.Z, 0, inland.X);
			_walker.SetFlying(true);
			var up = dock.Bank + inland * 25 + side * 18 + Vector3.Up * 16;
			_walker.GlobalPosition = up; _walker.Velocity = Vector3.Zero;
			for (int f = 0; f < 600 && !_terrain.HasCollisionAt(up); f++) await Frames(1);
			await Frames(90);
			Look(dock.Water); await Frames(20);
			await Shot("1_landing_above");
			// On the bank by the captain, looking at him and the jetty.
			_walker.SetFlying(false);
			var stand = dock.Captain + inland * 2.2f + side * 1.2f; stand.Y = _world.HeightAt(stand.X, stand.Z) + .3f;
			_walker.GlobalPosition = stand; await Frames(60);
			Look(dock.Captain + Vector3.Up * 1.4f); await Frames(20);
			await Shot("2_captain");
			GD.Print($"[boattest] at the captain: {_walker.GlobalPosition.DistanceTo(dock.Captain):0.0} m; Boatmen standing {DeadRecon.World.Region.Standing(DeadRecon.World.Region.Side.Boatmen):0}");
			// Talk: trade (buy a rice parcel with base stores), then goodbye.
			async Task Press(Key k) { Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Pressed = true }); await Frames(3); Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Pressed = false }); await Frames(3); }
			DeadRecon.Gear.Kit.Current!.Add(DeadRecon.Gear.ItemDef.Supplies, 10, quiet: true);
			Input.MouseMode = Input.MouseModeEnum.Captured;
			await Press(Key.F); await Frames(10);
			await Shot("2b_talk");
			await Press(Key.Key1); await Frames(10);
			await Shot("2c_trade");
			int rice = DeadRecon.Gear.Kit.Current!.AllItems.Where(x => x.Def == DeadRecon.Gear.ItemDef.RiceParcel).Sum(x => x.Count);
			await Press(Key.Key3); await Frames(10);
			int rice2 = DeadRecon.Gear.Kit.Current!.AllItems.Where(x => x.Def == DeadRecon.Gear.ItemDef.RiceParcel).Sum(x => x.Count);
			GD.Print($"[boattest] bought rice: parcels {rice} -> {rice2}, supplies 10 -> {DeadRecon.Base.Structures.Supplies()}, Boatmen {DeadRecon.World.Region.Standing(DeadRecon.World.Region.Side.Boatmen):0} ({DeadRecon.World.Region.StandingWhy(DeadRecon.World.Region.Side.Boatmen)})");
			await Press(Key.Key7); await Press(Key.Key4); await Frames(5);
			// A ride.
			if (!boats.TestRide()) GD.Print("[boattest] no ride possible");
			await Frames(240);
			GD.Print($"[boattest] riding: {boats.Riding}, at {boats.RidingAt}, walker {_walker.GlobalPosition}");
			Look(_walker.Camera.GlobalPosition + (boats.RidingAt!.Value - _walker.Camera.GlobalPosition).Normalized() * -1 + Vector3.Down * .1f);
			await Shot("3_riding");
			_walker.Look(_walker.Camera.GlobalRotationDegrees.Y + 180, -5); await Frames(10);
			await Shot("4_riding_ahead");
			float before = _time.Hour;
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Space, Pressed = true });
			for (int f = 0; f < 200 && boats.Riding; f++) await Frames(1);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Space, Pressed = false });
			GD.Print($"[boattest] arrived: riding {boats.Riding}, walker {_walker.GlobalPosition}, clock {before:0.00} -> {_time.Hour:0.00}");
			await Frames(60);
			await Shot("5_arrived");
			// A trade boat, from the water behind it.
			_walker.Holstered = true;
			_walker.SetFlying(true);
			var (eye, _) = boats.TradeBoatView(_walker.GlobalPosition);
			_walker.GlobalPosition = eye; for (int f = 0; f < 600 && !_terrain.HasCollisionAt(eye); f++) await Frames(1);
			await Frames(90);
			var (eye2, boat) = boats.TradeBoatView(_walker.GlobalPosition);
			_walker.GlobalPosition = eye2 - Vector3.Up * 1.6f; await Frames(2);
			Look(boat); await Frames(3);
			await Shot("6_trade_boat");
			// Distant ground from a hill: should be calm, not grainy (mipmaps).
			var hill = dock.Bank + new Vector3(0, 70, 0);
			_walker.GlobalPosition = hill; await Frames(120);
			_walker.Look(30, -12); await Frames(20);
			await Shot("7_far_ground");
			_walker.SetFlying(false);
		}
		catch (Exception e) { GD.PrintErr($"[boattest] FAILED: {e}"); }
		DeadRecon.World.Region.TestFile = null;
		GetTree().Quit();
	}

	private async Task RunGarrisonTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			string file = Path.Combine(dir, "region_test.json");
			if (File.Exists(file)) File.Delete(file);
			DeadRecon.World.Region.TestFile = file;
			DeadRecon.World.Region.Load(_world.Name, _towns);
			_time.Frozen = true; _time.Hour = 10.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			_walker.Invulnerable = true; _walker.Holstered = true;
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			if (Garrison.Site is not { } site) { GD.Print("[garrisontest] no garrison in this world"); GetTree().Quit(); return; }
			var basis = new Basis(Vector3.Up, site.Yaw);
			void Look(Vector3 at) { var d = at - _walker.Camera.GlobalPosition; _walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()))); }
			async Task Go(Vector3 local, float up, Vector3 lookLocal, float lookUp)
			{
				var at = site.At + basis * local; at.Y = _world.HeightAt(at.X, at.Z) + up;
				_walker.GlobalPosition = at; _walker.Velocity = Vector3.Zero;
				for (int f = 0; f < 600 && !_terrain.HasCollisionAt(at); f++) await Frames(1);
				await Frames(60);
				var l = site.At + basis * lookLocal; l.Y = _world.HeightAt(l.X, l.Z) + lookUp;
				Look(l); await Frames(20);
			}
			_walker.SetFlying(true);
			await Go(new Vector3(30, 0, 95), 38, Vector3.Zero, 0);
			await Frames(120);
			await Shot("1_from_above");
			GD.Print($"[garrisontest] {site.Name}: men {DeadRecon.World.Region.GarrisonMen}, on duty {_guards.Count(g => g.GlobalPosition.DistanceTo(site.At) < 70)}");
			foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
			await Go(new Vector3(-6, 0, 52), 1.7f, new Vector3(0, 0, 30), 1.5f);
			await Shot("2_front_gate");
			// Inside the headquarters: stand on its floor (it sits on a base above the slope), look at the desk.
			float floorY = new[] { (-4.5f, -3.25f), (4.5f, -3.25f), (-4.5f, 3.25f), (4.5f, 3.25f), (0f, 0f) }.Max(o => { var q = site.At + basis * new Vector3(18 + o.Item1, 0, -14 + o.Item2); return _world.HeightAt(q.X, q.Z); }) + .25f;
			var inside = site.At + basis * new Vector3(18, 0, -11.6f); inside.Y = floorY + .1f;   // (the walker; its eye is 1.6 m up)
			_walker.GlobalPosition = inside; await Frames(30);
			var desk = site.At + basis * new Vector3(18, 0, -16); desk.Y = floorY + .9f;
			Look(desk); await Frames(20);
			await Shot("3_headquarters");
			await Go(new Vector3(-12, 0, 8), 1.7f, new Vector3(18, 0, 12), 1);
			await Shot("4_motor_pool");
			_time.Hour = 22.5f; await Frames(30);
			await Go(new Vector3(-20, 0, 60), 6, new Vector3(0, 0, 0), 2);
			await Shot("5_night");
			// Wipe them out.
			var men = Garrison.Current!.TestMan().ToList();
			foreach (var g in men) if (IsInstanceValid(g)) g.TakeHit(1000, g.GlobalPosition + Vector3.Up, g.GlobalPosition + Vector3.Right);
			for (int f = 0; f < 120 && DeadRecon.World.Region.GarrisonMen > 0; f++) await Frames(2);
			GD.Print($"[garrisontest] killed {men.Count}: men now {DeadRecon.World.Region.GarrisonMen}; Garrison standing {DeadRecon.World.Region.Standing(DeadRecon.World.Region.Side.Garrison):0}, HQ {DeadRecon.World.Region.Standing(DeadRecon.World.Region.Side.HQ):0}");
			foreach (var n in DeadRecon.World.Region.History) GD.Print($"[garrisontest] log {n.Text}");
			// Walk away three days: it comes back (not while you watch).
			_walker.GlobalPosition = site.At + new Vector3(2000, 0, 0); await Frames(20);
			for (int h = 0; h < 74; h++) { _time.Hour = ((int)_time.Hour + 1) % 24 + .1f; await Frames(2); }
			GD.Print($"[garrisontest] three days later: men {DeadRecon.World.Region.GarrisonMen}; last: {DeadRecon.World.Region.History.LastOrDefault()?.Text}");
			_walker.SetFlying(false);
		}
		catch (Exception e) { GD.PrintErr($"[garrisontest] FAILED: {e}"); }
		DeadRecon.World.Region.TestFile = null;
		GetTree().Quit();
	}

	private async Task RunSlotTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			void Key(Godot.Key key) { Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true }); Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false }); }
			void Wheel(bool down) => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = down ? MouseButton.WheelDown : MouseButton.WheelUp, Pressed = true });
			void Click(bool down) => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down });
			_time.Frozen = true; _time.Hour = 10.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			_walker.Invulnerable = true;
			foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
			var spot = _walker.GlobalPosition + new Vector3(60, 0, 60); spot.Y = _world.HeightAt(spot.X, spot.Z) + .2f; _walker.GlobalPosition = spot;
			await Frames(30);
			Input.MouseMode = Input.MouseModeEnum.Captured;
			var k = _kit;
			string Slots() => $"active {k.Active + 1} ({k.Weapon.Id}, {k.Loaded}/{k.Capacity}); 1 {k.InSlot(0)?.Id ?? "-"} 2 {k.InSlot(1)?.Id ?? "-"} 3 {k.InSlot(2)?.Id ?? "-"}; kg {k.Kg:0.0}";
			GD.Print($"[slottest] start: {Slots()}");
			Key(Godot.Key.Key3); await Frames(2);
			int ammo = _weapon.Ammo;
			Click(true); await Frames(3); Click(false);
			GD.Print($"[slottest] pressed 3, fired straight away: shots {ammo - _weapon.Ammo} (swapping {_weapon.Swapping}); {Slots()}");
			await Frames(60);
			await Shot("1_pistol");
			_weapon.ForceAim(true); await Frames(30); await Shot("2_pistol_aim"); _weapon.ForceAim(false);
			ammo = _weapon.Ammo; Click(true); await Frames(3); Click(false); await Frames(5);
			GD.Print($"[slottest] pistol fired after the swap: shots {ammo - _weapon.Ammo}");
			Key(Godot.Key.Key2); await Frames(5);
			GD.Print($"[slottest] pressed 2 (empty): {Slots()}");
			// A shotgun on the ground: into slot 2, nothing dropped.
			RigidBody3D Drop(string id, int rounds)
			{
				var body = new RigidBody3D { CollisionLayer = 1 << 2, CollisionMask = 1, Freeze = true };
				body.SetMeta("weapon", id); body.SetMeta("rounds", rounds);
				body.AddToGroup("dropped_weapon");
				AddChild(body);
				body.GlobalPosition = _walker.GlobalPosition + Vector3.Up * .3f;
				return body;
			}
			k.PickUp(Drop("shotgun_5507", 7)); await Frames(5);
			GD.Print($"[slottest] picked up a shotgun: {Slots()}; on the ground {GetTree().GetNodesInGroup("dropped_weapon").Count}");
			Wheel(true); await Frames(5);
			GD.Print($"[slottest] wheel down: {Slots()}");
			Wheel(true); await Frames(5);
			GD.Print($"[slottest] wheel down: {Slots()}");
			await Frames(60);
			await Shot("3_after_wheel");
			Key(Godot.Key.Key1); await Frames(40);
			k.PickUp(Drop("smg_3310", 23)); await Frames(10);
			GD.Print($"[slottest] picked up an SMG with both long slots full: {Slots()}; on the ground {GetTree().GetNodesInGroup("dropped_weapon").Count}");
			k.PickUp(Drop("revolver_1911", 6)); await Frames(10);
			GD.Print($"[slottest] picked up a revolver: {Slots()}");
			_kitScreen.Open(0); _kitScreen.TestShow(null, 0); await Frames(40); await Shot("4_kit"); _kitScreen.Close();
		}
		catch (Exception e) { GD.PrintErr($"[slottest] FAILED: {e}"); }
		GetTree().Quit();
	}

	private async Task RunPoiTest(string dir)
	{
		try
		{
			Directory.CreateDirectory(dir);
			async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			async Task Shot(string name) { await Frames(4); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png")); }
			string file = Path.Combine(dir, "region_test.json");
			if (File.Exists(file)) File.Delete(file);
			DeadRecon.World.Region.TestFile = file;
			DeadRecon.World.Region.Load(_world.Name, _towns);
			_time.Frozen = true; _time.Hour = 10.5f;
			_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
			_walker.Invulnerable = true; _walker.Holstered = true;
			for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
			for (int k = 0; k < 6; k++) { var (who, text) = DeadRecon.Base.Chatter.Next(_walker.GlobalPosition); if (who == "Rumour") GD.Print($"[poitest] rumour: {text}"); }
			foreach (var s in Landmarks.Spots) GD.Print($"[poitest] {s.Id}: {s.Name} at {s.At.X:0},{s.At.Z:0} (height {s.At.Y:0})");
			var done = new System.Collections.Generic.HashSet<Landmarks.Kind>();
			foreach (var s in Landmarks.Spots)
			{
				if (!done.Add(s.Kind)) continue;
				var dir2 = new Vector3(MathF.Cos(s.Yaw + .8f), 0, MathF.Sin(s.Yaw + .8f));
				var eye = s.At + dir2 * (s.Kind == Landmarks.Kind.Firebase ? 22 : 15);
				eye.Y = _world.HeightAt(eye.X, eye.Z) + .2f;
				_walker.SetFlying(true); _walker.GlobalPosition = eye + Vector3.Up * 2; _walker.Velocity = Vector3.Zero;
				int before = DeadRecon.Gear.Kit.LootCount;
				for (int f = 0; f < 600 && !_terrain.HasCollisionAt(eye); f++) await Frames(1);
				await Frames(90);
				var d = s.At - _walker.Camera.GlobalPosition;
				_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y + 1, new Vector2(d.X, d.Z).Length())));
				await Frames(30);
				await Shot($"{(int)s.Kind}_{s.Kind}");
				_walker.GlobalPosition = s.At + dir2 * 6 + Vector3.Up * 2;
				await Frames(30);
				GD.Print($"[poitest] {s.Name}: loot spots +{DeadRecon.Gear.Kit.LootCount - before}, found {DeadRecon.World.Region.HasFound(s.Id)}");
			}
			_walker.SetFlying(false);
			var map = DeadRecon.World.Region.Places;
			GD.Print($"[poitest] found {Landmarks.Spots.Count(s => DeadRecon.World.Region.HasFound(s.Id))} of {Landmarks.Spots.Count}");
		}
		catch (Exception e) { GD.PrintErr($"[poitest] FAILED: {e}"); }
		DeadRecon.World.Region.TestFile = null;
		GetTree().Quit();
	}

	private async Task RunCallTest()
	{
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		_walker.Invulnerable = true;
		var herd = _wildlife!.TestSpawn("elephant", _walker.GlobalPosition + new Vector3(12, 0, 0), 3);
		await Frames(30);
		DeadRecon.People.Animal.Calls = 0;
		double t0 = Time.GetTicksMsec() / 1000.0;
		while (Time.GetTicksMsec() / 1000.0 - t0 < 20)
		{
			// Keep walking into them so they stay scared.
			if (herd.Count > 0 && IsInstanceValid(herd[0])) { var to = herd[0].GlobalPosition - _walker.GlobalPosition; _walker.GlobalPosition += (to with { Y = 0 }).Normalized() * .15f; }
			await Frames(1);
		}
		GD.Print($"[calltest] {herd.Count} elephants, {DeadRecon.People.Animal.Calls} calls in 20 s");
		GetTree().Quit();
	}

	private async Task RunZooTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[zoo] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 9.5f;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		var start = _walker.GlobalPosition;
		var village = _towns.Sites.Where(s => s.Kind == "village").OrderBy(s => s.Centre.DistanceTo(start)).First();
		_walker.SetFlying(true);
		_walker.GlobalPosition = village.Centre + new Vector3(-14, 6, 12);
		for (int f = 0; f < 2400 && (_life.Population == 0 || _trees.Pending > 0 || !_terrain.Settled); f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await Seconds(6);
		var tame = DeadRecon.People.Animal.All.Where(a => a.Site == village.Index).ToList();
		GD.Print($"[zoo] {village.Name}: {tame.Count} animals: {string.Join(", ", tame.GroupBy(a => a.Def.Id).Select(g => $"{g.Count()} {g.Key}"))}");
		LookAt(village.Centre);
		await Shot("1_village_animals");
		var dog = tame.FirstOrDefault(a => a.Def.Role == "dog");
		if (dog != null)
		{
			_walker.SetFlying(false);
			_walker.GlobalPosition = dog.GlobalPosition + new Vector3(4, 1, 4);
			await Seconds(3);
			LookAt(dog.GlobalPosition + Vector3.Up * .4f);
			await Shot("2_dog_close");
		}
		// Wildlife, right here.
		var spot = village.Centre + new Vector3(80, 0, -80);
		_walker.SetFlying(true);
		_walker.GlobalPosition = spot + new Vector3(0, 30, 0);
		for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(spot)); f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		_walker.SetFlying(false);
		_walker.GlobalPosition = spot with { Y = _world.HeightAt(spot.X, spot.Z) + 1 };
		var deer = _wildlife!.TestSpawn("deer", spot + new Vector3(0, 0, -45), 2);
		var boar = _wildlife.TestSpawn("boar", spot + new Vector3(-6, 0, -30), 3);
		var eleph = _wildlife.TestSpawn("elephant", spot + new Vector3(14, 0, -60), 1);
		var tiger = _wildlife.TestSpawn("tiger", spot + new Vector3(9, 0, -22), 1);
		_walker.Crouching.ToString();
		await Seconds(1.5);
		LookAt(deer[0].GlobalPosition + Vector3.Up * .8f);
		_walker.Camera.Fov = 40;
		await Shot("3_wildlife");
		var before = deer[0].GlobalPosition;
		DeadRecon.Combat.Hearing.Make(_walker.GlobalPosition, DeadRecon.Combat.Hearing.Gunshot, _walker);
		await Seconds(1.2);
		await Shot("4_scatter");
		await Seconds(3);
		GD.Print($"[zoo] after a gunshot the deer ran {before.DistanceTo(deer[0].GlobalPosition):0} m; tiger {(tiger[0].Dead ? "dead" : "alive")} at {tiger[0].GlobalPosition.DistanceTo(_walker.GlobalPosition):0} m");
		GD.Print($"[zoo] animals in the world: {DeadRecon.People.Animal.All.Count}");
		GetTree().Quit();
	}

	/// <summary>Risk: send the intel (alarm), reinforcements arrive; die with supplies in the pack; it's left where you
	/// fell; get it back. Prints what happened.</summary>
	private async Task RunRiskTest()
	{
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		_weather.AutoChange = false; _time.Frozen = true; _time.Hour = 10;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		var away = (_spawn.position - _mission.Camp) with { Y = 0 };
		for (int k = 0; k < 24; k++)
		{
			var at = _mission.Camp + away.Normalized().Rotated(Vector3.Up, k * .5f) * (300 + k * 10);
			at.Y = _world.HeightAt(at.X, at.Z);
			if (DeadRecon.Base.HomeBase.Establish(at, 0, _world) == null) break;
		}
		_kit.Pack.Items.Clear();
		_kit.Add(DeadRecon.Gear.ItemDef.Supplies, 6, quiet: true);
		_kit.Pack.Place(new DeadRecon.Gear.Item(DeadRecon.Gear.ItemDef.Laser));
		_mission.TestTakeIntel();
		GD.Print($"[risk] {_mission.Objective()}; transmitted {_mission.Transmitted}");
		await Seconds(38);
		GD.Print($"[risk] reinforcements: {_mission.Reinforcements}, guards now {_mission.Guards.Count}");
		var died = _walker.GlobalPosition;
		_walker.TakeHit(1000, _walker.Chest, _walker.Chest + Vector3.Forward);
		await Seconds(.5);
		GD.Print($"[risk] died: pack now {_kit.Pack.Items.Count} items; lost pack saved {DeadRecon.Base.HomeBase.Saved?.Lost != null}, {DeadRecon.Base.HomeBase.Saved?.Lost?.Items.Length} chars");
		GD.Print($"[risk] recover: {_kit.Recover()}; pack now {_kit.Pack.Items.Count} items, supplies {_kit.AllItems.Where(i => i.Def == DeadRecon.Gear.ItemDef.Supplies).Sum(i => i.Count)}");
		GetTree().Quit();
	}

	/// <summary>Your people: set up home, three rescued soldiers move in (two in the squad, one builder), plan a tent
	/// and watch it go up, then take the squad into the enemy camp, weapons free.</summary>
	private async Task RunSquadBaseTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[sb] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		// Home: 300 m from the camp, away from it.
		var away = (_spawn.position - _mission.Camp) with { Y = 0 };
		Vector3 home = _spawn.position;
		for (int k = 0; k < 24; k++)
		{
			var at = _mission.Camp + away.Normalized().Rotated(Vector3.Up, k * .5f) * (300 + k * 10);
			at.Y = _world.HeightAt(at.X, at.Z);
			if (DeadRecon.Base.HomeBase.Establish(at, 0, _world) == null) { home = at; break; }
		}
		var faces = DeadRecon.AI.SoldierBody.Catalogue();
		foreach (var n in new[] { "Sergeant Okafor", "Private Santos", "Corporal Tran" }) DeadRecon.Base.HomeBase.AddSoldier(n, faces[Math.Abs(n.GetHashCode()) % faces.Count]);
		var roster = DeadRecon.Base.HomeBase.Saved!.Soldiers;
		roster[2].Squad = false; roster[2].Task = "build";
		roster[0].Weapon = "lmg_7741"; roster[1].Weapon = "rifle_4121";
		var siteAt = home + new Vector3(5, 0, 3);
		DeadRecon.Base.Structures.Current!.TestPlace("tent", siteAt);
		_walker.GlobalPosition = home + new Vector3(0, 1, 6);
		_squadNode!.OnOperation = true;
		_squadNode.Muster();
		await Seconds(2);
		GD.Print($"[sb] home {home}; squad {_squadNode.Team.Count}, at home {_squadNode.AtHome.Count}; tent {DeadRecon.Base.Structures.Progress("tent") * 100:0}%");
		for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		_walker.GlobalPosition = home + new Vector3(-6, 3, 12);
		LookAt(home + new Vector3(3, 0, 3));
		await Seconds(8);
		await Shot("1_camp_building");
		GD.Print($"[sb] after 10 s: tent {DeadRecon.Base.Structures.Progress("tent") * 100:0}%");
		await Seconds(25);
		GD.Print($"[sb] after 35 s: tent {DeadRecon.Base.Structures.Progress("tent") * 100:0}%");
		await Shot("2_camp_later");
		// Off to the camp: walk the squad there (fly ahead, they catch up), then weapons free.
		foreach (var g in _guards) { g.SetPhysicsProcess(true); g.SetProcess(true); }
		var near = _mission.Camp + away.Normalized() * 45;
		_walker.SetFlying(true);
		_walker.GlobalPosition = near + Vector3.Up * 30;
		for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(near)); f++) await Frames(1);
		_walker.SetFlying(false);
		_walker.GlobalPosition = near with { Y = _world.HeightAt(near.X, near.Z) + .5f };
		LookAt(_mission.Camp);
		await Seconds(3);
		foreach (var c in _squadNode.Team) c.Command(DeadRecon.People.Comrade.Order.Move, _mission.Camp + (near - _mission.Camp).Normalized() * 25);
		await Seconds(6);
		await Shot("3_squad_moving");
		foreach (var c in _squadNode.Team) c.SetFire(true);
		_walker.Flying.ToString();
		for (int t = 0; t < 40; t++)
		{
			await Seconds(1);
			if (t == 8) await Shot("4_firefight");
		}
		int dead = _mission.Guards.Count(g => g.State == Guard.Mood.Dead);
		GD.Print($"[sb] firefight: guards down {dead}/{_mission.Guards.Count}; squad: {string.Join(", ", _squadNode.Team.Select(c => $"{c.Person} {(c.Dead ? "dead" : c.Down ? "down" : $"{c.Health:0} hp")}"))}");
		GetTree().Quit();
	}

	/// <summary>One operation of the kind --op names (cache, officer, prisoner, intel): do the objective, get out.</summary>
	private async Task RunOpTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[op] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		Input.MouseMode = Input.MouseModeEnum.Captured;
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		GD.Print($"[op] {_mission.OperationName}: {_mission.Kind}; {_mission.Objective()}");
		var t = _mission.Target ?? _mission.Camp;
		_walker.SetFlying(true);
		_walker.GlobalPosition = t + new Vector3(7, 4, 7);
		for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(t)); f++) await Frames(1);
		await Seconds(1.5);
		LookAt(t);
		await Shot("1_objective");
		_mission.TestTakeIntel();
		await Seconds(1.5);
		GD.Print($"[op] after the objective: {_mission.State}; {_mission.Objective()}");
		await Shot("2_after");
		// Anyone to talk into following you (prisoner, pilot, trader): walk up, F, then carry on.
		for (int guard = 0; guard < 4 && _mission.Now is Mission.Talk talk && talk.Who() is { } who; guard++)
		{
			_walker.SetFlying(false);
			_walker.GlobalPosition = who.GlobalPosition + new Vector3(0, .5f, 2.4f);
			for (int f = 0; f < 600 && !_terrain.HasCollisionAt(_walker.GlobalPosition); f++) await Frames(1);
			await Seconds(1.5);
			LookAt(who.GlobalPosition + Vector3.Up);
			await Shot("3_talk");
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.F, Keycode = Godot.Key.F, Pressed = true });
			await Frames(3);
			Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Godot.Key.F, Keycode = Godot.Key.F, Pressed = false });
			await Seconds(1);
			GD.Print($"[op] {who.Name} following: {who.Following}; {_mission.State}; {_mission.Objective()}");
			_mission.TestTakeIntel();
		}
		GD.Print($"[op] before the way out: {_mission.State}; {_mission.Objective()}");
		_walker.SetFlying(false);
		var ex = _mission.Extraction;
		_walker.GlobalPosition = ex with { Y = _world.HeightAt(ex.X, ex.Z) + .5f };
		// Your company comes with you (escorts behind, a captive in front).
		foreach (var (v, _) in _mission.Escorts) if (IsInstanceValid(v)) v.GlobalPosition = _walker.GlobalPosition + new Vector3(1.5f, 0, 2);
		if (_mission.Captive is { } cap && IsInstanceValid(cap)) cap.GlobalPosition = _walker.GlobalPosition + new Vector3(0, 0, -3);
		for (int f = 0; f < 900 && !_terrain.HasCollisionAt(ex); f++) await Frames(1);
		await Seconds(4);
		GD.Print($"[op] at the way out: {_mission.State}; supplies {_kit.AllItems.Where(i => i.Def == DeadRecon.Gear.ItemDef.Supplies).Sum(i => i.Count)}");
		if (_mission.Prisoner is { } p2)
		{
			var stop = p2.GlobalPosition;
			_walker.GlobalPosition = ex with { Y = _world.HeightAt(ex.X, ex.Z) + .5f } + new Vector3(40, 0, 0);
			await Seconds(5);
			GD.Print($"[op] after you walk away, the prisoner moved {stop.DistanceTo(p2.GlobalPosition):0.0} m (following {p2.Following})");
		}
		GetTree().Quit();
	}

	/// <summary>Village jobs: take each kind from the nearest village's headman and finish it (checkpoint, patrol,
	/// missing farmer walked home, rice delivered), with photos of the HUD line, the map and the lost farmer.</summary>
	private async Task RunJobTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[jobtest] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		async Task PressF() { Key(Godot.Key.F, true); await Frames(3); Key(Godot.Key.F, false); await Frames(3); }
		void Kill(System.Collections.Generic.IEnumerable<Guard> men) { foreach (var g in men.ToList()) if (IsInstanceValid(g)) g.TakeHit(1000, g.GlobalPosition + Vector3.Up, g.GlobalPosition + new Vector3(10, 1, 0)); }
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		Input.MouseMode = Input.MouseModeEnum.Captured;
		var board = DeadRecon.People.JobBoard.Current!;
		var start = _walker.GlobalPosition;
		var village = _towns.Sites.Where(s => s.Kind == "village").OrderBy(s => s.Centre.DistanceTo(start)).First();
		_walker.SetFlying(true);
		_walker.GlobalPosition = village.Centre + new Vector3(-8, 2, 6);
		for (int f = 0; f < 2400 && (_life.Population == 0 || !_terrain.HasCollisionAt(village.Centre)); f++) await Frames(1);
		await Seconds(1);
		string Support() => $"{DeadRecon.People.Support.Get(village.Index):0} ({DeadRecon.People.Support.LevelAt(village.Index)})";
		GD.Print($"[jobtest] {village.Name}, support {Support()}");
		for (int round = 0; round < 4; round++)
		{
			string reply = _life.TestTalk(village.Index, 2);
			var job = board.Tracked;
			if (job == null || !job.Active) { GD.Print($"[jobtest] no job: {reply}"); break; }
			GD.Print($"[jobtest] job {round + 1}: {job.Kind}: {job.Title}");
			await Frames(2);
			switch (job.Kind)
			{
				case DeadRecon.People.JobBoard.Kind.Checkpoint:
				{
					var cp = job.Place;
					Kill(_patrols!.GarrisonOf(cp!.Index));
					break;
				}
				case DeadRecon.People.JobBoard.Kind.Patrol:
					Kill(_patrols!.TestMuster(board.PatrolOf(village.Index)!));
					break;
				case DeadRecon.People.JobBoard.Kind.Missing:
				{
					_walker.GlobalPosition = village.Centre + new Vector3(0, 30, 0);
					_kitScreen.Open(2);
					for (int f = 0; f < 900 && DeadRecon.UI.MapPainter.Get(_world, _towns) == null; f++) await Frames(1);
					await Frames(5);
					await Shot("2_map_missing");
					_kitScreen.Close();
					Input.MouseMode = Input.MouseModeEnum.Captured;
					var lost = board.LostOf(village.Index)!;
					_walker.SetFlying(false);
					_walker.GlobalPosition = lost.GlobalPosition + new Vector3(2, 1, 1.5f);
					for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.HasCollisionAt(lost.GlobalPosition)); f++) await Frames(1);
					await Seconds(4);
					LookAt(lost.GlobalPosition + Vector3.Up);
					await Shot("3_lost_farmer");
					await PressF();
					GD.Print($"[jobtest] found him: following {lost.Following}");
					// Walk home (well, teleport near home; he catches up).
					_walker.GlobalPosition = village.Centre + new Vector3(4, 1, 4);
					await Seconds(3);
					break;
				}
				case DeadRecon.People.JobBoard.Kind.Delivery:
				{
					var to = job.Place;
					GD.Print($"[jobtest] rice in the backpack: {_kit.AllItems.Any(i => i.Def == DeadRecon.Gear.ItemDef.RiceSacks)}, {_kit.Kg:0} kg");
					_walker.SetFlying(false);
					_walker.GlobalPosition = to!.Centre + new Vector3(2, 1, 2);
					for (int f = 0; f < 900 && !_terrain.HasCollisionAt(to.Centre); f++) await Frames(1);
					await Seconds(1);
					await Shot("4_delivery_prompt");
					await PressF();
					break;
				}
			}
			await Seconds(2);
			GD.Print($"[jobtest] -> done {!job.Active && job.Done}, support {Support()}");
			if (round == 0) { _walker.GlobalPosition = village.Centre + new Vector3(-8, 2, 6); await Seconds(1); await Shot("1_hud_after_first"); }
			_walker.SetFlying(true);
			_walker.GlobalPosition = village.Centre + new Vector3(-8, 2, 6);
			await Seconds(1);
		}
		foreach (var j in board.All) GD.Print($"[jobtest] {j.Kind}: {(j.Done ? "done" : "open")} - {j.Title}");
		GetTree().Quit();
	}

	/// <summary>Patrols: a checkpoint's garrison appears as you come near and can be cleared; a road patrol becomes
	/// real near you, walks its road, and goes back to being a dot when you leave.</summary>
	private async Task RunPatrolTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[patrol] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		_walker.Invulnerable = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || !_terrain.Settled); f++) await Frames(1);
		var p = _patrols!;
		var start = _walker.GlobalPosition;
		var cp = _towns.Sites.Where(s => s.Kind == "outpost").OrderBy(s => s.Centre.DistanceTo(start)).First();
		int before = _guards.Count;
		_walker.SetFlying(true);
		_walker.GlobalPosition = cp.Centre + new Vector3(30, 18, 30);
		await Seconds(2);
		var garrison = p.GarrisonOf(cp.Index);
		GD.Print($"[patrol] {cp.Name}: garrison {garrison.Count} ({_guards.Count - before} new guards in the world)");
		for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled || !_terrain.HasCollisionAt(cp.Centre)); f++) await Frames(1);
		await Seconds(2);
		LookAt(cp.Centre);
		await Shot("1_checkpoint_manned");
		foreach (var g in garrison.ToList()) g.TakeHit(1000, g.GlobalPosition + Vector3.Up, g.GlobalPosition + new Vector3(10, 1, 0));
		await Seconds(1.5);
		GD.Print($"[patrol] {cp.Name} cleared: {p.IsCleared(cp.Index)}");
		// A road patrol.
		var meet = p.TestBringPatrolNear(start + new Vector3(0, 0, 900));
		if (meet is { } m)
		{
			_walker.GlobalPosition = m + new Vector3(60, 25, 60);
			await Seconds(2);
			GD.Print($"[patrol] real patrols near {m}: {p.RealPatrols}, men {p.PatrolGuards.Count()}");
			for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
			var lead = p.PatrolGuards.FirstOrDefault();
			if (lead != null)
			{
				var from = lead.GlobalPosition;
				_walker.GlobalPosition = lead.GlobalPosition + new Vector3(18, 9, 18);
				LookAt(lead.GlobalPosition);
				await Seconds(1);
				await Shot("2_patrol");
				await Seconds(20);
				GD.Print($"[patrol] the patrol walked {from.DistanceTo(lead.GlobalPosition):0} m in 20 s, mood {lead.State}");
				_walker.GlobalPosition = lead.GlobalPosition + new Vector3(10, 6, 10);
				LookAt(lead.GlobalPosition + Vector3.Up);
				await Seconds(.5);
				await Shot("3_patrol_later");
			}
			_walker.GlobalPosition = m + new Vector3(900, 40, 0);
			await Seconds(3);
			GD.Print($"[patrol] after leaving: real patrols {p.RealPatrols}");
		}
		GetTree().Quit();
	}

	/// <summary>The kit: HUD, both pages of the kit screen, attachments fitted (red dot, suppressor, light, laser) seen
	/// in the field, and magazines being used up by reloads.</summary>
	private async Task RunKitTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[kit] shot {name}");
		}
		_hud.Visible = false;
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 10;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		await Frames(90);
		var k = _kit;
		GD.Print($"[kit] start: loaded {k.Loaded}/{k.LoadedMag.Capacity}, {k.Magazines} magazines, {k.Bandages} dressings, {k.Kg:0.0} kg");
		// Fire five, reload: one magazine fewer, the part-used one back in the vest.
		for (int i = 0; i < 5; i++) { _weapon.TestFire(); await Frames(8); }
		int before = k.Magazines;
		k.SwapMagazine();
		GD.Print($"[kit] fired 5 and reloaded: loaded {k.Loaded}, magazines {before} -> {k.Magazines} (the old one has {k.AllItems.Where(i => i.Def.Kind == DeadRecon.Gear.ItemKind.Magazine).Min(i => i.Rounds)} rounds)");
		await Frames(20);
		await Shot("1_hud");
		_kitScreen.Open(0);
		await Frames(30);
		await Shot("2_backpack");
		// Real mouse input: drag the first backpack magazine three cells right.
		{
			var view = GetViewport().GetVisibleRect().Size;
			float sc = Math.Min(view.X / 1600, view.Y / 900);
			var off = (view - new Vector2(1600, 900) * sc) / 2;
			Vector2 Scr(Vector2 r) => r * sc + off;
			var mag = k.Pack.Items.First(i => i.Def.Kind == DeadRecon.Gear.ItemKind.Magazine);
			int x0 = mag.X;
			var from = Scr(new Vector2(70, 340) + new Vector2(mag.X + .5f, mag.Y + .5f) * 58);
			var to = from + new Vector2(0, 58 * 4) * sc;
			GetViewport().PushInput(new InputEventMouseMotion { Position = from, GlobalPosition = from });
			GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = from, GlobalPosition = from });
			await Frames(3);
			for (int i = 1; i <= 8; i++) { var p = from.Lerp(to, i / 8f); GetViewport().PushInput(new InputEventMouseMotion { Position = p, GlobalPosition = p, ButtonMask = MouseButtonMask.Left }); await Frames(1); }
			await Shot("2b_dragging");
			GetViewport().PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = to, GlobalPosition = to });
			await Frames(3);
			GD.Print($"[kit] drag test: magazine moved from ({x0},?) to ({mag.X},{mag.Y}) in {k.GridOf(mag)?.Name}");
		}
		_kitScreen.TestShow(k.Pack.Items.FirstOrDefault(i => i.Def == DeadRecon.Gear.ItemDef.Suppressor), 0);
		await Frames(5);
		await Shot("3_backpack_details");
		_kitScreen.TestShow(null, 1);
		await Frames(40);
		await Shot("4_gunsmith_factory");
		foreach (var id in new[] { "optic_reddot", "muzzle_suppressor", "side_flashlight" })
		{
			var item = k.AllItems.First(i => i.Def.Id == id);
			GD.Print($"[kit] fit {id}: {k.Fit(item.Def.Slot, item) ?? "ok"}");
		}
		k.Paint("tan");
		await Frames(60);
		await Shot("5_gunsmith_fitted");
		_kitScreen.Close();
		await Frames(30);
		await Shot("6_hud_fitted");
		GD.Print($"[kit] suppressed {_weapon.Suppressed}, light {_weapon.HasLight}");
		_weapon.ForceAim(true);
		await Frames(30);
		await Shot("7_red_dot");
		// Irons guns with a dot: the front sight post goes, so it doesn't sit in the middle of the window.
		string was = k.Loadout.Weapon;
		k.SwapWeapon("smg_3310", 32);
		if (k.AllItems.FirstOrDefault(i => i.Def.Id == "optic_reddot") is { } dot) GD.Print($"[kit] red dot on the SMG: {k.Fit(DeadRecon.Gear.Slot.Optic, dot) ?? "ok"}");
		await Frames(40);
		await Shot("7b_smg_red_dot");
		k.SwapWeapon(was, 20);
		await Frames(20);
		_weapon.ForceAim(false);
		_time.Hour = 22.5f;
		k.LightOn = true;
		await Frames(40);
		await Shot("8_flashlight_night");
		k.Add(DeadRecon.Gear.ItemDef.Laser);
		var laser = k.AllItems.First(i => i.Def == DeadRecon.Gear.ItemDef.Laser);
		GD.Print($"[kit] fit laser: {k.Fit(DeadRecon.Gear.Slot.Side, laser) ?? "ok"}");
		k.LightOn = true;
		await Frames(40);
		await Shot("9_laser_night");
		// Every gun in the list: swap to it, fire, reload, photograph (daylight).
		_time.Hour = 10; k.LightOn = false;
		foreach (var w in DeadRecon.Gear.WeaponDef.All.Values)
		{
			k.SwapWeapon(w.Id, w.Capacity);
			await Frames(15);
			for (int i = 0; i < Math.Min(3, w.Capacity); i++) { _weapon.TestFire(); await Frames(6); }
			int before2 = k.Loaded;
			k.Add(DeadRecon.Gear.ItemDef.Mag30, 4, quiet: true);
			k.Reload();
			GD.Print($"[kit] {w.Id}: fired to {before2}, reloaded to {k.Loaded}/{w.Capacity}, {_weapon.LastHit}");
			await Shot($"w_{w.Id}");
		}
		k.SwapWeapon(DeadRecon.Gear.WeaponDef.Default, 20);
		// The map: wait for the painting, set a waypoint, look.
		_time.Hour = 10; k.LightOn = false;
		var start = _walker.GlobalPosition;
		DeadRecon.UI.MapMemory.Current!.Waypoint = start + new Vector3(350, 0, -250);
		_kitScreen.Open(2);
		for (int f = 0; f < 900 && DeadRecon.UI.MapPainter.Get(_world, _towns) == null; f++) await Frames(1);
		await Frames(10);
		await Shot("10_map");
		_kitScreen.Close();
		await Frames(20);
		await Shot("11_compass_waypoint");
		GetTree().Quit();
	}

	/// <summary>Village life: a day in the nearest village (work, lunch, bed), gunfire panic, the headman's news,
	/// help and job (its checkpoint guards killed), and shooting a villager. Prints what everyone is doing.</summary>
	private async Task RunLifeTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_hud.Visible = false;
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 9;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		DeadRecon.People.Support.Reset();
		var start = _walker.GlobalPosition;
		Settlements.Site? village = null;
		foreach (var s in _towns.Sites)
			if (s.Kind == "village" && (village == null || s.Centre.DistanceTo(start) < village.Centre.DistanceTo(start))) village = s;
		var c = village!.Centre;
		void Census(string when)
		{
			var counts = new System.Collections.Generic.Dictionary<string, int>();
			foreach (var v in _life.PeopleOf(village.Index)) { string k = $"{v.Activity}/{v.State}"; counts[k] = (counts.TryGetValue(k, out var n) ? n : 0) + 1; }
			GD.Print($"[life] {when}: " + string.Join(", ", counts.Select(kv => $"{kv.Value} {kv.Key}")));
		}
		_walker.SetFlying(true);
		_walker.GlobalPosition = c + new Vector3(-12, 3, 10);
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || _life.Population == 0 || !_terrain.HasCollisionAt(c)); f++) await Frames(1);
		await Seconds(2);
		GD.Print($"[life] {village.Name}: {_life.Population} people, support {DeadRecon.People.Support.Get(village.Index):0}");
		Census("09:00");
		LookAt(c); await Shot("1_morning");
		var farmer = _life.PeopleOf(village.Index).FirstOrDefault(v => v.Job == DeadRecon.People.Villager.Role.Farmer);
		if (farmer != null)
		{
			await Seconds(20);
			_walker.GlobalPosition = farmer.GlobalPosition + new Vector3(4, 2.2f, 4);
			LookAt(farmer.GlobalPosition + Vector3.Up);
			await Seconds(1); await Shot("2_farmer");
			Census("09:00 +20s");
		}
		_time.Hour = 12;
		_walker.GlobalPosition = c + new Vector3(-8, 2.5f, 7);
		await Seconds(40);
		Census("12:00 +40s");
		LookAt(_villages.LayoutOf(village.Index)!.Fire); await Shot("3_lunch");
		_time.Hour = 21.4f;
		await Seconds(45);
		Census("21:24 +45s");
		await Shot("4_night");
		_time.Hour = 9.5f;
		await Seconds(30);
		Census("09:30 +30s");
		var chief = _life.HeadmanOf(village.Index);
		if (chief != null) { _walker.GlobalPosition = chief.GlobalPosition + chief.GlobalTransform.Basis.Z * -2.2f + Vector3.Up * .2f; LookAt(chief.GlobalPosition + Vector3.Up * 1.4f); }
		GD.Print($"[life] news: {_life.TestTalk(village.Index, 0)}");
		GD.Print($"[life] help: {_life.TestTalk(village.Index, 1)}");
		GD.Print($"[life] job: {_life.TestTalk(village.Index, 2)}");
		await Frames(3); await Shot("6_dialog");
		DeadRecon.Combat.Hearing.Make(c + new Vector3(30, 1, 0), DeadRecon.Combat.Hearing.Gunshot, _walker);
		await Seconds(1);
		Census("gunshot +1s");
		await Seconds(15);
		Census("gunshot +16s");
		await Shot("5_panic");
		GD.Print($"[life] support after gunfire: {DeadRecon.People.Support.Get(village.Index):0}");
		var cpGuards = _guards.Where(g => g.Home.DistanceTo(c) > 100 && g.Home.DistanceTo(_mission.Camp) > 60).ToList();
		GD.Print($"[life] checkpoint guards: {cpGuards.Count}");
		foreach (var g in cpGuards) g.TakeHit(1000, g.GlobalPosition + Vector3.Up, g.GlobalPosition + new Vector3(10, 1, 0));
		await Seconds(2);
		GD.Print($"[life] support after the job: {DeadRecon.People.Support.Get(village.Index):0} ({DeadRecon.People.Support.LevelAt(village.Index)})");
		GD.Print($"[life] help now: {_life.TestTalk(village.Index, 1)}");
		var victim = _life.PeopleOf(village.Index).FirstOrDefault(v => !v.Indoors);
		for (int k = 0; k < 2; k++) victim?.TakeHit(34, victim.GlobalPosition + Vector3.Up * 1.2f, victim.GlobalPosition + new Vector3(8, 1.5f, 0));
		await Seconds(1);
		GD.Print($"[life] support after shooting a villager: {DeadRecon.People.Support.Get(village.Index):0} ({DeadRecon.People.Support.LevelAt(village.Index)})");
		DeadRecon.People.Support.Reset();
		GetTree().Quit();
	}

	/// <summary>Villages and roads: photos of the nearest village (noon, golden hour, night, rain), a road, and a walk up a
	/// house's stairs onto its veranda.</summary>
	private async Task RunVillageTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[village] {name}: {Engine.GetFramesPerSecond()} fps");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		void Key(Godot.Key k, bool down) => Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down });
		foreach (var h in FindChildren("*", nameof(DeadRecon.UI.Hud), true, false)) ((Control)h).Visible = false;
		_hud.Visible = false;
		_weather.AutoChange = false; _weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true; _time.Hour = 12;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		_weapon.Visible = false;
		var start = _walker.GlobalPosition;
		Settlements.Site? village = null;
		foreach (var s in _towns.Sites)
			if (s.Kind == "village" && (village == null || s.Centre.DistanceTo(start) < village.Centre.DistanceTo(start))) village = s;
		if (village == null) { GD.PrintErr("[village] no village"); GetTree().Quit(1); return; }
		GD.Print($"[village] {village.Name} at {village.Centre}, {village.Centre.DistanceTo(start):0} m from spawn");
		var c = village.Centre;
		_walker.SetFlying(true);
		_walker.GlobalPosition = c + new Vector3(0, 40, 0);
		for (int f = 0; f < 2400 && (_trees.Pending > 0 || !_terrain.Settled || _villages.BuiltCount == 0 || !_terrain.HasCollisionAt(c)); f++) await Frames(1);
		await Frames(60);
		var over = c + new Vector3(-38, 26, 34);
		_walker.GlobalPosition = over; LookAt(c);
		await Frames(20); await Shot("1_overview_noon");
		var eye = c + new Vector3(-9, 0, 7); eye.Y = _world.HeightAt(eye.X, eye.Z) + .2f;
		_walker.GlobalPosition = eye; LookAt(c + new Vector3(0, 1.5f, 0) - (eye - c) * 1.5f);
		await Frames(20); await Shot("2_plaza_noon");
		_time.Hour = 17.4f; await Frames(30); await Shot("3_plaza_golden");
		_walker.GlobalPosition = over; LookAt(c); await Frames(20); await Shot("4_overview_golden");
		_time.Hour = 21.5f;
		_walker.GlobalPosition = eye; LookAt(c + new Vector3(0, 1.5f, 0) - (eye - c) * 1.5f);
		await Frames(40); await Shot("5_plaza_night");
		_walker.GlobalPosition = over; LookAt(c); await Frames(20); await Shot("6_overview_night");
		_time.Hour = 15; _weather.SetNow(Weather.Kind.Rain);
		_walker.GlobalPosition = eye; LookAt(c + new Vector3(0, 1.5f, 0) - (eye - c) * 1.5f);
		await Frames(60); await Shot("7_plaza_rain");
		_weather.SetNow(Weather.Kind.Clear); _time.Hour = 9.5f;
		// A road just outside the village.
		foreach (var road in _towns.Roads)
		{
			int i = Array.FindIndex(road.Points, q => q.DistanceTo(c) is > 90 and < 130);
			if (i < 0 || i + 3 >= road.Points.Length) continue;
			var p = road.Points[i];
			_walker.GlobalPosition = p + Vector3.Up * 1.0f;
			LookAt(road.Points[Math.Max(0, i - 6)] + Vector3.Up * 1.2f);
			for (int f = 0; f < 600 && _trees.Pending > 0; f++) await Frames(1);
			await Frames(40); await Shot("8_road");
			break;
		}
		// Fields: the nearest paddy and wheat field to spawn, by day, in the rain, at golden hour.
		foreach (var kind in new[] { "paddy", "wheat" })
		{
			Settlements.Field? best = null;
			foreach (var f in _towns.Fields)
				if (f.Kind == kind && f.Stage != "flooded" && (best == null || f.Centre.DistanceTo(start) < best.Centre.DistanceTo(start))) best = f;
			if (best == null) continue;
			var fc = best.Centre;
			var basis = new Basis(Vector3.Up, best.Rotation);
			var from = fc + basis * new Vector3(-best.W / 2 - 4, 0, best.D / 2 + 3);
			from.Y = _world.HeightAt(from.X, from.Z) + 2.2f;
			_walker.SetFlying(true);
			_walker.GlobalPosition = from;
			for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
			await Frames(90);
			LookAt(fc + basis * new Vector3(best.W / 4, 0, -best.D / 4));
			_time.Hour = 10; _weather.SetNow(Weather.Kind.Clear);
			await Frames(30); await Shot($"f_{kind}_day");
			_time.Hour = 17.3f; await Frames(30); await Shot($"f_{kind}_golden");
			_time.Hour = 14; _weather.SetNow(Weather.Kind.Rain);
			_walker.GlobalPosition = from - new Vector3(0, 1.0f, 0);
			LookAt(fc + basis * new Vector3(-best.W / 4, 0, 0));
			await Frames(90); await Shot($"f_{kind}_rain");
			_weather.SetNow(Weather.Kind.Clear);
		}
		// The nearest checkpoint.
		Settlements.Site? cp = null;
		foreach (var s in _towns.Sites) if (s.Kind == "outpost" && (cp == null || s.Centre.DistanceTo(start) < cp.Centre.DistanceTo(start))) cp = s;
		if (cp != null)
		{
			_time.Hour = 11;
			_walker.SetFlying(true);
			_walker.GlobalPosition = cp.Centre + new Vector3(14, 7, 14);
			for (int f = 0; f < 900 && (_trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
			await Frames(90);
			LookAt(cp.Centre + Vector3.Up);
			await Frames(20); await Shot("c_checkpoint");
		}
		_time.Hour = 9.5f;
		_walker.GlobalPosition = c + new Vector3(0, 30, 0);
		for (int f = 0; f < 600 && (_trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		await Frames(60);
		// Walk up some stairs.
		bool climbed = false;
		foreach (var (foot, top) in _villages.Stairs)
		{
			if (foot.DistanceTo(c) > village.Radius + 10) continue;
			_walker.SetFlying(true);
			var side = (top - foot).Cross(Vector3.Up).Normalized();
			_walker.GlobalPosition = (foot + top) / 2 + side * 4.5f + Vector3.Up * .4f;
			LookAt((foot + top) / 2);
			await Frames(20); await Shot("8b_stairs");
			_walker.SetFlying(false);
			_walker.GlobalPosition = foot + Vector3.Up * .3f;
			LookAt(new Vector3(top.X, foot.Y + 1.65f, top.Z));
			await Frames(30);
			Key(Godot.Key.W, true);
			for (int f = 0; f < 240 && _walker.GlobalPosition.Y < top.Y - .3f; f++) await Frames(1);
			await Frames(25);
			Key(Godot.Key.W, false);
			await Frames(20);
			float floorRise = _walker.GlobalPosition.Y - _world.HeightAt(_walker.GlobalPosition.X, _walker.GlobalPosition.Z);
			GD.Print($"[village] stairs: feet {_walker.GlobalPosition.Y:0.00}, veranda {top.Y:0.00}, {floorRise:0.0} m above ground");
			climbed = _walker.GlobalPosition.Y > top.Y - .4f;
			_walker.Look(Mathf.RadToDeg(_walker.Rotation.Y) + 180, -5);
			await Frames(10); await Shot("9_from_veranda");
			break;
		}
		GD.Print(climbed ? "[village] climbed the stairs: ok" : "[village] FAILED to climb the stairs");
		GetTree().Quit();
	}

	private async Task RunDayTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[day] {name}: {Engine.GetFramesPerSecond()} fps, darkness {_time.Darkness:0.00}");
		}
		_hud.Visible = false;
		foreach (var h in FindChildren("*", "", true, false)) if (h is DeadRecon.UI.Hud hud) hud.Visible = false;
		_weather.AutoChange = false;
		_weather.SetNow(Weather.Kind.Clear);
		_time.Frozen = true;
		foreach (var g in _guards) { g.SetPhysicsProcess(false); g.SetProcess(false); }
		_weapon.Visible = false;
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		var start = _walker.GlobalPosition;
		float yaw = Mathf.RadToDeg(_walker.Rotation.Y);
		var forest = ForestSpot(start);
		foreach (var (hour, name) in new[] { (5.9f, "1_dawn"), (7.3f, "2_morning"), (12f, "3_noon"), (17.2f, "4_golden"), (18.4f, "5_sunset"), (19.5f, "6_dusk"), (22.5f, "7_night") })
		{
			_time.Hour = hour;
			_walker.SetFlying(true);
			_walker.GlobalPosition = start + Vector3.Up * 3;
			_walker.Look(yaw, -6);
			await Frames(30);
			await Shot($"{name}_river");
			_walker.GlobalPosition = start + forest + Vector3.Up * .2f;
			_walker.Look(yaw + 200, 4);
			await Frames(30);
			await Shot($"{name}_forest");
		}
		// The sky itself: looking up, and toward the setting sun (west is yaw 90).
		foreach (var (hour, look, name) in new[] { (11f, yaw, "s1_noon_sky"), (17.6f, 90f, "s2_golden_sky"), (18.4f, 90f, "s3_sunset_sky"), (22.5f, yaw, "s4_night_sky") })
		{
			_time.Hour = hour;
			_walker.GlobalPosition = start + Vector3.Up * 40;
			_walker.Look(look, 22);
			await Frames(30);
			await Shot(name);
		}
		// God rays: in the forest, looking at the sun through the canopy.
		foreach (var (hour, name) in new[] { (8.2f, "g1_rays_morning"), (16.6f, "g2_rays_afternoon") })
		{
			_time.Hour = hour;
			await Frames(2);
			var toSun = _time.Sun.GlobalTransform.Basis.Z;
			_walker.GlobalPosition = start + forest + Vector3.Up * .2f;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-toSun.X, -toSun.Z)), Math.Min(Mathf.RadToDeg(MathF.Asin(toSun.Y)), 40));
			await Frames(40);
			await Shot(name);
		}
		// Tom's view: 17:54, in the forest, looking east (sun behind).
		_time.Hour = 17.9f;
		_walker.GlobalPosition = start + forest + Vector3.Up * .2f;
		_walker.Look(-90, 0);
		await Frames(40);
		await Shot("g3_evening_east");
		// Sunset sweep: brightness minute by minute through 17:40-18:20 must change smoothly (no flare).
		var sweep = new System.Text.StringBuilder("[day] sunset sweep:");
		for (float hh = 17.6f; hh <= 18.35f; hh += .05f)
		{
			_time.Hour = hh;
			await Frames(8);
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			var img = GetViewport().GetTexture().GetImage();
			img.Resize(64, 36);
			float sum = 0; for (int yy = 0; yy < 36; yy++) for (int xx = 0; xx < 64; xx++) { var px = img.GetPixel(xx, yy); sum += .2126f * px.R + .7152f * px.G + .0722f * px.B; }
			sweep.Append($" {hh:0.00}={sum / (64 * 36) * 255:0}");
		}
		GD.Print(sweep.ToString());
		// Rocks, by day.
		if (_rocks is { } rocks)
		{
			_time.Hour = 10.5f;
			for (int k = 0; k < 2; k++)
				if (rocks.Nearest(start + new Vector3(k * 120, 0, 0), k == 0 ? 1.2f : .6f) is { } rk)
				{
					var side = new Vector3(1, 0, .6f).Normalized();
					_walker.GlobalPosition = rk.At + side * (rk.Size * 1.6f + 2.5f) + Vector3.Up * (1.4f + rk.Size * .3f);
					var d = rk.At - _walker.Camera.GlobalPosition;
					_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
					await Frames(40);
					await Shot($"r{k + 1}_rock");
				}
			GD.Print($"[day] rocks near: {rocks.Count}");
		}
		_time.Hour = 18.6f; _weather.SetNow(Weather.Kind.Rain);
		_walker.GlobalPosition = start + Vector3.Up * 3; _walker.Look(yaw, -6);
		await Frames(40);
		await Shot("8_rainy_dusk");
		_time.Hour = 23.5f; await Frames(40); await Shot("8b_rainy_night");
		_walker.Look(yaw, 50); await Frames(10); await Shot("8c_rainy_night_up");
		_time.Hour = 14;
		_walker.GlobalPosition = start + Vector3.Up * 40; _walker.Look(yaw, 22);
		await Frames(60);
		await Shot("s5_storm_sky");
		GetTree().Quit();
	}

	/// <summary>Ragdoll check: shoot each guard from 8 m (hovering, so they stay calm), photograph hit, fall and rest.</summary>
	private async Task RunRagdollTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_hud.Visible = false;
		foreach (var h in FindChildren("*", nameof(DeadRecon.UI.Hud), true, false)) ((Control)h).Visible = false;
		_weather.AutoChange = false;
		_walker.SetFlying(true);
		_walker.GlobalPosition = _mission.Camp + Vector3.Up * 30;
		for (int f = 0; f < 1800 && (_trees.Pending > 0 || !_terrain.HasCollisionAt(_mission.Camp)); f++) await Frames(1);
		await Seconds(2);
		int n = 0;
		foreach (var g in _guards)
		{
			n++;
			// 8 m from him, on the side with no trunk in the way, eye height.
			var gp = g.GlobalPosition;
			Vector3 eyeAt = gp + new Vector3(8, 1.6f, 0);
			for (int k = 0; k < 16; k++)
			{
				var c = gp + new Vector3(MathF.Cos(k * .39f) * 8, 0, MathF.Sin(k * .39f) * 8);
				c.Y = _world.HeightAt(c.X, c.Z) + 1.6f;
				if (Foliage.RaycastTrunk(c, gp + Vector3.Up * 1.2f) == null) { eyeAt = c; break; }
			}
			_walker.GlobalPosition = eyeAt - Vector3.Up * 1.65f;
			bool head = n == 2;
			var aim = g.GlobalPosition + Vector3.Up * (head ? 1.58f : 1.15f);
			LookAt(aim);
			await Frames(3);
			_weapon.TestFire();
			await Frames(2);
			await Shot($"{n}_a_hit");
			for (int k = 0; k < 6 && g.State != Guard.Mood.Dead; k++) { LookAt(g.GlobalPosition + Vector3.Up * 1.15f); await Frames(2); _weapon.TestFire(); await Seconds(.12); }
			GD.Print($"[ragdoll] guard {n}: {g.State}");
			await Seconds(.25);
			LookAt(g.GlobalPosition + Vector3.Up * .9f);
			await Frames(1);
			await Shot($"{n}_b_falling");
			await Seconds(2.5);
			// Low and close, from the side.
			var flat = (g.GlobalPosition - _walker.GlobalPosition); flat.Y = 0;
			var sideDir = flat.Normalized().Cross(Vector3.Up);
			var cam = g.GlobalPosition + sideDir * 3.2f - flat.Normalized() * 1.5f;
			_walker.GlobalPosition = new Vector3(cam.X, _world.HeightAt(cam.X, cam.Z) - .7f, cam.Z);
			LookAt(g.GlobalPosition + flat.Normalized() * .6f + Vector3.Up * .25f);
			await Frames(3);
			await Shot($"{n}_c_rest");
		}
		GetTree().Quit();
	}

	/// <summary>Character lineup: BadCharacters soldiers from assets/soldiers, in four poses, photographed.</summary>
	private async Task RunCharTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}");
		}
		_hud.Visible = false;
		_weather.AutoChange = false;
		foreach (var g in _guards) g.ProcessMode = ProcessModeEnum.Disabled;
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		var files = DeadRecon.AI.SoldierBody.Catalogue("res://assets/soldiers/blocky");
		files.AddRange(DeadRecon.AI.SoldierBody.Catalogue("res://assets/soldiers/smooth").Take(4));
		GD.Print($"[chars] {files.Count} characters");
		// Stand them in a row in the camp clearing, facing a camera.
		var c = _mission.Camp;
		var bodies = new System.Collections.Generic.List<DeadRecon.AI.SoldierBody>();
		for (int i = 0; i < files.Count; i++)
		{
			var b = new DeadRecon.AI.SoldierBody { CharacterScene = files[i] };
			AddChild(b);
			var at = c + new Vector3((i - (files.Count - 1) / 2f) * 1.25f, 0, -3);
			b.GlobalPosition = new Vector3(at.X, _world.HeightAt(at.X, at.Z), at.Z);
			b.RotationDegrees = new Vector3(0, 180, 0); // face +Z, toward the camera
			bodies.Add(b);
		}
		_walker.SetFlying(true);
		_walker.GlobalPosition = new Vector3(c.X, _world.HeightAt(c.X, c.Z + 5) + 1.4f, c.Z + 5.5f);
		_walker.Look(0, -4);
		_weapon.Visible = false;
		var poses = new (string name, float speed, float ready, float pitch, float crouch)[]
		{
			("1_relaxed", 0, 0, 0, 0), ("2_aiming", 0, 1, 0, 0), ("3_walking", 1.5f, .2f, 0, 0), ("4_cover", 0, 1, .1f, 1),
		};
		foreach (var (name, speed, ready, pitch, crouch) in poses)
		{
			foreach (var b in bodies) { b.Speed = speed; b.Ready = ready; b.AimPitch = pitch; b.Crouch = crouch; }
			await Frames(40);
			await Shot(name);
		}
		// A close side view of one, aiming.
		foreach (var b in bodies) { b.Speed = 0; b.Ready = 1; b.Crouch = 0; }
		var one = bodies[bodies.Count / 2];
		_walker.GlobalPosition = one.GlobalPosition + new Vector3(2.2f, 1.3f, .9f);
		_walker.Look(68, -8);
		await Frames(20);
		await Shot("5_side");
		GetTree().Quit();
	}

	/// <summary>Automated HUD check: the player's view (no debug text) while being noticed, shot at, at the desk, and paused.</summary>
	private async Task RunHudTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}: {_mission.Objective()}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		_hud.Visible = false;
		_weather.AutoChange = false;
		_walker.Invulnerable = true;
		var patrol = _guards.First(g => !g.Sentry);
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		await Shot("0_start");

		// Stand where the patroller will notice us, looking a bit to his left so the arc points at him off-centre.
		_walker.SetFlying(true);
		_walker.GlobalPosition = _mission.Camp + Vector3.Up * 40;
		for (int f = 0; f < 600 && !_terrain.HasCollisionAt(_mission.Camp); f++) await Frames(1);
		await Seconds(1.5);
		_walker.SetFlying(false);
		float bestT = -1;
		void Reposition()
		{
			var eye = patrol.GlobalPosition + Vector3.Up * 1.6f;
			var fwd = -patrol.GlobalTransform.Basis.Z; fwd.Y = 0; fwd = fwd.Normalized();
			Vector3 spot = patrol.GlobalPosition + fwd * 20; bestT = -1;
			for (int c = 0; c < 48; c++)
			{
				var p = patrol.GlobalPosition + fwd.Rotated(Vector3.Up, (c % 8 - 3.5f) * .12f) * (14 + c / 8 * 3);
				p.Y = _world.HeightAt(p.X, p.Z) + .2f;
				float t = Foliage.RaycastTrunk(eye, p + Vector3.Up * 1.3f) == null ? Foliage.Transmission(eye, p + Vector3.Up * 1.3f) : 0;
				if (t > bestT) { bestT = t; spot = p; }
			}
			_walker.GlobalPosition = spot;
		}
		bool gotYellow = false;
		double moved = -10;
		for (int f = 0; f < 1500 && patrol.State != Guard.Mood.Alert; f++)
		{
			double now = Time.GetTicksMsec() / 1000.0;
			if (patrol.Suspicion < .05f && now - moved > 2.5) { moved = now; Reposition(); }
			var d = patrol.GlobalPosition - _walker.GlobalPosition;
			LookAt(_walker.Camera.GlobalPosition + d.Normalized().Rotated(Vector3.Up, .5f) * 10);
			await Frames(1);
			if (!gotYellow && patrol.Suspicion > .45f) { gotYellow = true; await Shot("1_being_noticed"); }
		}
		GD.Print($"[hud] visible {bestT * 100:0}%, patrol now {patrol.State} susp {patrol.Suspicion:0.00} exposure {patrol.Exposure:0.00} dist {patrol.GlobalPosition.DistanceTo(_walker.GlobalPosition):0}");
		for (int f = 0; f < 600 && _walker.HitsTaken < 2; f++) { LookAt(_walker.Camera.GlobalPosition + (patrol.GlobalPosition - _walker.GlobalPosition).Normalized().Rotated(Vector3.Up, -.9f) * 10); await Frames(1); }
		await Frames(2);
		await Shot("2_shot_at");

		// At the radio desk.
		_walker.GlobalPosition = _mission.IntelAt + new Vector3(-1.4f, -.4f, -.9f);
		LookAt(_mission.IntelAt);
		await Frames(6);
		await Shot("3_desk_prompt");

		_menu.Show();
		await Frames(4);
		await Shot("4_paused");
		_menu.Close();
		GetTree().Quit();
	}

	/// <summary>
	/// Automated squad check: (1) get spotted by the patroller: does the sentry hear the alarm, and how much of the
	/// fight does the patroller spend behind a trunk? (2) silently remove the sentry: does the patroller find the body?
	/// </summary>
	private async Task RunSquadTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		double Now() => Time.GetTicksMsec() / 1000.0;
		var patrol = _guards.First(g => !g.Sentry);
		var sentry = _guards.First(g => g.Sentry);

		_weather.AutoChange = false;
		_walker.Invulnerable = true;
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0 || !_terrain.HasCollisionAt(_mission.Camp)); f++) await Frames(1);
		// Wait at the camp edge (flying = ignored) until collision is there for everyone.
		_walker.SetFlying(true);
		_walker.GlobalPosition = _mission.Camp + Vector3.Up * 40;
		for (int f = 0; f < 600 && !_terrain.Settled; f++) await Frames(1);
		await Seconds(2);

		// ---- 0. Camp life while nobody knows we're here (hovering high = ignored).
		await Seconds(45);
		GD.Print($"[squad] calm 45 s: {Guard.Chats_} chats, {Guard.SitsStarted} sit-downs; {_guards.Count} guards in camp");

		// ---- 1. Spotted: alarm and cover
		Vector3 BestSpot()
		{
			var eye = patrol.GlobalPosition + Vector3.Up * 1.6f;
			var f2 = -patrol.GlobalTransform.Basis.Z; f2.Y = 0; f2 = f2.Normalized();
			Vector3 best = Vector3.Zero; float bestT = -1;
			for (int c = 0; c < 40; c++)
			{
				var p = patrol.GlobalPosition + f2.Rotated(Vector3.Up, (c % 8 - 3.5f) * .12f) * (24 + c / 8 * 3);
				p.Y = _world.HeightAt(p.X, p.Z) + .2f;
				float t = Foliage.RaycastTrunk(eye, p + Vector3.Up * 1.3f) == null ? Foliage.Transmission(eye, p + Vector3.Up * 1.3f) : 0;
				if (t > bestT) { bestT = t; best = p; }
			}
			return best;
		}
		_walker.SetFlying(false);
		double t0 = Now(), moved = 0;
		while (patrol.State != Guard.Mood.Alert && Now() - t0 < 30)
		{
			if (Now() - moved > 3 && patrol.Suspicion < .3f) { moved = Now(); _walker.GlobalPosition = BestSpot(); }
			LookAt(patrol.GlobalPosition + Vector3.Up * 1.4f);
			await Frames(1);
		}
		GD.Print($"[squad] patrol alerted after {Now() - t0:0.0} s at {patrol.GlobalPosition.DistanceTo(_walker.GlobalPosition):0} m; sentry is now: {sentry.State}");
		await Seconds(1);
		GD.Print($"[squad] 1 s later the sentry is: {sentry.State} ({sentry.GlobalPosition.DistanceTo(_walker.GlobalPosition):0} m from you)");

		int samples = 0, hidden = 0, peeking = 0, wood = 0, shotsAtMe = _walker.HitsTaken;
		bool hidShot = false, peekShot = false;
		_weapon.ForceAim(true);
		for (double end = Now() + 15; Now() < end;)
		{
			LookAt(patrol.GlobalPosition + Vector3.Up * 1.2f);
			await Seconds(.25);
			samples++;
			if (patrol.InCover && !patrol.Peeking) hidden++;
			if (patrol.Peeking) peeking++;
			if (Foliage.RaycastTrunk(_walker.Camera.GlobalPosition, patrol.GlobalPosition + Vector3.Up * 1.0f) != null) wood++;
			if (!hidShot && patrol.InCover && !patrol.Peeking && samples > 8) { hidShot = true; await Shot("1_hiding"); }
			if (!peekShot && patrol.Peeking && samples > 8) { peekShot = true; await Shot("2_peeking"); }
		}
		_weapon.ForceAim(false);
		GD.Print($"[squad] flanks started {Guard.FlanksStarted}, suppressive shots {Guard.SuppressShots}; sentry flanking now {sentry.Flanking}, {sentry.GlobalPosition.DistanceTo(_walker.GlobalPosition):0} m from me");
		GD.Print($"[squad] 15 s of fight: patrol hiding {hidden * 100 / samples}%, peeking {peeking * 100 / samples}%, " +
				 $"a trunk between us {wood * 100 / samples}% of the time; he hit me {_walker.HitsTaken - shotsAtMe} times; sentry: {sentry.State}");

		// ---- 2. A body
		sentry.TakeHit(500, sentry.GlobalPosition + Vector3.Up, sentry.GlobalPosition); // silently
		// Bodies in the ferns stay hidden (by design); for this check, leave him in the open middle of the camp.
		var open = _mission.Camp + new Vector3(-1, 0, -4);
		sentry.GlobalPosition = new Vector3(open.X, _world.HeightAt(open.X, open.Z) + .05f, open.Z);
		_walker.SetFlying(true);
		_walker.GlobalPosition = _mission.Camp + new Vector3(0, 60, 0);
		t0 = Now();
		bool found = false;
		while (Now() - t0 < 90)
		{
			await Seconds(.25);
			if (patrol.BodiesFound > 0) { found = true; break; }
		}
		GD.Print($"[squad] body: {(found ? $"found after {Now() - t0:0.0} s" : "not found in 90 s")}; patrol is {patrol.State}");
		if (found)
		{
			_walker.GlobalPosition = patrol.GlobalPosition + new Vector3(5, 3, 5);
			LookAt(patrol.GlobalPosition + Vector3.Up);
			await Frames(4);
			await Shot("3_found_body");
		}
		GetTree().Quit();
	}

	/// <summary>
	/// Automated mission run: overview of the camp, approach, take out both guards, take the intel, extract.
	/// Screenshots of each step and the debrief; logs the mission state. Then quit.
	/// </summary>
	private async Task RunMissionTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double t) => await ToSignal(GetTree().CreateTimer(t), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}: {_mission.State}, health {_walker.Health:0}, {_mission.Objective()}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		async Task Settle() { for (int f = 0; f < 1800 && (_trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1); await Frames(20); }
		void Put(Vector3 p, bool fly = false) { _walker.SetFlying(fly); _walker.GlobalPosition = new Vector3(p.X, _world.HeightAt(p.X, p.Z) + (fly ? p.Y : .2f), p.Z); }

		_weather.AutoChange = false;
		for (int f = 0; f < 1800 && _waitingForGround; f++) await Frames(1);
		await Settle();
		await Shot("0_start");

		// 1. The camp from the air (guards ignore a flying player).
		var camp = _mission.Camp;
		var toCamp = (camp - _spawn.position); toCamp.Y = 0; toCamp = toCamp.Normalized();
		Put(camp - toCamp * 28 + Vector3.Up * 14, fly: true);
		_walker.GlobalPosition = new Vector3(_walker.GlobalPosition.X, _world.HeightAt(camp.X, camp.Z) + 16, _walker.GlobalPosition.Z);
		LookAt(camp);
		await Settle();
		await Shot("1_camp_overview");

		// 2. Approach on foot to ~30 m, to a spot where no trunk is between us and the radio desk, and look through the scope.
		Vector3 spot = camp - toCamp * 30;
		for (int k = 0; k < 48; k++)
		{
			float ang = k * .37f, r = 24 + (k % 4) * 3;
			var c = camp - toCamp.Rotated(Vector3.Up, MathF.Sin(ang) * 1.2f) * r;
			c.Y = _world.HeightAt(c.X, c.Z) + 1.6f;
			if (Foliage.RaycastTrunk(c, _mission.IntelAt + Vector3.Up * 1.2f) == null) { spot = c; break; }
		}
		Put(spot);
		LookAt(_mission.IntelAt + Vector3.Up * .5f);
		await Settle();
		_weapon.ForceAim(true);
		await Frames(3);
		await Shot("2_recon_scope");

		// 3. Take out both guards (aimed headshots, a few tries each).
		foreach (var g in _guards)
		{
			for (int k = 0; k < 10 && g.State != Guard.Mood.Dead && !_walker.Dead; k++)
			{
				// Step to a spot with a clear line to this guard if a trunk is in the way.
				var head = g.GlobalPosition + Vector3.Up * 1.62f;
				if (Foliage.RaycastTrunk(_walker.Camera.GlobalPosition, head) != null)
					for (int m = 0; m < 24; m++)
					{
						var c = g.GlobalPosition + new Vector3(MathF.Cos(m * .9f), 0, MathF.Sin(m * .9f)) * (18 + m % 3 * 4);
						c.Y = _world.HeightAt(c.X, c.Z) + 1.6f;
						if (Foliage.RaycastTrunk(c, head) == null) { Put(c); await Frames(3); break; }
					}
				LookAt(head);
				await Frames(2);
				if (_weapon.Ammo == 0) _weapon.TestReload();
				_weapon.TestFire();
				await Seconds(.25);
			}
			GD.Print($"[test] guard {(g.Sentry ? "sentry" : "patrol")}: {g.State}");
		}
		_weapon.ForceAim(false);
		await Seconds(1);

		// 4. Walk up to the desk and take the intel (hold E is simulated).
		Put(_mission.IntelAt + new Vector3(-1.4f, 0, -.9f));
		LookAt(_mission.IntelAt);
		await Frames(10);
		await Shot("3_at_the_desk");
		_mission.TestTakeIntel();
		await Frames(5);

		// 5. Look toward the extraction smoke from the camp, then go there.
		LookAt(_mission.Extraction + Vector3.Up * 4);
		await Frames(5);
		await Shot("4_extraction_marker");
		Put(_mission.Extraction + new Vector3(12, 0, 0));
		LookAt(_mission.Extraction + Vector3.Up * 2);
		await Settle();
		await Shot("5_landing_zone");
		Put(_mission.Extraction + new Vector3(2, 0, 0));
		await Frames(10);
		await Shot("6_debrief");
		GD.Print($"[test] done: {_mission.State}, {_mission.OperationName}");
		GetTree().Quit();
	}

	/// <summary>
	/// Automated rain check: the same views dry, in rain and in a storm (with a lightning flash), plus the gameplay
	/// numbers (how far footsteps and gunshots carry, how far the guard sees). Screenshots + log, then quit.
	/// </summary>
	/// <summary>Offset from the spawn to the spot within 40 m with the thickest canopy overhead.</summary>
	private Vector3 ForestSpot(Vector3 from)
	{
		Vector3 best = Vector3.Zero; float least = 2;
		for (int k = 0; k < 120; k++)
		{
			float a = k * 2.4f, r = 6 + k * .3f;
			var o = new Vector3(MathF.Cos(a) * r, 0, MathF.Sin(a) * r);
			var p = from + o; p.Y = _world.HeightAt(p.X, p.Z) + 1.6f;
			float sky = Foliage.SkyAbove(p);
			if (sky < least) { least = sky; best = new Vector3(o.X, _world.HeightAt(p.X, p.Z) + .2f - from.Y, o.Z); }
		}
		return best;
	}

	private async Task RunRainTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}: {Engine.GetFramesPerSecond()} fps, weather {_weather.Describe()} rain {_weather.Intensity:0.00} wet {_weather.Wetness:0.00} canopy {_weather.UnderCanopy:0.00}");
		}
		_weather.AutoChange = false;
		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0 || !_terrain.Settled); f++) await Frames(1);
		var start = _walker.GlobalPosition;
		float yaw = Mathf.RadToDeg(_walker.Rotation.Y);
		var views = new (string name, Vector3 offset, float yaw, float pitch, bool fly)[]
		{
			("river", Vector3.Zero, yaw, -8, false),            // open view toward the river: rain streaks, wet bank
			("forest", ForestSpot(start), yaw + 180, -4, false), // under the canopy: much less rain gets through
			("ground", Vector3.Zero, yaw + 150, -40, false),    // looking down: wet litter, puddles, splashes
		};
		foreach (var (kind, label) in new[] { (Weather.Kind.Clear, "dry"), (Weather.Kind.Rain, "rain"), (Weather.Kind.Storm, "storm") })
		{
			_weather.SetNow(kind);
			GD.Print($"[rain] {label}: running steps carry {Hearing.Carry(Hearing.RunningSteps):0.0} m (of {Hearing.RunningSteps}), walking {Hearing.Carry(Hearing.WalkingSteps):0.0} m, " +
					 $"gunshot {Hearing.Carry(Hearing.Gunshot):0} m, tree crash {Hearing.Carry(140):0} m; guard sight x{_weather.SightFactor:0.00}");
			foreach (var v in views)
			{
				_walker.SetFlying(v.fly);
				_walker.GlobalPosition = start + v.offset;
				_walker.Look(v.yaw, v.pitch);
				await Frames(45); // let the drops fill the air
				await Shot($"{label}_{v.name}");
			}
		}
		// A lightning flash, caught mid-flicker.
		_walker.Look(yaw, 5);
		await Frames(20);
		_weather.Strike(800);
		await Frames(2);
		await Shot("storm_lightning");
		GD.Print($"[test] done: {_weather.LightningStrikes} strikes");
		GetTree().Quit();
	}

	/// <summary>
	/// Automated tree check: shoot a sapling and a big tree until each falls. Logs hits needed and what the guard
	/// made of it; screenshots of splinters, falling and fallen. Then quit.
	/// </summary>
	private async Task RunTreeTest(string dir)
	{
		Directory.CreateDirectory(dir);
		async Task Frames(int n) { for (int f = 0; f < n; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
		async Task Seconds(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
		async Task Shot(string name)
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, name + ".png"));
			GD.Print($"[test] shot {name}: trees felled {_trees.TreesFelled}, guard {GuardStatus()}");
		}
		void LookAt(Vector3 target)
		{
			var d = target - _walker.Camera.GlobalPosition;
			_walker.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length())));
		}
		// A trunk we can see directly (it's the first thing a shot at it would hit), within a size band.
		Foliage.Plant? Pick(float minR, float maxR, float minDist, float maxDist)
		{
			var eye = _walker.Camera.GlobalPosition;
			Foliage.Plant? best = null; float bestD = float.MaxValue;
			foreach (var p in Foliage.TrunksNear(_walker.GlobalPosition, maxDist))
			{
				if (p.TrunkRadius < minR || p.TrunkRadius > maxR) continue;
				var aim = new Vector3(p.X, p.BaseY + 1.3f, p.Z);
				float d = eye.DistanceTo(aim);
				if (d < minDist || d > bestD) continue;
				if (Foliage.RaycastTrunk(eye, aim + (aim - eye).Normalized() * 2) is not { } first || !first.Plant.Equals(p)) continue;
				best = p; bestD = d;
			}
			return best;
		}
		async Task<int> FellIt(Foliage.Plant p, string label)
		{
			int felledBefore = _trees.TreesFelled, shots = 0;
			_weapon.ForceAim(true);
			while (_trees.TreesFelled == felledBefore && shots < 400)
			{
				LookAt(new Vector3(p.X, p.BaseY + 1.2f, p.Z));
				await Frames(2);
				if (_weapon.Ammo == 0) _weapon.TestReload();
				_weapon.TestFire();
				shots++;
				if (shots == 1) { await Frames(2); await Shot($"{label}_1_splinters"); }
				await Frames(3);
			}
			_weapon.ForceAim(false);
			GD.Print($"[test] {label}: trunk radius {p.TrunkRadius:0.00} m, felled after {shots} shots");
			// Watch from the side: fly 10 m off to the side of the line of fire (the guard ignores a flying player).
			var back = _walker.GlobalPosition;
			var trunk = new Vector3(p.X, p.BaseY, p.Z);
			var line = (trunk - back); line.Y = 0; line = line.Normalized();
			var view = trunk - line * 4 + line.Cross(Vector3.Up) * 10;
			_walker.SetFlying(true);
			_walker.GlobalPosition = new Vector3(view.X, _world.HeightAt(view.X, view.Z) + .6f, view.Z);
			LookAt(trunk + line * 5 + Vector3.Up * 3.5f);
			await Seconds(1.2);
			await Shot($"{label}_2_falling");
			await Seconds(3.5);
			LookAt(trunk + line * 4 + Vector3.Up * 1f);
			await Frames(3);
			await Shot($"{label}_3_fallen");
			_walker.GlobalPosition = back;
			_walker.SetFlying(false);
			await Frames(3);
			return shots;
		}

		for (int f = 0; f < 1800 && (_waitingForGround || _trees.Pending > 0); f++) await Frames(1);
		await Seconds(1);
		var sapling = Pick(.05f, .15f, 5, 25);
		var tree = Pick(.24f, .5f, 8, 30);
		GD.Print($"[test] sapling {(sapling is { } a ? $"r {a.TrunkRadius:0.00} m" : "none")}, tree {(tree is { } b ? $"r {b.TrunkRadius:0.00} m" : "none")}");
		if (sapling is { } s1) await FellIt(s1, "sapling");
		await Seconds(2);
		GD.Print($"[test] guard after the crash: {GuardStatus()}");
		if (tree is { } t1) await FellIt(t1, "tree");
		// Scattered shots: 15 hits spread from 0.5 to 3.5 m up a big trunk should scar it, not cut it.
		if (Pick(.24f, .5f, 8, 30) is { } t2)
		{
			int before = _trees.TreesFelled;
			_weapon.ForceAim(true);
			for (int k = 0; k < 15; k++)
			{
				LookAt(new Vector3(t2.X, t2.BaseY + .5f + 3f * (k % 7) / 6f, t2.Z));
				await Frames(2);
				if (_weapon.Ammo == 0) _weapon.TestReload();
				_weapon.TestFire();
				await Frames(2);
			}
			_weapon.ForceAim(false);
			GD.Print($"[test] scattered: 15 hits over 3 m on a {t2.TrunkRadius:0.00} m trunk -> worst band at {_trees.WorstBand(t2) * 100:0}% of cutting, felled {_trees.TreesFelled > before}");
		}
		await Seconds(1);
		GD.Print($"[test] done: felled {_trees.TreesFelled}, guard {GuardStatus()}");
		GetTree().Quit();
	}

	/// <summary>
	/// Test numbers: from random spots near the player, how visible is a standing vs crouching person at several
	/// distances (plants only, same exposure formula as the guard). Prints a small table.
	/// </summary>
	private void MeasureCover()
	{
		GD.Print($"[cover] plants registered for sight: {Foliage.Count:N0}");
		var rng = new RandomNumberGenerator { Seed = 1234 };
		var centre = _walker.GlobalPosition;
		foreach (float dist in new[] { 10f, 20f, 30f, 45f })
		{
			double standSum = 0, crouchSum = 0; int standHidden = 0, crouchHidden = 0, n = 200;
			for (int k = 0; k < n; k++)
			{
				float a = rng.Randf() * MathF.Tau, b = rng.Randf() * MathF.Tau, r = rng.Randf() * 40;
				var g = centre + new Vector3(MathF.Cos(a) * r, 0, MathF.Sin(a) * r);
				var p = g + new Vector3(MathF.Cos(b) * dist, 0, MathF.Sin(b) * dist);
				g.Y = _world.HeightAt(g.X, g.Z); p.Y = _world.HeightAt(p.X, p.Z);
				var eye = g + Vector3.Up * 1.6f;
				float Exp(float chest, float head) => Math.Max(Foliage.Transmission(eye, p + Vector3.Up * chest), Foliage.Transmission(eye, p + Vector3.Up * head) * .7f);
				float stand = Exp(1.3f, 1.65f), crouch = Exp(.8f, 1.05f);
				standSum += stand; crouchSum += crouch;
				if (stand <= .12f) standHidden++;
				if (crouch <= .12f) crouchHidden++;
			}
			GD.Print($"[cover] {dist,2:0} m: standing avg exposure {standSum / n * 100:0}% (fully hidden {standHidden * 100 / n}%), " +
					 $"crouching avg {crouchSum / n * 100:0}% (fully hidden {crouchHidden * 100 / n}%)");
		}
	}

	/// <summary>How hidden the player is from the guard by plants (whether or not he's looking), and what he sees now.</summary>
	private string CoverStatus()
	{
		var _guard = NearestGuard();
		if (_guard == null || _guard.State == Guard.Mood.Dead) return "cover: nobody left to hide from";
		var eye = _guard.GlobalPosition + Vector3.Up * 1.6f;
		if (eye.DistanceTo(_walker.GlobalPosition) > 90) return "cover: out of his sight range";
		float through = Math.Max(Foliage.Transmission(eye, _walker.Chest), Foliage.Transmission(eye, _walker.Camera.GlobalPosition) * .7f);
		string sees = _guard.Exposure > 0 ? $"he sees {_guard.Exposure * 100:0}% of you" : "he isn't looking at you";
		return $"cover from plants: {(1 - through) * 100:0}%   {sees}";
	}

	/// <summary>The nearest living guard (null: nobody around, e.g. an operation away from any camp).</summary>
	private Guard? NearestGuard()
	{
		_guards.RemoveAll(g => !IsInstanceValid(g));
		Guard? best = _guard != null && IsInstanceValid(_guard) ? _guard : null; float bd = float.MaxValue;
		foreach (var g in _guards)
		{
			float d = g.GlobalPosition.DistanceTo(_walker.GlobalPosition) + (g.State == Guard.Mood.Dead ? 1e6f : 0);
			if (d < bd) { bd = d; best = g; }
		}
		return best;
	}

	private string GuardStatus()
	{
		var _guard = NearestGuard();
		if (_guard == null) return "nobody around";
		float d = _guard.GlobalPosition.DistanceTo(_walker.GlobalPosition);
		string mood = _guard.State switch
		{
			Guard.Mood.Patrol => "patrolling, grumpily",
			Guard.Mood.Suspicious => "suspicious",
			Guard.Mood.Investigate => "coming to look",
			Guard.Mood.Alert => "ALERT",
			Guard.Mood.Search => "searching",
			Guard.Mood.Unconscious => "out cold",
			Guard.Mood.Restrained => "cuffed, sulking",
			Guard.Mood.Captive => "your prisoner",
			_ => "has retired permanently",
		};
		return $"{mood} ({_guard.Suspicion * 100:0}%, {d:0} m, health {Math.Max(0, _guard.Health):0})";
	}

	/// <summary>Spawn on dry ground a little way from the water nearest the centre, facing the water.</summary>
	private (Vector3 position, float yaw) FindSpawn()
	{
		int mid = _world.SamplesPerSide / 2, best = int.MaxValue, bx = mid, bz = mid;
		for (int gz = 0; gz < _world.SamplesPerSide; gz += 8)
		for (int gx = 0; gx < _world.SamplesPerSide; gx += 8)
		{
			if (!_world.IsWet(gx, gz)) continue;
			int d = (gx - mid) * (gx - mid) + (gz - mid) * (gz - mid);
			if (d < best) { best = d; bx = gx; bz = gz; }
		}
		// Walk from the water back toward the centre until dry and a few metres clear.
		var dir = new Vector2(mid - bx, mid - bz);
		dir = dir.Length() > 0 ? dir.Normalized() : Vector2.Right;
		int x = bx, z = bz;
		for (int k = 0; k < 400; k++)
		{
			x = bx + (int)(dir.X * k); z = bz + (int)(dir.Y * k);
			if (!_world.NearWater(x, z, 6)) break;
		}
		float wx = _world.SampleToWorld(x), wz = _world.SampleToWorld(z);
		float yaw = Mathf.RadToDeg(MathF.Atan2(dir.X, dir.Y)); // face back toward the water (-Z forward)
		return (new Vector3(wx, _world.HeightAt(wx, wz) + .2f, wz), yaw);
	}

	/// <summary>Humid tropical daylight: hazy sky, thick aerial perspective, mist pooling in low valleys.</summary>
	private static WorldEnvironment MakeEnvironment()
	{
		var sky = new ShaderMaterial { Shader = GD.Load<Shader>("res://game/World/sky.gdshader") };
		var env = new Godot.Environment
		{
			BackgroundMode = Godot.Environment.BGMode.Sky,
			Sky = new Sky { SkyMaterial = sky },
			AmbientLightSource = Godot.Environment.AmbientSource.Sky,
			AmbientLightEnergy = .8f,
			TonemapMode = Godot.Environment.ToneMapper.Filmic,
			SsaoEnabled = true, SsaoRadius = 2.0f, SsaoIntensity = 2.6f,
			FogEnabled = true,
			FogLightColor = new Color(.64f, .71f, .64f),
			FogDensity = .0007f,
			FogAerialPerspective = .35f,     // far hills fade to the blue-green fog, not the pale horizon (Tom: "weird haze")
			FogSkyAffect = .5f,
			FogHeight = 220,           // metres above sea level: valleys below this fill with mist
			FogHeightDensity = .0015f,
			GlowEnabled = true,
			AdjustmentEnabled = true, AdjustmentSaturation = 1.12f,
		};
		return new WorldEnvironment { Environment = env };
	}

	/// <summary>Automated check: a few viewpoints, each saved as a PNG once streaming has settled; then quit.</summary>
	private async Task TakeShots(string dir)
	{
		Directory.CreateDirectory(dir);
		var start = _walker.GlobalPosition;
		float startYaw = Mathf.RadToDeg(_walker.Rotation.Y);
		var views = new (string name, Vector3 offset, float yaw, float pitch, bool fly)[]
		{
			("1_ground", Vector3.Zero, startYaw, -2, false),
			("2_treetops", new Vector3(0, 60, 0), startYaw, -12, true),
			("3_overview", new Vector3(0, 700, 0), startYaw, -28, true),
			("4_forest", Vector3.Zero, startYaw + 180, 0, false),
			("5_forest_painted", Vector3.Zero, startYaw + 180, 0, false),
		};
		foreach (var v in views)
		{
			_terrain.TextureMix = v.name.Contains("painted") ? 0 : 1;
			_walker.SetFlying(v.fly);
			_walker.GlobalPosition = start + v.offset;
			_walker.Look(v.yaw, v.pitch);
			for (int f = 0; f < 1800 && (f < 30 || !_terrain.Settled || _trees.Pending > 0); f++)
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			for (int f = 0; f < 20; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, v.name + ".png"));
			GD.Print($"shot {v.name}: fps {Engine.GetFramesPerSecond()}, trees {_trees.TreesShown}, plants {_cover.PlantsShown}, on floor {_walker.IsOnFloor()}, y {_walker.GlobalPosition.Y:0.0}");
		}
		// Gun: hip, aimed, firing (from the forest view).
		var guns = new (string name, bool aim, bool flash)[] { ("6_gun_hip", false, false), ("7_gun_aim", true, false), ("8_gun_fire", false, true) };
		_walker.SetFlying(false);
		_walker.GlobalPosition = start;
		_walker.Look(startYaw + 180, -6);
		foreach (var g in guns)
		{
			_weapon.ForceAim(g.aim);
			for (int f = 0; f < 15; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			if (g.flash) { _weapon.FlashForShot(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, g.name + ".png"));
			GD.Print($"shot {g.name}: weapon loaded {_weapon.Loaded}, fov {_walker.Camera.Fov:0}, scoped {_weapon.Scoped}");
		}
		// Bullets: look at the ground a few metres ahead, fire five rounds, photograph the holes.
		_weapon.ForceAim(false);
		_walker.Look(startYaw + 180, -35);
		for (int f = 0; f < 10; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		for (int k = 0; k < 5; k++)
		{
			_walker.Look(startYaw + 180 + (k - 2) * 2.5f, -35 + (k % 2) * 3);
			_weapon.TestFire();
			for (int f = 0; f < 8; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		}
		_walker.Look(startYaw + 180, -35);
		for (int f = 0; f < 4; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
		GetViewport().GetTexture().GetImage().SavePng(Path.Combine(dir, "9_impacts.png"));
		GD.Print($"shot 9_impacts: ammo {_weapon.Ammo}");
		GetTree().Quit();
	}
}
