using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using DeadRecon.AI;
using DeadRecon.Player;
using DeadRecon.UI;
using Godot;

namespace DeadRecon.Gear;

/// <summary>
/// Everything you carry: a vest (quick access: reloads and bandages come from here first) and a backpack, both
/// grids of cells; the magazine in the rifle; what's fitted to the rifle (<see cref="Loadout"/>). Also: bandaging
/// (H), searching bodies (F), and keeping it all between operations (user://kit.json).
/// </summary>
public partial class Kit : Node
{
    public static Kit? Current { get; private set; }
    /// <summary>False in scripted tests: they start from the standard kit and save nothing.</summary>
    public static bool Persist { get; set; } = true;

    public Walker Player = null!;

    public sealed class Grid
    {
        public readonly string Name;
        public readonly int W, H;
        public readonly List<Item> Items = new();
        public Grid(string name, int w, int h) { Name = name; W = w; H = h; }

        public bool Fits(int x, int y, int w, int h, Item? ignore = null)
        {
            if (x < 0 || y < 0 || x + w > W || y + h > H) return false;
            foreach (var o in Items)
                if (o != ignore && x < o.X + o.W && o.X < x + w && y < o.Y + o.H && o.Y < y + h) return false;
            return true;
        }

        public Item? At(int x, int y) => Items.FirstOrDefault(o => x >= o.X && x < o.X + o.W && y >= o.Y && y < o.Y + o.H);

        /// <summary>Put it in the first place it fits (either way round).</summary>
        public bool Place(Item item)
        {
            foreach (bool rot in new[] { item.Rotated, !item.Rotated })
            {
                int w = rot ? item.Def.H : item.Def.W, h = rot ? item.Def.W : item.Def.H;
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < W; x++)
                        if (Fits(x, y, w, h)) { item.X = x; item.Y = y; item.Rotated = rot; Items.Add(item); return true; }
            }
            return false;
        }
    }

    public readonly Grid Vest = new("Vest", 6, 2), Pack = new("Backpack", 8, 6);
    public Loadout Loadout { get; private set; } = new();
    /// <summary>Rounds in the rifle's magazine, and what kind of magazine that is.</summary>
    public int Loaded { get; private set; } = 20;
    public ItemDef LoadedMag { get; private set; } = ItemDef.Mag20;
    public bool LightOn { get; set; }

    public event Action? Changed, LoadoutChanged;

    private float _healLeft;
    /// <summary>Snake venom in you: drains health until a dressing (H).</summary>
    public float Venom { get; private set; }
    public void Poison(float amount) => Venom = Math.Max(Venom, 0) + amount;
    private readonly HashSet<Guard> _searched = new();

    /// <summary>Places to search once (crates at a camp or a checkpoint): where, the prompt, what you get (returns a message).</summary>
    private static readonly List<(Vector3 At, string Prompt, Func<Kit, string> Give)> Loot = new();
    public static void AddLoot(Vector3 at, string prompt, Func<Kit, string> give, string? key = null)
    {
        if (key != null && (Looted.Contains(key) || LootKeys.Contains(key))) return;   // already there, or already taken
        if (key != null) LootKeys.Add(key);
        Loot.Add((at, prompt, kit => { if (key != null) Looted.Add(key); return give(kit); }));
    }
    private static readonly HashSet<string> LootKeys = new(), Looted = new();
    public static void ClearLoot() { Loot.Clear(); LootKeys.Clear(); }
    /// <summary>Already taken (remembered somewhere else, e.g. the valley's save): it won't be offered.</summary>
    public static void MarkLooted(string key) => Looted.Add(key);
    public static int LootCount => Loot.Count;
    private bool _fWas, _hWas, _lWas;

    public IEnumerable<Item> AllItems => Vest.Items.Concat(Pack.Items);
    /// <summary>Magazines (boxes, clips, belts) for the gun in your hands, with rounds in them.</summary>
    public int Magazines => AllItems.Count(i => Fits(i) && i.Rounds > 0);
    /// <summary>Spare rounds for the gun in your hands (the shotgun counts shells, not boxes).</summary>
    public int SpareRounds => AllItems.Where(i => Fits(i)).Sum(i => i.Rounds);
    /// <summary>This magazine goes in the gun you're holding.</summary>
    public bool Fits(Item i) => i.Def.Kind == ItemKind.Magazine && i.Def.Ammo == Weapon.Ammo;
    public int Medical => AllItems.Where(i => i.Def.Kind == ItemKind.Medical).Sum(i => i.Count);
    public int Bandages => AllItems.Where(i => i.Def == ItemDef.Bandage).Sum(i => i.Count);
    public float Kg => AllItems.Sum(i => i.Kg) + Weapon.Kg + Slots.Where((s, i) => s != null && i != Active).Sum(s => WeaponDef.Get(s!.Loadout.Weapon).Kg);

    // ================================================================= what you carry: two long guns and a sidearm

    /// <summary>A gun you carry but aren't holding: what's fitted on it and the rounds in it.</summary>
    public sealed record Carried(Loadout Loadout, int Loaded);
    /// <summary>1 primary, 2 secondary (long guns), 3 sidearm. The one in your hands is <see cref="Active"/>; its
    /// state is <see cref="Loadout"/> and <see cref="Loaded"/> (its slot entry is refreshed when you switch).</summary>
    public Carried?[] Slots { get; private set; } = new Carried?[3];
    public int Active { get; private set; }
    public static readonly string[] SlotNames = { "PRIMARY", "SECONDARY", "SIDEARM" };

    /// <summary>What's in a slot (the gun in your hands for the active one).</summary>
    public WeaponDef? InSlot(int i) => i == Active ? Weapon : Slots[i] is { } c ? WeaponDef.Get(c.Loadout.Weapon) : null;

    /// <summary>Take the gun in slot <paramref name="i"/> in hand. False if there's nothing there (or it's already there).</summary>
    public bool Switch(int i)
    {
        if (i < 0 || i > 2 || i == Active || Slots[i] is not { } next) return false;
        Slots[Active] = new Carried(Loadout, Loaded);
        Active = i;
        Loadout = next.Loadout; Loaded = next.Loaded; LoadedMag = Weapon.AmmoItem;
        LightOn = false;
        Changed?.Invoke(); LoadoutChanged?.Invoke(); Save();
        return true;
    }

    /// <summary>The next slot with a gun in it (mouse wheel), or -1.</summary>
    public int NextSlot(int step)
    {
        for (int k = 1; k < 3; k++) { int i = ((Active + step * k) % 3 + 3) % 3; if (Slots[i] != null || i == Active) return i == Active ? -1 : i; }
        return -1;
    }

    /// <summary>Which slot a gun of this kind would go in: an empty one of its kind first, else the held one (if it's
    /// the right kind), else the first of its kind.</summary>
    private int SlotFor(WeaponDef w, out bool empty)
    {
        int[] mine = w.Sidearm ? new[] { 2 } : new[] { 0, 1 };
        foreach (int i in mine) if (i != Active && Slots[i] == null) { empty = true; return i; }
        empty = false;
        return mine.Contains(Active) ? Active : mine[0];
    }
    public bool Healing => _healLeft > 0;

    public override void _Ready()
    {
        Current = this;
        if (!Load()) Standard();
        Player.Died += DropPack;
        // A pack you lost last time is still out there.
        if (DeadRecon.Base.HomeBase.Saved?.Lost is { } lost)
            AddLoot(new Vector3(lost.X, lost.Y, lost.Z), "Get your backpack back", kit => kit.Recover(), key: "lostpack");
    }

    /// <summary>Died out there (with a home to wake up in): the backpack stays where you fell. The vest, the gun and
    /// what's on it come home with you. Building supplies in the pack are lost with it until you go back.</summary>
    private void DropPack()
    {
        if (DeadRecon.Base.HomeBase.Saved is not { } home || Pack.Items.Count == 0) return;
        if (Player.GlobalPosition.DistanceTo(new Vector3(home.X, Player.GlobalPosition.Y, home.Z)) < DeadRecon.Base.Structures.CampRadius()) return;
        var items = Pack.Items.Where(i => i.Def != ItemDef.Intel).Select(i => new SavedItem(i.Def.Id, i.Count, i.Rounds, i.X, i.Y, i.Rotated)).ToList();
        home.Lost = new DeadRecon.Base.HomeBase.LostPack { X = Player.GlobalPosition.X, Y = Player.GlobalPosition.Y + .3f, Z = Player.GlobalPosition.Z, Items = JsonSerializer.Serialize(items) };
        Pack.Items.Clear();
        DeadRecon.Base.HomeBase.SaveNow();
        Save();
        GD.Print($"[kit] pack dropped at {Player.GlobalPosition} ({items.Count} items)");
    }

    /// <summary>Picking your lost pack back up.</summary>
    public string Recover()
    {
        if (DeadRecon.Base.HomeBase.Saved?.Lost is not { } lost) return "Nothing there.";
        var items = JsonSerializer.Deserialize<List<SavedItem>>(lost.Items) ?? new();
        int got = 0, left = 0;
        foreach (var s in items)
            if (ItemDef.All.TryGetValue(s.Id, out var def))
            {
                var item = new Item(def, s.Count) { Rounds = s.Rounds };
                if (Pack.Place(item) || Vest.Place(item)) got++; else left++;
            }
        DeadRecon.Base.HomeBase.Saved.Lost = null;
        DeadRecon.Base.HomeBase.SaveNow();
        Changed?.Invoke(); Save();
        return left > 0 ? $"Got your pack back ({left} things didn't fit and stayed in the mud)" : "Got your pack back. Everything's a bit damp.";
    }

    public override void _ExitTree() { if (Current == this) Current = null; }

    /// <summary>The kit you start with: rifle with its factory scope, six magazines, dressings, a few toys.</summary>
    public void Standard()
    {
        Vest.Items.Clear(); Pack.Items.Clear();
        Loadout = new Loadout();
        Active = 0;
        Slots = new Carried?[3];
        Slots[2] = new Carried(new Loadout(Weapon: "pistol_4471"), 15);
        Loaded = 20; LoadedMag = ItemDef.Mag20;
        for (int k = 0; k < 4; k++) Vest.Place(new Item(ItemDef.Mag20));
        Vest.Place(new Item(ItemDef.Bandage, 3));
        if (ItemDef.All.TryGetValue("mag_pistol15", out var pm)) for (int k = 0; k < 2; k++) Pack.Place(new Item(pm));
        for (int k = 0; k < 2; k++) Pack.Place(new Item(ItemDef.Mag20));
        Pack.Place(new Item(ItemDef.OpticRedDot));
        Pack.Place(new Item(ItemDef.Suppressor));
        Pack.Place(new Item(ItemDef.Flashlight));
        Pack.Place(new Item(ItemDef.RiceParcel));
        Changed?.Invoke(); LoadoutChanged?.Invoke();
    }

    // ================================================================= adding and removing

    /// <summary>Into the bags: tops up stacks first, then a free spot (vest first for magazines and dressings).
    /// Returns false if there's no room.</summary>
    public bool Add(ItemDef def, int count = 1, int rounds = -1, bool quiet = false)
    {
        for (int n = 0; n < count; n++)
        {
            var stack = def.Stack > 1 ? AllItems.FirstOrDefault(i => i.Def == def && i.Count < def.Stack) : null;
            if (stack != null) { stack.Count++; continue; }
            var item = new Item(def) { Rounds = rounds >= 0 ? rounds : def.Capacity };
            bool quick = def.Kind is ItemKind.Magazine or ItemKind.Medical;
            if (!(quick && Vest.Place(item)) && !Pack.Place(item))
            {
                if (!quiet) Hud.Toast("No room in your backpack");
                Changed?.Invoke(); Save();
                return false;
            }
        }
        Changed?.Invoke(); Save();
        return true;
    }

    public void Remove(Item item)
    {
        Vest.Items.Remove(item); Pack.Items.Remove(item);
        Changed?.Invoke(); Save();
    }

    public Grid? GridOf(Item item) => Vest.Items.Contains(item) ? Vest : Pack.Items.Contains(item) ? Pack : null;

    /// <summary>Move an item (dragged in the backpack screen). Dropped on the same kind of item, stacks merge.</summary>
    public bool Move(Item item, Grid to, int x, int y, bool rotated)
    {
        int w = rotated ? item.Def.H : item.Def.W, h = rotated ? item.Def.W : item.Def.H;
        var target = to.At(x, y);
        if (target != null && target != item && target.Def == item.Def && item.Def.Stack > 1 && target.Count < item.Def.Stack)
        {
            int moved = Math.Min(item.Count, item.Def.Stack - target.Count);
            target.Count += moved; item.Count -= moved;
            if (item.Count <= 0) GridOf(item)?.Items.Remove(item);
            Changed?.Invoke(); Save();
            return true;
        }
        if (!to.Fits(x, y, w, h, item)) return false;
        GridOf(item)?.Items.Remove(item);
        item.X = x; item.Y = y; item.Rotated = rotated;
        to.Items.Add(item);
        Changed?.Invoke(); Save();
        return true;
    }

    // ================================================================= magazines

    /// <summary>The fullest magazine you carry (vest first: from the backpack, reloading takes longer).</summary>
    public (Item Mag, bool FromPack)? NextMagazine()
    {
        var v = Vest.Items.Where(i => Fits(i) && i.Rounds > 0).OrderByDescending(i => i.Rounds).FirstOrDefault();
        if (v != null) return (v, false);
        var p = Pack.Items.Where(i => Fits(i) && i.Rounds > 0).OrderByDescending(i => i.Rounds).FirstOrDefault();
        return p != null ? (p, true) : null;
    }

    /// <summary>The swap at the end of a reload: the old magazine goes back in the vest (if it has rounds left;
    /// empties are dropped), the new one goes in the rifle.</summary>
    /// <summary>The gun in your hands.</summary>
    public WeaponDef Weapon => WeaponDef.Get(Loadout.Weapon);
    public int Capacity => Weapon.Capacity;

    /// <summary>Top the gun up from the magazines you carry (fullest first; several if it's a big box). Empty ones
    /// are thrown away, part-used ones stay in the bag. Returns false if there was nothing to load.</summary>
    public bool Reload(int upTo = int.MaxValue)
    {
        int need = Math.Min(Capacity - Loaded, upTo), got = 0;
        while (need > 0 && NextMagazine() is { } next)
        {
            var mag = next.Mag;
            int take = Math.Min(need, mag.Rounds);
            mag.Rounds -= take; need -= take; got += take;
            if (mag.Rounds <= 0) GridOf(mag)?.Items.Remove(mag);
        }
        Loaded += got;
        Changed?.Invoke(); Save();
        return got > 0;
    }

    /// <summary>Change guns (a dropped one you picked up): what's fitted moves over; the rounds in it come with it.</summary>
    public string SwapWeapon(string id, int rounds)
    {
        string old = Loadout.Weapon;
        Loadout = Loadout with { Weapon = id };
        DeadRecon.Base.HomeBase.AddToArmory(id);
        Loaded = Math.Min(rounds, Capacity);
        LoadedMag = Weapon.AmmoItem;
        Conform(loud: true);
        Changed?.Invoke(); LoadoutChanged?.Invoke(); Save();
        return old;
    }

    /// <summary>Attachments the gun can't take come off into the bags (a gun you picked up, an old save). With no
    /// room in the bags they stay on, unusable, until there is.</summary>
    public List<string> Conform(bool loud = false)
    {
        var moved = new List<string>();
        var gun = WeaponDef.Get(Loadout.Weapon);
        foreach (var slot in new[] { Slot.Optic, Slot.Muzzle, Slot.Side, Slot.Underbarrel })
        {
            string? id = Loadout.In(slot);
            if (id == null || Factory(id) || !ItemDef.All.TryGetValue(id, out var def) || gun.Refuses(def) == null) continue;
            var item = new Item(def);
            if (!Pack.Place(item) && !Vest.Place(item)) continue;
            Loadout = Loadout.With(slot, null);
            if (slot == Slot.Side) LightOn = false;
            moved.Add(def.Name);
        }
        if (loud && moved.Count > 0) DeadRecon.UI.Hud.Toast($"Doesn't fit the {gun.LowerName}, into the bag: {string.Join(", ", moved)}");
        return moved;
    }

    public bool SwapMagazine()
    {
        if (NextMagazine() is not { } next) return false;
        var (mag, _) = next;
        var grid = GridOf(mag)!;
        grid.Items.Remove(mag);
        if (Loaded > 0)
        {
            var old = new Item(LoadedMag) { Rounds = Loaded };
            if (!Vest.Place(old)) Pack.Place(old);
        }
        Loaded = mag.Rounds;
        LoadedMag = mag.Def;
        Changed?.Invoke(); Save();
        return true;
    }

    public bool Shoot()
    {
        if (Loaded <= 0) return false;
        Loaded--;
        return true;
    }

    /// <summary>Tests: a full magazine in the rifle without using one up.</summary>
    public void TestTopUp() => Loaded = Capacity;

    // ================================================================= the rifle

    /// <summary>Fit an attachment from the bags; what it replaces goes into the bags. Null removes (side/underbarrel).</summary>
    /// <summary>A factory part: it lives on the gun (irons, its own scope, its flash hider), never in your bag.</summary>
    public static bool Factory(string? id) => id is "optic_stock" or "muzzle_stock";

    /// <summary>Put an attachment from the bags on the gun (or, <paramref name="fromBag"/> null: take it off and go
    /// back to the factory part). The gun decides what fits (WeaponDef.Refuses); the old part goes in the bag.</summary>
    public string? Fit(Slot slot, Item? fromBag)
    {
        string? current = Loadout.In(slot);
        var gun = WeaponDef.Get(Loadout.Weapon);
        if (fromBag != null && fromBag.Def.Slot != slot) return "That doesn't go there.";
        if (fromBag != null && gun.Refuses(fromBag.Def) is { } why) return why;
        if (fromBag == null && (current == null || Factory(current))) return null;   // nothing to take off
        if (fromBag != null) GridOf(fromBag)?.Items.Remove(fromBag);
        if (current != null && !Factory(current) && ItemDef.All.TryGetValue(current, out var old))
        {
            var back = new Item(old);
            if (!Pack.Place(back) && !Vest.Place(back))
            {
                if (fromBag != null) Pack.Place(fromBag);
                Changed?.Invoke();
                return "No room in the backpack for the old one.";
            }
        }
        Loadout = Loadout.With(slot, Factory(fromBag?.Def.Id) ? null : fromBag?.Def.Id);
        if (slot == Slot.Side && fromBag == null) LightOn = false;
        Changed?.Invoke(); LoadoutChanged?.Invoke(); Save();
        return null;
    }

    public void Paint(string id)
    {
        Loadout = Loadout with { Paint = id };
        LoadoutChanged?.Invoke(); Save();
    }

    // ================================================================= intel

    public void AddIntel(string name)
    {
        var item = new Item(ItemDef.Intel) { Label = char.ToUpper(name[0]) + name[1..] };
        if (!Pack.Place(item) && !Vest.Place(item))
        {
            // Make room: intel matters more than anything else in there.
            var drop = Pack.Items.OrderBy(i => i.Def.Kind == ItemKind.Attachment ? 1 : 0).First();
            Pack.Items.Remove(drop);
            Pack.Place(item);
        }
        Changed?.Invoke();
    }

    public void RemoveIntel()
    {
        Vest.Items.RemoveAll(i => i.Def == ItemDef.Intel);
        Pack.Items.RemoveAll(i => i.Def == ItemDef.Intel);
        Changed?.Invoke(); Save();
    }

    // ================================================================= per frame: bandages, bodies, light

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_healLeft > 0 && !Player.Dead)
        {
            float h = Math.Min(_healLeft, 12 * dt);
            Player.Heal(h);
            _healLeft -= h;
        }
        if (Venom > 0 && !Player.Dead)
        {
            float v = Math.Min(Venom, (1.2f + Venom * .02f) * dt);
            Venom -= v;
            Player.TakeHit(v, Player.GlobalPosition, Player.GlobalPosition);
            if (Player.Dead) Venom = 0;
        }
        bool captured = Input.MouseMode == Input.MouseModeEnum.Captured;
        bool hKey = Input.IsPhysicalKeyPressed(Key.H), lKey = Input.IsPhysicalKeyPressed(Key.L), fKey = Input.IsPhysicalKeyPressed(Key.F);
        if (captured && hKey && !_hWas) UseMedical(null);
        if (captured && lKey && !_lWas && Loadout.Side != null) LightOn = !LightOn;
        _hWas = hKey; _lWas = lKey;

        // Searching bodies.
        Guard? body = null;
        if (!Player.Dead)
            foreach (var g in Guard.All)
                if (g.State is Guard.Mood.Dead or Guard.Mood.Restrained && !_searched.Contains(g) && g.GlobalPosition.DistanceTo(Player.GlobalPosition) < 2.4f) { body = g; break; }
        if (body != null)
        {
            Hud.Prompt(body.State == Guard.Mood.Restrained ? "F   Search his pockets" : "F   Search the body");
            if (fKey && !_fWas && captured) Search(body);
        }
        // A prisoner right here owns F (cuff him first); his thrown-down gun can wait.
        else if (!Player.Dead && !Guard.All.Exists(g => g.State is Guard.Mood.Surrendered or Guard.Mood.Unconscious && g.GlobalPosition.DistanceTo(Player.GlobalPosition) < 2.6f)
                 && DroppedGunNear() is { } gun)
        {
            var def = WeaponDef.Get((string)gun.GetMeta("weapon"));
            if (def.Id != Loadout.Weapon)
            {
                Hud.Prompt($"F   Swap for the {def.Name.ToLower()} ({(int)gun.GetMeta("rounds")} rounds)");
                if (fKey && !_fWas && captured) PickUp(gun);
            }
        }
        else if (!Player.Dead)
            for (int i = 0; i < Loot.Count; i++)
            {
                if (Loot[i].At.DistanceTo(Player.GlobalPosition) > 2.2f) continue;
                Hud.Prompt($"F   {Loot[i].Prompt}");
                if (fKey && !_fWas && captured) { Hud.Toast(Loot[i].Give(this)); Loot.RemoveAt(i); }
                break;
            }
        _fWas = fKey;
    }

    /// <summary>Use a dressing or a rice parcel (null: the best one for the job, vest first).</summary>
    public void UseMedical(Item? item)
    {
        if (Player.Down)
        {
            if (Player.Wound != Walker.WoundLevel.Light) { Hud.Toast("You can't reach it. Shout for help (F), or wait for your squad."); return; }
            var d = item ?? Vest.Items.FirstOrDefault(i => i.Def == ItemDef.Bandage) ?? Pack.Items.FirstOrDefault(i => i.Def == ItemDef.Bandage);
            if (d == null) { Hud.Toast("No dressings. That's... not ideal."); return; }
            if (!Player.StartSelfDressing()) return;
            d.Count--;
            if (d.Count <= 0) GridOf(d)?.Items.Remove(d);
            Hud.Toast("Pressing a dressing on it. Hands steady. Steadier. Come on...");
            Changed?.Invoke(); Save();
            return;
        }
        if (Player.Dead) return;
        item ??= Vest.Items.FirstOrDefault(i => i.Def == ItemDef.Bandage) ?? Pack.Items.FirstOrDefault(i => i.Def == ItemDef.Bandage)
              ?? AllItems.FirstOrDefault(i => i.Def.Kind == ItemKind.Medical);
        if (item == null) { Hud.Toast("No dressings left"); return; }
        if (Player.Health >= Walker.MaxHealth - .5f && Venom <= 0) { Hud.Toast("You're fine. Mostly."); return; }
        bool wasVenom = Venom > 0;
        Venom = 0;
        _healLeft += item.Def.Heal;
        item.Count--;
        if (item.Count <= 0) GridOf(item)?.Items.Remove(item);
        Hud.Toast(wasVenom ? "Tourniquet, suck, spit, pray. The venom's out." : item.Def == ItemDef.Bandage ? "Patching yourself up..." : "Rice. Grandmother was right.");
        Changed?.Invoke(); Save();
    }

    private void Search(Guard g)
    {
        _searched.Add(g);
        var rng = new RandomNumberGenerator();
        // He carries spares for his own gun (so taking his gun, or not, is a real choice).
        var his = WeaponDef.Get(g.WeaponId);
        var ammo = his.AmmoItem;
        int mags = ammo.Capacity >= 60 ? 1 : rng.RandiRange(1, 2);
        var found = new List<string>();
        int got = 0;
        for (int k = 0; k < mags; k++) if (Add(ammo, 1, rng.RandiRange(Math.Max(1, ammo.Capacity / 4), ammo.Capacity), quiet: true)) got++;
        string what = got == 1 ? ammo.Name.ToLower() : $"{got} x {ammo.Name.ToLower()}";
        if (got > 0) found.Add(his.Ammo == Weapon.Ammo ? what : $"{what} (for his {his.LowerName})");
        if (rng.Randf() < .35f && Add(ItemDef.Bandage, 1, quiet: true)) found.Add("a dressing");
        Hud.Toast(found.Count > 0 ? $"Found {string.Join(", ", found)}" : "Nothing useful. Or no room for it.");
    }

    private RigidBody3D? DroppedGunNear()
    {
        RigidBody3D? best = null;
        foreach (var n in GetTree().GetNodesInGroup("dropped_weapon"))
            if (n is RigidBody3D b && b.GlobalPosition.DistanceTo(Player.GlobalPosition) < 2 && (best == null || b.GlobalPosition.DistanceTo(Player.GlobalPosition) < best.GlobalPosition.DistanceTo(Player.GlobalPosition)))
                best = b;
        return best;
    }

    /// <summary>Take the dropped gun; yours goes on the ground where it was (so you can change your mind).</summary>
    public void PickUp(RigidBody3D gun)
    {
        string id = (string)gun.GetMeta("weapon");
        int rounds = (int)gun.GetMeta("rounds");
        var at = gun.GlobalTransform;
        var def = WeaponDef.Get(id);
        int slot = SlotFor(def, out bool empty);
        if (empty)
        {
            // Room for it: slung, nothing dropped (1/2/3 or the wheel to take it).
            Slots[slot] = new Carried(new Loadout(Weapon: id), Math.Min(rounds, def.Capacity));
            DeadRecon.Base.HomeBase.AddToArmory(id);
            gun.QueueFree();
            Changed?.Invoke(); Save();
            Hud.Toast($"Took the {def.LowerName} ({slot + 1}: {SlotNames[slot].ToLower()})");
            return;
        }
        if (slot != Active) Switch(slot);   // (it replaces the gun in that slot: that one goes on the ground)
        int mine = Loaded;
        string old = SwapWeapon(id, rounds);
        gun.QueueFree();
        var oldDef = WeaponDef.Get(old);
        if (ResourceLoader.Exists(oldDef.Model))
        {
            var body = new RigidBody3D { Mass = 3.5f, CollisionLayer = 1 << 2, CollisionMask = 1, ContinuousCd = true };
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(.07f, .2f, .95f) }, Position = new Vector3(0, 0, .12f) });
            body.AddChild(ResourceLoader.Load<PackedScene>(oldDef.Model).Instantiate<Node3D>());
            body.SetMeta("weapon", old); body.SetMeta("rounds", mine);
            body.AddToGroup("dropped_weapon");
            GetTree().CurrentScene.AddChild(body);
            body.GlobalTransform = new Transform3D(at.Basis.Orthonormalized(), at.Origin + Vector3.Up * .3f);
        }
        Hud.Toast($"Took the {WeaponDef.Get(id).Name.ToLower()}");
    }

    // ================================================================= keeping it

    private sealed record SavedItem(string Id, int Count, int Rounds, int X, int Y, bool Rot);
    private sealed record Saved(Loadout Loadout, int Loaded, string LoadedMag, List<SavedItem> Vest, List<SavedItem> Pack, List<Carried?>? Slots = null, int Active = 0);
    private const string File = "user://kit.json";

    public void Save()
    {
        if (!Persist) return;
        static List<SavedItem> Of(Grid g) => g.Items.Where(i => i.Def != ItemDef.Intel).Select(i => new SavedItem(i.Def.Id, i.Count, i.Rounds, i.X, i.Y, i.Rotated)).ToList();
        try
        {
            using var f = FileAccess.Open(File, FileAccess.ModeFlags.Write);
            f.StoreString(JsonSerializer.Serialize(new Saved(Loadout, Loaded, LoadedMag.Id, Of(Vest), Of(Pack), Slots.ToList(), Active)));
        }
        catch (Exception e) { GD.PushWarning($"Couldn't save the kit: {e.Message}"); }
    }

    private bool Load()
    {
        if (!Persist || !FileAccess.FileExists(File)) return false;
        try
        {
            using var f = FileAccess.Open(File, FileAccess.ModeFlags.Read);
            var s = JsonSerializer.Deserialize<Saved>(f.GetAsText());
            if (s == null) return false;
            Loadout = s.Loadout;
            Loaded = s.Loaded;
            Active = Math.Clamp(s.Active, 0, 2);
            Slots = new Carried?[3];
            if (s.Slots is { Count: 3 }) for (int i = 0; i < 3; i++) Slots[i] = i == Active ? null : s.Slots[i];
            else
            {
                // A save from before slots: what you held is your primary, and you get a holster (and a pistol in it).
                Active = WeaponDef.Get(Loadout.Weapon).Sidearm ? 2 : 0;
                if (Active != 2) Slots[2] = new Carried(new Loadout(Weapon: "pistol_4471"), 15);
            }
            LoadedMag = Weapon.AmmoItem;
            void Fill(Grid g, List<SavedItem> items)
            {
                foreach (var i in items)
                    if (ItemDef.All.TryGetValue(i.Id, out var def))
                    {
                        var item = new Item(def, i.Count) { Rounds = i.Rounds, X = i.X, Y = i.Y, Rotated = i.Rot };
                        if (g.Fits(item.X, item.Y, item.W, item.H)) g.Items.Add(item); else g.Place(item);
                    }
            }
            Fill(Vest, s.Vest); Fill(Pack, s.Pack);
            // Factory parts used to come off into the bag; they live on the gun now.
            foreach (var g in new[] { Vest, Pack }) g.Items.RemoveAll(i => Factory(i.Def.Id));
            Conform();
            // Magazines changed under you (per gun, then BadGun's magazine families): if you carry nothing for the gun
            // you're holding, your magazines become its kind (rounds and all, as near as they go). Once.
            if (!AllItems.Any(Fits))
                foreach (var g in new[] { Vest, Pack })
                    foreach (var old in g.Items.Where(i => i.Def.Kind == ItemKind.Magazine).ToList())
                    {
                        g.Items.Remove(old);
                        var mag = new Item(Weapon.AmmoItem) { Rounds = Math.Min(Weapon.AmmoItem.Capacity, (int)MathF.Ceiling(old.Rounds / (float)old.Def.Capacity * Weapon.AmmoItem.Capacity)) };
                        if (!g.Place(mag) && !Pack.Place(mag)) Vest.Place(mag);
                    }
            return true;
        }
        catch (Exception e) { GD.PushWarning($"Couldn't read the kit ({e.Message}); starting fresh."); return false; }
    }
}
