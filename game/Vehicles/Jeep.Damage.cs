using System;
using System.Linq;
using DeadRecon.Combat;
using Godot;

namespace DeadRecon.Vehicles;

/// <summary>
/// Shooting a jeep (docs/VEHICLES_PLAN.md, phase 2): where the bullet lands decides what breaks. A tyre: it goes flat
/// (the jeep sags on that corner, grips badly and pulls). The engine (the front): it smokes, then dies. Keep shooting a
/// dead engine and it catches fire; a burning jeep goes up after a few seconds, hurting anyone close.
/// </summary>
public partial class Jeep : IDamageable
{
    public float EngineHealth { get; private set; } = 100;
    public bool Burning { get; private set; }
    public bool Wrecked { get; private set; }
    public bool EngineDead => EngineHealth <= 0 || Wrecked;
    private readonly bool[] _flat = new bool[4];
    private CpuParticles3D? _smoke, _fire;
    private float _burnLeft;

    public void TakeHit(float damage, Vector3 at, Vector3 from)
    {
        if (Wrecked) return;
        var local = ToLocal(at);
        Effects.Impact(this, at, (from - at).Normalized());
        // A tyre?
        for (int k = 0; k < _wheels.Count; k++)
        {
            if (_flat[k] || local.DistanceTo(_wheels[k].Position) > .48f) continue;
            _flat[k] = true;
            var w = _wheels[k];
            w.WheelFrictionSlip *= .35f; w.WheelRadius = .29f;     // flat: sags on the rim, slides
            w.GetChild<Node3D>(0).Scale = new Vector3(1, .78f, .78f);
            Hearing.Make(at, 30, this);
            GD.Print($"[jeep] tyre {k} shot out");
            if (Driving == this) DeadRecon.UI.Hud.Toast("A tyre's gone. She pulls like a mule.");
            return;
        }
        // The engine sits in the front (+Z).
        if (local.Z > .55f && local.Y < 1.3f)
        {
            EngineHealth -= damage;
            if (EngineHealth < 50 && _smoke == null) _smoke = Plume(new Color(.25f, .24f, .23f, .55f), 1.6f, false);
            if (EngineHealth <= 0 && EngineHealth + damage > 0)
            {
                GD.Print("[jeep] engine dead");
                if (Driving == this) DeadRecon.UI.Hud.Toast("The engine coughs, rattles and dies. You're walking.");
            }
            if (EngineHealth < -60 && !Burning) { Burning = true; _burnLeft = 9; _fire = Plume(new Color(1, .55f, .2f, .8f), 1.2f, true); GD.Print("[jeep] on fire"); if (Driving == this) DeadRecon.UI.Hud.Toast("FIRE! Get out! GET OUT!"); }
            return;
        }
        EngineHealth -= damage * .15f;   // bodywork: holes, mostly
    }

    private CpuParticles3D Plume(Color c, float size, bool fire)
    {
        var p = new CpuParticles3D
        {
            Amount = fire ? 40 : 30, Lifetime = fire ? 1 : 3, Direction = Vector3.Up, Spread = 18, InitialVelocityMin = 1, InitialVelocityMax = 2.4f,
            Gravity = new Vector3(0, fire ? 1.5f : .4f, 0), ScaleAmountMin = size * .5f, ScaleAmountMax = size, Mesh = new QuadMesh { Size = new Vector2(1, 1) },
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = c, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles, BlendMode = fire ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
                AlbedoTexture = new GradientTexture2D { Gradient = new Gradient { Colors = new[] { new Color(1, 1, 1, 1), new Color(1, 1, 1, 0) }, Offsets = new[] { 0f, 1f } }, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(.5f, .5f), FillTo = new Vector2(1, .5f) },
            },
            Position = new Vector3(0, 1.1f, 1.2f),   // the bonnet
        };
        AddChild(p);
        if (fire) { var light = new OmniLight3D { LightColor = new Color(1, .55f, .25f), LightEnergy = 2.5f, OmniRange = 10, Position = new Vector3(0, 1.4f, 1.2f) }; AddChild(light); }
        return p;
    }

    /// <summary>Burning: a few seconds, then it goes up. Everything within 6 m gets hurt; what's left is a black shell.</summary>
    private void DamageTick(float dt)
    {
        if (!Burning || Wrecked) return;
        _burnLeft -= dt;
        if (_burnLeft > 0) return;
        Wrecked = true;
        if (Driving == this) GetOut();
        var at = GlobalPosition + Vector3.Up;
        var flash = new OmniLight3D { LightColor = new Color(1, .7f, .35f), LightEnergy = 14, OmniRange = 30 };
        GetTree().CurrentScene.AddChild(flash); flash.GlobalPosition = at + Vector3.Up * 2;
        var tw = flash.CreateTween(); tw.TweenProperty(flash, "light_energy", 0f, .8f); tw.TweenCallback(Callable.From(flash.QueueFree));
        var boom = new AudioStreamPlayer3D { Stream = Effects.Gunshot(), UnitSize = 50, MaxDistance = 1500, VolumeDb = 10, PitchScale = .4f, Bus = "Effects" };
        AddChild(boom); boom.Play();
        Hearing.Make(at, 500, this);
        if (Player.GlobalPosition.DistanceTo(at) < 6) Player.TakeHit(Player.GlobalPosition.DistanceTo(at) < 3 ? 90 : 40, Player.Chest, at);
        foreach (var g in DeadRecon.AI.Guard.All.ToList()) if (g.State != DeadRecon.AI.Guard.Mood.Dead && g.GlobalPosition.DistanceTo(at) < 6) g.TakeHit(200, g.GlobalPosition + Vector3.Up, at);
        foreach (var r in Riders.ToList()) Unseat(r);
        ApplyCentralImpulse(Vector3.Up * 4000);
        // A burnt-out shell.
        var burnt = new StandardMaterial3D { AlbedoColor = new Color(.08f, .07f, .06f), Roughness = 1 };
        foreach (var mi in GetNode("Model").GetChildren().OfType<MeshInstance3D>()) mi.MaterialOverride = burnt;
        if (_smoke == null) _smoke = Plume(new Color(.12f, .11f, .1f, .6f), 2.2f, false);
        GD.Print("[jeep] blew up");
    }
}
