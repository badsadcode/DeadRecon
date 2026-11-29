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
                bool watched = PlayerAt.DistanceTo(site.Centre) < 700;
                if (p.Men == 0)
                {
                    p.EmptyHours++;
                    if (p.EmptyHours >= ReoccupyHours && !watched)
                    {
                        p.Men = 2; p.EmptyHours = 0; p.RefillHours = 0; p.Owner = Side.Garrison;
                        Shake(p, Mood.Alert, 24, "they lost this place once");
                        Add($"The army is back at {site.Name}. Two men, for now.", p.Site);
                    }
                }
                else if (p.Men < full && (p.RefillHours += 1) >= RefillEvery && !watched)
                {
                    p.Men++; p.RefillHours = 0;
                    Add($"Another soldier walked up the road to {site.Name}. {p.Men} there now.", p.Site);
                }
            }
            else if (site.IsSettlement)
            {
                // Stores settle back toward normal (step 2 brings the army's rice tax that pulls them down).
                float normal = site.Kind == "town" ? 80 : 60;
                p.Supplies += Math.Clamp(normal - p.Supplies, -.5f, .5f);
            }
        }
    }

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
    public static void Shake(int site, Mood mood, float hours, string why, bool note = true)
    {
        if (At(site) is not { } p) return;
        if (!Shake(p, mood, hours, why)) return;
        if (note && Site(site) is { } s) Add($"{s.Name} is {Describe(mood, s.Kind == "outpost")}: {why}.", site);
        Save();
    }

    private static int Weight(Mood m) => m switch { Mood.Calm => 0, Mood.Confident => 1, Mood.Nervous => 2, Mood.Celebrating => 3, Mood.Hungry => 3, Mood.Alert => 4, Mood.Angry => 5, _ => 6 };

    private static bool Shake(Place p, Mood mood, float hours, string why)
    {
        if (p.Mood != Mood.Calm && Weight(mood) < Weight(p.Mood) && p.MoodHours > 1) return false;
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
