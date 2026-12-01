using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.AI;
using DeadRecon.Gear;
using DeadRecon.Player;
using DeadRecon.UI;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// The Boatmen (docs/LIVING_WORLD_PLAN.md, step 4): river traders who like whoever is good for business. A landing
/// (a jetty, a hut, crates) on the river near each town or village that has one, a captain at each who trades and
/// gives rides, and long boats running between the landings on the same river network. Their standing with you
/// (the valley's "Boatmen" side) sets the prices; at hostile they won't deal with you at all.
/// <para>Rivers come from river_lines.json (RiverRibbons.Lines): lines whose end meets another's start are one
/// network. Boats follow the centre line at the water's surface.</para>
/// </summary>
public partial class Boatmen : Node3D
{
    public static Boatmen? Current { get; private set; }
    public BakedWorld World = null!;
    public Settlements Towns = null!;
    public Walker Player = null!;

    public sealed class Dock
    {
        public string Name = "";
        public int Site, Line, Index, Net;
        public Vector3 Water, Bank, Captain;
        public float Yaw;
    }
    public static readonly List<Dock> Docks = new();

    private List<RiverRibbons.Line> _lines = new();
    private int[] _net = Array.Empty<int>();
    private readonly List<(int A, int Ai, int B, int Bi)> _joins = new();
    private readonly Dictionary<Dock, (Node3D Root, SoldierBody? Captain)> _built = new();
    private readonly List<Boat> _boats = new();
    private Material _wood = null!, _tin = null!, _canvas = null!, _crate = null!, _boatWood = null!, _boatCanvas = null!;
    private List<string> _faces = new();
    private double _since;

    // Talking
    private Dock? _talking;
    private string _page = "main";
    private bool _fWas;
    private readonly bool[] _keyWas = new bool[9];

    // Riding
    private Boat? _riding;
    private Node3D? _seat;

    public override void _Ready()
    {
        Current = this;
        _lines = RiverRibbons.Lines;
        Material M(string tex, float m, Color tint, Color fallback) => (Material?)Surfaces.Make(tex, m, tint, .85f) ?? new StandardMaterial3D { AlbedoColor = fallback };
        _wood = M("weathered_planks", 1.5f, new Color(.9f, .85f, .78f), new Color(.4f, .3f, .2f));
        _tin = M("corrugated_tin", 1.5f, Colors.White, new Color(.5f, .5f, .48f));
        _canvas = M("canvas_tent", 1.5f, new Color(.62f, .55f, .4f), new Color(.45f, .4f, .3f));
        _crate = M("crate_slats", 1, Colors.White, new Color(.4f, .33f, .2f));
        // Boats move: their textures are mapped in the boat's own space, or the grain would slide over the hull (Tom).
        Material Local(Material m) { if (m is not StandardMaterial3D sm) return m; var c = (StandardMaterial3D)sm.Duplicate(); c.Uv1WorldTriplanar = false; return c; }
        _boatWood = Local(_wood); _boatCanvas = Local(_canvas);
        _faces = SoldierBody.Catalogue("res://assets/villagers/blocky").Where(f => !f.Contains("headman")).ToList();
        Networks();
        PlaceDocks();
        // Room for the jetty, the hut and the crates: no mangrove through the planks.
        foreach (var d in Docks) TreeScatter.Current?.ClearArea(new Vector2(d.Bank.X, d.Bank.Z), 11);
        // Trade boats: two per network with two landings or more, shuttling between them.
        foreach (var net in Docks.GroupBy(d => d.Net).Where(g => g.Count() >= 2))
        {
            var list = net.ToList();
            for (int k = 0; k < 2; k++)
            {
                var b = new Boat(this, $"Trade boat {_boats.Count + 1}") { Stops = list, Next = (k + 1) % list.Count };
                b.Path = Route(list[k], list[(k + 1) % list.Count]);
                b.At = k * .5f * b.Path.GetBakedLength();
                _boats.Add(b);
            }
        }
        GD.Print($"[boatmen] {Docks.Count} landings ({string.Join(", ", Docks.Select(d => d.Name))}), {_boats.Count} trade boats");
    }

    public override void _ExitTree() { if (Current == this) Current = null; Docks.Clear(); }

    // ================================================================= the rivers as networks

    private void Networks()
    {
        int n = _lines.Count;
        _net = Enumerable.Range(0, n).ToArray();
        int Find(int x) { while (_net[x] != x) x = _net[x] = _net[_net[x]]; return x; }
        for (int a = 0; a < n; a++)
            for (int b = 0; b < n; b++)
            {
                if (a == b) continue;
                var A = _lines[a]; var B = _lines[b];
                // A's end meets B (its start or anywhere along it: a tributary joining).
                float ex = A.X[^1], ez = A.Z[^1];
                int best = -1; float bd = 12;
                for (int i = 0; i < B.X.Length; i++) { float d = new Vector2(B.X[i] - ex, B.Z[i] - ez).Length(); if (d < bd) { bd = d; best = i; } }
                if (best < 0) continue;
                _joins.Add((a, A.X.Length - 1, b, best));
                _net[Find(a)] = Find(b);
            }
        for (int i = 0; i < n; i++) _net[i] = Find(i);
    }

    private void PlaceDocks()
    {
        Docks.Clear();
        if (_lines.Count == 0) return;
        foreach (var site in Towns.Sites.Where(s => s.Kind is "town" or "village"))
        {
            // The nearest wide, not-a-ford stretch of river within 250 m of the settlement's edge.
            (int L, int I, float D) best = (-1, -1, 1e9f);
            for (int l = 0; l < _lines.Count; l++)
            {
                var L = _lines[l];
                for (int i = 20; i < L.X.Length - 20; i += 2)
                {
                    if (L.W[i] < 8 || L.D[i] < 1) continue;
                    float d = new Vector2(L.X[i] - site.Centre.X, L.Z[i] - site.Centre.Z).Length() - site.Radius;
                    if (d < best.D && d > 25) best = (l, i, d);
                }
            }
            if (best.L < 0 || best.D > 250) continue;
            var line = _lines[best.L];
            int k = best.I;
            var along = new Vector2(line.X[k + 2] - line.X[k - 2], line.Z[k + 2] - line.Z[k - 2]).Normalized();
            var side = new Vector2(-along.Y, along.X);
            var toTown = new Vector2(site.Centre.X - line.X[k], site.Centre.Z - line.Z[k]);
            if (side.Dot(toTown) < 0) side = -side;
            float hw = line.W[k] / 2;
            var water = new Vector3(line.X[k] + side.X * hw * .35f, line.S[k], line.Z[k] + side.Y * hw * .35f);
            var bank = new Vector3(line.X[k] + side.X * (hw + 3), 0, line.Z[k] + side.Y * (hw + 3));
            bank.Y = World.HeightAt(bank.X, bank.Z);
            Docks.Add(new Dock
            {
                Name = $"{site.Name} landing", Site = site.Index, Line = best.L, Index = k, Net = _net[best.L],
                Water = water, Bank = bank, Captain = bank + new Vector3(side.X, 0, side.Y) * 1.5f, Yaw = MathF.Atan2(side.X, side.Y),
            });
        }
    }

    /// <summary>A path along the rivers from one landing to another (same network): the centre line, at the surface.</summary>
    public Curve3D Route(Dock from, Dock to)
    {
        var pts = new List<Vector3>();
        void Run(int l, int i0, int i1)
        {
            var L = _lines[l];
            int step = i1 >= i0 ? 1 : -1;
            for (int i = i0; i != i1 + step; i += step) pts.Add(new Vector3(L.X[i], L.S[i] + .05f, L.Z[i]));
        }
        // Lines as a graph through the joins (breadth first).
        var prev = new Dictionary<int, (int From, int FromI, int AtI)>();
        var q = new Queue<int>(); q.Enqueue(from.Line); prev[from.Line] = (-1, -1, from.Index);
        while (q.Count > 0 && !prev.ContainsKey(to.Line))
        {
            int l = q.Dequeue();
            foreach (var (a, ai, b, bi) in _joins)
            {
                if (a == l && !prev.ContainsKey(b)) { prev[b] = (a, ai, bi); q.Enqueue(b); }
                if (b == l && !prev.ContainsKey(a)) { prev[a] = (b, bi, ai); q.Enqueue(a); }
            }
        }
        if (!prev.ContainsKey(to.Line)) { pts.Add(from.Water); pts.Add(to.Water); }
        else
        {
            // Walk back from the destination line, collecting legs, then run them forward.
            var legs = new List<(int L, int I0, int I1)>();
            int cur = to.Line, endI = to.Index;
            while (true)
            {
                var (f, fi, ati) = prev[cur];
                if (f < 0) { legs.Add((cur, from.Index, endI)); break; }
                legs.Add((cur, ati, endI));
                cur = f; endI = fi;
            }
            legs.Reverse();
            pts.Add(from.Water);
            foreach (var (l, a, b) in legs) Run(l, a, b);
            pts.Add(to.Water);
        }
        var curve = new Curve3D();
        Vector3? last = null;
        foreach (var p in pts) if (last == null || p.DistanceTo(last.Value) > 1.5f) { curve.AddPoint(p); last = p; }
        return curve;
    }

    // ================================================================= every frame

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        foreach (var b in _boats) b.Tick(dt, Player.GlobalPosition);
        if (_riding != null) Ride(dt);
        Conversation();
        _since += delta;
        if (_since < .5) return;
        _since = 0;
        var me = Player.GlobalPosition;
        foreach (var d in Docks)
        {
            float dist = d.Bank.DistanceTo(me);
            if (!_built.ContainsKey(d) && dist < 400) _built[d] = Build(d);
            else if (_built.TryGetValue(d, out var b) && dist > 550) { b.Root.QueueFree(); _built.Remove(d); }
            if (dist < 25 && !Region.HasFound("dock:" + d.Name)) { Region.Found("dock:" + d.Name); Hud.Announce(d.Name, "the Boatmen trade here: supplies, rides up and down the river"); }
        }
    }

    // ================================================================= a landing

    /// <summary>Model export (--exportmodels, with BakedWorld.Flat): a river boat, and a landing on a bank at height 0
    /// with the water 0.6 m below it and the jetty running out along -Z.</summary>
    internal List<(string Name, Node3D Node)> ExportPieces()
    {
        var boat = Boat.Model(_boatWood, _boatCanvas);
        boat.Name = "river_boat";
        var d = new Dock { Name = "landing", Bank = Vector3.Zero, Water = new Vector3(0, -.6f, -9), Yaw = 0 };
        var (root, captain) = Build(d);
        captain?.QueueFree();
        RemoveChild(root);
        root.Name = "river_landing";
        return new() { ("river_boat", boat), ("river_landing", root) };
    }

    private (Node3D, SoldierBody?) Build(Dock d)
    {
        var root = new Node3D { Name = d.Name };
        AddChild(root);
        var body = new StaticBody3D();
        root.AddChild(body);
        var basis = new Basis(Vector3.Up, d.Yaw);   // local -Z toward the water
        Vector3 Out = basis * Vector3.Forward;
        void Box(Material m, Vector3 size, Vector3 at, float yaw = 0, bool solid = true)
        {
            var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = m };
            root.AddChild(mi);
            mi.GlobalTransform = new Transform3D(basis * new Basis(Vector3.Up, yaw), at);
            if (!solid) return;
            var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = size } };
            body.AddChild(cs);
            cs.GlobalTransform = mi.GlobalTransform;
        }
        // The jetty: planks from the bank out over the water, on posts.
        var start = d.Bank - Out * 1.5f;
        var end = d.Water;
        float deck = MathF.Max(d.Water.Y + .55f, World.HeightAt(start.X, start.Z) + .15f);
        var mid = (start + end) / 2;
        float len = new Vector2(end.X - start.X, end.Z - start.Z).Length() + 1;
        Box(_wood, new Vector3(2.2f, .12f, len), mid with { Y = deck });
        for (float t = 0; t <= 1.01f; t += .25f)
            foreach (float sx in new[] { -1f, 1f })
            {
                var p = start.Lerp(end, t) + basis * new Vector3(sx * 1.05f, 0, 0);
                float g = MathF.Min(World.HeightAt(p.X, p.Z), d.Water.Y - 1.2f);
                Box(_wood, new Vector3(.16f, deck - g + .2f, .16f), p with { Y = (deck + g) / 2 }, 0, false);
            }
        // A hut, crates, a lamp post.
        var hut = d.Bank - Out * 6 + basis * new Vector3(4, 0, 0);
        hut.Y = World.HeightAt(hut.X, hut.Z);
        Box(_wood, new Vector3(3, 2.2f, 2.6f), hut + Vector3.Up * 1.1f);
        Box(_tin, new Vector3(3.6f, .08f, 3.2f), hut + Vector3.Up * 2.3f, 0, false);
        for (int k = 0; k < 5; k++)
        {
            var c = d.Bank - Out * 3 + basis * new Vector3(-2.5f - (k % 2) * .9f, 0, (k / 2) * .7f);
            c.Y = World.HeightAt(c.X, c.Z);
            Box(_crate, new Vector3(.8f, .5f, .55f), c + Vector3.Up * (.25f + (k > 3 ? .5f : 0)), k * .1f);
        }
        // A moored boat at the jetty's end.
        var moored = Boat.Model(_boatWood, _boatCanvas);
        root.AddChild(moored);
        moored.GlobalTransform = new Transform3D(basis * new Basis(Vector3.Up, MathF.PI / 2), d.Water + basis * new Vector3(1.9f, 0, 0) + Vector3.Up * .05f);
        // The captain.
        SoldierBody? captain = null;
        if (_faces.Count > 0)
        {
            captain = new SoldierBody { CharacterScene = _faces[(d.Site * 7) % _faces.Count], GunScene = "" };
            root.AddChild(captain);
            var c = d.Bank - Out * 1.2f;
            c.Y = deck - .06f;
            captain.GlobalPosition = c;
            captain.GlobalRotation = new Vector3(0, d.Yaw + MathF.PI, 0);
        }
        d.Captain = (captain?.GlobalPosition ?? d.Bank);
        return (root, captain);
    }

    // ================================================================= talking to a captain

    public static string CaptainName(Dock d)
    {
        string[] first = { "Captain Huu", "Old Sau", "Captain Lam", "Auntie Mai", "Captain Tho", "Uncle Bay" };
        return first[(d.Site * 5 + d.Name.Length) % first.Length];
    }

    private float PriceFactor => Region.Standing(Region.Side.Boatmen) switch { < -15 => 1.5f, < 15 => 1.2f, < 50 => 1f, _ => .8f };
    private int Price(int baseCost) => Math.Max(1, (int)MathF.Round(baseCost * PriceFactor));

    private (string Label, int Cost, Func<Kit, bool> Give)[] Goods(Kit kit) => new (string, int, Func<Kit, bool>)[]
    {
        ($"{kit.Weapon.AmmoItem.Name} (for your {kit.Weapon.LowerName})", 2, k => k.Add(k.Weapon.AmmoItem, 1, quiet: true)),
        ("Field dressings x2", 2, k => k.Add(ItemDef.Bandage, 2, quiet: true)),
        ("Sticky rice parcel", 1, k => k.Add(ItemDef.RiceParcel, 1, quiet: true)),
        ("Suppressor (oiled, no questions)", 7, k => k.Add(ItemDef.Suppressor, 1, quiet: true)),
        ("4x combat scope", 7, k => k.Add(ItemDef.OpticScope, 1, quiet: true)),
        ("Weapon light", 4, k => k.Add(ItemDef.Flashlight, 1, quiet: true)),
    };

    private void Conversation()
    {
        bool f = Input.IsPhysicalKeyPressed(Key.F), fPressed = f && !_fWas;
        _fWas = f;
        if (_riding != null || Input.MouseMode != Input.MouseModeEnum.Captured && _talking == null) return;
        if (_talking != null)
        {
            if (Player.Dead || Player.GlobalPosition.DistanceTo(_talking.Captain) > 6 || fPressed) { _talking = null; Hud.CloseDialog(); return; }
            for (int k = 0; k < 9; k++)
            {
                bool down = Input.IsPhysicalKeyPressed(Key.Key1 + k);
                if (down && !_keyWas[k]) Choose(k);
                _keyWas[k] = down;
            }
            return;
        }
        if (Player.Dead || Player.Seat != null) return;
        var d = Docks.FirstOrDefault(x => _built.ContainsKey(x) && Player.GlobalPosition.DistanceTo(x.Captain) < 3.2f);
        if (d == null) return;
        Hud.Prompt($"F   Talk to {CaptainName(d)}");
        if (fPressed) { _talking = d; _page = "main"; for (int k = 0; k < 9; k++) _keyWas[k] = true; Show(Hello(d)); }
    }

    private string Hello(Dock d) => Region.Standing(Region.Side.Boatmen) switch
    {
        < -35 => "You. We know what you did to our cargo. Find another river.",
        < -15 => "Hm. Money first, talk later. What do you want?",
        < 15 => "A soldier at my landing. Good for business or bad for business? Let's find out.",
        < 50 => "Ah, our customer! What'll it be?",
        _ => "Friend of the river! Sit, sit. Tea? Rides, goods, gossip: name it.",
    };

    private void Show(string text)
    {
        var d = _talking!;
        string title = $"{CaptainName(d)}, {d.Name}  ·  Boatmen: {Region.Relationship(Region.Standing(Region.Side.Boatmen))}";
        var opts = new List<string>();
        if (Region.Standing(Region.Side.Boatmen) < -35) opts.Add("1   ...fine. Goodbye.");
        else if (_page == "main") opts.AddRange(new[] { "1   Let's trade.", "2   I need a ride.", "3   What's the news on the river?", "4   Goodbye." });
        else if (_page == "trade")
        {
            var goods = Goods(Kit.Current!);
            for (int i = 0; i < goods.Length; i++) opts.Add($"{i + 1}   {goods[i].Label}   ·   {Supplies(Price(goods[i].Cost))}");
            opts.Add($"{goods.Length + 1}   Back.");
        }
        else if (_page == "ride")
        {
            var dest = Docks.Where(x => x != d && x.Net == d.Net).ToList();
            for (int i = 0; i < dest.Count; i++) opts.Add($"{i + 1}   To {dest[i].Name}   ·   {Supplies(Price(RideCost(d, dest[i])))}");
            if (dest.Count == 0) text += "\n\n(This river doesn't reach any other landing.)";
            opts.Add($"{dest.Count + 1}   Back.");
        }
        Hud.ShowDialog(title, text + $"\n\nYou carry {DeadRecon.Base.Structures.Supplies()} building supplies.", opts.ToArray());
    }

    private static string Supplies(int n) => n == 1 ? "1 supply" : $"{n} supplies";

    private int RideCost(Dock a, Dock b) => 2 + (int)(Route(a, b).GetBakedLength() / 900);

    private void Choose(int k)
    {
        var d = _talking!;
        var kit = Kit.Current;
        if (Region.Standing(Region.Side.Boatmen) < -35 || kit == null) { _talking = null; Hud.CloseDialog(); return; }
        switch (_page)
        {
            case "main":
                if (k == 0) { _page = "trade"; Show("Rice, ammunition, dressings. And a few things that fell off a boat."); }
                else if (k == 1) { _page = "ride"; Show("Where to? Sit low, keep your rifle out of sight, and don't rock the boat."); }
                else if (k == 2) Show(News(d));
                else { _talking = null; Hud.CloseDialog(); }
                break;
            case "trade":
            {
                var goods = Goods(kit);
                if (k >= goods.Length) { _page = "main"; Show(Hello(d)); break; }
                int cost = Price(goods[k].Cost);
                if (DeadRecon.Base.Structures.Supplies() < cost) { Show("You haven't got the supplies for that. We don't do credit. We especially don't do credit for soldiers."); break; }
                if (!goods[k].Give(kit)) { Show("No room in your pack. Come back lighter."); break; }
                Spend(cost);
                Region.Nudge(Region.Side.Boatmen, 2, "you buy from them");
                Show("Pleasure doing business. Anything else?");
                break;
            }
            case "ride":
            {
                var dest = Docks.Where(x => x != d && x.Net == d.Net).ToList();
                if (k >= dest.Count) { _page = "main"; Show(Hello(d)); break; }
                int cost = Price(RideCost(d, dest[k]));
                if (DeadRecon.Base.Structures.Supplies() < cost) { Show("A ride costs. You can't pay, you swim."); break; }
                Spend(cost);
                Region.Nudge(Region.Side.Boatmen, 1, "you ride with them");
                _talking = null; Hud.CloseDialog();
                StartRide(d, dest[k]);
                break;
            }
        }
    }

    private string News(Dock d)
    {
        var lines = new List<string>();
        if (Garrison.Site is { } g && Region.GarrisonMen > 0) lines.Add($"The army's big camp near {Towns.Sites[g.Near].Name} has about {Region.GarrisonMen} men. They don't pay for their fish.");
        var outpost = Towns.Sites.Where(s => s.Kind == "outpost" && Region.Men(s.Index) > 0).OrderBy(s => s.Centre.DistanceTo(d.Bank)).FirstOrDefault();
        if (outpost != null) lines.Add($"{outpost.Name} has {Region.Men(outpost.Index)} men on it. They want a 'toll'. Every time.");
        var act = Region.Active.FirstOrDefault();
        if (act != null && act.Site < Towns.Sites.Count) lines.Add($"Soldiers are busy at {Towns.Sites[act.Site].Name}. Bad day to sell rice there.");
        if (lines.Count == 0) lines.Add("Quiet on the water. Too quiet. I don't trust quiet.");
        return string.Join(" ", lines);
    }

    private static void Spend(int cost)
    {
        int fromStores = Math.Min(DeadRecon.Base.Structures.Stores, cost);
        DeadRecon.Base.Structures.Stores -= fromStores;
        int left = cost - fromStores;
        if (left > 0 && Kit.Current is { } kit)
            foreach (var it in kit.AllItems.Where(x => x.Def == ItemDef.Supplies).ToList())
            {
                int take = Math.Min(left, it.Count);
                it.Count -= take; left -= take;
                if (it.Count <= 0) kit.Remove(it);
                if (left == 0) break;
            }
        Kit.Current?.Save();
        DeadRecon.Base.HomeBase.SaveNow();
    }

    // ================================================================= riding

    private Dock? _rideTo;

    private void StartRide(Dock from, Dock to)
    {
        _riding = new Boat(this, "Your boat") { Path = Route(from, to), Speed = 8, Passenger = true };
        _rideTo = to;
        _seat = new Node3D();
        _riding.Node.AddChild(_seat);
        _seat.Position = new Vector3(0, .3f, 2.2f);   // in the bow, ahead of the canopy
        Player.Seat = _seat;
        Player.CollisionLayer = 0;
        Player.Holstered = true;
        Hud.Toast($"To {to.Name}, about {_riding.Path.GetBakedLength() / 1000:0.0} km. Space: doze off until you're there.");
        GD.Print($"[boatmen] ride {from.Name} -> {to.Name}, {_riding.Path.GetBakedLength():0} m");
    }

    private void Ride(float dt)
    {
        var b = _riding!;
        if (Input.IsPhysicalKeyPressed(Key.Space))
        {
            // Doze off: the river goes by; the clock moves on.
            float left = b.Path.GetBakedLength() - b.At;
            // Game time runs 24 h per DayMinutes real minutes; the rest of the trip at boat speed, in game hours.
            if (TimeOfDay.Current is { } t) t.Hour = (t.Hour + left / b.Speed * (24 * 60f / t.DayMinutes) / 3600) % 24;
            b.At = b.Path.GetBakedLength();
        }
        b.Tick(dt, Player.GlobalPosition);
        Player.GlobalPosition = _seat!.GlobalPosition;
        if (b.At >= b.Path.GetBakedLength() - .1f) EndRide();
    }

    private void EndRide()
    {
        var to = _rideTo!;
        Player.Seat = null;
        Player.CollisionLayer = 1;
        Player.GlobalPosition = to.Bank + Vector3.Up * .3f;
        Player.Velocity = Vector3.Zero;
        Player.Holstered = false;
        _riding!.Node.QueueFree();
        _riding = null;
        Hud.Announce(to.Name, "the boatman holds out a hand for the rope. Mind the gap.");
        GD.Print($"[boatmen] arrived at {to.Name}");
    }

    /// <summary>Tests: ride now, from the first landing to the next on its river.</summary>
    public bool TestRide()
    {
        var from = Docks.FirstOrDefault(d => Docks.Any(x => x != d && x.Net == d.Net));
        if (from == null) return false;
        StartRide(from, Docks.First(x => x != from && x.Net == from.Net));
        return true;
    }
    public bool Riding => _riding != null;
    public Vector3? RidingAt => _riding?.Node.GlobalPosition;
    public IEnumerable<Vector3> BoatPositions => _boats.Select(b => b.Node.GlobalPosition);
    /// <summary>Tests: a spot on the water behind the trade boat nearest <paramref name="near"/>, and the boat.</summary>
    public (Vector3 Eye, Vector3 Boat) TradeBoatView(Vector3 near)
    {
        var b = _boats.OrderBy(x => x.Node.GlobalPosition.DistanceTo(near)).First();
        var eye = b.Path.SampleBaked(MathF.Max(0, b.At - 16), true) + Vector3.Up * 2.2f;
        return (eye, b.Node.GlobalPosition + Vector3.Up * .8f);
    }

    // ================================================================= a boat

    public sealed class Boat
    {
        public readonly Node3D Node;
        public Curve3D Path = new();
        public float At, Speed = 6, Pause;
        public List<Dock> Stops = new();
        public int Next;
        public bool Passenger;
        private readonly Boatmen _owner;

        public Boat(Boatmen owner, string name)
        {
            _owner = owner;
            Node = Model(owner._boatWood, owner._boatCanvas);
            Node.Name = name;
            owner.AddChild(Node);
            if (owner._faces.Count > 0)
            {
                var man = new SoldierBody { CharacterScene = owner._faces[name.Length % owner._faces.Count], GunScene = "", Crouch = 1 };
                Node.AddChild(man);
                man.Position = new Vector3(0, .1f, -2.6f);   // at the stern, steering
            }
        }

        /// <summary>A long river boat: a flat hull, two sides, a pointed bow, a canvas canopy amidships.</summary>
        public static Node3D Model(Material wood, Material canvas)
        {
            var n = new Node3D();
            void Box(Material m, Vector3 size, Vector3 at, Vector3 rot = default)
            {
                var mi = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = m, Position = at, Rotation = rot };
                n.AddChild(mi);
            }
            Box(wood, new Vector3(1.4f, .1f, 6.5f), new Vector3(0, 0, 0));
            foreach (float s in new[] { -.7f, .7f }) Box(wood, new Vector3(.08f, .5f, 6.5f), new Vector3(s, .22f, 0), new Vector3(0, 0, s * .3f));
            n.AddChild(new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(1.4f, 1.4f, .45f) }, MaterialOverride = wood, Position = new Vector3(0, .22f, 3.9f), Rotation = new Vector3(MathF.PI / 2, 0, 0) });
            n.AddChild(new MeshInstance3D { Mesh = new PrismMesh { Size = new Vector3(1.6f, .7f, 2.6f) }, MaterialOverride = canvas, Position = new Vector3(0, 1.15f, .3f) });
            foreach (float s in new[] { -.65f, .65f }) foreach (float z in new[] { -.9f, 1.5f }) Box(wood, new Vector3(.06f, .9f, .06f), new Vector3(s, .7f, z));
            return n;
        }

        public void Tick(float dt, Vector3 viewer)
        {
            float len = Path.GetBakedLength();
            if (len < 1) return;
            if (Pause > 0) { Pause -= dt; }
            else
            {
                At = MathF.Min(len, At + Speed * dt);
                if (At >= len && !Passenger && Stops.Count >= 2)
                {
                    // At a landing: a few minutes' trade, then on to the next.
                    var here = Stops[Next];
                    Next = (Next + 1) % Stops.Count;
                    Path = _owner.Route(here, Stops[Next]);
                    At = 0; Pause = 40;
                }
            }
            var p = Path.SampleBaked(MathF.Min(At, Path.GetBakedLength()), true);
            var ahead = Path.SampleBaked(MathF.Min(At + 3, Path.GetBakedLength()), true);
            var dir = (ahead - p) with { Y = 0 };
            float t = Time.GetTicksMsec() / 1000f;
            Node.Visible = Passenger || p.DistanceTo(viewer) < 900;
            Node.GlobalPosition = p + Vector3.Up * (.04f * MathF.Sin(t * 1.7f + At));
            if (dir.LengthSquared() > .01f) Node.GlobalRotation = new Vector3(.015f * MathF.Sin(t * 1.3f), MathF.Atan2(dir.X, dir.Z), .02f * MathF.Sin(t * 1.1f + 1));
        }
    }
}
