using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// The valley's memory (docs/LIVING_WORLD_PLAN.md, build step 1: "the region core"). Who the sides are, how each one
/// sees you (standing) and each other (relations), and every place's state: who holds it, how many men, its stores,
/// its mood right now and why. One cheap tick per game hour (see <see cref="RegionClock"/>) moves it along whether or
/// not you're watching; the game reports what happens through the small event calls at the bottom.
/// <para>Saved per world in user://region.json. Village support (<see cref="DeadRecon.People.Support"/>) lives here
/// now; the old villages.json is read once, the first time a world has no region yet.</para>
/// </summary>
public static class Region
{
    public enum Side { Garrison, Villages, Boatmen, Bands, HQ }
    public enum Mood { Calm, Nervous, Frightened, Angry, Hungry, Celebrating, Alert, Confident }

    /// <summary>One site's state. <see cref="Men"/> matters for checkpoints (their garrison); Support for settlements.</summary>
    public sealed class Place
    {
        public int Site { get; set; }
        public Side Owner { get; set; }
        public int Men { get; set; }
        public float Supplies { get; set; } = 60;
        public Mood Mood { get; set; }
        public float MoodHours { get; set; }
        public string Why { get; set; } = "";
        public float? Support { get; set; }
        /// <summary>Hours since the checkpoint was emptied (it's re-manned after <see cref="ReoccupyHours"/>).</summary>
        public float EmptyHours { get; set; }
        /// <summary>Hours since a short-handed garrison last got a man back.</summary>
        public float RefillHours { get; set; }
        /// <summary>Checkpoints: villagers the army arrested and keeps here ("Young Kiet of Bobai").</summary>
        public List<string> Prisoners { get; set; } = new();
        /// <summary>Settlements: houses the army burnt (the n-th house the village builder places) and when.</summary>
        public List<Burn> Burnt { get; set; } = new();
    }

    public sealed record Burn(int House, int At);

    public enum ActKind { Tax, Arrest, Reprisal, Convoy }
    public enum ActState { Pending, Active, Done, Foiled }

    /// <summary>Something a side does (build step 2: the Garrison's acts). Pending until <see cref="Start"/> (an
    /// absolute game hour), active for <see cref="Hours"/>, then done, unless you foil it first.</summary>
    public sealed class Act
    {
        public int Id { get; set; }
        public ActKind Kind { get; set; }
        /// <summary>Where it happens: the village (tax, arrest, reprisal) or the checkpoint a convoy goes to.</summary>
        public int Site { get; set; }
        /// <summary>The checkpoint the soldiers come from (convoys: -1, they come from the town).</summary>
        public int From { get; set; } = -1;
        public int Start { get; set; }
        public int Hours { get; set; }
        public int Men { get; set; }
        public ActState State { get; set; }
        /// <summary>Arrests: who they've come for. Convoys: "reoccupy" when the checkpoint was empty.</summary>
        public string Detail { get; set; } = "";
        /// <summary>You've taken the operation against it: it waits (nothing starts or finishes) until that's over.</summary>
        public bool Claimed { get; set; }
        public int End => Start + Hours;
    }

    public sealed record Note(int Day, int Hour, string Text, int Site = -1);

    /// <summary>What goes in the file (one per world).</summary>
    private sealed class State
    {
        public int Day { get; set; } = 1;
        public int Hour { get; set; } = -1;
        public Dictionary<string, float> Standing { get; set; } = new();
        public Dictionary<string, string> StandingWhy { get; set; } = new();
        public Dictionary<string, float> Relations { get; set; } = new();
        public List<Place> Places { get; set; } = new();
        public List<Note> History { get; set; } = new();
        public List<Act> Acts { get; set; } = new();
        /// <summary>Points of interest you've found, and the ones whose cache you've searched (Landmarks).</summary>
        public List<string> FoundPlaces { get; set; } = new();
        public List<string> TakenPlaces { get; set; } = new();
        /// <summary>Men at the garrison (Garrison.cs), and hours since it was emptied (0: it isn't).</summary>
        public int GarrisonMen { get; set; } = Garrison.Full;
        public float GarrisonEmptyHours { get; set; }
        public float GarrisonRefillHours { get; set; }
        /// <summary>Villagers held in the garrison's cage ("Young Kiet of Bobai").</summary>
        public List<string> GarrisonPrisoners { get; set; } = new();
        /// <summary>Absolute hours until which: the motor pool is burnt (no taxes, no convoys), the mast is down
        /// (no radio: alarms don't spread, no reprisals), their plans are known (acts on your map).</summary>
        public int GroundedUntil { get; set; }
        public int MastDownUntil { get; set; }
        public int PlansKnownUntil { get; set; }
        public int NextAct { get; set; } = 1;
        /// <summary>The Garrison's hunger: grows by the hour, a rice tax resets it.</summary>
        public float RiceNeed { get; set; } = 12;
    }

    public const float ReoccupyHours = 48, RefillEvery = 24;
    private const string File = "user://region.json";

    private static State _s = new();
    private static readonly Dictionary<int, Place> Index = new();
    private static string _world = "";
    private static Settlements? _towns;

    /// <summary>False in scripted tests: they must not touch the player's saved world.</summary>
    public static bool Persist { get; set; } = true;
    /// <summary>Tests: save here instead (an absolute path), even with Persist off.</summary>
    public static string? TestFile { get; set; }
    /// <summary>Where you are (the clock sets it): nobody re-mans a checkpoint while you're watching it.</summary>
    public static Vector3 PlayerAt { get; set; } = new(1e6f, 0, 1e6f);

    public static int Day => _s.Day;
    /// <summary>Absolute game hours since day 1, 00:00.</summary>
    public static int Now => _s.Day * 24 + Math.Max(0, _s.Hour);
    public static IEnumerable<Act> Acts => _s.Acts;
    public static IEnumerable<Act> Active => _s.Acts.Where(a => a.State == ActState.Active);
    public static Act? ActAt(int site, ActKind? kind = null) =>
        _s.Acts.FirstOrDefault(a => a.Site == site && a.State == ActState.Active && (kind == null || a.Kind == kind));
    private static Random _rng = new(1);
    public static int Hour => _s.Hour;
    public static IReadOnlyList<Note> History => _s.History;
    public static IEnumerable<Place> Places => _s.Places;
    public static event Action<Note>? Noted;

    // ================================================================= reading

    public static Place? At(int site) => Index.TryGetValue(site, out var p) ? p : null;
    public static float Standing(Side side) => side == Side.Villages ? VillageStanding() : _s.Standing.GetValueOrDefault(side.ToString());
    public static string StandingWhy(Side side) => _s.StandingWhy.GetValueOrDefault(side.ToString(), "");
    public static float Relation(Side a, Side b) => a == b ? 100 : _s.Relations.GetValueOrDefault(Key(a, b));
    public static int Men(int site) => At(site)?.Men ?? -1;
    public static Mood MoodAt(int site) => At(site)?.Mood ?? Mood.Calm;

    /// <summary>The villages as one side: the average of how each settlement sees you.</summary>
    private static float VillageStanding()
    {
        var v = _s.Places.Where(p => p.Support != null).Select(p => p.Support!.Value).ToList();
        return v.Count == 0 ? 0 : v.Average();
    }

    public static string Name(Side s) => s switch
    {
        Side.Garrison => "The Garrison", Side.Villages => "The villages", Side.Boatmen => "The Boatmen", Side.Bands => "The Hill Bands", _ => "HQ",
    };

    public static string Describe(Mood m, bool army) => m switch
    {
        Mood.Calm => army ? "steady" : "calm", Mood.Nervous => "nervous", Mood.Frightened => "frightened", Mood.Angry => "angry",
        Mood.Hungry => "hungry", Mood.Celebrating => "celebrating", Mood.Alert => "on alert", _ => "confident",
    };

    public static string Relationship(float r) => r switch
    {
        < -60 => "at war", < -20 => "hostile", < 20 => "uneasy", < 60 => "on good terms", _ => "allies",
    };

    public static string Clock(Note n) => $"DAY {n.Day}  {n.Hour:00}:00";

    // ================================================================= loading and saving

    /// <summary>The world's region, or a fresh one (importing the old village support) if it has none yet.</summary>
    public static void Load(string world, Settlements towns)
    {
        _world = world;
        _towns = towns;
        _s = new State();
        bool found = false;
        string? path = TestFile ?? (Persist ? File : null);
        try
        {
            if (path != null && FileAccess.FileExists(path))
            {
                using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                var all = JsonSerializer.Deserialize<Dictionary<string, State>>(f.GetAsText());
                if (all != null && all.TryGetValue(world, out var mine)) { _s = mine; found = true; }
            }
        }
        catch (Exception e) { GD.PushWarning($"Couldn't read {path}: {e.Message}"); }
        if (!found) Fresh(towns);
        // Places the world gained since the save (a re-bake): add them.
        Index.Clear();
        foreach (var p in _s.Places) Index[p.Site] = p;
        foreach (var site in towns.Sites) if (!Index.ContainsKey(site.Index)) { var p = NewPlace(site); _s.Places.Add(p); Index[p.Site] = p; }
        _rng = new Random(world.GetHashCode() ^ (_s.Day * 7919 + _s.Hour));
        GD.Print($"[region] {(found ? "loaded" : "new")}: day {_s.Day}, {_s.Places.Count} places, {_s.History.Count} notes");
    }

    private static void Fresh(Settlements towns)
    {
        _s.Standing = new()
        {
            [nameof(Side.Garrison)] = -60, [nameof(Side.Boatmen)] = 0, [nameof(Side.Bands)] = -10, [nameof(Side.HQ)] = 20,
        };
        _s.StandingWhy = new()
        {
            [nameof(Side.Garrison)] = "you're the enemy", [nameof(Side.Boatmen)] = "never heard of you",
            [nameof(Side.Bands)] = "another foreign soldier", [nameof(Side.HQ)] = "new in the valley",
        };
        void R(Side a, Side b, float v) => _s.Relations[Key(a, b)] = v;
        R(Side.Garrison, Side.Villages, -30); R(Side.Garrison, Side.Boatmen, -10); R(Side.Garrison, Side.Bands, -80);
        R(Side.Garrison, Side.HQ, -100); R(Side.Villages, Side.Boatmen, 30); R(Side.Villages, Side.Bands, -10);
        R(Side.Villages, Side.HQ, 0); R(Side.Boatmen, Side.Bands, 10); R(Side.Boatmen, Side.HQ, 0); R(Side.Bands, Side.HQ, 20);
        _s.Places = towns.Sites.Select(NewPlace).ToList();
        ImportVillages();
    }

    private static Place NewPlace(Settlements.Site site) => new()
    {
        Site = site.Index,
        Owner = site.Kind == "outpost" ? Side.Garrison : site.IsSettlement ? Side.Villages : Side.Garrison,
        Men = site.Kind == "outpost" ? FullGarrison(site) : 0,
        Supplies = site.Kind == "town" ? 80 : 60,
    };

    /// <summary>A checkpoint near the market town has four men, the others three.</summary>
    public static int FullGarrison(Settlements.Site site) =>
        _towns != null && _towns.Sites.Any(s => s.Kind == "town" && s.Centre.DistanceTo(site.Centre) < 1500) ? 4 : 3;

    /// <summary>One time: how villages felt about you before the region existed (user://villages.json).</summary>
    private static void ImportVillages()
    {
        const string old = "user://villages.json";
        if (!Persist || TestFile != null || !FileAccess.FileExists(old)) return;
        try
        {
            using var f = FileAccess.Open(old, FileAccess.ModeFlags.Read);
            using var doc = JsonDocument.Parse(f.GetAsText());
            if (!doc.RootElement.TryGetProperty(_world, out var w)) return;
            int n = 0;
            foreach (var p in w.EnumerateObject())
            {
                var place = _s.Places.FirstOrDefault(x => x.Site == int.Parse(p.Name));
                if (place != null) { place.Support = (float)p.Value.GetDouble(); n++; }
            }
            GD.Print($"[region] imported support for {n} villages from villages.json");
        }
        catch (Exception e) { GD.PushWarning($"Couldn't import {old}: {e.Message}"); }
    }

    public static void Save()
    {
        string? path = TestFile ?? (Persist ? File : null);
        if (_world == "" || path == null) return;
        try
        {
            var all = new Dictionary<string, State>();
            if (FileAccess.FileExists(path))
            {
                using var r = FileAccess.Open(path, FileAccess.ModeFlags.Read);
                try { all = JsonSerializer.Deserialize<Dictionary<string, State>>(r.GetAsText()) ?? all; } catch (JsonException) { }
            }
            all[_world] = _s;
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Write);
            f.StoreString(JsonSerializer.Serialize(all));
        }
        catch (Exception e) { GD.PushWarning($"Couldn't save {path}: {e.Message}"); }
    }

    /// <summary>Forget everything (tests).</summary>
    public static void Reset() { if (_towns != null) { _s = new State(); Fresh(_towns); Index.Clear(); foreach (var p in _s.Places) Index[p.Site] = p; } }

    // ================================================================= the hourly tick

    /// <summary>The clock has reached <paramref name="hour"/> (0..23): one tick for every whole hour since the last.
    /// Returns the notes those ticks wrote.</summary>
    public static List<Note> AdvanceTo(int hour)
    {
        var made = new List<Note>();
        if (_s.Hour < 0) { _s.Hour = hour; Save(); return made; }
        int steps = (hour - _s.Hour + 24) % 24;
        int before = _s.History.Count;
        for (int k = 0; k < steps; k++)
        {
            _s.Hour = (_s.Hour + 1) % 24;
            if (_s.Hour == 0) _s.Day++;
            Tick();
        }
        if (steps > 0) Save();
        made.AddRange(_s.History.Skip(before));
        return made;
    }

    private static void Tick()
    {
        foreach (var p in _s.Places)
        {
            var site = Site(p.Site);
            if (site == null) continue;
            // Moods wear off.
            if (p.Mood != Mood.Calm && (p.MoodHours -= 1) <= 0) { p.Mood = Mood.Calm; p.Why = ""; p.MoodHours = 0; }
            if (site.Kind == "outpost")
            {
                int full = FullGarrison(site);
                bool convoying = _s.Acts.Any(a => a.Kind == ActKind.Convoy && a.Site == p.Site && a.State is ActState.Pending or ActState.Active);
                if (p.Men == 0)
                {
                    p.EmptyHours++;
                    if (p.EmptyHours >= ReoccupyHours && !convoying && !Grounded) Plan(ActKind.Convoy, p.Site, -1, 0, 2, 2, "reoccupy");
                }
                else if (p.Men < full && (p.RefillHours += 1) >= RefillEvery && !convoying && !Grounded)
                    Plan(ActKind.Convoy, p.Site, -1, 0, 2, Math.Min(2, full - p.Men), "");
            }
            else if (site.IsSettlement)
            {
                // Stores grow back slowly toward normal (the army's rice tax pulls them down).
                float normal = site.Kind == "town" ? 80 : 60;
                p.Supplies += Math.Clamp(normal - p.Supplies, -.3f, .3f);
                if (p.Mood == Mood.Hungry && p.Supplies > 35) { p.Mood = Mood.Calm; p.Why = ""; }
            }
        }
        RunActs();
        GarrisonTick();
        Think();
    }

    // ================================================================= the Garrison acts (build step 2)

    private static Act Plan(ActKind kind, int site, int from, int inHours, int hours, int men, string detail)
    {
        var a = new Act { Id = _s.NextAct++, Kind = kind, Site = site, From = from, Start = Now + inHours, Hours = hours, Men = men, Detail = detail };
        _s.Acts.Add(a);
        GD.Print($"[region] planned #{a.Id} {kind} at {Site(site)?.Name} in {inHours} h for {hours} h ({men} men{(detail != "" ? ", " + detail : "")})");
        return a;
    }

    /// <summary>Start what's due, finish what's over, forget the old.</summary>
    private static void RunActs()
    {
        foreach (var a in _s.Acts.ToList())
        {
            if (a.Claimed) { if (a.State == ActState.Pending) a.Start = Math.Max(a.Start, Now); else if (a.State == ActState.Active) a.Hours = Math.Max(a.Hours, Now - a.Start + 1); continue; }
            if (a.State == ActState.Pending && a.Start <= Now) Begin(a);
            else if (a.State == ActState.Active && a.End <= Now)
            {
                // Nobody re-mans a checkpoint under your nose: the convoy is "held up on the road" until you've gone.
                if (a.Kind == ActKind.Convoy && Site(a.Site) is { } cp && PlayerAt.DistanceTo(cp.Centre) < 700) { a.Hours++; continue; }
                Finish(a);
            }
        }
        _s.Acts.RemoveAll(a => a.State is ActState.Done or ActState.Foiled && Now - a.End > 72);
    }

    private static void Begin(Act a)
    {
        a.State = ActState.Active;
        var s = Site(a.Site);
        if (s == null) { a.State = ActState.Done; return; }
        string from = Site(a.From)?.Name ?? "the town";
        switch (a.Kind)
        {
            case ActKind.Tax:
                Shake(a.Site, Mood.Nervous, a.Hours, "soldiers are taking the rice", note: false);
                Add($"Soldiers from {from} are in {s.Name}, taking rice.", a.Site);
                break;
            case ActKind.Arrest:
                Shake(a.Site, Mood.Frightened, a.Hours + 2, "soldiers are searching the houses", note: false);
                Add($"Soldiers from {from} came to {s.Name} looking for {a.Detail}.", a.Site);
                break;
            case ActKind.Reprisal:
                Shake(a.Site, Mood.Frightened, a.Hours + 2, "the army came to punish them", note: false);
                Add($"Soldiers are in {s.Name}. Angry ones. Someone has to pay for what happened.", a.Site);
                break;
            case ActKind.Convoy:
                Add(a.Detail == "reoccupy" ? $"A jeep with soldiers is on the road to {s.Name}." : $"A supply jeep set off for {s.Name}.", a.Site);
                break;
        }
    }

    private static void Finish(Act a)
    {
        a.State = ActState.Done;
        var s = Site(a.Site)!;
        var p = At(a.Site)!;
        switch (a.Kind)
        {
            case ActKind.Tax:
                p.Supplies = Math.Max(0, p.Supplies - 30);
                if (p.Supplies < 25) Shake(p, Mood.Hungry, 48, "the army took their rice");
                else Shake(p, Mood.Angry, 12, "the army took their rice");
                Relate(Side.Garrison, Side.Villages, -3);
                Add($"The army took {s.Name}'s rice. {(p.Supplies < 25 ? "There's not much left to eat." : "They're not happy.")}", a.Site);
                break;
            case ActKind.Arrest:
            {
                // Half the prisoners go up to the garrison's cage (if there's a garrison to go to).
                bool toGarrison = Garrison.Site != null && _s.GarrisonMen > 0 && _rng.NextDouble() < .5;
                if (toGarrison) _s.GarrisonPrisoners.Add($"{a.Detail} of {s.Name}");
                else if (At(a.From) is { } cell) cell.Prisoners.Add($"{a.Detail} of {s.Name}");
                Shake(p, Mood.Frightened, 24, $"the army took {a.Detail}");
                Relate(Side.Garrison, Side.Villages, -4);
                Add($"The army took {a.Detail} from {s.Name} to {(toGarrison ? Garrison.Site!.Value.Name : Site(a.From)?.Name ?? "a camp")}.", a.Site);
                break;
            }
            case ActKind.Reprisal:
                p.Supplies = Math.Max(0, p.Supplies - 20);
                p.Burnt.Add(new Burn(_rng.Next(0, s.Kind == "hamlet" ? 3 : 8), Now));
                Shake(p, Mood.Frightened, 36, "the army burnt a house");
                Relate(Side.Garrison, Side.Villages, -10);
                Add($"The army burnt a house in {s.Name}. They say it was {(a.Detail != "" ? a.Detail : "a warning")}.", a.Site);
                DeadRecon.People.Support.Change(a.Site, -6, "the army punished them for what you did");
                break;
            case ActKind.Convoy:
                p.Owner = Side.Garrison; p.RefillHours = 0;
                if (a.Detail == "reoccupy")
                {
                    p.Men = a.Men; p.EmptyHours = 0;
                    Shake(p, Mood.Alert, 24, "they lost this place once");
                    Add($"The army is back at {s.Name}. {Count(a.Men)} men, for now.", a.Site);
                }
                else
                {
                    p.Men += a.Men;
                    Add($"The supply jeep reached {s.Name}. {Count(p.Men)} men there now.", a.Site);
                }
                break;
        }
        Save();
    }

    /// <summary>You stopped it: every soldier on it is down (or the convoy is wrecked).</summary>
    public static void Foil(int id)
    {
        var a = _s.Acts.FirstOrDefault(x => x.Id == id);
        if (a == null || a.State is ActState.Done or ActState.Foiled) return;
        a.State = ActState.Foiled;
        var s = Site(a.Site)!;
        switch (a.Kind)
        {
            case ActKind.Tax:
                Shake(a.Site, Mood.Celebrating, 12, "the rice is still theirs", force: true);
                DeadRecon.People.Support.Change(a.Site, 12, "you stopped the army taking their rice");
                Add($"The rice tax at {s.Name} never got back to the army.", a.Site);
                MaybeReprisal(a.Site, .5f, "for the rice that never reached them");
                break;
            case ActKind.Arrest:
                Shake(a.Site, Mood.Celebrating, 12, $"{a.Detail} is still home", force: true);
                DeadRecon.People.Support.Change(a.Site, 15, $"you stopped them taking {a.Detail}");
                Add($"The soldiers who came for {a.Detail} in {s.Name} never left.", a.Site);
                MaybeReprisal(a.Site, .4f, "for the soldiers who never came back");
                break;
            case ActKind.Reprisal:
                Shake(a.Site, Mood.Celebrating, 12, "the soldiers who came to punish them are dead", force: true);
                DeadRecon.People.Support.Change(a.Site, 20, "you protected them from the army");
                Add($"The army came to punish {s.Name}, and didn't come back.", a.Site);
                break;
            case ActKind.Convoy:
                if (At(a.Site) is { } p) p.RefillHours = 0;
                Add($"The jeep for {s.Name} never arrived.", a.Site);
                break;
        }
        Nudge(Side.Garrison, -5, a.Kind switch
        {
            ActKind.Tax => $"you stopped the rice tax at {s.Name}", ActKind.Arrest => $"you stopped an arrest at {s.Name}",
            ActKind.Reprisal => $"you stopped a reprisal at {s.Name}", _ => $"you hit the convoy to {s.Name}",
        });
        Nudge(Side.Bands, 2, "the army is having a bad week");
        Save();
    }

    /// <summary>The army's answer to losing a checkpoint or a tax: the nearest village pays for it, later.</summary>
    private static void MaybeReprisal(int nearSite, float chance, string why)
    {
        if (MastDown) return;   // (no radio: nobody orders one)
        if (_towns == null || _rng.NextDouble() > chance) return;
        var at = Site(nearSite)!.Centre;
        var village = _towns.Sites.Where(x => x.IsSettlement && x.Centre.DistanceTo(at) < 1500).OrderBy(x => x.Centre.DistanceTo(at)).FirstOrDefault();
        if (village == null || _s.Acts.Any(a => a.Kind == ActKind.Reprisal && a.Site == village.Index && a.State is ActState.Pending or ActState.Active)) return;
        var from = NearestManned(village.Centre);
        Plan(ActKind.Reprisal, village.Index, from?.Index ?? -1, _rng.Next(6, 19), 2, 5, why);
    }

    /// <summary>The Garrison's mind, once an hour: rice when it's hungry, an arrest now and then (more when nervous).</summary>
    private static void Think()
    {
        if (_towns == null) return;
        _s.RiceNeed += 1;
        bool day = _s.Hour is >= 7 and <= 15;
        int busy = _s.Acts.Count(a => a.State is ActState.Pending or ActState.Active && a.Kind != ActKind.Convoy);
        if (!day || busy >= 2) return;

        if (_s.RiceNeed >= 30 && !Grounded && !_s.Acts.Any(a => a.Kind == ActKind.Tax && a.State is ActState.Pending or ActState.Active))
        {
            var choices = _towns.Sites.Where(x => x.IsSettlement && x.Kind != "town" && At(x.Index)!.Supplies >= 35 && NearestManned(x.Centre) is { } cp && cp.Centre.DistanceTo(x.Centre) < 3000)
                .OrderByDescending(x => At(x.Index)!.Supplies).Take(5).ToList();
            if (choices.Count > 0)
            {
                var v = choices[_rng.Next(choices.Count)];
                var from = NearestManned(v.Centre)!;
                Plan(ActKind.Tax, v.Index, from.Index, 1, 3, 3, "");
                Add($"The army is short of rice. Word is they're going to {v.Name} for it.", v.Index);
                _s.RiceNeed = 0;
                return;
            }
        }

        bool nervous = _s.Places.Any(x => x.Mood == Mood.Alert);
        if (_rng.NextDouble() < (nervous ? .05 : .015))
        {
            var cp = _s.Places.Where(x => x.Men > 0 && (!nervous || x.Mood == Mood.Alert) && Site(x.Site)?.Kind == "outpost").OrderBy(_ => _rng.Next()).FirstOrDefault();
            if (cp == null) return;
            var at = Site(cp.Site)!.Centre;
            var v = _towns.Sites.Where(x => x.IsSettlement && x.Centre.DistanceTo(at) < 2500).OrderBy(_ => _rng.Next()).FirstOrDefault();
            if (v == null || ActAt(v.Index) != null) return;
            string[] who = DeadRecon.Data.Content.Strings("arrest_names", new[] { "Young Kiet", "Brother Hoa", "Cousin Vinh", "the schoolteacher", "the headman's son", "Old Bao's grandson", "the boatman's boy", "Sister Lan" });
            Plan(ActKind.Arrest, v.Index, cp.Site, 0, 2, 3, who[_rng.Next(who.Length)]);
        }
    }

    private static Settlements.Site? NearestManned(Vector3 at) =>
        _towns?.Sites.Where(x => x.Kind == "outpost" && At(x.Index) is { Men: > 0 }).OrderBy(x => x.Centre.DistanceTo(at)).FirstOrDefault();

    private static void Relate(Side a, Side b, float delta) => _s.Relations[Key(a, b)] = Math.Clamp(Relation(a, b) + delta, -100, 100);

    private static string Count(int n) => n switch { 1 => "One", 2 => "Two", 3 => "Three", 4 => "Four", 5 => "Five", _ => n.ToString() };

    // ================================================================= places you've found (Landmarks)

    public static bool HasFound(string id) => _s.FoundPlaces.Contains(id);
    public static void Found(string id) { if (!_s.FoundPlaces.Contains(id)) { _s.FoundPlaces.Add(id); Save(); } }
    public static bool HasTaken(string id) => _s.TakenPlaces.Contains(id);
    public static void Took(string id) { if (!_s.TakenPlaces.Contains(id)) { _s.TakenPlaces.Add(id); Save(); } }

    // ================================================================= the garrison (Garrison.cs)

    public static bool Grounded => Now < _s.GroundedUntil;
    public static bool MastDown => Now < _s.MastDownUntil;
    public static bool PlansKnown => Now < _s.PlansKnownUntil;
    public static IReadOnlyList<string> GarrisonPrisoners => _s.GarrisonPrisoners;

    /// <summary>An operation at the garrison worked: what it does to the valley.</summary>
    public static void GarrisonHit(string what)
    {
        string name = Garrison.Site?.Name ?? "the garrison";
        switch (what)
        {
            case "motorpool":
                _s.GroundedUntil = Now + 72;
                Add($"The jeeps at {name} burnt. No convoys, no tax runs, until they get new ones.");
                Nudge(Side.Garrison, -8, $"you burnt their motor pool");
                foreach (var p in _s.Places) if (Site(p.Site) is { IsSettlement: true }) Shake(p, Mood.Celebrating, 6, "the army's jeeps burnt");
                break;
            case "mast":
                _s.MastDownUntil = Now + 72;
                Add($"{name}'s radio mast is down. The checkpoints can't call anyone.");
                Nudge(Side.Garrison, -6, "you brought down their mast");
                break;
            case "papers":
                _s.PlansKnownUntil = Now + 48;
                Add($"HQ has {name}'s duty roster: where the army goes next is on your map for two days.");
                Nudge(Side.HQ, 6, "you stole the garrison's duty roster");
                break;
            case "prisoners":
                foreach (var who in _s.GarrisonPrisoners.ToList())
                {
                    string village = who.Contains(" of ") ? who.Split(" of ")[1] : "";
                    var site = _towns?.Sites.FirstOrDefault(x => x.Name == village);
                    if (site != null) Released(-1, who, site.Index);
                }
                _s.GarrisonPrisoners.Clear();
                Nudge(Side.Garrison, -6, $"you emptied the cage at {name}");
                break;
        }
        Save();
    }

    /// <summary>Tests: an arrest straight to the garrison.</summary>
    public static void TestGarrisonPrisoner(string who) { _s.GarrisonPrisoners.Add(who); Save(); }

    public static int GarrisonMen => _s.GarrisonMen;
    /// <summary>You're close enough to see it: nobody arrives or leaves while you watch.</summary>
    public static bool GarrisonWatched { get; set; }

    /// <summary>Men killed at the garrison (all of them: it's emptied).</summary>
    public static void GarrisonLost(int dead)
    {
        if (dead <= 0) return;
        _s.GarrisonMen = Math.Max(0, _s.GarrisonMen - dead);
        _s.GarrisonRefillHours = 0;
        string name = Garrison.Site?.Name ?? "the garrison";
        if (_s.GarrisonMen == 0)
        {
            _s.GarrisonEmptyHours = 0;
            Add($"{name} has fallen. The army will want it back.");
            Nudge(Side.Garrison, -25, $"you took {name}");
            Nudge(Side.HQ, 15, $"you took {name}");
            Nudge(Side.Bands, 8, "the army lost its garrison");
            Relate(Side.Garrison, Side.Villages, -5);
            foreach (var p in _s.Places)
                if (Site(p.Site) is { } s && s.IsSettlement && Garrison.Site is { } g && s.Centre.DistanceTo(g.At) < 2500) Shake(p, Mood.Celebrating, 24, $"{name} has fallen");
            foreach (var p in _s.Places) if (Site(p.Site)?.Kind == "outpost") Shake(p, Mood.Alert, 36, $"{name} fell");
        }
        else Add($"{name} lost {dead} men. {_s.GarrisonMen} left.");
        Save();
    }

    /// <summary>Hourly: the garrison fills up again, a man at a time; emptied, a new one comes after three days.</summary>
    private static void GarrisonTick()
    {
        if (Garrison.Site == null || GarrisonWatched) return;
        if (_s.GarrisonMen == 0)
        {
            if ((_s.GarrisonEmptyHours += 1) >= 72) { _s.GarrisonMen = Garrison.Full / 2; _s.GarrisonEmptyHours = 0; Add($"Trucks came up the road: {Garrison.Site.Value.Name} has soldiers again. Eight, for now."); }
        }
        else if (_s.GarrisonMen < Garrison.Full && (_s.GarrisonRefillHours += 1) >= 8) { _s.GarrisonMen++; _s.GarrisonRefillHours = 0; }
    }

    // ================================================================= operations against the acts (build step 3)

    /// <summary>You took the operation against this act: it holds still until the operation's over.</summary>
    public static void Claim(int id) { if (_s.Acts.FirstOrDefault(a => a.Id == id) is { } a) { a.Claimed = true; Save(); } }
    public static void Unclaim(int id) { if (_s.Acts.FirstOrDefault(a => a.Id == id) is { } a && a.Claimed) { a.Claimed = false; Save(); } }
    /// <summary>A new operation: claims from one you walked away from let go.</summary>
    public static void UnclaimAllBut(int id) { foreach (var a in _s.Acts) if (a.Id != id) a.Claimed = false; }

    /// <summary>You brought a prisoner home.</summary>
    public static void Released(int checkpoint, string prisoner, int village)
    {
        At(checkpoint)?.Prisoners.Remove(prisoner);
        string name = prisoner.Split(" of ")[0];
        if (village >= 0)
        {
            Shake(village, Mood.Celebrating, 12, $"{name} is home", force: true);
            DeadRecon.People.Support.Change(village, 20, $"you brought {name} home");
        }
        Nudge(Side.Garrison, -4, $"you took {name} out of their cage");
        Add($"{name} is home{(Site(village) is { } v ? " in " + v.Name : "")}. The army doesn't know how.", village);
        Save();
    }

    /// <summary>You ambushed the tax party: the rice goes home (stopped before it was taken, or carried back after).</summary>
    public static void RiceSaved(int act, int village)
    {
        var a = _s.Acts.FirstOrDefault(x => x.Id == act);
        if (a != null) a.Claimed = false;
        if (a != null && a.State is ActState.Pending or ActState.Active) { if (a.State == ActState.Pending) a.State = ActState.Active; Foil(act); return; }
        if (At(village) is { } p)
        {
            p.Supplies = Math.Min(100, p.Supplies + 30);
            if (p.Mood is Mood.Hungry or Mood.Angry) { p.Mood = Mood.Calm; p.Why = ""; }
            Shake(village, Mood.Celebrating, 12, "the rice came back", force: true);
            DeadRecon.People.Support.Change(village, 12, "you brought their rice back");
        }
        Nudge(Side.Garrison, -5, "you ambushed their tax party");
        Add($"The tax party never got back. {Site(village)?.Name}'s rice went home.", village);
        Save();
    }

    /// <summary>Tests: plan an act to start now (or in <paramref name="inHours"/>).</summary>
    public static Act TestPlan(ActKind kind, int site, int from, int hours, int men, string detail = "", int inHours = 0) =>
        Plan(kind, site, from, inHours, hours, men, detail);
    /// <summary>Tests: run the acts now (start what's due) without waiting for the next hour.</summary>
    public static void TestRunActs() => RunActs();

    // ================================================================= what happens (the game reports in)

    /// <summary>A side thinks better or worse of you.</summary>
    public static void Nudge(Side side, float delta, string why)
    {
        if (side == Side.Villages || delta == 0) return;   // (villages: per village, through Support)
        string k = side.ToString();
        _s.Standing[k] = Math.Clamp(_s.Standing.GetValueOrDefault(k) + delta, -100, 100);
        _s.StandingWhy[k] = why;
        GD.Print($"[region] {Name(side)} {(delta > 0 ? "+" : "")}{delta:0}: {why}");
        Save();
    }

    /// <summary>How a village sees you (null: never changed: the caller's starting value).</summary>
    public static float? SupportOf(int site) => At(site)?.Support;
    public static void SetSupport(int site, float v) { if (At(site) is { } p) { p.Support = v; Save(); } }

    /// <summary>A place's mood changes, if the new one is at least as strong as what they're feeling now.</summary>
    public static void Shake(int site, Mood mood, float hours, string why, bool note = true, bool force = false)
    {
        if (At(site) is not { } p) return;
        if (force) p.MoodHours = 0;   // (good news that settles what they were afraid of)
        if (!Shake(p, mood, hours, why)) return;
        if (note && Site(site) is { } s) Add($"{s.Name} is {Describe(mood, s.Kind == "outpost")}: {why}.", site);
        Save();
    }

    private static int Weight(Mood m) => m switch { Mood.Calm => 0, Mood.Confident => 1, Mood.Nervous => 2, Mood.Celebrating => 3, Mood.Hungry => 3, Mood.Alert => 4, Mood.Angry => 5, _ => 6 };

    private static bool Shake(Place p, Mood mood, float hours, string why)
    {
        if (p.Mood != Mood.Calm && Weight(mood) < Weight(p.Mood) && p.MoodHours > 1) return false;   // (forced: MoodHours is 0)
        bool same = p.Mood == mood;
        p.Mood = mood; p.MoodHours = Math.Max(hours, same ? p.MoodHours : 0); p.Why = why;
        return !same;
    }

    /// <summary>A checkpoint's garrison as you left it (the men still standing).</summary>
    public static void GarrisonLeft(int site, int men)
    {
        if (At(site) is not { } p || p.Men == men) return;
        if (men < p.Men) { p.RefillHours = 0; Shake(site, Mood.Alert, 8, "they've lost men"); }
        p.Men = men;
        Save();
    }

    /// <summary>Every man at a checkpoint is down.</summary>
    public static void CheckpointCleared(int site)
    {
        if (At(site) is not { } p || Site(site) is not { } s) return;
        p.Men = 0; p.EmptyHours = 0; p.Mood = Mood.Calm; p.Why = "";
        Add($"{s.Name} was wiped out. Nobody's manning it.", site);
        Nudge(Side.Garrison, -8, $"you cleared {s.Name}");
        Nudge(Side.Bands, 3, "someone is hurting the army");
        if (_towns == null) return;
        foreach (var o in _towns.Sites)
        {
            float d = o.Centre.DistanceTo(s.Centre);
            if (o.Kind == "outpost" && o.Index != site && d < 2500)
            {
                Shake(o.Index, Mood.Alert, 12, $"{s.Name} went quiet");
                if (At(o.Index) is { Men: > 0 } q && q.Men <= FullGarrison(o)) q.Men++;   // one more man on the gate
            }
            else if (o.IsSettlement && d < 1500) Shake(o.Index, Mood.Celebrating, 8, $"{s.Name} is gone", note: false);
        }
        MaybeReprisal(site, .6f, $"for what happened at {s.Name}");
        Save();
    }

    /// <summary>Shooting in a village, a villager hurt or killed.</summary>
    public static void VillageShaken(int site, bool killed, bool hurt)
    {
        if (killed) Shake(site, Mood.Angry, 24, "a villager was killed");
        else if (hurt) Shake(site, Mood.Frightened, 8, "a villager was shot");
        else Shake(site, Mood.Nervous, 3, "shooting in the village", note: false);
    }

    /// <summary>An operation's end. Near a village (the camp you hit, the trader you saw home): it hears of it.</summary>
    public static void OperationEnded(bool won, string name, int nearVillage)
    {
        Nudge(Side.HQ, won ? 4 : -3, won ? $"{name}: done" : $"{name}: failed");
        if (won && nearVillage >= 0) Shake(nearVillage, Mood.Celebrating, 6, "the soldiers had a bad night", note: false);
        if (won) Add($"HQ: {name} done.");
    }

    // ================================================================= helpers

    private static Settlements.Site? Site(int i) => _towns != null && i >= 0 && i < _towns.Sites.Count ? _towns.Sites[i] : null;

    private static void Add(string text, int site = -1)
    {
        var n = new Note(_s.Day, Math.Max(0, _s.Hour), text, site);
        _s.History.Add(n);
        if (_s.History.Count > 60) _s.History.RemoveAt(0);
        GD.Print($"[region] day {n.Day} {n.Hour:00}:00  {text}");
        Noted?.Invoke(n);
    }

    /// <summary>A hash that's the same every run (string.GetHashCode isn't: .NET salts it per process), for anything
    /// placed from a name: the same world must put its garrison and landmarks in the same places every session.</summary>
    public static uint StableHash(string text)
    {
        uint h = 2166136261;
        foreach (char ch in text) { h ^= ch; h *= 16777619; }
        return h;
    }

    private static string Key(Side a, Side b) => a < b ? $"{a}-{b}" : $"{b}-{a}";
}

/// <summary>Turns the region's hours: watches the time of day and ticks once per game hour crossed (sleeping or the
/// debug skip cross several at once; the radio then says what happened meanwhile).</summary>
public partial class RegionClock : Node
{
    public Node3D? Player;

    public override void _Ready()
    {
        if (TimeOfDay.Current is not { } t) return;
        // Time passed between sessions: from where the save left off to where this one starts.
        Report(Region.AdvanceTo((int)t.Hour), "While you were away");
    }

    public override void _Process(double delta)
    {
        if (Player != null && IsInstanceValid(Player)) Region.PlayerAt = Player.GlobalPosition;
        if (TimeOfDay.Current is not { } t || (int)t.Hour == Region.Hour) return;
        var notes = Region.AdvanceTo((int)t.Hour);
        Report(notes, "While you slept");
    }

    /// <summary>A jump of several hours: a short summary on the radio. Single hours speak through their own notes.</summary>
    private static void Report(List<Region.Note> notes, string lead)
    {
        if (notes.Count == 0) return;
        foreach (var n in notes) DeadRecon.Base.Chatter.Add("Valley", n.Text);
        if (notes.Count > 1) DeadRecon.UI.Hud.Toast($"{lead}: {notes.Count} things happened in the valley (radio, page 5)");
        else DeadRecon.UI.Hud.Toast(notes[0].Text);
    }
}
