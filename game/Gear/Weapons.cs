using System.Collections.Generic;
using System.Linq;

namespace DeadRecon.Gear;

/// <summary>
/// A gun: its BadGun model and how it handles. Data: the "weapons" section (content/game/weapons.json, mods add more
/// by id). Generate a model with BadGun (tools/weapons/README.md), drop it in assets/weapons/guns and add an entry.
/// </summary>
/// <param name="Sight">"scope" (the model's own scope: zoom FOV <paramref name="ScopeFov"/>, gun hides) or "irons".</param>
/// <param name="Rpm">Rounds per minute. Below ~120 it's a bolt or pump: one shot per click whatever the mode.</param>
/// <param name="Pellets">More than 1: a shotgun (each pellet does <paramref name="Damage"/>, spread <paramref name="PelletSpread"/>).</param>
/// <param name="Noise">Multiplies how far guards hear it (1 = rifle, 260 m).</param>
/// <param name="GuardWeight">How often guards carry it (0 = never).</param>
public sealed record WeaponDef(
    string Id, string Name, string Description, string Model,
    float Rpm = 600, float Damage = 34, int Capacity = 20, bool Auto = true,
    float HipSpread = .014f, float AimSpread = .0006f, float Recoil = 1, float Noise = 1,
    string Sight = "scope", float ScopeFov = 11, int Pellets = 1, float PelletSpread = .03f, float Kg = 4.2f,
    float GuardWeight = 1, float GuardDamage = 22,
    string Family = "rifle", string OpticMount = "rail", string MuzzleMount = "thread", string SideMount = "rail", string UnderMount = "rail",
    string StockOptic = "", string StockMuzzle = "Flash hider", string Ammo = "rifle_762_box_20", string Feed = "box")
{
    public const string Default = "rifle_97232";

    /// <summary>The BadGun data next to the model, if it was exported with it (Interchange).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Interchange.Gun? Data => Interchange.GunAt(Model);

    private static readonly WeaponDef[] Builtin =
    {
        new("rifle_97232", "Scoped battle rifle", "Your old friend: a heavy rifle with a 6x scope. Accurate, loud, reliable.",
            "res://assets/weapons/guns/BadGun_rifle_jungle_1960s_97232.glb", 600, 34, 20, GuardWeight: .6f, Family: "rifle", OpticMount: "dovetail", MuzzleMount: "thread", SideMount: "rail", UnderMount: "rail", StockOptic: "6x field scope", Ammo: "rifle_762_box_20", Feed: "box"),
        new("rifle_4121", "Black rifle", "Light, quick and plasticky. Thirty rounds, iron sights, a bayonet you'll never use.",
            "res://assets/weapons/guns/BadGun_rifle_jungle_1960s_4121.glb", 720, 30, 30, Sight: "irons", Recoil: .85f, AimSpread: .0011f, Kg: 3.4f, GuardWeight: 1.4f, Family: "rifle", OpticMount: "rail", MuzzleMount: "thread", SideMount: "rail", UnderMount: "rail", StockOptic: "Iron sights", Ammo: "rifle_762_box_30", Feed: "box"),
        new("smg_3310", "Wire-stock SMG", "Spits pistol rounds very fast. Brilliant up close, hopeless past fifty metres.",
            "res://assets/weapons/guns/BadGun_smg_jungle_1960s_3310.glb", 880, 20, 32, Sight: "irons", HipSpread: .009f, AimSpread: .0028f, Recoil: .55f, Noise: .8f, Kg: 3f, GuardWeight: 1, GuardDamage: 16, Family: "smg", OpticMount: "rail", MuzzleMount: "thread", SideMount: "rail", UnderMount: "none", StockOptic: "Iron sights", Ammo: "pistol_9_box_23", Feed: "box"),
        new("shotgun_5507", "Pump shotgun", "Eight pellets of very strong opinion. Six shells. Pump between shots.",
            "res://assets/weapons/guns/BadGun_shotgun_jungle_1960s_5507.glb", 70, 16, 6, false, HipSpread: .006f, AimSpread: .002f, Recoil: 2.2f, Sight: "irons", Pellets: 8, PelletSpread: .035f, Kg: 3.6f, GuardWeight: .5f, GuardDamage: 30, Family: "shotgun", OpticMount: "none", MuzzleMount: "none", SideMount: "rail", UnderMount: "none", StockOptic: "Bead sight", Ammo: "shell_12", Feed: "tube"),
        new("sniper_6633", "Suppressed marksman rifle", "Bolt action, built-in suppressor, 9x scope. One shot, one very surprised man.",
            "res://assets/weapons/guns/BadGun_sniper_jungle_1960s_6633.glb", 50, 95, 5, false, HipSpread: .03f, AimSpread: .00015f, Recoil: 2f, Noise: .35f, ScopeFov: 7.5f, Kg: 5.4f, GuardWeight: .15f, GuardDamage: 40, Family: "sniper", OpticMount: "dovetail", MuzzleMount: "integral", SideMount: "none", UnderMount: "none", StockOptic: "9x scope", Ammo: "rifle_762_box_6", Feed: "box"),
        new("lmg_7741", "Light machine gun", "A hundred rounds in a box and a bipod you can't use standing. Heavy. Very, very persuasive.",
            "res://assets/weapons/guns/BadGun_lmg_jungle_1960s_7741.glb", 650, 34, 100, HipSpread: .02f, AimSpread: .0016f, Recoil: 1.25f, Noise: 1.15f, Sight: "irons", Kg: 9f, GuardWeight: .25f, Family: "lmg", OpticMount: "rail", MuzzleMount: "thread", SideMount: "rail", UnderMount: "none", StockOptic: "Iron sights", Ammo: "rifle_762_belt_200", Feed: "belt"),
        new("dmr_8812", "Wooden marksman rifle", "Semi-automatic, wood and steel, a 4x scope. For people who count their shots.",
            "res://assets/weapons/guns/BadGun_rifle_jungle_1960s_8812.glb", 320, 52, 20, false, AimSpread: .0003f, Recoil: 1.3f, ScopeFov: 15, Kg: 4.6f, GuardWeight: .3f, Family: "dmr", OpticMount: "dovetail", MuzzleMount: "thread", SideMount: "none", UnderMount: "none", StockOptic: "4x scope", Ammo: "rifle_762_box_30", Feed: "box"),
    };

    /// <summary>A sidearm goes in the holster (slot 3); everything else is a long gun (slots 1 and 2).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool Sidearm => Family is "pistol" or "revolver";

    private static Dictionary<string, WeaponDef>? _all;
    public static Dictionary<string, WeaponDef> All => _all ??= Load();

    private static Dictionary<string, WeaponDef> Load()
    {
        var d = new Dictionary<string, WeaponDef>();
        foreach (var w in DeadRecon.Data.Content.Get("weapons", Builtin)) d[w.Id] = FromData(w);
        d.TryAdd(Default, Builtin[0]);
        return d;
    }

    /// <summary>What BadGun says about the model wins over the table for physical facts: family, mounts, what feeds it
    /// and how much. (Rate, damage, zoom: the table.)</summary>
    private static WeaponDef FromData(WeaponDef w)
    {
        if (Interchange.GunAt(w.Model) is not { } g) return w;
        string M(string slot, string fallback) => g.Mounts.TryGetValue(slot, out var v) ? v : fallback;
        return w with
        {
            Family = g.Family == "carbine" ? "rifle" : g.Family,
            OpticMount = M("optic", w.OpticMount), MuzzleMount = M("muzzle", w.MuzzleMount),
            SideMount = M("side", w.SideMount), UnderMount = M("underbarrel", w.UnderMount),
            Capacity = g.Capacity > 0 ? g.Capacity : w.Capacity, Ammo = g.Feeds, Feed = g.FeedType,
        };
    }

    public static WeaponDef Get(string? id) => id != null && All.TryGetValue(id, out var w) ? w : All[Default];

    [System.Text.Json.Serialization.JsonIgnore] public bool Bolt => Rpm < 120;

    // ================================================================= mounts (docs/ATTACHMENTS_PLAN.md)

    /// <summary>What a slot on this gun takes: "rail", "dovetail" (scope rings), "thread" (muzzle devices),
    /// "integral" (built in, can't change) or "none" (nothing there).</summary>
    public string Mount(Slot s) => s switch
    {
        Slot.Optic => OpticMount, Slot.Muzzle => MuzzleMount, Slot.Side => SideMount, Slot.Underbarrel => UnderMount, _ => "none",
    };

    /// <summary>The name mid-sentence: "the wire-stock SMG" (first letter only, so SMG and LMG keep their capitals).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string LowerName => Name.Length == 0 ? Name : char.ToLower(Name[0]) + Name[1..];

    /// <summary>The magazine (box, clip, belt) this gun's ammunition comes in by default: what restocks and loot give.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public ItemDef AmmoItem => ItemDef.AmmoFor(Ammo);

    /// <summary>Loaded a round at a time (the pump shotgun): reloads take as long as the shells you push in.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool SingleLoad => Feed is "tube" or "single" or "internal" or "cylinder";

    /// <summary>The muzzle-device size made for this gun (BadGun makes them per family: smg, rifle, lmg).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string MuzzleFamily => Family is "smg" or "lmg" ? Family : "rifle";

    /// <summary>An attachment's model path on this gun ("{family}" in its name picks the size made for it).</summary>
    public string AttachmentPath(ItemDef a) => "res://assets/weapons/attachments/" + a.Model.Replace("{family}", MuzzleFamily) + ".glb";

    /// <summary>Can anything be fitted there at all?</summary>
    public bool Takes(Slot s) => Mount(s) is not ("none" or "integral" or "bipod");

    /// <summary>What the gun has there out of the factory (and goes back to when you take an attachment off).</summary>
    public string StockName(Slot s) => s switch
    {
        Slot.Optic => StockOptic != "" ? StockOptic : Sight == "irons" ? "Iron sights" : "Factory scope",
        Slot.Muzzle => MuzzleMount switch { "integral" => "Integral suppressor", "none" => "Bare muzzle", _ => StockMuzzle },
        _ => "Nothing",
    };

    /// <summary>Why <paramref name="a"/> won't go on this gun, or null if it will.</summary>
    public string? Refuses(ItemDef a)
    {
        if (a.Slot == Slot.None) return "That's not a gun part.";
        if (a.Id is "optic_stock" or "muzzle_stock") return null;   // (the factory part: always goes back)
        string where = a.Slot switch { Slot.Optic => "optic", Slot.Muzzle => "muzzle", Slot.Side => "side rail", _ => "underbarrel" };
        string mount = Mount(a.Slot);
        if (mount == "integral") return $"The {LowerName}'s {(a.Slot == Slot.Muzzle ? "suppressor" : where)} is built in.";
        if (mount == "none") return $"The {LowerName} has no {where} mount.";
        if (mount == "bipod") return $"The {LowerName} has its bipod there.";
        var data = Interchange.PartAt(AttachmentPath(a));
        var needs = data is { Mount.Length: > 0 } ? data.Mount : a.Mount.Split(',', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries);
        if (needs.Length > 0 && !needs.Contains(mount))
            return $"{a.Name} needs a {string.Join(" or ", needs.Select(Describe))}; the {LowerName} has a {Describe(mount)}.";
        if (a.NotOn.Split(',', System.StringSplitOptions.RemoveEmptyEntries | System.StringSplitOptions.TrimEntries).Contains(Family))
            return a.NotOnWhy != "" ? a.NotOnWhy : $"Not on a {Family}.";
        if (data != null && data.NotFor.Contains(Family)) return $"The {a.Name.ToLower()} isn't made for a {(Family == "smg" ? "SMG" : Family == "lmg" ? "machine gun" : Family)}.";
        return null;
    }

    private static string Describe(string mount) => mount switch
    {
        "rail" => "rail", "dovetail" => "dovetail (scope rings)", "thread" => "threaded muzzle", _ => mount,
    };

    /// <summary>A gun for a guard, weighted (only ones whose model exists).</summary>
    public static WeaponDef ForGuard(Godot.RandomNumberGenerator rng)
    {
        var pool = All.Values.Where(w => w.GuardWeight > 0 && Godot.ResourceLoader.Exists(w.Model)).ToList();
        if (pool.Count == 0) return Get(Default);
        float total = pool.Sum(w => w.GuardWeight), r = rng.Randf() * total;
        foreach (var w in pool) { r -= w.GuardWeight; if (r <= 0) return w; }
        return pool[^1];
    }
}
