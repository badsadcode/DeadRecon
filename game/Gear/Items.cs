using System.Collections.Generic;
using System.Linq;

namespace DeadRecon.Gear;

public enum ItemKind { Magazine, Medical, Attachment, Intel, Cargo }

/// <summary>Which rail or socket an attachment goes on.</summary>
public enum Slot { None, Optic, Muzzle, Side, Underbarrel }

/// <summary>
/// One kind of thing you can carry. Attachments say which mount they need (<c>Mount</c>: "rail", "dovetail",
/// "thread"; several with commas) and which gun families they're pointless on (<c>NotOn</c>, with a reason). Size is in backpack cells (w x h, before rotating); attachments name the BadGun
/// part they come from (a file in res://assets/weapons/attachments, or a part of the rifle itself for "stock" ones).
/// </summary>
public sealed record ItemDef(
    string Id, string Name, string Description, ItemKind Kind, int W, int H, float Kg, int Stack = 1,
    int Capacity = 0, float Heal = 0, Slot Slot = Slot.None, string Model = "",
    string Mount = "", string NotOn = "", string NotOnWhy = "", string Ammo = "")
{
    /// <summary>Every item: the built-in ones below, then content/game/items.json and mods ("items" section: by id).</summary>
    public static Dictionary<string, ItemDef> All => _all ??= Load();
    private static Dictionary<string, ItemDef>? _all;

    private static Dictionary<string, ItemDef> Load()
    {
        var d = new Dictionary<string, ItemDef>();
        foreach (var i in DeadRecon.Data.Content.Get("items", Builtin)) d[i.Id] = i;
        foreach (var i in Builtin) d.TryAdd(i.Id, i);   // code still refers to these by id: never lose them
        return d;
    }

    private static readonly ItemDef[] Builtin =
    {
        new("mag20", "20-round rifle magazine", "Steel box, twenty rounds, one bad day.", ItemKind.Magazine, 1, 2, 0.45f, Capacity: 20, Ammo: "rifle_762_box_20"),
        new("mag30", "30-round rifle magazine", "Longer and heavier. Fewer reloads, more swearing when it snags on a vine.", ItemKind.Magazine, 1, 2, 0.6f, Capacity: 30, Ammo: "rifle_762_box_30"),
        new("mag_smg32", "23-round SMG magazine", "A long, thin stick of pistol rounds. Empties itself in about two seconds.", ItemKind.Magazine, 1, 2, 0.35f, Capacity: 23, Ammo: "pistol_9_box_23"),
        new("shells12", "Box of shells", "Twelve buckshot shells in a cardboard box that won't survive the rain. They go in one at a time.", ItemKind.Magazine, 1, 1, 0.5f, Capacity: 12, Ammo: "shell_12"),
        new("clip_bolt5", "6-round sniper magazine", "Five long rounds on a strip of steel. Push them in with your thumb, mind the thumb.", ItemKind.Magazine, 1, 1, 0.2f, Capacity: 6, Ammo: "rifle_762_box_6"),
        new("box_belt100", "200-round belt box", "A hundred linked rounds in a steel can. Heavy. Worth it, about four seconds at a time.", ItemKind.Magazine, 2, 2, 4.5f, Capacity: 200, Ammo: "rifle_762_belt_200"),
        new("mag_pistol15", "15-round pistol magazine", "Small, flat, easy to lose in a pocket. Fifteen rounds for the service pistol.", ItemKind.Magazine, 1, 1, .2f, Capacity: 15, Ammo: "pistol_9_box_15"),
        new("rounds_357", "Box of revolver rounds", "Eighteen fat cartridges in a paper box. They go in one at a time.", ItemKind.Magazine, 1, 1, .3f, Capacity: 18, Ammo: "pistol_357"),
        new("mag_dmr20", "20-round marksman magazine", "Heavier rounds for the wooden rifle. Twenty of them, each one meant.", ItemKind.Magazine, 1, 2, 0.55f, Capacity: 20, Ammo: "rifle_762_box_20"),
        new("bandage", "Field dressing", "Press firmly. Think of something nice. Heals 35 over a few seconds (H).", ItemKind.Medical, 1, 1, .1f, Stack: 5, Heal: 35),
        new("rice", "Sticky rice parcel", "Wrapped in a banana leaf by somebody's grandmother. Heals 15, and morale.", ItemKind.Medical, 1, 1, .2f, Stack: 4, Heal: 15),
        new("optic_stock", "6x field scope", "The rifle's own scope. Long, heavy, honest. Six times closer.", ItemKind.Attachment, 3, 1, .6f, Slot: Slot.Optic, Model: "rifle:Optic"),
        new("optic_scope", "4x combat scope", "Shorter and wider than the factory glass: easier to find a target, a bit less zoom.", ItemKind.Attachment, 3, 1, .5f, Slot: Slot.Optic, Model: "BadGun_optic_scope_jungle_1960s_97232", Mount: "rail,dovetail"),
        new("optic_reddot", "Red dot sight", "No zoom. Fast. Put the dot on it.", ItemKind.Attachment, 2, 1, .2f, Slot: Slot.Optic, Model: "BadGun_optic_reddot_jungle_1960s_97232", Mount: "rail"),
        new("optic_holo", "Holographic sight", "A ring and a dot floating in a window. A little zoom, a lot of style.", ItemKind.Attachment, 2, 1, .3f, Slot: Slot.Optic, Model: "BadGun_optic_holo_jungle_1960s_97232", Mount: "rail"),
        new("muzzle_stock", "Flash hider", "Factory fit. Hides a bit of the flash from you, none of the noise from them.", ItemKind.Attachment, 1, 1, .1f, Slot: Slot.Muzzle, Model: "rifle:Muzzle"),
        new("muzzle_suppressor", "Suppressor", "Not silent, whatever the films say. Guards hear it about a third as far, and see no flash.", ItemKind.Attachment, 2, 1, .5f, Slot: Slot.Muzzle, Model: "BadGun_muzzle_suppressor_{family}_jungle_1960s_97232", Mount: "thread", NotOn: "lmg", NotOnWhy: "A belt-fed would cook a suppressor in one belt. Fit a compensator instead."),
        new("muzzle_compensator", "Compensator", "Throws the blast sideways and keeps the muzzle down. Less kick, more noise.", ItemKind.Attachment, 1, 1, .15f, Slot: Slot.Muzzle, Model: "BadGun_muzzle_compensator_{family}_jungle_1960s_97232", Mount: "thread", NotOn: "smg", NotOnWhy: "Pointless on pistol rounds: the SMG barely kicks."),
        new("side_flashlight", "Weapon light", "Turns night into day, a cone at a time (L). Guards can see it too, from far away.", ItemKind.Attachment, 2, 1, .2f, Slot: Slot.Side, Model: "BadGun_side_flashlight_jungle_1960s_97232", Mount: "rail"),
        new("side_laser", "Laser pointer", "A red line from you to them (L). Steadier shots from the hip.", ItemKind.Attachment, 1, 1, .1f, Slot: Slot.Side, Model: "BadGun_side_laser_jungle_1960s_97232", Mount: "rail", NotOn: "shotgun", NotOnWhy: "A laser on a shotgun points at one pellet in eight."),
        new("grip_vgrip", "Vertical foregrip", "Something to hold on to. Less recoil, steadier aim.", ItemKind.Attachment, 1, 1, .15f, Slot: Slot.Underbarrel, Model: "BadGun_underbarrel_vgrip_jungle_1960s_97232", Mount: "rail"),
        new("rice_sacks", "Sack of rice", "Twenty kilos of somebody's harvest, for somebody else's dinner. Heavy, lumpy, important.", ItemKind.Cargo, 2, 2, 20f),
        new("field_radio", "Field radio", "Heavy, olive, crackly. Set it up somewhere quiet and that's home: operations, news and gossip come through it. (Right-click: set up camp here.)", ItemKind.Cargo, 2, 2, 6f, Model: "res://assets/ham_radio.glb"),
        new("supplies", "Building supplies", "Planks, sandbags, tin sheet, rope, nails. Whatever wasn't nailed down at their camp. Build with it at the radio.", ItemKind.Cargo, 1, 1, 1.5f, Stack: 10),
        new("intel", "Intel", "What you came for. Don't lose it, don't read it, don't spill rice on it.", ItemKind.Intel, 2, 2, .4f),
    };

    public static ItemDef Mag20 => All["mag20"];
    public static ItemDef Mag30 => All["mag30"];

    /// <summary>The usual magazine for a magazine family (BadGun's feed.magazine, e.g. "rifle_762_box_30"; loose rounds: the cartridge, "shell_12").</summary>
    public static ItemDef AmmoFor(string ammo) => All.Values.FirstOrDefault(d => d.Kind == ItemKind.Magazine && d.Ammo == ammo) ?? Mag20;

    /// <summary>The guns that take this magazine (for the backpack's details).</summary>
    public IEnumerable<WeaponDef> Guns => WeaponDef.All.Values.Where(w => w.Ammo == Ammo);
    public static ItemDef Bandage => All["bandage"];
    public static ItemDef RiceParcel => All["rice"];
    public static ItemDef OpticStock => All["optic_stock"];
    public static ItemDef OpticScope => All["optic_scope"];
    public static ItemDef OpticRedDot => All["optic_reddot"];
    public static ItemDef OpticHolo => All["optic_holo"];
    public static ItemDef MuzzleStock => All["muzzle_stock"];
    public static ItemDef Suppressor => All["muzzle_suppressor"];
    public static ItemDef Compensator => All["muzzle_compensator"];
    public static ItemDef Flashlight => All["side_flashlight"];
    public static ItemDef Laser => All["side_laser"];
    public static ItemDef Foregrip => All["grip_vgrip"];
    public static ItemDef RiceSacks => All["rice_sacks"];
    public static ItemDef FieldRadio => All["field_radio"];
    public static ItemDef Supplies => All["supplies"];
    public static ItemDef Intel => All["intel"];





}

/// <summary>One thing in a bag: where it sits, which way round, how many, and (magazines) how many rounds.</summary>
public sealed class Item
{
    public ItemDef Def;
    public int Count = 1;
    public int Rounds;
    public int X, Y;
    public bool Rotated;
    /// <summary>A name that overrides the definition's (the intel: "the codebook").</summary>
    public string? Label;

    public Item(ItemDef def, int count = 1) { Def = def; Count = count; Rounds = def.Capacity; }
    public int W => Rotated ? Def.H : Def.W;
    public int H => Rotated ? Def.W : Def.H;
    public string Name => Label ?? Def.Name;
    public float Kg => Def.Kg * Count;
}

/// <summary>What's on the rifle. Paint is cosmetic.</summary>
public sealed record Loadout(string Optic = "optic_stock", string Muzzle = "muzzle_stock", string? Side = null, string? Underbarrel = null, string Paint = "factory", string Weapon = WeaponDef.Default)
{
    public string? In(Slot s) => s switch { Slot.Optic => Optic, Slot.Muzzle => Muzzle, Slot.Side => Side, Slot.Underbarrel => Underbarrel, _ => null };
    public Loadout With(Slot s, string? id) => s switch
    {
        Slot.Optic => this with { Optic = id ?? "optic_stock" }, Slot.Muzzle => this with { Muzzle = id ?? "muzzle_stock" },
        Slot.Side => this with { Side = id }, Slot.Underbarrel => this with { Underbarrel = id }, _ => this,
    };

    public static readonly (string Id, string Name, Godot.Color? Colour)[] Paints =
    {
        ("factory", "Factory olive", null), ("black", "Night black", new Godot.Color(.035f, .035f, .04f)),
        ("tan", "Desert tan", new Godot.Color(.36f, .29f, .19f)), ("jungle", "Jungle green", new Godot.Color(.11f, .15f, .07f)),
        ("wood", "Wood and steel", new Godot.Color(.30f, .15f, .07f)),
    };
}
