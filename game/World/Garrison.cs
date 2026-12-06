using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.AI;
using DeadRecon.Gear;
using BadWorld.Bridge;
using BadWorld.Godot;
using DeadRecon.BadWorld;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// The army's garrison: the big camp the checkpoints, taxes and convoys come from (Tom: "we're still missing big
/// enemy camps"). One per world, on flat ground beside a road, a fenced compound of about 80 x 60 m: a front and a
/// back gate, four watchtowers (with ladders), two barracks, the officer's headquarters you can walk into, a motor
/// pool with real jeeps, a radio mast, a fuel and ammunition dump, a prison cage, a mess tent, lamps at night.
/// <para>Its men (sixteen when it's full) live in the valley's memory: the ones you kill stay dead, a new man
/// arrives every eight hours you're not watching, and if you clear it the army takes three days to send a new
/// garrison. At night half the men are asleep in the barracks; the towers and gates are always manned.</para>
/// </summary>
public partial class Garrison : Node3D
{
    public static Garrison? Current { get; private set; }
    /// <summary>Where it is (null: no room for one in this world). Picked by <see cref="Place"/> before the trees plant.</summary>
    public static (Vector3 At, float Yaw, string Name, int Near)? Site { get; private set; }

    public BakedWorld World = null!;
    public Node3D Viewer = null!;
    public TerrainStreamer Terrain = null!;
    public DeadRecon.Player.Walker Player = null!;
    /// <summary>Make a soldier (where, sentry, setup); Main knows the wiring.</summary>
    public Func<Vector3, bool, Action<Guard>?, Guard>? Spawn;
    public Action<Guard>? Despawn;

    public const int Full = 16;
    private const float HalfW = 40, HalfD = 30, BuildDistance = 650, ManDistance = 480, FreeDistance = 760;
    private Node3D? _root;
    private readonly List<Guard> _men = new();
    private readonly List<DeadRecon.Vehicles.Jeep> _jeeps = new();
    private readonly List<(OmniLight3D Light, float Energy)> _lamps = new();
    private double _since;
    private bool _wiped;
    private Basis _basis;
    private Vector3 _c;

    // ================================================================= where

    public static void Place(BakedWorld world, Settlements towns)
    {
        Site = null;
        var rng = new RandomNumberGenerator { Seed = (ulong)Region.StableHash(world.Name) * 40503UL + 11 };
        float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
        float H(float x, float z) => world.HeightAt(x, z);
        var town = towns.Sites.Where(s => s.Kind == "town").FirstOrDefault() ?? towns.Sites.FirstOrDefault(s => s.IsSettlement);
        var roads = towns.Roads.Where(r => r.Points.Length > 30).ToList();
        if (town == null || roads.Count == 0) return;
        (Vector3 At, float Yaw)? best = null; float bestScore = float.MaxValue;
        for (int tries = 0; tries < 3000; tries++)
        {
            // Beside a road, facing it, a walk from the market town.
            var road = roads[rng.RandiRange(0, roads.Count - 1)];
            int i = rng.RandiRange(3, road.Points.Length - 4);
            var p0 = road.Points[i];
            float dt = Flat(p0 - town.Centre);
            if (dt < 400 || dt > 3000) continue;
            var along = (road.Points[i + 2] - road.Points[i - 2]) with { Y = 0 };
            if (along.LengthSquared() < .01f) continue;
            var side = new Vector3(-along.Z, 0, along.X).Normalized() * (rng.Randf() < .5f ? 1 : -1);
            var c = p0 + side * (HalfD + road.Width / 2 + 6);
            if (towns.Sites.Any(s => Flat(s.Centre - c) < s.Radius + 260)) continue;
            if (Landmarks.Spots.Any(s => Flat(s.At - c) < 200)) continue;
            // Flat and dry over the whole compound, and no other road through it.
            float yaw = MathF.Atan2(-side.X, -side.Z);   // local +Z (the front gate) faces the road
            var basis = new Basis(Vector3.Up, yaw);
            float lo = float.MaxValue, hi = float.MinValue; bool bad = false;
            for (int x = -2; x <= 2 && !bad; x++)
                for (int z = -2; z <= 2 && !bad; z++)
                {
                    var q = c + basis * new Vector3(x * HalfW / 2, 0, z * HalfD / 2);
                    float h = H(q.X, q.Z); lo = MathF.Min(lo, h); hi = MathF.Max(hi, h);
                    var (gx, gz) = world.ToSample(q.X, q.Z);
                    if (world.NearWater((int)gx, (int)gz, 2) || (z < 1 && towns.RoadAt(q.X, q.Z) > .25f)) bad = true;
                }
            if (bad) continue;
            // The flattest wins (a little preference for a sensible walk from town); foundations take up to ~12 m.
            float score = (hi - lo) + MathF.Abs(dt - 1200) / 500;
            if (hi - lo < 12 && score < bestScore) { bestScore = score; best = (c with { Y = H(c.X, c.Z) }, yaw); }
        }
        if (best is not { } b) { GD.Print("[garrison] no room for one in this world"); return; }
        var near = towns.Sites.Where(s => s.IsSettlement).OrderBy(s => Flat(s.Centre - b.At)).First();
        Site = (b.At, b.Yaw, $"Garrison {near.Name}", near.Index);
        TreeScatter.Clearings.Add((new Vector2(b.At.X, b.At.Z), 56));
        GD.Print($"[garrison] {Site.Value.Name} at {b.At.X:0},{b.At.Z:0}, {Flat(b.At - town.Centre):0} m from {town.Name}");
    }

    /// <summary>Where things are (world space), for operations planned before the compound is built: "desk" (in the
    /// headquarters), "cage", "motorpool", "mast", "gate".</summary>
    public static Vector3 Spot(string what, BakedWorld world)
    {
        if (Site is not { } s) return Vector3.Zero;
        var basis = new Basis(Vector3.Up, s.Yaw);
        Vector3 P(float x, float z, float up) { var q = s.At + basis * new Vector3(x, 0, z); return q with { Y = world.HeightAt(q.X, q.Z) + up }; }
        switch (what)
        {
            case "desk":
            {
                float floor = float.MinValue;
                foreach (var (a, b) in new[] { (-4.5f, -3.25f), (4.5f, -3.25f), (-4.5f, 3.25f), (4.5f, 3.25f), (0f, 0f) }) floor = MathF.Max(floor, P(18 + a, -14 + b, 0).Y + .25f);
                return P(18, -16, 0) with { Y = floor + .95f };
            }
            case "cage": return P(-6, -19.8f, 1);
            case "motorpool": return P(18, 12, .9f);
            case "mast": return P(-32, -22, 1);
            default: return P(0, HalfD + 4, 0);
        }
    }

    // ================================================================= life

    public override void _Ready() => Current = this;
    public override void _ExitTree() { if (Current == this) Current = null; }

    public override void _Process(double delta)
    {
        if (Site is not { } site) return;
        Region.GarrisonWatched = new Vector2(Viewer.GlobalPosition.X - site.At.X, Viewer.GlobalPosition.Z - site.At.Z).Length() < 800;
        float dark = TimeOfDay.Current?.Darkness ?? 0;
        foreach (var (l, e) in _lamps) { l.Visible = dark > .35f; l.LightEnergy = e; }
        _since += delta;
        if (_since < .5) return;
        _since = 0;
        float d = new Vector2(Viewer.GlobalPosition.X - site.At.X, Viewer.GlobalPosition.Z - site.At.Z).Length();
        if (_root == null && d < BuildDistance) Build(site);
        if (_root != null && d < ManDistance && _men.Count == 0 && !_wiped && Region.GarrisonMen > 0) Man();
        if (_men.Count > 0)
        {
            int alive = _men.Count(g => IsInstanceValid(g) && g.State != Guard.Mood.Dead);
            if (alive == 0 && !_wiped) { _wiped = true; Region.GarrisonLost(Region.GarrisonMen); DeadRecon.UI.Hud.Announce(site.Name.ToUpper(), "it's yours. For now."); }
            bool calm = _men.All(g => !IsInstanceValid(g) || g.State is Guard.Mood.Patrol or Guard.Mood.Dead);
            if (d > FreeDistance && calm)
            {
                // Back to numbers: the dead stay dead.
                int dead = _men.Count(g => !IsInstanceValid(g) || g.State == Guard.Mood.Dead);
                if (!_wiped && dead > 0) Region.GarrisonLost(dead);
                foreach (var g in _men) if (IsInstanceValid(g)) Despawn?.Invoke(g);
                _men.Clear();
                _wiped = false;
            }
        }
        if (_root != null && d > FreeDistance + 100 && _men.Count == 0)
        {
            foreach (var j in _jeeps) if (IsInstanceValid(j) && j.GetParent() == _root) j.QueueFree();
            _jeeps.Clear(); _lamps.Clear();
            Ladders.RemoveOwner(this);
            _root.QueueFree(); _root = null;
        }
        if (d < 120 && !Region.HasFound("garrison")) { Region.Found("garrison"); DeadRecon.UI.Hud.Announce(site.Name, "the army's garrison: towers, jeeps, a radio mast, a lot of men"); }
    }

    /// <summary>The men on duty: towers and gates always; the officer by his headquarters; the rest walk the
    /// compound (half of them asleep in the barracks at night).</summary>
    /// <summary>
    /// The compound's guard posts as generated, at full strength: four towers, three gates, the officer, and the yard
    /// (the men walking the compound). For the game and the BadWORLD export (each is a guard-post marker there).
    /// </summary>
    public IEnumerable<(string Post, Vector3 At, bool Sentry, string Role, int Men, float Wander)> Posts()
    {
        if (Site is not { } s) yield break;
        _c = s.At; _basis = new Basis(Vector3.Up, s.Yaw);
        int k = 0;
        foreach (var (x, z) in new[] { (-HalfW + 2, -HalfD + 2), (HalfW - 2, -HalfD + 2), (-HalfW + 2, HalfD - 2), (HalfW - 2, HalfD - 2) })
            yield return ($"tower{k++}", L(x, z, 4.7f), true, "tower", 1, 0);
        yield return ("gate0", L(-5, HalfD + 1.5f), true, "gate", 1, 0);
        yield return ("gate1", L(5, HalfD + 1.5f), true, "gate", 1, 0);
        yield return ("gate2", L(0, -HalfD - 1.5f), true, "gate", 1, 0);
        yield return ("officer", L(18, -8), false, "officer", 1, 8);
        yield return ("yard", L(-0.5f, -3), false, "walk", Full - 8, 32);
    }

    private void Man()
    {
        if (Spawn == null) return;
        int men = Region.GarrisonMen;
        bool night = (TimeOfDay.Current?.Darkness ?? 0) > .5f;
        var posts = new List<(Vector3 At, bool Sentry, string Role)>();
        int yardMen = 0;
        Vector3 yardShift = Vector3.Zero;
        bool yard = false;
        // Each post is a BadWORLD guard-post marker: Tom can move, drop or resize it.
        foreach (var (post, at0, sentry0, role0, men0, wander0) in Posts())
        {
            var m = BadWorldMarkers.Resolve(BadWorldLink.GarrisonPostId(post), BadWorldLink.At(at0), BadWorldLink.GuardPost.Id,
                BadWorldLink.Props(("men", men0), ("sentry", sentry0), ("wander", wander0)));
            if (m.Outcome == Outcome.Delete) continue;
            var at = m.Transform.Origin;
            if (role0 == "walk") { yard = true; yardMen = m.Int("men", men0); yardShift = (at - at0) with { Y = 0 }; continue; }
            // Tom's transform wins, height included (never below the ground). A tower man Tom moved is held at
            // his new spot like any other post; untouched posts are as generated (towers up top, the rest on the ground).
            string role = role0 == "tower" && m.Outcome == Outcome.Change && at.DistanceTo(at0) > .5f ? "post" : role0;
            at.Y = MathF.Max(at.Y, World.HeightAt(at.X, at.Z));
            for (int n = 0; n < m.Int("men", men0); n++)
                posts.Add((n == 0 ? at : at + new Vector3(MathF.Cos(n * 2.1f), 0, MathF.Sin(n * 2.1f)) * 2.5f, n == 0 && m.Bool("sentry", sentry0), role));
        }
        int walkers = yard ? Math.Min(men - posts.Count, yardMen) : 0;
        if (night) walkers = (walkers + 1) / 2;
        for (int k = 0; k < Math.Max(0, walkers); k++)
        {
            var at = L(-14 + (k % 4) * 9, -10 + (k / 4) * 14) + yardShift;
            posts.Add((at with { Y = World.HeightAt(at.X, at.Z) }, false, "walk"));
        }
        foreach (var (at, sentry, role) in posts.Take(men))
        {
            var g = Spawn(at, sentry, x =>
            {
                if (role == "officer") { x.WeaponId = "pistol_4471"; x.Leader = true; x.Name = "Garrison_Officer"; x.PatrolMin = 2; x.PatrolMax = 8; }
                if (role == "walk") { x.PatrolMin = 8; x.PatrolMax = 32; }
                if (role == "tower") x.Home = at;
            });
            if (role == "tower") g.GlobalPosition = at + Vector3.Up * .2f;
            _men.Add(g);
        }
        GD.Print($"[garrison] {_men.Count} men on duty ({men} in the garrison{(night ? ", night: half asleep" : "")})");
    }

    // ================================================================= the compound

    private Vector3 L(float x, float z, float up = 0)
    {
        var q = _c + _basis * new Vector3(x, 0, z);
        return q with { Y = World.HeightAt(q.X, q.Z) + up };
    }

    /// <summary>Model export (--exportmodels, with BakedWorld.Flat): the whole compound at the origin.</summary>
    internal Node3D ExportCompound() { Build((Vector3.Zero, 0, "Garrison", 0)); var r = _root!; _root = null; return r; }

    private void Build((Vector3 At, float Yaw, string Name, int Near) site)
    {
        _c = site.At; _basis = new Basis(Vector3.Up, site.Yaw);
        _root = new Node3D { Name = "Garrison" };
        AddChild(_root);
        var body = new StaticBody3D();
        _root.AddChild(body);
        var rng = new RandomNumberGenerator { Seed = 7331 };
        StandardMaterial3D M(string tex, float m, Color tint, float rough, Color fallback)
        {
            var mat = Surfaces.Make(tex, m, tint, rough) ?? new StandardMaterial3D { AlbedoColor = fallback, Roughness = rough };
            TreeScatter.RegisterWet(mat);
            return mat;
        }
        var wood = M("weathered_planks", 1.5f, new Color(.95f, .9f, .84f), .85f, new Color(.4f, .3f, .2f));
        var tin = M("corrugated_tin", 1.5f, Colors.White, .6f, new Color(.5f, .5f, .48f));
        var canvas = M("canvas_tent", 1.5f, new Color(.55f, .6f, .42f), .95f, new Color(.33f, .36f, .22f));
        var crate = M("crate_slats", 1, Colors.White, .9f, new Color(.4f, .33f, .2f));
        var olive = M("olive_paint_metal", 1.2f, Colors.White, .6f, new Color(.28f, .31f, .19f));
        var bamboo = M("rough_bamboo_poles", 1.5f, Colors.White, .9f, new Color(.62f, .55f, .32f));
        var wire = new StandardMaterial3D { AlbedoColor = new Color(.25f, .24f, .22f), Metallic = .6f, Roughness = .5f };
        var white = new StandardMaterial3D { AlbedoColor = new Color(.85f, .84f, .8f) };
        var red = new StandardMaterial3D { AlbedoColor = new Color(.62f, .12f, .1f) };

        void Piece(Mesh mesh, Material mat, Vector3 at, Basis rot, Vector3? solid)
        {
            var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat };
            _root!.AddChild(mi);
            mi.GlobalTransform = new Transform3D(rot, at);
            if (solid is { } size)
            {
                var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = size } };
                body.AddChild(cs);
                cs.GlobalTransform = new Transform3D(rot, at);
            }
        }
        void Box(Material m, Vector3 size, Vector3 at, float yaw = 0, bool solid = true) =>
            Piece(new BoxMesh { Size = size }, m, at, _basis * new Basis(Vector3.Up, yaw), solid ? size : null);
        // A building on uneven ground: a plank floor on a base that reaches down to the lowest corner.
        float Floor(float x, float z, float w, float d)
        {
            float hi = float.MinValue, lo = float.MaxValue;
            foreach (var (a, b) in new[] { (-w / 2, -d / 2), (w / 2, -d / 2), (-w / 2, d / 2), (w / 2, d / 2), (0f, 0f) })
            { float h = L(x + a, z + b).Y; hi = MathF.Max(hi, h); lo = MathF.Min(lo, h); }
            float top = hi + .25f, h2 = top - lo + .3f;
            Box(wood, new Vector3(w, h2, d), L(x, z) with { Y = top - h2 / 2 });
            return top;
        }
        // A hut: walls (a door gap in the front when it's open), a tin roof.
        void Hut(float x, float z, float w, float d, float wallH, bool door)
        {
            float f = Floor(x, z, w, d);
            Vector3 P(float a, float b, float up) => (_c + _basis * new Vector3(x + a, 0, z + b)) with { Y = f + up };
            Box(wood, new Vector3(w, wallH, .15f), P(0, -d / 2, wallH / 2));
            Box(wood, new Vector3(.15f, wallH, d), P(-w / 2, 0, wallH / 2));
            Box(wood, new Vector3(.15f, wallH, d), P(w / 2, 0, wallH / 2));
            if (door)
            {
                float side = (w - 1.4f) / 2;
                Box(wood, new Vector3(side, wallH, .15f), P(-w / 2 + side / 2, d / 2, wallH / 2));
                Box(wood, new Vector3(side, wallH, .15f), P(w / 2 - side / 2, d / 2, wallH / 2));
                Box(wood, new Vector3(1.4f, wallH - 2.1f, .15f), P(0, d / 2, 2.1f + (wallH - 2.1f) / 2));
            }
            else Box(wood, new Vector3(w, wallH, .15f), P(0, d / 2, wallH / 2));
            Piece(new PrismMesh { Size = new Vector3(d + .8f, .9f, w + .6f) }, tin, P(0, 0, wallH + .45f), _basis * new Basis(Vector3.Up, MathF.PI / 2), new Vector3(w + .6f, .9f, d + .8f));
        }
        void Lamp(Vector3 at)
        {
            Box(wood, new Vector3(.12f, 3.2f, .12f), at + Vector3.Up * 1.6f, 0, false);
            Box(new StandardMaterial3D { AlbedoColor = new Color(1, .85f, .5f), EmissionEnabled = true, Emission = new Color(1, .7f, .35f), EmissionEnergyMultiplier = 2 },
                new Vector3(.25f, .3f, .25f), at + Vector3.Up * 3.1f, 0, false);
            var l = new OmniLight3D { LightColor = new Color(1, .75f, .45f), OmniRange = 14, ShadowEnabled = false, Visible = false };
            _root!.AddChild(l);
            l.GlobalPosition = at + Vector3.Up * 3;
            _lamps.Add((l, 1.6f));
        }

        // The fence: posts every 4 m, three strands of wire; gaps for the gates.
        var corners = new[] { new Vector2(-HalfW, -HalfD), new Vector2(HalfW, -HalfD), new Vector2(HalfW, HalfD), new Vector2(-HalfW, HalfD) };
        for (int e = 0; e < 4; e++)
        {
            var a = corners[e]; var b = corners[(e + 1) % 4];
            float len = (b - a).Length(); var dir = (b - a) / len;
            int posts = (int)(len / 4);
            for (int k = 0; k <= posts; k++)
            {
                var p = a + dir * (len * k / posts);
                bool frontGap = MathF.Abs(p.Y - HalfD) < .1f && MathF.Abs(p.X) < 5;
                bool backGap = MathF.Abs(p.Y + HalfD) < .1f && MathF.Abs(p.X) < 2.5f;
                if (frontGap || backGap) continue;
                Box(wood, new Vector3(.14f, 2.2f, .14f), L(p.X, p.Y, 1.1f), 0, false);
                if (k == posts) continue;
                var q = a + dir * (len * (k + 1) / posts);
                if ((MathF.Abs(q.Y - HalfD) < .1f && MathF.Abs(q.X) < 5) || (MathF.Abs(q.Y + HalfD) < .1f && MathF.Abs(q.X) < 2.5f)) continue;
                var mid = (p + q) / 2;
                float yaw = MathF.Atan2(-(q - p).Y, (q - p).X);
                for (int s = 0; s < 3; s++) Box(wire, new Vector3(len / posts, .02f, .02f), L(mid.X, mid.Y, .6f + s * .6f), yaw, false);
                var wall = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(len / posts, 2, .2f) } };
                body.AddChild(wall);
                wall.GlobalTransform = new Transform3D(_basis * new Basis(Vector3.Up, yaw), L(mid.X, mid.Y, 1));
            }
        }
        // The front gate: sandbags either side, a striped barrier, a little guard box.
        if (Sandbags.Available)
            foreach (float sx in new[] { -1f, 1f })
                Sandbags.Run(_root, L(sx * 5.5f, HalfD + 3), L(sx * 10, HalfD + 3), 2, World.HeightAt, (ulong)(sx > 0 ? 71 : 72), body);
        for (int i = 0; i < 8; i++) Box(i % 2 == 0 ? red : white, new Vector3(1.1f, .1f, .1f), L(-4.4f + i * 1.1f + .55f, HalfD + .6f, 1.05f), 0, false);
        foreach (float sx in new[] { -1f, 1f }) Box(wood, new Vector3(.2f, 1.2f, .2f), L(sx * 4.8f, HalfD + .6f, .6f));
        Box(wood, new Vector3(1.6f, 2.3f, 1.6f), L(-7.5f, HalfD - 1.5f, 1.15f));
        Box(tin, new Vector3(2, .08f, 2), L(-7.5f, HalfD - 1.5f, 2.4f), 0, false);

        // Four watchtowers, each with a ladder.
        foreach (var (x, z) in new[] { (-HalfW + 2, -HalfD + 2), (HalfW - 2, -HalfD + 2), (-HalfW + 2, HalfD - 2), (HalfW - 2, HalfD - 2) })
        {
            float deck = L(x, z).Y + 4.5f;
            foreach (var (a, b) in new[] { (-1.2f, -1.2f), (1.2f, -1.2f), (-1.2f, 1.2f), (1.2f, 1.2f) })
            {
                var leg = L(x + a, z + b);
                float g = leg.Y - .3f;
                Box(wood, new Vector3(.18f, deck - g + 1.2f, .18f), leg with { Y = (g + deck + 1.2f) / 2 });
            }
            Box(wood, new Vector3(2.8f, .14f, 2.8f), L(x, z) with { Y = deck });
            foreach (var (a, b, w2, d2) in new[] { (0f, -1.35f, 2.8f, .08f), (0f, 1.35f, 2.8f, .08f), (-1.35f, 0f, .08f, 2.8f) })
                Box(wood, new Vector3(w2, 1, d2), L(x + a, z + b) with { Y = deck + .5f });
            Piece(new PrismMesh { Size = new Vector3(3.4f, .8f, 3.4f) }, tin, L(x, z) with { Y = deck + 2.3f }, _basis, null);
            // The ladder on the open side (the inward side of the compound).
            float inward = x < 0 ? 1 : -1;
            var foot = L(x + inward * 1.55f, z);
            var outward = _basis * new Vector3(inward, 0, 0);
            Box(wood, new Vector3(.08f, deck - foot.Y, .6f), foot with { Y = (foot.Y + deck) / 2 } + outward * 0, 0, false);
            Ladders.Add(foot, foot with { Y = deck + .06f }, outward, this);
        }

        // Inside: two barracks, the HQ you can enter, a motor pool, a mess tent, the dump, the mast, a cage.
        Hut(-22, -14, 14, 6, 2.6f, door: false);
        Hut(-22, 2, 14, 6, 2.6f, door: false);
        Hut(18, -14, 9, 6.5f, 2.6f, door: true);
        float hq = L(18, -14).Y;
        float hqFloor = MathF.Max(hq, L(18 + 4.5f, -14 - 3.2f).Y) + .25f;
        foreach (var (a, b) in new[] { (-4.5f, -3.25f), (4.5f, -3.25f), (-4.5f, 3.25f), (4.5f, 3.25f), (0f, 0f) }) hqFloor = MathF.Max(hqFloor, L(18 + a, -14 + b).Y + .25f);
        Vector3 HQ(float a, float b, float up) => (_c + _basis * new Vector3(18 + a, 0, -14 + b)) with { Y = hqFloor + up };
        Box(wood, new Vector3(2, .1f, 1), HQ(0, -2, .78f));
        foreach (var (a, b) in new[] { (-.9f, -2.4f), (.9f, -2.4f), (-.9f, -1.6f), (.9f, -1.6f) }) Box(wood, new Vector3(.08f, .78f, .08f), HQ(a, b, .39f), 0, false);
        Box(olive, new Vector3(.5f, .3f, .3f), HQ(-.5f, -2.1f, 1), 0, false);
        Box(white, new Vector3(.3f, .02f, .4f), HQ(.4f, -2, .84f), .3f, false);
        Box(crate, new Vector3(1.2f, .8f, .6f), HQ(3.4f, -2.6f, .4f));
        Lamp(L(18, -7));

        // Motor pool: an open shed, two jeeps (real ones: you can take one).
        foreach (var (a, b) in new[] { (-6f, -3.5f), (6f, -3.5f), (-6f, 3.5f), (6f, 3.5f), (0f, -3.5f), (0f, 3.5f) })
            Box(wood, new Vector3(.2f, 3.2f, .2f), L(18 + a, 12 + b, 1.6f));
        Box(tin, new Vector3(13, .08f, 8), L(18, 12, 3.25f), 0, false);
        if (Region.Grounded)
            foreach (var a in new[] { -3f, 3f })
            {
                // Burnt: black hulks where the jeeps stood.
                var charred = new StandardMaterial3D { AlbedoColor = new Color(.12f, .11f, .1f), Roughness = 1 };
                Box(charred, new Vector3(1.7f, .9f, 3.4f), L(18 + a, 12, .55f), .1f);
                Box(charred, new Vector3(1.5f, .5f, 1.2f), L(18 + a, 12.4f, 1.25f), .1f, false);
            }
        else foreach (var (a, yaw) in new[] { (-3f, 0f), (3f, 0f) })
        {
            var jeep = new DeadRecon.Vehicles.Jeep { Player = Player, World = World, Terrain = Terrain, Name = "GarrisonJeep" };
            _root.AddChild(jeep);
            jeep.PlaceAt(L(18 + a, 12), site.Yaw + MathF.PI + yaw);
            _jeeps.Add(jeep);
        }
        for (int k = 0; k < 4; k++) Piece(new CylinderMesh { TopRadius = .3f, BottomRadius = .3f, Height = .9f }, olive, L(24.5f, 8 + k * .7f, .45f), _basis, new Vector3(.5f, .9f, .5f));

        // Mess tent with a table.
        Piece(new PrismMesh { Size = new Vector3(5, 2.4f, 7) }, canvas, L(0, 2, 1.2f), _basis, null);
        Box(wood, new Vector3(1, .08f, 4), L(0, 2, .78f), 0, false);
        Lamp(L(4, 6));

        // The dump: fuel drums and ammunition crates behind sandbags.
        if (Sandbags.Available) Sandbags.Run(_root, L(28, -2), L(36, -2), 1, World.HeightAt, 73, body);
        for (int k = 0; k < 6; k++) Piece(new CylinderMesh { TopRadius = .3f, BottomRadius = .3f, Height = .9f }, olive, L(29 + (k % 3) * .7f, -5 - (k / 3) * .7f, .45f), _basis, null);
        for (int k = 0; k < 5; k++) Box(crate, new Vector3(.9f, .5f, .55f), L(33.5f, -4 - k * .6f, .25f + (k % 2) * .5f), rng.RandfRange(-.1f, .1f));

        // The radio mast, with guy wires.
        var mast = L(-32, -22);
        if (Region.MastDown) { Piece(new BoxMesh { Size = new Vector3(.25f, 12, .25f) }, olive, mast + _basis * new Vector3(0, .3f, 6), _basis * new Basis(Vector3.Right, MathF.PI / 2), null); }
        else Box(olive, new Vector3(.25f, 12, .25f), mast + Vector3.Up * 6);
        if (!Region.MastDown) foreach (var (a, b) in new[] { (5f, 0f), (-5f, 0f), (0f, 5f), (0f, -5f) })
        {
            var anchor = L(-32 + a, -22 + b);
            var top = mast + Vector3.Up * 11;
            var mid = (anchor + top) / 2;
            var dir = (top - anchor).Normalized();
            var rot = new Basis(new Quaternion(Vector3.Up, dir));
            Piece(new CylinderMesh { TopRadius = .012f, BottomRadius = .012f, Height = (top - anchor).Length() }, wire, mid, rot, null);
        }

        // The cage (empty, for now) and the generator.
        for (int k = 0; k < 7; k++)
            foreach (var (a, b) in new[] { (-1.1f + k * .37f, -1.1f), (-1.1f + k * .37f, 1.1f), (-1.1f, -1.1f + k * .37f), (1.1f, -1.1f + k * .37f) })
                Box(bamboo, new Vector3(.08f, 2, .08f), L(-6 + a, -22 + b, 1), 0, false);
        Box(bamboo, new Vector3(2.4f, .1f, 2.4f), L(-6, -22, 2));
        var cs2 = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(2.3f, 2, 2.3f) } };
        body.AddChild(cs2); cs2.GlobalTransform = new Transform3D(_basis, L(-6, -22, 1));
        Box(olive, new Vector3(1.2f, .8f, .7f), L(-30, 10, .4f));
        Lamp(L(-12, -6)); Lamp(L(-6, HalfD - 4));

        // What's worth taking: the officer's desk, the armoury crate, the stores.
        Kit.AddLoot(HQ(0, -2, 1), "Go through the officer's desk", kit => Took("desk", () =>
        {
            int got = 0; for (int i = 0; i < 5; i++) if (kit.Add(ItemDef.Supplies, 1, quiet: true)) got++;
            Region.Nudge(Region.Side.HQ, 6, "you read the garrison's duty roster");
            return $"The duty roster, the guard rota, a requisition for peaches. HQ will love it. And {got} building supplies' worth of their stores.";
        }), key: "garrison:desk");
        Kit.AddLoot(HQ(3.4f, -2.6f, .8f), "Open the armoury crate", kit => Took("armoury", () =>
        {
            kit.Add(kit.Weapon.AmmoItem, 2, quiet: true);
            if (ItemDef.All.TryGetValue("mag_pistol15", out var pm)) kit.Add(pm, 2, quiet: true);
            var part = new[] { ItemDef.OpticScope, ItemDef.Suppressor, ItemDef.Foregrip }.FirstOrDefault(d => !kit.AllItems.Any(i => i.Def == d));
            bool got = part != null && kit.Add(part, 1, quiet: true);
            return $"Ammunition for your {kit.Weapon.LowerName}, pistol magazines" + (got ? $", and a {part!.Name.ToLower()} still in its grease." : ".");
        }), key: "garrison:armoury");
        Kit.AddLoot(L(33.5f, -6.5f, .6f), "Help yourself to their stores", kit => Took("stores", () =>
        {
            int got = 0; for (int i = 0; i < 6; i++) if (kit.Add(ItemDef.Supplies, 1, quiet: true)) got++;
            kit.Add(ItemDef.Bandage, 2, quiet: true);
            return $"{got} building supplies and two dressings. They had plenty.";
        }), key: "garrison:stores");
        foreach (var k in new[] { "desk", "armoury", "stores" }) if (Region.HasTaken("garrison:" + k)) Kit.MarkLooted("garrison:" + k);
        GD.Print($"[garrison] built {site.Name}");
    }

    private static string Took(string what, Func<string> give) { Region.Took("garrison:" + what); return give(); }

    /// <summary>An operation's charge went off: the jeeps burn (motor pool) or the mast comes down.</summary>
    public void Blow(string what)
    {
        if (_root == null) return;
        if (what == "motorpool")
            foreach (var j in _jeeps.Where(IsInstanceValid))
            {
                foreach (var mi in DeadRecon.Gear.RifleBuilder.FindAll<MeshInstance3D>(j))
                    mi.MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(.1f, .09f, .08f), Roughness = 1 };
                j.SetMeta("burnt", true);
            }
        if (what == "mast")
            foreach (var mi in _root.GetChildren().OfType<MeshInstance3D>().Where(m => m.Mesh is BoxMesh { Size.Y: > 11 }))
            {
                var t = mi.GlobalTransform;
                var foot = t.Origin - Vector3.Up * 6;
                mi.GlobalTransform = new Transform3D(_basis * new Basis(Vector3.Right, MathF.PI / 2 - .08f), foot + _basis * new Vector3(0, .4f, 6));
            }
    }

    /// <summary>Tests: everyone on duty now.</summary>
    public IReadOnlyList<Guard> TestMan() { if (_men.Count == 0) Man(); return _men; }
}
