using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.Gear;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// Points of interest between the villages: the things you stumble on in the jungle (Tom: "it feels a bit empty").
/// A hilltop shrine, a crashed spotter plane, a burnt-out truck by the road, a smugglers' landing on the river, an
/// abandoned firebase, a hunters' camp. Placed once per world from its name (same world, same places), each where it
/// makes sense; built when you come near, like the villages. Each has a name you learn when you find it, a cache to
/// search once (remembered in the valley's save), sometimes a few soldiers resting there, and rumours that point
/// the way before you've found it.
/// </summary>
public partial class Landmarks : Node3D
{
    public enum Kind { Shrine, Plane, Wreck, Smugglers, Firebase, Hunters }

    /// <summary>A landmark. <paramref name="Lift"/>: metres above (or below) the ground Tom put it in BadWORLD; it's
    /// built as if the ground under it were that much higher (0 for every landmark he hasn't moved).</summary>
    public sealed record Spot(string Id, Kind Kind, string Name, string Line, Vector3 At, float Yaw, int Near, float Lift = 0);

    public static Landmarks? Current { get; private set; }
    public static readonly List<Spot> Spots = new();

    public BakedWorld World = null!;
    public Settlements Towns = null!;
    public Node3D Viewer = null!;
    /// <summary>Make a resting soldier (at, setup); Main knows the wiring. Null: nobody rests anywhere.</summary>
    public Func<Vector3, Action<DeadRecon.AI.Guard>?, DeadRecon.AI.Guard>? Spawn;
    public Action<DeadRecon.AI.Guard>? Despawn;

    private const float BuildDistance = 520, FreeDistance = 700, FindDistance = 35;
    private readonly Dictionary<string, (Node3D Root, List<DeadRecon.AI.Guard> Men)> _built = new();
    private double _since;
    private StandardMaterial3D _stone = null!, _moss = null!, _wood = null!, _tin = null!, _canvas = null!, _crate = null!, _olive = null!, _charred = null!, _rust = null!, _hull = null!;

    // ================================================================= where they are

    /// <summary>Pick the places for this world (once per load; before the trees plant, so their clearings hold).</summary>
    public static void Place(BakedWorld world, Settlements towns)
    {
        Spots.Clear();
        var rng = new RandomNumberGenerator { Seed = (ulong)Region.StableHash(world.Name) * 2654435761UL + 7 };
        float half = world.Half - 250;
        float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
        float H(float x, float z) => world.HeightAt(x, z);
        bool Wet(Vector3 p, int r) { var (gx, gz) = world.ToSample(p.X, p.Z); return world.NearWater((int)gx, (int)gz, r); }
        float Slope(Vector3 p, float r) => MathF.Max(MathF.Abs(H(p.X + r, p.Z) - H(p.X - r, p.Z)), MathF.Abs(H(p.X, p.Z + r) - H(p.X, p.Z - r))) / (2 * r);
        float Rise(Vector3 p, float r)
        {
            float sum = 0;
            for (int k = 0; k < 8; k++) sum += H(p.X + MathF.Cos(k * MathF.Tau / 8) * r, p.Z + MathF.Sin(k * MathF.Tau / 8) * r);
            return H(p.X, p.Z) - sum / 8;
        }
        float FromSites(Vector3 p) => towns.Sites.Count == 0 ? 9999 : towns.Sites.Min(s => Flat(s.Centre - p) - s.Radius);
        bool Spaced(Vector3 p) => Spots.All(s => Flat(s.At - p) > 450);
        Vector3 Random() => new(rng.RandfRange(-half, half), 0, rng.RandfRange(-half, half));

        void Find(Kind kind, int count, Func<Vector3, bool> ok, Func<Vector3>? pick = null)
        {
            int made = 0;
            for (int tries = 0; tries < 4000 && made < count; tries++)
            {
                var p = pick?.Invoke() ?? Random();
                if (Math.Abs(p.X) > half || Math.Abs(p.Z) > half || !Spaced(p) || !ok(p)) continue;
                p.Y = H(p.X, p.Z);
                // Named after the nearest village not already taken by one of its kind.
                var near = towns.Sites.Where(s => s.IsSettlement).OrderBy(s => Flat(s.Centre - p))
                    .FirstOrDefault(s => !Spots.Any(o => o.Kind == kind && o.Near == s.Index)) ?? towns.Sites.Where(s => s.IsSettlement).OrderBy(s => Flat(s.Centre - p)).FirstOrDefault();
                var (name, line) = Describe(kind, near, p, rng);
                Spots.Add(new Spot($"{kind}_{made}", kind, name, line, p, rng.Randf() * MathF.Tau, near?.Index ?? -1));
                made++;
            }
        }
        // Each where it makes sense.
        Find(Kind.Shrine, 3, p => FromSites(p) > 350 && !Wet(p, 6) && Rise(p, 70) > 9 && Slope(p, 6) < .25f && !towns.NearRoad(p.X, p.Z, 40));
        Find(Kind.Firebase, 2, p => FromSites(p) > 450 && !Wet(p, 6) && Rise(p, 60) > 4 && Slope(p, 12) < .15f && !towns.NearRoad(p.X, p.Z, 30));
        Find(Kind.Plane, 2, p => FromSites(p) > 300 && !Wet(p, 4) && Slope(p, 10) < .3f && !towns.NearRoad(p.X, p.Z, 150));
        Find(Kind.Smugglers, 3, p => FromSites(p) > 250 && Wet(p, 9) && !Wet(p, 2) && Slope(p, 6) < .2f && !towns.NearRoad(p.X, p.Z, 60));
        Find(Kind.Hunters, 4, p => FromSites(p) > 300 && !Wet(p, 4) && Slope(p, 6) < .22f && !towns.NearRoad(p.X, p.Z, 60));
        var roads = towns.Roads.Where(r => r.Points.Length > 30).ToList();
        if (roads.Count > 0)
            Find(Kind.Wreck, 4, p => FromSites(p) > 250 && Slope(p, 4) < .25f && !Wet(p, 3) && !towns.NearRoad(p.X, p.Z, 2.5f), () =>
            {
                // Just off a road: a point on one, pushed to its side.
                var road = roads[rng.RandiRange(0, roads.Count - 1)];
                int i = rng.RandiRange(2, road.Points.Length - 3);
                var along = (road.Points[i + 1] - road.Points[i - 1]) with { Y = 0 };
                var side = new Vector3(-along.Z, 0, along.X).Normalized();
                return road.Points[i] + side * (road.Width / 2 + 4) * (rng.Randf() < .5f ? 1 : -1);
            });
        ApplyBadWorld(world);
        foreach (var s in Spots) TreeScatter.Clearings.Add((new Vector2(s.At.X, s.At.Z), s.Kind is Kind.Firebase ? 16 : s.Kind is Kind.Plane ? 13 : 9));
        GD.Print($"[landmarks] {Spots.Count} places: {string.Join(", ", Spots.GroupBy(s => s.Kind).Select(g => $"{g.Count()} {g.Key}"))}");
    }

    /// <summary>
    /// Tom's changes from BadWORLD (before the clearings are made, so trees make room where a landmark now is):
    /// delete a landmark, or move/turn it. Tom's height wins: it's built that far above (or below) the ground there.
    /// </summary>
    private static void ApplyBadWorld(BakedWorld world)
    {
        if (!DeadRecon.BadWorld.BadWorldLink.Active) return;
        for (int k = Spots.Count - 1; k >= 0; k--)
        {
            var s = Spots[k];
            var generated = new Transform3D(new Basis(Vector3.Up, s.Yaw), s.At);
            var r = DeadRecon.BadWorld.BadWorldLink.Resolve(DeadRecon.BadWorld.BadWorldLink.LandmarkId(s.Id), generated, AssetId(s));
            if (r.Outcome == global::BadWorld.Bridge.Outcome.Delete) { Spots.RemoveAt(k); continue; }
            if (r.Outcome != global::BadWorld.Bridge.Outcome.Change) continue;
            var t = DeadRecon.BadWorld.BadWorldLink.ToGodot(r.Xform);
            float ground = world.HeightAt(t.Origin.X, t.Origin.Z);
            Spots[k] = s with { At = t.Origin with { Y = ground }, Yaw = DeadRecon.BadWorld.BadWorldLink.YawOf(t), Lift = t.Origin.Y - ground };
        }
    }

    /// <summary>BadWORLD's asset id for a landmark: each one is built for its own place, so each is its own model.</summary>
    public static string AssetId(Spot s) => DeadRecon.BadWorld.BadWorldLink.LandmarkId(s.Id);

    /// <summary>For the BadWORLD export: the landmark's pieces, in its own space (origin at <see cref="Spot.At"/>,
    /// facing its yaw). The caller frees the node.</summary>
    public Node3D BuildForExport(Spot s)
    {
        var built = Build(s);
        RemoveChild(built);
        var local = new Transform3D(new Basis(Vector3.Up, s.Yaw), s.At).AffineInverse();
        var wrapper = new Node3D { Name = $"Landmark_{s.Id}" };
        built.Transform = local;
        wrapper.AddChild(built);
        return wrapper;
    }

    private static (string Name, string Line) Describe(Kind kind, Settlements.Site? near, Vector3 p, RandomNumberGenerator rng)
    {
        string by = near != null ? near.Name : "nowhere";
        return kind switch
        {
            Kind.Shrine => ($"The shrine above {by}", "Old stones on a hilltop. Somebody still leaves rice here."),
            Kind.Firebase => ($"Old firebase above {by}", "Somebody else's war, long gone. Sandbags, a fallen tower, empty crates. Mostly empty."),
            Kind.Plane => ($"Crashed plane near {by}", "It came down through the trees a long time ago. The jungle is taking it back."),
            Kind.Smugglers => ($"Smugglers' landing near {by}", "A boat pulled up under the trees, crates under a tarp. Whoever owns it isn't far."),
            Kind.Hunters => ($"Hunters' camp by {by}", "A lean-to, a cold fire, a rack for drying meat. They come and go."),
            _ => ($"Burnt-out truck on the {by} road", "An army truck, ambushed and burnt. Not by you. Not recently."),
        };
    }

    public static Spot? Nearest(Vector3 p, float within) => Spots.Where(s => s.At.DistanceTo(p) < within).OrderBy(s => s.At.DistanceTo(p)).FirstOrDefault();

    // ================================================================= building them

    public override void _Ready()
    {
        Current = this;
        StandardMaterial3D M(string tex, float metres, Color tint, float rough, Color fallback)
        {
            var m = Surfaces.Make(tex, metres, tint, rough) ?? new StandardMaterial3D { AlbedoColor = fallback, Roughness = rough };
            TreeScatter.RegisterWet(m);
            return m;
        }
        _stone = M("fieldstone", 1.2f, new Color(.85f, .85f, .8f), .95f, new Color(.45f, .44f, .4f));
        _moss = ResourceLoader.Exists("res://assets/textures/mossy_limestone.png")
            ? new StandardMaterial3D { AlbedoTexture = GD.Load<Texture2D>("res://assets/textures/mossy_limestone.png"), Uv1Triplanar = true, Uv1WorldTriplanar = true, Uv1Scale = Vector3.One / 2.5f, Roughness = .95f }
            : new StandardMaterial3D { AlbedoColor = new Color(.4f, .42f, .35f), Roughness = .95f };
        TreeScatter.RegisterWet(_moss);
        _wood = M("weathered_planks", 1.5f, new Color(.95f, .9f, .84f), .85f, new Color(.4f, .3f, .2f));
        _tin = M("corrugated_tin", 1.5f, Colors.White, .6f, new Color(.5f, .5f, .48f));
        _canvas = M("canvas_tent", 1.5f, new Color(.55f, .6f, .42f), .95f, new Color(.33f, .36f, .22f));
        _crate = M("crate_slats", 1, Colors.White, .9f, new Color(.4f, .33f, .2f));
        _olive = M("olive_paint_metal", 1.2f, Colors.White, .6f, new Color(.28f, .31f, .19f));
        _charred = M("weathered_planks", 1.5f, new Color(.2f, .18f, .16f), .95f, new Color(.16f, .14f, .13f));
        _rust = M("corrugated_tin", 1.2f, new Color(.55f, .35f, .25f), .8f, new Color(.4f, .25f, .15f));
        _hull = M("olive_paint_metal", 2, new Color(.85f, .88f, .8f), .55f, new Color(.5f, .52f, .48f));
    }

    public override void _ExitTree() { if (Current == this) Current = null; }

    public override void _Process(double delta)
    {
        _since += delta;
        if (_since < .5) return;
        _since = 0;
        var me = Viewer.GlobalPosition;
        foreach (var s in Spots)
        {
            float d = new Vector2(s.At.X - me.X, s.At.Z - me.Z).Length();
            if (_built.TryGetValue(s.Id, out var b))
            {
                if (d > FreeDistance && b.Men.All(g => !IsInstanceValid(g) || g.State is DeadRecon.AI.Guard.Mood.Patrol or DeadRecon.AI.Guard.Mood.Dead))
                {
                    foreach (var g in b.Men) if (IsInstanceValid(g)) Despawn?.Invoke(g);
                    b.Root.QueueFree();
                    _built.Remove(s.Id);
                }
            }
            else if (d < BuildDistance) { _built[s.Id] = (Build(s), Rest(s)); break; }   // (one a tick)
            if (d < FindDistance && !Region.HasFound(s.Id))
            {
                Region.Found(s.Id);
                DeadRecon.UI.Hud.Announce(s.Name, s.Line);
            }
        }
    }

    /// <summary>Sometimes soldiers are resting there (an old firebase, the wreck by the road, the shrine with its view).</summary>
    /// <summary>Places soldiers may be resting (a BadWORLD guard post each; the export lists them).</summary>
    public static bool SoldiersRest(Kind k) => k is not (Kind.Hunters or Kind.Smugglers or Kind.Plane);

    private List<DeadRecon.AI.Guard> Rest(Spot s)
    {
        var men = new List<DeadRecon.AI.Guard>();
        if (Spawn == null || !SoldiersRest(s.Kind)) return men;
        // Their spot is a guard post in BadWORLD: Tom can move it, set how many, or have nobody rest here.
        var post = global::BadWorld.Godot.BadWorldMarkers.Resolve(DeadRecon.BadWorld.BadWorldLink.LandmarkPostId(s.Id), DeadRecon.BadWorld.BadWorldLink.At(s.At, s.Yaw),
            DeadRecon.BadWorld.BadWorldLink.GuardPost.Id, DeadRecon.BadWorld.BadWorldLink.Props(("men", 3), ("sentry", false), ("wander", 7f)));
        if (post.Outcome == global::BadWorld.Bridge.Outcome.Delete) return men;
        var centre = post.Transform.Origin;
        if (DeadRecon.Missions.Mission.Current is { Setting: "rest" } m && m.Camp.DistanceTo(s.At) < 40) return men;   // (the operation's patrol is there)
        // A new roll each time you come by, steady for the hour.
        var rng = new RandomNumberGenerator { Seed = (ulong)(Region.StableHash(s.Id) * 31 + (uint)Region.Now) };
        if (rng.Randf() > (s.Kind == Kind.Firebase ? .45f : .3f)) return men;
        int n = rng.RandiRange(2, 3);
        if (post.Outcome == global::BadWorld.Bridge.Outcome.Change) n = post.Int("men", n);
        float wander = post.Float("wander", 7);
        for (int k = 0; k < n; k++)
        {
            var at = centre + new Vector3(MathF.Cos(k * 2.2f + s.Yaw), 0, MathF.Sin(k * 2.2f + s.Yaw)) * (3 + k);
            at.Y = World.HeightAt(at.X, at.Z) + .2f;
            if (post.Outcome == global::BadWorld.Bridge.Outcome.Change) at.Y = MathF.Max(at.Y, centre.Y + .2f);   // (Tom's height wins)
            men.Add(Spawn(at, g => { g.PatrolMin = MathF.Min(2, wander * .3f); g.PatrolMax = MathF.Max(wander, g.PatrolMin + 1); }));
        }
        GD.Print($"[landmarks] {n} soldiers resting at {s.Name}");
        return men;
    }

    private Node3D Build(Spot s)
    {
        var root = new Node3D { Name = $"Landmark_{s.Id}" };
        AddChild(root);
        var body = new StaticBody3D();
        root.AddChild(body);
        var basis = new Basis(Vector3.Up, s.Yaw);
        var rng = new RandomNumberGenerator { Seed = (ulong)Region.StableHash(s.Id) };
        float GroundY(float x, float z) => World.HeightAt(x, z) + s.Lift;   // (lifted where Tom raised it)
        Vector3 G(float x, float z, float up = 0) { var q = s.At + basis * new Vector3(x, 0, z); return q with { Y = GroundY(q.X, q.Z) + up }; }
        void Piece(Mesh mesh, Material mat, Vector3 at, Basis rot, Vector3? solid = null)
        {
            var mi = new MeshInstance3D { Mesh = mesh, MaterialOverride = mat };
            root.AddChild(mi);
            mi.GlobalTransform = new Transform3D(rot, at);
            if (solid is { } size)
            {
                var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = size } };
                body.AddChild(cs);
                cs.GlobalTransform = new Transform3D(rot, at);
            }
        }
        void Box(Material m, Vector3 size, Vector3 at, float yaw = 0, float tilt = 0, bool solid = true) =>
            Piece(new BoxMesh { Size = size }, m, at, basis * new Basis(Vector3.Up, yaw) * new Basis(Vector3.Forward, tilt), solid ? size : null);
        void Cyl(Material m, float r, float h, Vector3 at, Basis rot, bool solid = true) =>
            Piece(new CylinderMesh { TopRadius = r, BottomRadius = r, Height = h }, m, at, rot, solid ? new Vector3(r * 1.6f, h, r * 1.6f) : null);
        Vector3 cache;
        if (Region.HasTaken(s.Id)) Kit.MarkLooted("landmark:" + s.Id);   // searched in an earlier session

        switch (s.Kind)
        {
            case Kind.Shrine:
            {
                // A stepped platform, broken pillars, a little roofed shrine with an offering, fallen stones.
                // The base reaches down to the lowest ground under it (it's on a hilltop: the slope falls away).
                float top = float.MinValue, low = float.MaxValue;
                for (int i = -1; i <= 1; i++) for (int j = -1; j <= 1; j++) { var q = G(i * 4.5f, j * 4.5f); top = MathF.Max(top, q.Y); low = MathF.Min(low, q.Y); }
                float baseH = top - low + .6f;
                var foot = G(0, 0) with { Y = low - .3f };
                Box(_moss, new Vector3(9, baseH, 9), foot + Vector3.Up * baseH / 2);
                float deck = foot.Y + baseH;
                for (int step = 1; step < 3; step++)
                {
                    float w = 9 - step * 2.4f;
                    Box(_stone, new Vector3(w, .5f, w), G(0, 0) with { Y = deck + (step - .5f) * .5f });
                }
                for (int k = 0; k < 6; k++)
                {
                    float a = k * MathF.Tau / 6 + .3f, h = k % 3 == 1 ? .8f : rng.RandfRange(1.4f, 3.2f);
                    Box(_moss, new Vector3(.6f, h, .6f), G(MathF.Cos(a) * 4, MathF.Sin(a) * 4, h / 2 - .1f), a);
                }
                Box(_stone, new Vector3(1.6f, 1.2f, 1.2f), G(0, 0) with { Y = deck + 1 + .6f });
                Piece(new PrismMesh { Size = new Vector3(2.2f, .8f, 1.8f) }, _moss, G(0, 0) with { Y = deck + 2.6f }, basis, null);
                for (int k = 0; k < 5; k++)
                    Box(_moss, new Vector3(rng.RandfRange(.6f, 1.1f), .5f, rng.RandfRange(.5f, .9f)), G(rng.RandfRange(-8, 8), rng.RandfRange(-8, 8), .15f), rng.Randf() * 3, rng.RandfRange(-.3f, .3f));
                cache = G(0, -.9f) with { Y = deck + 1.2f };
                Kit.AddLoot(cache, "Look behind the shrine", kit => Take(s, () =>
                {
                    int got = 0; for (int i = 0; i < 3; i++) if (kit.Add(ItemDef.Supplies, 1, quiet: true)) got++;
                    kit.Add(ItemDef.RiceParcel, 1, quiet: true);
                    return $"An old tin box behind the stones: {got} building supplies, and someone's offering of rice. Sorry, someone.";
                }), key: "landmark:" + s.Id);
                break;
            }
            case Kind.Firebase:
            {
                // A broken ring of sandbags, a collapsed tower, a tin-roofed bunker, scattered crates.
                if (Sandbags.Available)
                    for (int i = 0; i < 10; i++)
                    {
                        if (i is 2 or 6 or 7) continue;   // gaps: it was hit
                        float a0 = i / 10f * MathF.Tau, a1 = (i + 1) / 10f * MathF.Tau;
                        Sandbags.Run(root, G(MathF.Cos(a0) * 12, MathF.Sin(a0) * 12), G(MathF.Cos(a1) * 12, MathF.Sin(a1) * 12), i % 3 == 0 ? 1 : 2, GroundY, (ulong)(i + 41), body);
                    }
                for (int k = 0; k < 4; k++) Box(_wood, new Vector3(.2f, 4.5f, .2f), G(-6 + (k % 2) * 2.2f, -5 + (k / 2) * 2.2f, 2.1f), 0, k == 3 ? .5f : 0);
                Box(_wood, new Vector3(2.6f, .15f, 2.6f), G(-5, -3.4f, .9f), .2f, .6f);
                Box(_tin, new Vector3(3, .08f, 3), G(-4.2f, -2.6f, .5f), .9f, .3f, solid: false);
                Box(_wood, new Vector3(4, 1.4f, 3), G(5, 3, .7f));
                Box(_tin, new Vector3(4.6f, .08f, 3.6f), G(5, 3, 1.45f), 0, .05f, solid: false);
                for (int k = 0; k < 6; k++)
                    Box(_crate, new Vector3(.8f, .5f, .5f), G(rng.RandfRange(-7, 7), rng.RandfRange(-7, 7), .25f), rng.Randf() * 3, k % 2 == 0 ? rng.RandfRange(-1.2f, 1.2f) : 0, solid: false);
                cache = G(5, 1.2f, .5f);
                Kit.AddLoot(cache, "Search the bunker", kit => Take(s, () =>
                {
                    kit.Add(kit.Weapon.AmmoItem, 2, quiet: true);
                    kit.Add(ItemDef.Bandage, 2, quiet: true);
                    int got = 0; for (int i = 0; i < 4; i++) if (kit.Add(ItemDef.Supplies, 1, quiet: true)) got++;
                    return $"Whoever left forgot some things: ammunition for your {kit.Weapon.LowerName}, two dressings, {got} building supplies.";
                }), key: "landmark:" + s.Id);
                break;
            }
            case Kind.Plane:
            {
                // Fuselage nose-down and tilted, a wing torn off, the tail on its own, a path of broken trees.
                var down = basis * new Basis(Vector3.Right, -.18f) * new Basis(Vector3.Forward, .35f) * new Basis(Vector3.Right, MathF.PI / 2);
                Cyl(_hull, .75f, 6.5f, G(0, 0, .6f), down);
                Piece(new SphereMesh { Radius = .75f, Height = 1.2f }, _hull, G(0, 3.4f, .2f), basis, null);
                Box(_hull, new Vector3(5.5f, .12f, 1.3f), G(.4f, .6f, 1.2f), .1f, .3f);
                Box(_hull, new Vector3(4.8f, .12f, 1.2f), G(-6.5f, 1.5f, .3f), .7f, -.2f);
                Box(_hull, new Vector3(.12f, 1.6f, 1.1f), G(1.5f, -7.5f, .8f), .4f, .6f);
                Box(_hull, new Vector3(2.4f, .1f, .8f), G(1.2f, -7.6f, .5f), .4f, .2f, solid: false);
                for (int k = 0; k < 4; k++) Cyl(_wood, .18f, rng.RandfRange(3, 6), G(rng.RandfRange(-2, 2), -10 - k * 4, .25f), basis * new Basis(Vector3.Forward, MathF.PI / 2) * new Basis(Vector3.Up, rng.Randf()), false);
                cache = G(.9f, 1.2f, .7f);
                Kit.AddLoot(cache, "Search the cockpit", kit => Take(s, () =>
                {
                    kit.Add(ItemDef.Bandage, 2, quiet: true);
                    bool light = !kit.AllItems.Any(i => i.Def == ItemDef.Flashlight) && kit.Loadout.Side != "side_flashlight" && kit.Add(ItemDef.Flashlight, 1, quiet: true);
                    return "The pilot's kit, under the seat: two dressings" + (light ? " and a weapon light, still working." : ". His torch is long gone.");
                }), key: "landmark:" + s.Id);
                break;
            }
            case Kind.Wreck:
            {
                // An army truck on its side, burnt black; a wheel off; scattered crates.
                var lying = basis * new Basis(Vector3.Forward, 1.35f);
                Box(_charred, new Vector3(2.3f, 1.6f, 2), G(0, 2.4f, 1.1f), 0, 1.35f);
                Box(_rust, new Vector3(2.4f, 2.2f, 4), G(.1f, -.8f, 1.2f), 0, 1.35f);
                Box(_charred, new Vector3(.4f, 2.2f, 7), G(-1.1f, 0, .5f), 0, 1.35f, solid: false);
                foreach (var (x, z) in new[] { (1.4f, 2.5f), (1.4f, -2.5f) }) Cyl(_charred, .5f, .35f, G(x, z, 1.6f), lying * new Basis(Vector3.Forward, MathF.PI / 2), false);
                Cyl(_charred, .5f, .35f, G(3.5f, 4, .2f), basis * new Basis(Vector3.Right, .1f), false);
                for (int k = 0; k < 4; k++) Box(_crate, new Vector3(.8f, .5f, .5f), G(rng.RandfRange(-3, 4), rng.RandfRange(-5, 5), .25f), rng.Randf() * 3, solid: false);
                cache = G(2.6f, -1.5f, .5f);
                Kit.AddLoot(cache, "Search the wreck", kit => Take(s, () =>
                {
                    kit.Add(kit.Weapon.AmmoItem, 1, quiet: true);
                    int got = 0; for (int i = 0; i < 3; i++) if (kit.Add(ItemDef.Supplies, 1, quiet: true)) got++;
                    return $"One crate didn't burn: a magazine for your {kit.Weapon.LowerName}, {got} building supplies.";
                }), key: "landmark:" + s.Id);
                break;
            }
            case Kind.Smugglers:
            {
                // A long boat pulled up, crates under a tarp, a lean-to.
                var (toWater, edge) = WaterSide(s.At);
                float yaw = MathF.Atan2(toWater.X, toWater.Z);
                var boatBasis = new Basis(Vector3.Up, yaw);
                // A long boat pulled half up the bank, bow toward the water: bottom, two sides, a pointed bow, a bench.
                var hull = s.At + toWater * Math.Max(2, edge - 2.2f);
                hull.Y = GroundY(hull.X, hull.Z) + .12f;
                Vector3 B(float x, float y, float z) => hull + boatBasis * new Vector3(x, y, z);
                Piece(new BoxMesh { Size = new Vector3(1.1f, .08f, 5.2f) }, _wood, B(0, 0, 0), boatBasis, new Vector3(1.2f, .5f, 6));
                foreach (float side in new[] { -.58f, .58f }) Piece(new BoxMesh { Size = new Vector3(.07f, .45f, 5.2f) }, _wood, B(side, .22f, 0), boatBasis * new Basis(Vector3.Forward, side * .25f), null);
                Piece(new PrismMesh { Size = new Vector3(1.2f, .45f, 1.1f) }, _wood, B(0, .22f, 3.1f), boatBasis * new Basis(Vector3.Right, MathF.PI / 2), null);
                Piece(new BoxMesh { Size = new Vector3(1.1f, .06f, .3f) }, _wood, B(0, .3f, -1.2f), boatBasis, null);
                Piece(new BoxMesh { Size = new Vector3(.6f, .35f, .45f) }, _crate, B(0, .25f, .6f), boatBasis, null);
                for (int k = 0; k < 5; k++) Box(_crate, new Vector3(.8f, .5f, .6f), G(-1.5f + (k % 3) * .9f, -1 + (k / 3) * .7f, .25f + (k / 3) * .5f), .05f * k);
                Box(_canvas, new Vector3(3.4f, .04f, 2.4f), G(-.6f, -.6f, 1.15f), .1f, .2f, solid: false);
                foreach (var (x, z) in new[] { (-3f, 2f), (-.4f, 2f) }) Box(_wood, new Vector3(.1f, 2, .1f), G(x, z, 1));
                Box(_canvas, new Vector3(3, .04f, 2.4f), G(-1.7f, 3, 1.3f), 0, .45f, solid: false);
                cache = G(-.6f, -1.6f, .5f);
                Kit.AddLoot(cache, "Help yourself to a crate", kit => Take(s, () =>
                {
                    var pick = new[] { ItemDef.Suppressor, ItemDef.Laser, ItemDef.Compensator }.FirstOrDefault(d => !kit.AllItems.Any(i => i.Def == d) && kit.Loadout.In(d.Slot) != d.Id);
                    bool part = pick != null && kit.Add(pick, 1, quiet: true);
                    kit.Add(ItemDef.RiceParcel, 2, quiet: true);
                    Region.Nudge(Region.Side.Boatmen, -6, "you helped yourself to their cargo");
                    return part ? $"A {pick!.Name.ToLower()} wrapped in oilcloth, and rice. The Boatmen will notice." : "Rice, and nothing you can use. The Boatmen will notice anyway.";
                }), key: "landmark:" + s.Id);
                break;
            }
            default: // Hunters
            {
                // A lean-to, a fire ring, a drying rack, a log to sit on.
                foreach (var (x, z) in new[] { (-1.4f, 0f), (1.4f, 0f) }) Box(_wood, new Vector3(.12f, 1.9f, .12f), G(x, 0, .95f));
                Box(_canvas, new Vector3(3.2f, .04f, 2.4f), G(0, -.9f, 1.25f), 0, 0, solid: false);
                Piece(new BoxMesh { Size = new Vector3(3.2f, .04f, 2.4f) }, _canvas, G(0, -.9f, 1.2f), basis * new Basis(Vector3.Right, .55f), null);
                for (int k = 0; k < 7; k++) { float a = k * MathF.Tau / 7; Box(_stone, new Vector3(.3f, .2f, .25f), G(MathF.Cos(a) * .55f, 2.4f + MathF.Sin(a) * .55f, .08f), a, 0, false); }
                foreach (var x in new[] { -.8f, .8f }) Box(_wood, new Vector3(.08f, 1.6f, .08f), G(x + 2.8f, 2.2f, .8f));
                Box(_wood, new Vector3(1.8f, .06f, .06f), G(2.8f, 2.2f, 1.55f), 0, 0, false);
                Cyl(_wood, .2f, 1.6f, G(-1.8f, 2.6f, .2f), basis * new Basis(Vector3.Forward, MathF.PI / 2));
                cache = G(0, -.4f, .3f);
                Kit.AddLoot(cache, "Look under the lean-to", kit => Take(s, () =>
                {
                    kit.Add(ItemDef.RiceParcel, 1, quiet: true);
                    kit.Add(ItemDef.Bandage, 1, quiet: true);
                    return "Rice wrapped in a leaf and a clean dressing. Hunters look after their own. And, today, you.";
                }), key: "landmark:" + s.Id);
                break;
            }
        }
        return root;
    }

    /// <summary>Which way the nearest water is from a point (for the smugglers' boat).</summary>
    private (Vector3 Dir, float Distance) WaterSide(Vector3 p)
    {
        for (int r = 2; r <= 24; r += 2)
            for (int k = 0; k < 16; k++)
            {
                var d = new Vector3(MathF.Cos(k * MathF.Tau / 16), 0, MathF.Sin(k * MathF.Tau / 16));
                var q = p + d * r;
                var (gx, gz) = World.ToSample(q.X, q.Z);
                if (World.NearWater((int)gx, (int)gz, 0)) return (d, r);
            }
        return (Vector3.Forward, 6);
    }

    private static string Take(Spot s, Func<string> give)
    {
        Region.Took(s.Id);
        return give();
    }
}
