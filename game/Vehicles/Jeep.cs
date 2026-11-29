using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.Combat;
using DeadRecon.Player;
using DeadRecon.World;
using Godot;

namespace DeadRecon.Vehicles;

/// <summary>
/// An open military jeep (docs/VEHICLES_PLAN.md, phase 1), built in code until there's a model. Godot's VehicleBody3D
/// with four wheels; trunks push it back (trees aren't physics bodies); frozen until the ground under it has
/// collision. F at the door: drive (WASD, Space handbrake, F out). Loud: guards hear the engine.
/// </summary>
public partial class Jeep : VehicleBody3D
{
    public Walker Player = null!;
    public BakedWorld World = null!;
    public TerrainStreamer Terrain = null!;
    public static readonly List<Jeep> All = new();
    /// <summary>The one you're driving.</summary>
    public static Jeep? Driving { get; private set; }
    /// <summary>You've driven it: it's yours now (saved where you leave it).</summary>
    public bool Yours;

    // A 1.1 t jeep with a ~52 kW engine: strong pull from a standstill (traction-limited), easing off with speed;
    // rolling resistance and air drag; ~80 km/h flat out on a road.
    private const float MaxForce = 3400, Power = 52000, MaxBrake = 45, MaxSteer = .5f, TopSpeed = 22;
    private readonly List<VehicleWheel3D> _wheels = new();
    private AudioStreamPlayer3D _engine = null!;
    private Node3D _seat = null!;
    private float _steer, _noiseIn, _lastYaw;
    private bool _fWas;

    public override void _Ready()
    {
        All.Add(this);
        Mass = 1100;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = new Vector3(0, .05f, -.05f);   // low (game cars roll over far too easily otherwise), a touch forward
        AngularDamp = .6f;
        CollisionLayer = 1; CollisionMask = 1;
        ContinuousCd = true;
        BuildBody();
        foreach (var (x, z, front) in new[] { (-.78f, 1.25f, true), (.78f, 1.25f, true), (-.78f, -1.2f, false), (.78f, -1.2f, false) })
        {
            var w = new VehicleWheel3D
            {
                Position = new Vector3(x, .42f, z), UseAsSteering = front, UseAsTraction = true,
                // (Godot's guide: damping ~0.3 compression / 0.5 relaxation for a normal car; the old 0.9/1.3 was so
                // overdamped the wheels skittered over every bump. Less grip: a hard turn slides instead of rolling.)
                WheelRadius = .38f, WheelRestLength = .2f, SuspensionTravel = .25f, SuspensionStiffness = 60, SuspensionMaxForce = 12000,
                DampingCompression = .48f, DampingRelaxation = .72f,   // (Tom: "a tiny bit too bouncy") WheelFrictionSlip = front ? 1.55f : 1.4f, WheelRollInfluence = .04f,
            };
            var tyre = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = .38f, BottomRadius = .38f, Height = .26f, RadialSegments = 14 }, MaterialOverride = Mat(.08f, .08f, .07f, .95f) };
            tyre.RotationDegrees = new Vector3(0, 0, 90);
            w.AddChild(tyre);
            var hub = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = .17f, BottomRadius = .17f, Height = .27f }, MaterialOverride = Mat(.3f, .33f, .22f, .6f) };
            hub.RotationDegrees = new Vector3(0, 0, 90);
            w.AddChild(hub);
            AddChild(w);
            _wheels.Add(w);
        }
        _seat = new Node3D { Position = new Vector3(.4f, .62f, -.15f) };   // left-hand drive (the model's turned round)
        AddChild(_seat);
        BuildSeats();
        _engine = new AudioStreamPlayer3D { Stream = DeadRecon.Audio.Synth.Engine(), UnitSize = 10, MaxDistance = 260, Bus = "Effects", VolumeDb = -6 };
        AddChild(_engine);
        Freeze = true;   // until the ground under it is solid
        _lastYaw = Rotation.Y;
    }

    public override void _ExitTree()
    {
        All.Remove(this);
        if (Driving == this) { Driving = null; Player.Seat = null; Player.CollisionLayer = _playerLayer; }
        if (Yours) VehicleSaves.Remember(this);
    }

    private static StandardMaterial3D Mat(float r, float g, float b, float rough = .85f) => new() { AlbedoColor = new Color(r, g, b), Roughness = rough };

    /// <summary>Boxes and cylinders: tub, bonnet, grille, wings, windscreen frame, seats, roll bar, spare wheel.</summary>
    private void BuildBody()
    {
        // (Godot's vehicles drive toward +Z; the parts below are laid out nose-to -Z, so the model is turned round.)
        var model = new Node3D { Name = "Model", RotationDegrees = new Vector3(0, 180, 0) };
        AddChild(model);
        var olive = Paint is { } paint ? Mat(paint.R, paint.G, paint.B, .45f) : Mat(.26f, .29f, .18f, .7f); var dark = Mat(.12f, .13f, .09f); var canvas = Mat(.32f, .31f, .22f);
        void Box(Vector3 size, Vector3 at, Material m, Vector3? rot = null)
        {
            model.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = m, Position = at, RotationDegrees = rot ?? Vector3.Zero });
        }
        Box(new Vector3(1.5f, .5f, 2.2f), new Vector3(0, .78f, .55f), olive);          // tub
        Box(new Vector3(1.3f, .42f, 1.3f), new Vector3(0, .82f, -1.15f), olive);       // bonnet
        Box(new Vector3(1.32f, .5f, .08f), new Vector3(0, .8f, -1.82f), dark);         // grille
        foreach (float s in new[] { -1f, 1f })
        {
            Box(new Vector3(.36f, .08f, 1.1f), new Vector3(s * .82f, .9f, -1.2f), olive);   // wings
            Box(new Vector3(.36f, .08f, .9f), new Vector3(s * .82f, .95f, 1.25f), olive);
            Box(new Vector3(.12f, .12f, .05f), new Vector3(s * .45f, .9f, -1.86f), Mat(.9f, .88f, .7f, .2f));   // lamps
        }
        if (StaffCar)
        {
            // A staff car: little pennants on the front wings, so you know which one he's in.
            var red = Mat(.7f, .1f, .08f, .8f);
            foreach (float s in new[] { -1f, 1f })
            {
                Box(new Vector3(.02f, .45f, .02f), new Vector3(s * .82f, 1.16f, -1.6f), dark);
                Box(new Vector3(.015f, .16f, .26f), new Vector3(s * .82f, 1.3f, -1.47f), red);
            }
        }
        // Windscreen: a thin frame round a pane of glass (glass.gdshader: dirt, rain, wipers).
        var screen = new Node3D { Position = new Vector3(0, 1.3f, -.48f), RotationDegrees = new Vector3(-12, 0, 0) };
        model.AddChild(screen);
        foreach (var (size, at) in new[] { (new Vector3(1.45f, .05f, .05f), new Vector3(0, .25f, 0)), (new Vector3(1.45f, .05f, .05f), new Vector3(0, -.25f, 0)),
                                            (new Vector3(.05f, .5f, .05f), new Vector3(-.7f, 0, 0)), (new Vector3(.05f, .5f, .05f), new Vector3(.7f, 0, 0)) })
            screen.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = dark, Position = at });
        _glass = new ShaderMaterial { Shader = GD.Load<Shader>("res://game/Vehicles/glass.gdshader") };
        // (A quad faces +Z; the model is turned round, so the driver looks at its back: flip it to read the right way.)
        screen.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(1.36f, .44f) }, MaterialOverride = _glass, RotationDegrees = new Vector3(0, 180, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        // Two wipers, resting at the bottom.
        foreach (float x in new[] { -.36f, .36f })
        {
            var arm = new Node3D { Position = new Vector3(x, -.24f, -.03f) };
            arm.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(.012f, .36f, .012f) }, MaterialOverride = dark, Position = new Vector3(0, .18f, 0) });
            screen.AddChild(arm); _wipers.Add(arm);
        }
        Box(new Vector3(.5f, .12f, .5f), new Vector3(-.4f, 1.02f, .2f), canvas);                         // seats
        Box(new Vector3(.5f, .12f, .5f), new Vector3(.4f, 1.02f, .2f), canvas);
        Box(new Vector3(.5f, .5f, .1f), new Vector3(-.4f, 1.27f, .45f), canvas);
        Box(new Vector3(.5f, .5f, .1f), new Vector3(.4f, 1.27f, .45f), canvas);
        Box(new Vector3(1.4f, .1f, .5f), new Vector3(0, 1.02f, 1.1f), canvas);                            // back bench
        Box(new Vector3(.06f, .9f, .06f), new Vector3(-.7f, 1.45f, .75f), dark); Box(new Vector3(.06f, .9f, .06f), new Vector3(.7f, 1.45f, .75f), dark);
        Box(new Vector3(1.46f, .06f, .06f), new Vector3(0, 1.9f, .75f), dark);                            // roll bar
        model.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = .36f, BottomRadius = .36f, Height = .22f }, MaterialOverride = Mat(.08f, .08f, .07f), Position = new Vector3(0, .95f, 1.75f), RotationDegrees = new Vector3(90, 0, 0) });
        // Steering wheel.
        // (Below your eyeline and out in front, tilted toward you: you look over it, not through it.)
        model.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = .15f, OuterRadius = .18f }, MaterialOverride = dark, Position = new Vector3(-.4f, 1.12f, -.05f), RotationDegrees = new Vector3(35, 0, 0) });
        // Collision: the body, a little above the ground (the wheels carry it).
        var body = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1.6f, .75f, 3.6f) }, Position = new Vector3(0, .9f, .1f) };
        AddChild(body);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        // (A body unfrozen stays asleep, and engine force doesn't wake it: the jeep sat there, revving.)
        if (Freeze)
        {
            if (!Terrain.HasCollisionAt(GlobalPosition)) return;
            // Parked inside something (a checkpoint hut, a rock)? It would stay trapped there: move to the nearest
            // clear spot first.
            if (!Clear(GlobalPosition)) Relocate();
            Freeze = false; Sleeping = false;
        }
        bool driving = Driving == this;
        // Parked, and something solid has appeared round it (rocks and props stream in after the ground): move clear.
        _checkIn -= dt;
        if (!driving && _checkIn <= 0)
        {
            _checkIn = 1;
            if (LinearVelocity.LengthSquared() < .5f && !Clear(GlobalPosition)) Relocate();
        }
        bool captured = Input.MouseMode == Input.MouseModeEnum.Captured;
        float speed = LinearVelocity.Dot(GlobalTransform.Basis.Z);   // +Z: Godot's vehicle forward
        // Getting in and out.
        bool f = Input.IsPhysicalKeyPressed(Key.F) && captured, fPressed = f && !_fWas;
        _fWas = f;
        if (!driving && Driving == null && !HasDriver && !Wrecked && !Player.Dead && Player.Seat == null && Player.GlobalPosition.DistanceTo(_seat.GlobalPosition) < 2.6f)
        {
            DeadRecon.UI.Hud.Prompt("F   Drive the jeep");
            if (fPressed) { GetIn(); return; }
        }
        bool flipped = GlobalTransform.Basis.Y.Y < .45f;
        if (driving && fPressed && (Math.Abs(speed) < 4 || flipped)) { GetOut(); return; }
        if (driving && flipped && _flipNote <= 0) { _flipNote = 6; DeadRecon.UI.Hud.Toast("You've rolled it. Get out (F) and push it back over."); }
        _flipNote -= dt;
        // On foot beside a jeep on its side or roof: push it back over.
        if (!driving && flipped && Driving == null && !Player.Dead && Player.Seat == null && Player.GlobalPosition.DistanceTo(GlobalPosition) < 3.5f && LinearVelocity.Length() < 1)
        {
            DeadRecon.UI.Hud.Prompt("F   Push it back over");
            if (fPressed) { Righten(); return; }
        }
        // Controls.
        float throttle = 0, steer = 0; bool handbrake = false;
        if (driving && captured && !Player.Dead)
        {
            throttle = (Input.IsPhysicalKeyPressed(Key.W) ? 1 : 0) - (Input.IsPhysicalKeyPressed(Key.S) ? 1 : 0);
            steer = (Input.IsPhysicalKeyPressed(Key.A) ? 1 : 0) - (Input.IsPhysicalKeyPressed(Key.D) ? 1 : 0);
            handbrake = Input.IsPhysicalKeyPressed(Key.Space);
        }
        if (driving && Player.Dead) GetOut();
        if (AiDriving) (throttle, steer, handbrake) = AiControls(dt, speed);
        else if (Halted) { throttle = 0; handbrake = true; Dismount(); }
        if (EngineDead) throttle = 0;
        AiRighten(dt);
        DamageTick(dt);
        if ((driving || AiDriving) && (throttle != 0 || steer != 0)) Sleeping = false;
        // Less steering at speed; S brakes when rolling forward, then reverses.
        // Full lock when parking, gentle at speed; it turns in briskly and comes back to centre faster still.
        float lockAt = MaxSteer / (1 + Math.Abs(speed) / 6);
        float want = steer * lockAt;
        _steer = Mathf.MoveToward(_steer, want, dt * (want == 0 || Math.Sign(want) != Math.Sign(_steer) ? 3.5f : 1.8f));
        Steering = _steer;
        bool braking = throttle < 0 && speed > 1 || throttle > 0 && speed < -1;
        // (Godot gives each driven wheel the whole engine_force: four of them, so a quarter each.)
        float pull = Math.Min(MaxForce, Power / Math.Max(Math.Abs(speed), 1)) / 4;
        // Low gear: climbing slowly, the engine gets help equal to the hill (flat-ground feel unchanged; it could
        // barely climb an 18-degree road before).
        float climb = Math.Sign(throttle) * GlobalTransform.Basis.Z.Y;   // +: pointing up the way we want to go
        if (climb > 0 && Math.Abs(speed) < 8) pull += Mass * 9.8f * climb * 1.1f * (1 - Math.Abs(speed) / 8) / 4;
        EngineForce = braking ? 0 : Math.Abs(speed) > TopSpeed && Math.Sign(speed) == Math.Sign(throttle) ? 0 : throttle * pull * (throttle < 0 ? .5f : 1);
        Brake = !driving && !AiDriving ? MaxBrake                                  // parked: handbrake on (it used to roll off downhill)
              : handbrake ? MaxBrake : braking ? MaxBrake * .9f : throttle == 0 ? 2.5f : 0;   // (a little engine braking)
        // Rolling resistance and air drag.
        var vel = LinearVelocity;
        ApplyCentralForce(-vel * 30 - vel * vel.Length() * .9f);
        AntiRoll(dt);
        // Off the road it bogs a little (mud, roots, ferns).
        if (Towns() is { } towns && towns.RoadAt(GlobalPosition.X, GlobalPosition.Z) < .3f) EngineForce *= .7f;
        Trunks(dt);
        Crash(dt);
        // The driver rides along; the view turns with the jeep.
        if (driving)
        {
            float yaw = Rotation.Y, d = Mathf.AngleDifference(_lastYaw, yaw);
            Player.TurnBy(d);
            Player.GlobalPosition = _seat.GlobalPosition;
        }
        _lastYaw = Rotation.Y;
        Windscreen(dt, speed);
        ChaseCamera(dt, driving, captured);
        // Engine: idle when someone's in it, revs with speed and throttle; heard far away.
        if ((driving || AiDriving || Halted && HasDriver) && !EngineDead)
        {
            if (!_engine.Playing) _engine.Play();
            _engine.PitchScale = .75f + Math.Abs(speed) / TopSpeed * .9f + Math.Abs(throttle) * .15f;
            _engine.VolumeDb = -6 + Math.Abs(throttle) * 3;
            _noiseIn -= dt;
            if (_noiseIn <= 0) { _noiseIn = .6f; Hearing.Make(GlobalPosition, 120 + Math.Abs(speed) * 6 + Math.Abs(throttle) * 40, this); }
        }
        else if (_engine.Playing) _engine.Stop();
    }

    private static Settlements? Towns() => Settlements.Current;

    /// <summary>Would the jeep's body fit here without overlapping anything solid?</summary>
    private bool Clear(Vector3 at)
    {
        var xf = new Transform3D(GlobalTransform.Basis, at).TranslatedLocal(new Vector3(0, .9f, .1f));
        // (The world only, layer 1: people and animals standing by it don't count as "stuck in something".)
        var q = new PhysicsShapeQueryParameters3D { Shape = new BoxShape3D { Size = new Vector3(1.7f, .8f, 3.7f) }, Transform = xf, Exclude = new Godot.Collections.Array<Rid> { GetRid() }, CollisionMask = 1 };
        foreach (var hit in GetWorld3D().DirectSpaceState.IntersectShape(q, 8))
            if (hit["collider"].AsGodotObject() is Node n && !n.IsInGroup("terrain") && n != Player) return false;
        return !Foliage.TrunksNear(at, 2.4f).Any(t => t.TrunkRadius > .12f);
    }

    // ================================================================= windscreen and chase camera

    /// <summary>Off the road, the windscreen gets dirty: mud when the ground's wet, dust when it's dry. Rain washes it
    /// slowly; in the rain the wipers run and keep two arcs clear.</summary>
    private void Windscreen(float dt, float speed)
    {
        float wet = Weather.Current?.Wetness ?? 0, rain = Weather.Current?.Intensity ?? 0;
        bool road = Towns() is { } towns && towns.RoadAt(GlobalPosition.X, GlobalPosition.Z) > .3f;
        float mph = Math.Abs(speed);
        if (mph > 2) Dirt += dt * mph * (road ? (wet > .4f ? .0006f : .00015f) : .0025f * (.6f + wet));
        Dirt = Math.Clamp(Dirt - dt * rain * .006f, 0, .85f);
        var dust = new Color(.55f, .48f, .36f); var mud = new Color(.24f, .17f, .1f);
        _glass.SetShaderParameter("dirt", Dirt);
        _glass.SetShaderParameter("dirt_color", dust.Lerp(mud, Math.Clamp(wet * 1.4f, 0, 1)));
        _glass.SetShaderParameter("rain", rain);
        bool wiping = Driving == this && rain > .05f;
        _glass.SetShaderParameter("wiping", wiping ? 1f : 0f);
        if (wiping) _wipe += dt * 1.1f;
        float sweep = wiping ? (1 - MathF.Cos(_wipe * MathF.Tau)) * .5f : 0;
        _glass.SetShaderParameter("wiper_phase", _wipe % 1);
        // Parallel wipers: resting flat along the bottom, sweeping up and over.
        foreach (var w in _wipers) w.Rotation = new Vector3(0, 0, 1.45f - sweep * 2.1f);
    }

    /// <summary>V while driving: a chase camera behind the jeep (the mouse swings it round), or back to the seat.</summary>
    private void ChaseCamera(float dt, bool driving, bool captured)
    {
        bool v = driving && captured && Input.IsPhysicalKeyPressed(Key.V), vPressed = v && !_vWas;
        _vWas = v;
        if (vPressed)
        {
            if (_chase == null) { _chase = new Camera3D { Fov = 70, Far = 9000 }; GetTree().CurrentScene.AddChild(_chase); _chase.GlobalPosition = GlobalPosition - GlobalTransform.Basis.Z * 7 + Vector3.Up * 3; }
            if (_chase.Current) Player.Camera.MakeCurrent(); else _chase.MakeCurrent();
        }
        if (_chase == null) return;
        if (!driving) { if (_chase.Current) Player.Camera.MakeCurrent(); _chase.QueueFree(); _chase = null; return; }
        if (!_chase.Current) return;
        // Behind where you're looking, a little up; eased so it doesn't jitter over bumps.
        var look = -Player.Camera.GlobalTransform.Basis.Z;
        var flat = new Vector3(look.X, 0, look.Z);
        flat = flat.LengthSquared() > .01f ? flat.Normalized() : GlobalTransform.Basis.Z;
        var want = GlobalPosition - flat * 7.5f + Vector3.Up * (2.6f - look.Y * 3);
        float ground = World.HeightAt(want.X, want.Z) + .8f;
        if (want.Y < ground) want.Y = ground;
        _chase.GlobalPosition = _chase.GlobalPosition.Lerp(want, Math.Min(1, dt * 6));
        _chase.LookAt(GlobalPosition + Vector3.Up * 1.4f);
    }

    // ================================================================= trees: solid, for the jeep

    /// <summary>Trees aren't physics bodies (the walkers push themselves round them). For a car that doesn't work: a
    /// pushed-out rigid body fights the solver (it once left a tree at 46 m/s). So a small pool of invisible solid
    /// cylinders follows the jeep that's moving, sitting on the real trunks nearby, and physics does the rest.</summary>
    private static readonly List<CollisionShape3D> TrunkPool = new();
    private static StaticBody3D? _trunkBody;
    private float _trunkIn;
    private Vector3 _lastVel;

    private void Trunks(float dt)
    {
        _trunkIn -= dt;
        bool moving = Driving == this || LinearVelocity.LengthSquared() > .25f;
        if (!moving || _trunkIn > 0) return;
        _trunkIn = .2f;
        if (_trunkBody == null || !IsInstanceValid(_trunkBody))
        {
            TrunkPool.Clear();
            _trunkBody = new StaticBody3D { Name = "TrunkColliders", CollisionLayer = 1, CollisionMask = 0 };
            GetTree().CurrentScene.AddChild(_trunkBody);
            for (int k = 0; k < 32; k++)
            {
                var c = new CollisionShape3D { Shape = new CylinderShape3D { Height = 4, Radius = .3f }, Disabled = true };
                _trunkBody.AddChild(c); TrunkPool.Add(c);
            }
        }
        var near = Foliage.TrunksNear(GlobalPosition, 14).Where(t => t.TrunkRadius > .12f)
            .OrderBy(t => new Vector2(t.X - GlobalPosition.X, t.Z - GlobalPosition.Z).LengthSquared()).Take(TrunkPool.Count).ToList();
        for (int k = 0; k < TrunkPool.Count; k++)
        {
            var c = TrunkPool[k];
            if (k >= near.Count) { c.Disabled = true; continue; }
            var t = near[k];
            ((CylinderShape3D)c.Shape).Radius = t.TrunkRadius;
            c.GlobalPosition = new Vector3(t.X, t.BaseY + 1.6f, t.Z);
            c.Disabled = false;
        }
    }

    /// <summary>A hard stop (a tree, a rock, a wall): the driver feels it, and it's heard.</summary>
    private void Crash(float dt)
    {
        // Only a sideways/forward stop counts (a tree, a wall): landing after a bump changes the vertical speed, and
        // that was being read as a crash and hurting you on every bounce.
        var flatLast = _lastVel with { Y = 0 }; var flatNow = LinearVelocity with { Y = 0 };
        float lost = flatLast.Length() - flatNow.Length();
        _lastVel = LinearVelocity;
        if (lost < 7 || Driving != this) return;
        Player.TakeHit(Math.Min(45, (lost - 6) * 5), Player.Chest, Player.Chest);
        DeadRecon.UI.Hud.Toast(lost > 12 ? "The tree wins. The tree always wins." : "Ouch. That was solid.");
        Hearing.Make(GlobalPosition, 60, this);
        GD.Print($"[jeep] crash: lost {lost:0} m/s");
    }

    public void GetIn()
    {
        Driving = this; Yours = true;
        Player.Seat = _seat;
        // (Your body in the seat would fight the jeep's: no collision while you ride.)
        _playerLayer = Player.CollisionLayer; Player.CollisionLayer = 0;
        Player.GlobalPosition = _seat.GlobalPosition;
        _lastYaw = Rotation.Y;
        DeadRecon.UI.Hud.Toast("W/S drive, A/D steer, Space handbrake, F get out (slow down first). Everyone can hear you.");
        GD.Print("[jeep] in");
    }

    public void GetOut()
    {
        Driving = null;
        Player.Seat = null;
        Player.CollisionLayer = _playerLayer;
        var at = GlobalPosition + GlobalTransform.Basis.X * 1.8f;
        at.Y = World.HeightAt(at.X, at.Z) + .2f;
        Player.GlobalPosition = at;
        Player.Velocity = Vector3.Zero;
        GD.Print("[jeep] out");
    }

    private uint _playerLayer = 2;
    private float _flipNote;

    /// <summary>An anti-roll bar, as a torque against the body's lean (and a damper on the roll rate): it leans in
    /// a corner, it doesn't fall over in one.</summary>
    private void AntiRoll(float dt)
    {
        var b = GlobalTransform.Basis;
        if (b.Y.Y < .3f) return;                        // already over: no bar holds that
        float roll = b.X.Y;                              // how far the side axis has tipped
        var fwd = b.Z;
        float rollRate = AngularVelocity.Dot(fwd);
        ApplyTorque(fwd * (roll * 9000 - rollRate * 1800));
        // Pitch a little too (it shouldn't nose-dive into ditches).
        float pitch = -b.Z.Y; var side = b.X;
        ApplyTorque(side * (-pitch * 2500 - AngularVelocity.Dot(side) * 600));
    }

    /// <summary>Back on its wheels: rolled upright over a second, set down gently.</summary>
    /// <summary>Put it down on the ground at <paramref name="at"/> facing <paramref name="yaw"/>: high enough that no
    /// wheel starts inside a slope (a road cut into a hillside rolled jeeps over at spawn). Call once it's in the tree.</summary>
    public void PlaceAt(Vector3 at, float yaw)
    {
        var b = new Basis(Vector3.Up, yaw);
        float top = World.HeightAt(at.X, at.Z);
        foreach (var c in new[] { new Vector3(-.9f, 0, 1.4f), new Vector3(.9f, 0, 1.4f), new Vector3(-.9f, 0, -1.4f), new Vector3(.9f, 0, -1.4f) })
        {
            var p = at + b * c;
            top = Math.Max(top, World.HeightAt(p.X, p.Z));
        }
        GlobalTransform = new Transform3D(b, at with { Y = top + .55f });
    }

    private float _onSide;

    /// <summary>An enemy jeep on its side: after a few seconds the men heave it back over (as you can with F).</summary>
    private void AiRighten(float dt)
    {
        if (Driving == this || Wrecked || Route == null || Freeze) { _onSide = 0; return; }
        bool over = GlobalTransform.Basis.Y.Dot(Vector3.Up) < .45f && LinearVelocity.Length() < 1;
        _onSide = over ? _onSide + dt : 0;
        if (_onSide > 3) { _onSide = 0; Righten(quiet: true); }
    }

    private void Righten(bool quiet = false)
    {
        var yaw = MathF.Atan2(GlobalTransform.Basis.Z.X, GlobalTransform.Basis.Z.Z);
        var at = GlobalPosition; at.Y = World.HeightAt(at.X, at.Z) + .9f;
        Freeze = true;
        var tw = CreateTween();
        tw.TweenProperty(this, "global_transform", new Transform3D(new Basis(Vector3.Up, yaw), at), 1.1f).SetTrans(Tween.TransitionType.Sine);
        tw.TweenCallback(Callable.From(() => { Freeze = false; Sleeping = false; LinearVelocity = Vector3.Zero; AngularVelocity = Vector3.Zero; }));
        if (!quiet) DeadRecon.UI.Hud.Toast("Hnngh... and over she goes.");
        GD.Print($"[jeep] {Name} pushed back over");
    }
    private ShaderMaterial _glass = null!;
    private readonly List<Node3D> _wipers = new();
    /// <summary>0..1: mud or dust on the windscreen.</summary>
    public float Dirt { get; private set; }
    /// <summary>Tests: a dirty windscreen right now.</summary>
    public void TestDirt(float d) => Dirt = d;
    private float _wipe;
    private Camera3D? _chase;
    private bool _vWas;
    /// <summary>Tests: wheels touching the ground, and the force and brake now.</summary>
    public string Debug => $"wheels on the ground {_wheels.Count(w => w.IsInContact())}/4, engine {EngineForce:0}, brake {Brake:0}, steer {Steering:0.00}, sleeping {Sleeping}";
    private float _checkIn;

    private void Relocate()
    {
        var start = GlobalPosition;
        for (int ring = 1; ring <= 6; ring++)
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.Tau / 8;
                var p = start + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * ring * 3;
                p.Y = World.HeightAt(p.X, p.Z) + .6f;
                if (!Clear(p)) continue;
                GlobalPosition = p; LinearVelocity = Vector3.Zero; AngularVelocity = Vector3.Zero; Sleeping = false;
                GD.Print($"[jeep] was stuck in something: moved {start.DistanceTo(p):0} m");
                return;
            }
    }
}
