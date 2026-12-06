using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.Player;
using DeadRecon.UI;
using DeadRecon.World;
using BadWorld.Bridge;
using BadWorld.Godot;
using DeadRecon.BadWorld;
using Godot;

namespace DeadRecon.AI;

/// <summary>
/// The enemy outside the camps (docs/LIVING_JUNGLE.md, step 5):
/// <list type="bullet">
/// <item><b>Checkpoint garrisons</b>: a sentry at the barrier and a couple of men walking about. They appear when you
/// come within <see cref="SpawnDistance"/> and remember how many are left when you go; kill them all and the
/// checkpoint is cleared.</item>
/// <item><b>Road patrols</b>: groups of two or three walking a road end to end and back. Off-screen a patrol is a
/// point moving along its road; near you it becomes real guards (the same AI as the camps) and back again when you
/// leave. Wipe one out and a fresh one sets off somewhere else a few minutes later.</item>
/// </list>
/// </summary>
public partial class Patrols : Node
{
    public static Patrols? Current { get; private set; }

    public Settlements Towns = null!;
    public Walker Player = null!;
    public BakedWorld World = null!;
    /// <summary>Make a guard (home, sentry, set him up before he's added) — Main knows the wiring.</summary>
    public Func<Vector3, bool, Action<Guard>?, Guard> Spawn = null!;
    /// <summary>Take a guard out of the world.</summary>
    public Action<Guard> Despawn = null!;
    public int PatrolCount = 4;

    private const float SpawnDistance = 380, FreeDistance = 560, Walk = 1.3f;

    private sealed class Garrison
    {
        public Settlements.Site Site = null!;
        /// <summary>Men at the checkpoint: the Region remembers (between sessions, and it re-mans it in time).</summary>
        public int Alive { get => Region.Men(Site.Index) is var m and >= 0 ? m : Region.FullGarrison(Site); set => Region.GarrisonLeft(Site.Index, value); }
        public readonly List<Guard> Guards = new();
        public bool Cleared => Alive == 0;
    }

    private sealed class Patrol
    {
        public List<Vector3> Route = new();
        public float At;                          // index along the route, fractional
        public bool Back;
        public float Pause;
        public int Size;
        public readonly List<Guard> Guards = new();
        public bool Real => Guards.Count > 0;
        public bool HasDog;
        /// <summary>A patrol with wheels: they drive the road in a jeep (docs/VEHICLES_PLAN.md, phase 2).</summary>
        public bool Motor;
        /// <summary>Its jeeps while it's real (two or more: a convoy, one behind the other).</summary>
        public List<DeadRecon.Vehicles.Jeep> Jeeps = new();
        public DeadRecon.People.Animal? Dog;
        /// <summary>The region's act this patrol is (a supply convoy), or 0.</summary>
        public int Act;
    }

    /// <summary>Soldiers in a village for the region's act (a rice tax, an arrest, a reprisal), while you're near.</summary>
    private sealed class Party
    {
        public Region.Act Act = null!;
        public readonly List<Guard> Guards = new();
        public bool Leaving;
    }
    private readonly Dictionary<int, Party> _parties = new();

    private readonly Dictionary<int, Garrison> _garrisons = new();

    /// <summary>A guard post Tom placed in BadWORLD: men appear when you come near; the dead stay dead this session.</summary>
    private sealed class Post
    {
        public GodotMarker Marker = null!;
        public int Alive;
        public readonly List<Guard> Guards = new();
    }
    private readonly List<Post> _posts = new();

    /// <summary>The routes patrols take: one per long road (BadWORLD patrol markers: Tom can redraw, drop or add
    /// them, and set how many men and whether they drive).</summary>
    private sealed record Route(List<Vector3> Points, int Men, string Vehicle);
    private readonly List<Route> _routes = new();

    /// <summary>Patrol routes as generated (road index, points one every ~16 m), for the game and the export.</summary>
    public static IEnumerable<(int Road, List<Vector3> Points)> RoadRoutes(Settlements towns)
    {
        for (int r = 0; r < towns.Roads.Count; r++)
        {
            var road = towns.Roads[r];
            if (road.Points.Length <= 25) continue;
            var route = new List<Vector3>();
            for (int k = 0; k < road.Points.Length; k += 4) route.Add(road.Points[k]);
            if (route[^1] != road.Points[^1]) route.Add(road.Points[^1]);
            yield return (r, route);
        }
    }

    /// <summary>A checkpoint's guard post as generated: its spot, and its men at full strength.</summary>
    public static (Vector3 At, int Men) CheckpointPost(Settlements.Site site, BakedWorld world) =>
        (site.Centre with { Y = world.HeightAt(site.Centre.X, site.Centre.Z) }, Region.FullGarrison(site));
    private readonly List<Patrol> _patrols = new();
    private readonly RandomNumberGenerator _rng = new() { Seed = 4242 };
    private double _since;
    private readonly List<float> _reinforcements = new();   // seconds until each replacement patrol sets off

    public int RealPatrols => _patrols.Count(p => p.Real);
    public IEnumerable<Guard> PatrolGuards => _patrols.SelectMany(p => p.Guards).Concat(_parties.Values.SelectMany(p => p.Guards));
    public bool IsCleared(int site) => _garrisons.TryGetValue(site, out var g) && g.Cleared;

    public override void _Ready()
    {
        Current = this;
        foreach (var s in Towns.Sites.Where(s => s.Kind == "outpost")) _garrisons[s.Index] = new Garrison { Site = s };
        // Routes: the roads (each a BadWORLD patrol marker: kept, redrawn, dropped), then the ones Tom added.
        foreach (var (road, points) in RoadRoutes(Towns))
        {
            var m = BadWorldMarkers.Resolve(BadWorldLink.PatrolRouteId(road), BadWorldLink.At(points[0]), BadWorldLink.Patrol.Id, null, points);
            if (m.Outcome == Outcome.Delete) continue;
            _routes.Add(new Route(m.Points is { Count: >= 2 } pts ? pts.ToList() : points, m.Int("men"), m.Text("vehicle", "any")));
        }
        foreach (var m in BadWorldMarkers.Placed())
        {
            if (m.Type == BadWorldLink.Patrol.Id)
            {
                var pts = new List<Vector3> { m.Transform.Origin };
                if (m.Points != null) pts.AddRange(m.Points.Where(q => q.DistanceTo(pts[0]) > .5f || pts.Count > 1));
                if (pts.Count >= 2) _routes.Add(new Route(pts, m.Int("men"), m.Text("vehicle", "any")));
            }
            else if (m.Type == BadWorldLink.GuardPost.Id) _posts.Add(new Post { Marker = m, Alive = Math.Max(1, m.Int("men", 2)) });
        }
        if (BadWorldLink.Active) GD.Print($"[patrols] {_routes.Count} patrol routes, {_posts.Count} guard posts added in BadWORLD");
        for (int k = 0; k < PatrolCount; k++) NewPatrol(awayFrom: Player.GlobalPosition);
    }

    public override void _ExitTree() { if (Current == this) Current = null; }

    /// <summary>A road, its points thinned to one every ~16 m, and a patrol somewhere along it.</summary>
    private void NewPatrol(Vector3 awayFrom)
    {
        if (_routes.Count == 0) return;
        for (int tries = 0; tries < 10; tries++)
        {
            var rt = _routes[_rng.RandiRange(0, _routes.Count - 1)];
            var route = rt.Points;
            var p = new Patrol { Route = route, At = _rng.RandfRange(0, route.Count - 1), Back = _rng.Randf() < .5f, Size = _rng.RandiRange(2, 3) };
            if (_rng.Randf() < .3f) { p.Motor = true; if (_rng.Randf() < .4f) p.Size = _rng.RandiRange(5, 7); }   // (5+: a convoy of two)
            else p.HasDog = _rng.Randf() < .35f;
            // Tom's settings for this route (after the rolls, so other patrols roll as before).
            if (rt.Vehicle == "foot") p.Motor = false;
            else if (rt.Vehicle == "jeep" && !p.Motor) { p.Motor = true; p.HasDog = false; }
            if (rt.Men > 0) p.Size = rt.Men;
            // Not right on top of you when it starts.
            if (Pos(p).DistanceTo(awayFrom) < SpawnDistance + 100 && tries < 9) continue;
            _patrols.Add(p);
            return;
        }
    }

    private static Vector3 Pos(Patrol p)
    {
        int i = Math.Clamp((int)p.At, 0, p.Route.Count - 1), j = Math.Min(i + 1, p.Route.Count - 1);
        return p.Route[i].Lerp(p.Route[j], p.At - i);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        // Off-screen patrols walk on.
        foreach (var p in _patrols.Where(p => !p.Real))
        {
            if (p.Pause > 0) { p.Pause -= dt; continue; }
            int i = Math.Clamp((int)p.At, 0, p.Route.Count - 2);
            float seg = Math.Max(1, p.Route[i].DistanceTo(p.Route[i + 1]));
            p.At += (p.Back ? -1 : 1) * (p.Motor ? Walk * 6 : Walk) * dt / seg;   // (a jeep: ~28 km/h with the stops)
            if (p.At <= 0 || p.At >= p.Route.Count - 1) { p.At = Math.Clamp(p.At, 0, p.Route.Count - 1); p.Back = !p.Back; p.Pause = _rng.RandfRange(8, 14); }
        }

        _since += delta;
        if (_since < .5) return;
        _since = 0;
        var me = Player.GlobalPosition;

        foreach (var g in _garrisons.Values)
        {
            float d = Flat(g.Site.Centre - me);
            if (g.Guards.Count == 0 && !g.Cleared && d < SpawnDistance) Man(g);
            else if (g.Guards.Count > 0)
            {
                int alive = g.Guards.Count(x => IsInstanceValid(x) && x.State != Guard.Mood.Dead);
                if (alive == 0 && !g.Cleared)
                {
                    Region.CheckpointCleared(g.Site.Index);
                    Hud.Toast($"{g.Site.Name} is clear");
                }
                if (d > FreeDistance && g.Guards.All(x => !IsInstanceValid(x) || x.State is Guard.Mood.Patrol or Guard.Mood.Dead))
                {
                    g.Alive = alive;
                    foreach (var x in g.Guards) if (IsInstanceValid(x)) Despawn(x);
                    g.Guards.Clear();
                }
            }
        }

        foreach (var post in _posts)
        {
            float d = Flat(post.Marker.Transform.Origin - me);
            if (post.Guards.Count == 0 && post.Alive > 0 && d < SpawnDistance) Man(post);
            else if (post.Guards.Count > 0 && d > FreeDistance && post.Guards.All(x => !IsInstanceValid(x) || x.State is Guard.Mood.Patrol or Guard.Mood.Dead))
            {
                post.Alive = post.Guards.Count(x => IsInstanceValid(x) && x.State != Guard.Mood.Dead);
                foreach (var x in post.Guards) if (IsInstanceValid(x)) Despawn(x);
                post.Guards.Clear();
            }
        }

        foreach (var p in _patrols.ToList())
        {
            if (!p.Real)
            {
                if (Flat(Pos(p) - me) < SpawnDistance) Muster(p);
                continue;
            }
            var alive = p.Guards.Where(x => IsInstanceValid(x) && x.State != Guard.Mood.Dead).ToList();
            if (alive.Count == 0)
            {
                // Wiped out. Bodies stay until you leave; the enemy sends someone else, later.
                if (p.Guards.All(x => !IsInstanceValid(x) || Flat(x.GlobalPosition - me) > FreeDistance))
                {
                    foreach (var x in p.Guards) if (IsInstanceValid(x)) Despawn(x);
                    if (p.Dog != null && IsInstanceValid(p.Dog)) p.Dog.QueueFree();
                    _patrols.Remove(p);
                    _reinforcements.Add(240);
                }
                continue;
            }
            var lead = alive[0];
            if (Flat(lead.GlobalPosition - me) > FreeDistance && alive.All(x => x.State == Guard.Mood.Patrol))
            {
                // Back to being a dot on a road.
                var front = p.Jeeps.FirstOrDefault(IsInstanceValid);
                p.At = front != null ? front.RouteIndex : lead.RouteIndex;
                p.Back = front != null ? front.RouteBack : lead.RouteGoingBack;
                if (p.Jeeps.Count > 0 && p.Jeeps.All(j => !IsInstanceValid(j) || j.Wrecked)) p.Motor = false;
                foreach (var j in p.Jeeps) if (IsInstanceValid(j)) j.QueueFree();
                p.Jeeps.Clear();
                p.Size = alive.Count;
                foreach (var x in p.Guards) if (IsInstanceValid(x)) { x.Riding?.Unseat(x); Despawn(x); }
                p.Guards.Clear();
                if (p.Dog != null && IsInstanceValid(p.Dog)) { if (p.Dog.Dead) p.HasDog = false; p.Dog.QueueFree(); }
                p.Dog = null;
            }
        }
        Acts(me);
        // A lost patrol is replaced about four minutes later, somewhere you aren't.
        for (int k = _reinforcements.Count - 1; k >= 0; k--)
        {
            _reinforcements[k] -= .5f;
            if (_reinforcements[k] <= 0) { _reinforcements.RemoveAt(k); NewPatrol(me); }
        }
    }

    // ================================================================= the region's acts, real near you

    private void Acts(Vector3 me)
    {
        // Village acts: a party of soldiers in the village while it lasts.
        foreach (var act in Region.Active.Where(a => a.Kind != Region.ActKind.Convoy && !a.Claimed))
        {
            if (_parties.ContainsKey(act.Id) || act.Site >= Towns.Sites.Count) continue;
            var site = Towns.Sites[act.Site];
            if (Flat(site.Centre - me) < SpawnDistance) Arrive(act, site);
        }
        foreach (var (id, party) in _parties.ToList())
        {
            var alive = party.Guards.Where(x => IsInstanceValid(x) && x.State != Guard.Mood.Dead).ToList();
            var site = Towns.Sites[party.Act.Site];
            float d = Flat(site.Centre - me);
            if (alive.Count == 0 && party.Act.State == Region.ActState.Active)
            {
                Region.Foil(id);
                Hud.Toast(party.Act.Kind switch
                {
                    Region.ActKind.Tax => $"The rice stays in {site.Name}",
                    Region.ActKind.Arrest => $"Nobody is taken from {site.Name} today",
                    _ => $"{site.Name} is safe, for now",
                });
            }
            // Done (or you left them to it): the men walk back toward their checkpoint and vanish once you've gone.
            if (party.Act.State != Region.ActState.Active && !party.Leaving)
            {
                party.Leaving = true;
                var back = party.Act.From >= 0 ? Towns.Sites[party.Act.From].Centre : site.Centre + new Vector3(300, 0, 0);
                foreach (var g in alive) { g.Home = back with { Y = World.HeightAt(back.X, back.Z) }; g.PatrolMin = 4; g.PatrolMax = 10; }
            }
            bool calm = alive.All(x => x.State is Guard.Mood.Patrol);
            if ((d > FreeDistance && calm) || (party.Leaving && alive.Count == 0 && d > FreeDistance) || (party.Leaving && calm && alive.All(x => Flat(x.GlobalPosition - me) > 160)))
            {
                party.Act.Men = alive.Count;
                foreach (var x in party.Guards) if (IsInstanceValid(x)) Despawn(x);
                _parties.Remove(id);
            }
        }

        // Convoys: a jeep on a road by the checkpoint (the patrol machinery does the rest).
        foreach (var act in Region.Active.Where(a => a.Kind == Region.ActKind.Convoy))
        {
            if (_patrols.Any(p => p.Act == act.Id) || act.Site >= Towns.Sites.Count) continue;
            var cp = Towns.Sites[act.Site];
            var road = Towns.Roads.Where(r => r.Points.Length > 25 && r.Points.Any(q => Flat(q - cp.Centre) < 120)).OrderBy(_ => _rng.Randi()).FirstOrDefault();
            if (road == null) continue;
            var route = new List<Vector3>();
            for (int k = 0; k < road.Points.Length; k += 4) route.Add(road.Points[k]);
            if (route[^1] != road.Points[^1]) route.Add(road.Points[^1]);
            // From the far end of the road, toward the checkpoint.
            bool fromEnd = Flat(route[0] - cp.Centre) < Flat(route[^1] - cp.Centre);
            _patrols.Add(new Patrol { Route = route, At = fromEnd ? route.Count - 1 : 0, Back = fromEnd, Size = act.Men + 1, Motor = true, Act = act.Id });
        }
        foreach (var p in _patrols.Where(p => p.Act != 0).ToList())
        {
            var act = Region.Acts.FirstOrDefault(a => a.Id == p.Act);
            if (act == null || act.State != Region.ActState.Active)
            {
                if (!p.Real) _patrols.Remove(p);   // arrived (or stopped): off the road
                else p.Act = 0;                     // real: they drive on as an ordinary patrol
                continue;
            }
            if (p.Real && (p.Guards.All(x => !IsInstanceValid(x) || x.State == Guard.Mood.Dead) || p.Jeeps.Count > 0 && p.Jeeps.All(j => !IsInstanceValid(j) || j.Wrecked)))
            {
                Region.Foil(act.Id);
                Hud.Toast($"The jeep for {Towns.Sites[act.Site].Name} won't get there");
                p.Act = 0;
            }
        }
    }

    /// <summary>Soldiers arrive at the village for the act: a few walking about the houses, one by the well.</summary>
    private void Arrive(Region.Act act, Settlements.Site site)
    {
        var party = new Party { Act = act };
        var c = site.Centre with { Y = World.HeightAt(site.Centre.X, site.Centre.Z) };
        int n = Math.Max(1, act.Men);
        for (int k = 0; k < n; k++)
        {
            float a = k * 2.4f + act.Id;
            var at = c + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * (k == 0 ? 4 : 9 + k * 2);
            party.Guards.Add(Spawn(at, k == 0, x => { x.PatrolMin = 5; x.PatrolMax = Math.Max(10, site.Radius * .7f); }));
        }
        _parties[act.Id] = party;
        GD.Print($"[patrols] {act.Kind} party of {n} in {site.Name} (act #{act.Id})");
    }

    /// <summary>Tests: the soldiers of an act, if they're in the world.</summary>
    public IReadOnlyList<Guard> PartyOf(int act) => _parties.TryGetValue(act, out var p) ? p.Guards : Array.Empty<Guard>();

    /// <summary>Put men at a checkpoint: a sentry at the barrier, the rest walking about.</summary>
    private void Man(Garrison g)
    {
        var (c, full) = CheckpointPost(g.Site, World);
        // Its guard post in BadWORLD: Tom can move it, drop it (an unmanned checkpoint), or change its men.
        var m = BadWorldMarkers.Resolve(BadWorldLink.CheckpointPostId(g.Site.Index), BadWorldLink.At(c), BadWorldLink.GuardPost.Id,
            BadWorldLink.Props(("men", full), ("sentry", true), ("wander", 14f)));
        if (m.Outcome == Outcome.Delete) return;
        // Tom's height wins (on a roof, a platform): never below the ground. Untouched: on the ground, as generated.
        c = m.Transform.Origin with { Y = MathF.Max(m.Transform.Origin.Y, World.HeightAt(m.Transform.Origin.X, m.Transform.Origin.Z)) };
        int n = Math.Max(0, g.Alive + m.Int("men", full) - full);   // (the region counts the dead against full strength)
        bool sentry = m.Bool("sentry", true);
        float wander = m.Float("wander", 14);
        for (int k = 0; k < n; k++)
        {
            var at = c + new Vector3(MathF.Cos(k * 2.1f) * (k == 0 ? 2.5f : 6), 0, MathF.Sin(k * 2.1f) * (k == 0 ? 2.5f : 6));
            g.Guards.Add(Spawn(at, k == 0 && sentry, x => { x.PatrolMin = MathF.Min(6, wander * .4f); x.PatrolMax = MathF.Max(wander, x.PatrolMin + 1); }));
        }
    }

    /// <summary>Men at a guard post Tom placed: the first on watch (if he said so), the rest about it.</summary>
    private void Man(Post p)
    {
        var c = p.Marker.Transform.Origin;
        c.Y = MathF.Max(c.Y, World.HeightAt(c.X, c.Z));   // (where Tom put it; never below the ground)
        bool sentry = p.Marker.Bool("sentry", true);
        float wander = p.Marker.Float("wander", 10);
        for (int k = 0; k < p.Alive; k++)
        {
            var at = c + new Vector3(MathF.Cos(k * 2.1f), 0, MathF.Sin(k * 2.1f)) * (k == 0 ? 0 : MathF.Min(6, 2 + wander * .3f));
            at.Y = MathF.Max(at.Y, World.HeightAt(at.X, at.Z));
            p.Guards.Add(Spawn(at, k == 0 && sentry, x => { x.PatrolMin = MathF.Min(4, wander * .4f); x.PatrolMax = MathF.Max(wander, x.PatrolMin + 1); }));
        }
    }

    /// <summary>A motorised patrol comes into range: a jeep on the road, its men in the seats, driving on.</summary>
    private bool MusterJeep(Patrol p, int idx, Vector3 dir)
    {
        // Four to a jeep; more than that and it's a convoy, each jeep 18 m behind the one in front.
        int count = (p.Size + 3) / 4, left = p.Size;
        for (int j = 0; j < count; j++)
        {
            var at = j == 0 ? Pos(p) : DeadRecon.Vehicles.Jeep.BackAlong(p.Route, idx, j * 18, p.Back);
            int n = Math.Min(4, (left + (count - j) - 1) / (count - j));   // spread the men evenly
            left -= n;
            var first = Spawn(at + Vector3.Up * 2, false, x => { x.Route = p.Route; x.RouteStart = idx; x.RouteBackwards = p.Back; });
            p.Guards.Add(first);
            var jeep = new DeadRecon.Vehicles.Jeep { Player = Player, World = World, Terrain = first.Terrain, Name = count > 1 ? $"ConvoyJeep{j + 1}" : "PatrolJeep" };
            AddChild(jeep);
            jeep.PlaceAt(at, MathF.Atan2(dir.X, dir.Z));
            jeep.Route = p.Route; jeep.RouteIndex = Math.Clamp(idx + (p.Back ? -1 : 1), 0, p.Route.Count - 1); jeep.RouteBack = p.Back;
            jeep.Board(first, driver: true);
            for (int k = 1; k < n; k++)
            {
                var g = Spawn(at + Vector3.Up * 2, false, x => { x.Route = p.Route; x.RouteStart = idx; x.RouteBackwards = p.Back; });
                p.Guards.Add(g); jeep.Board(g);
            }
            p.Jeeps.Add(jeep);
        }
        if (count > 1) DeadRecon.Vehicles.Jeep.LinkConvoy(p.Jeeps);
        GD.Print($"[patrols] a {(count > 1 ? $"convoy of {count} jeeps" : "jeep patrol")} with {p.Size} men, {Flat(Pos(p) - Player.GlobalPosition):0} m away");
        return true;
    }

    /// <summary>A patrol comes into range: real men, in file along the road, carrying on the way they were going.</summary>
    private void Muster(Patrol p)
    {
        int idx = Math.Clamp((int)MathF.Round(p.At), 0, p.Route.Count - 1);
        var ahead = p.Route[Math.Clamp(idx + (p.Back ? -1 : 1), 0, p.Route.Count - 1)];
        var dir = Flat3(ahead - Pos(p));
        if (dir.LengthSquared() < .01f) dir = Vector3.Forward;
        dir = dir.Normalized();
        if (p.Motor && MusterJeep(p, idx, dir)) return;
        for (int k = 0; k < p.Size; k++)
        {
            var at = Pos(p) - dir * (k * 4.5f);
            int start = Math.Clamp(idx + (p.Back ? -1 : 1), 0, p.Route.Count - 1);
            p.Guards.Add(Spawn(at, false, x => { x.Route = p.Route; x.RouteStart = start; x.RouteBackwards = p.Back; }));
        }
        // Its dog trots ahead of the first man.
        if (p.HasDog && DeadRecon.People.Wildlife.Current is { } zoo && zoo.CampDog(Pos(p) + dir * 3, (int)(p.At * 1000)) is { } dog)
        {
            dog.Handler = p.Guards[0]; dog.Name2 = "the patrol's dog";
            p.Dog = dog;
        }
    }

    /// <summary>A patrol whose road passes within <paramref name="within"/> m of a place (a new one if none does).</summary>
    public object? PatrolNear(Vector3 at, float within)
    {
        bool Passes(List<Vector3> route) => route.Any(q => Flat(q - at) < within);
        var found = _patrols.FirstOrDefault(p => Passes(p.Route) && !p.Real);
        if (found != null) return found;
        var road = Towns.Roads.Where(r => r.Points.Length > 25 && r.Points.Any(q => Flat(q - at) < within)).OrderBy(_ => _rng.Randi()).FirstOrDefault();
        if (road == null) return null;
        var route = new List<Vector3>();
        for (int k = 0; k < road.Points.Length; k += 4) route.Add(road.Points[k]);
        if (route[^1] != road.Points[^1]) route.Add(road.Points[^1]);
        // Start it at the far end of its road from the village, walking toward it.
        bool startEnd = Flat(route[0] - at) < Flat(route[^1] - at);
        var p2 = new Patrol { Route = route, At = startEnd ? route.Count - 1 : 0, Back = startEnd, Size = _rng.RandiRange(2, 3) };
        _patrols.Add(p2);
        return p2;
    }

    /// <summary>Where a patrol is now (its leader, or its dot on the road).</summary>
    public Vector3? Where(object patrol)
    {
        if (patrol is not Patrol p || !_patrols.Contains(p)) return null;
        var lead = p.Guards.FirstOrDefault(x => IsInstanceValid(x) && x.State != Guard.Mood.Dead);
        return lead?.GlobalPosition ?? Pos(p);
    }

    /// <summary>Every man of that patrol is down (or it's been cleaned up already).</summary>
    public bool IsGone(object patrol) =>
        patrol is not Patrol p || !_patrols.Contains(p) || (p.Real && p.Guards.All(x => !IsInstanceValid(x) || x.State == Guard.Mood.Dead));

    /// <summary>Tests: the men of a patrol, mustered now wherever it is.</summary>
    public IReadOnlyList<Guard> TestMuster(object patrol)
    {
        if (patrol is not Patrol p) return Array.Empty<Guard>();
        if (!p.Real) Muster(p);
        return p.Guards;
    }

    /// <summary>Where the patrols are now (for radio rumours).</summary>
    public IEnumerable<Vector3> PatrolPositions => _patrols.Select(p => Where(p) ?? Pos(p));
    public IEnumerable<(Settlements.Site Site, bool Cleared)> Checkpoints => _garrisons.Values.Select(g => (g.Site, g.Cleared));

    /// <summary>The checkpoint's garrison, manned now if it hasn't been met yet (the headman's job).</summary>
    public IReadOnlyList<Guard> GarrisonOf(int site)
    {
        if (!_garrisons.TryGetValue(site, out var g)) return Array.Empty<Guard>();
        if (g.Guards.Count == 0 && !g.Cleared) Man(g);
        return g.Guards;
    }

    /// <summary>Tests: bring the nearest patrol to a point on its road near you.</summary>
    public Vector3? TestBringPatrolNear(Vector3 me)
    {
        foreach (var p in _patrols)
        {
            if (p.Real) continue;
            int best = 0;
            for (int k = 0; k < p.Route.Count; k++) if (Flat(p.Route[k] - me) < Flat(p.Route[best] - me)) best = k;
            p.At = best;
            return p.Route[best];
        }
        return null;
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
    private static Vector3 Flat3(Vector3 v) => new(v.X, 0, v.Z);
}
