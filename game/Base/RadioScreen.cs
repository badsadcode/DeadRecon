using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.Gear;
using DeadRecon.Missions;
using DeadRecon.Player;
using DeadRecon.UI;
using DeadRecon.World;
using Godot;

namespace DeadRecon.Base;

/// <summary>
/// The radio at home (F): three pages.
/// <list type="bullet">
/// <item><b>Operations</b>: three generated operations to choose from (a new set after each one you finish). Picking
/// one plants the jungle again with its camp and starts you at home.</item>
/// <item><b>Build</b>: spend building supplies on the shelter, supply crate, walls and watchtower.</item>
/// <item><b>Radio log</b>: what's come over the air lately.</item>
/// </list>
/// </summary>
public partial class RadioScreen : Control
{
    public static RadioScreen? Current { get; private set; }
    public static bool IsOpen { get; private set; }
    public Walker Player = null!;
    /// <summary>Start an operation (Main reloads the jungle).</summary>
    public Action<Mission.Op, int> StartOperation = null!;

    private const float RefW = 1600, RefH = 900;
    private float _scale = 1;
    private Vector2 _offset, _mouse;
    private int _page;
    private readonly List<(Rect2 Rect, Action Do)> _buttons = new();
    private string _message = "";
    private float _messageAge = 99;

    public override void _Ready()
    {
        Current = this;
        ProcessMode = ProcessModeEnum.Always;
        SetAnchorsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Ignore;
        Visible = false;
    }

    public override void _ExitTree() { if (Current == this) { Current = null; IsOpen = false; } }

    public void Open(int page = 0)
    {
        _page = page;
        Visible = IsOpen = true;
        GetTree().Paused = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        QueueRedraw();
    }

    public void Close()
    {
        Visible = IsOpen = false;
        GetTree().Paused = false;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        Player.FireLockedUntilRelease = true;
    }

    /// <summary>This set of offers: three operations, from how many you've done (same set until you finish one).</summary>
    public static List<(Mission.Op Kind, int Seed)> Offers()
    {
        int done = HomeBase.Saved?.Operations ?? 0;
        var rng = new RandomNumberGenerator { Seed = (ulong)(done * 7919 + (int)(HomeBase.Saved?.X ?? 0) * 13 + 101) };
        // Every kind except the first-day radio job (and "none"); three different ones each time.
        var kinds = Mission.Info.Keys.Where(k => k is not (Mission.Op.None or Mission.Op.Radio or Mission.Op.Garrison)).ToList();
        var list = new List<(Mission.Op, int)>();
        if (DeadRecon.Missions.Chains.Offer(done, rng) is { } chain) { list.Add((chain.Kind, chain.Seed)); kinds.Remove(chain.Kind); }
        // What's happening in the valley comes next (up to two cards); HQ's own ideas fill the rest.
        var home = HomeBase.Position ?? (Current is { } radio && IsInstanceValid(radio.Player) ? radio.Player.GlobalPosition : Vector3.Zero);
        foreach (var (kind, seed, _) in DeadRecon.Missions.EventOps.Offer(home, Math.Min(2, 3 - list.Count))) list.Add((kind, seed));
        for (int k = list.Count; k < 3; k++)
        {
            var kind = kinds[rng.RandiRange(0, kinds.Count - 1)];
            kinds.Remove(kind);
            list.Add((kind, (int)(rng.Randi() % 2000000000)));
        }
        return list;
    }

    public override void _Input(InputEvent e)
    {
        if (!IsOpen) return;
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (k.PhysicalKeycode is Key.Escape or Key.Tab) Close();
            if (k.PhysicalKeycode == Key.Key1) _page = 0;
            if (k.PhysicalKeycode == Key.Key2) _page = 1;
            if (k.PhysicalKeycode == Key.Key3) _page = 2;
            if (k.PhysicalKeycode == Key.Key4) _page = 3;
            if (k.PhysicalKeycode == Key.Key5) _page = 4;
            QueueRedraw();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (e is InputEventMouse m)
        {
            _mouse = (m.Position - _offset) / _scale;
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
                foreach (var (rect, act) in _buttons.ToList()) if (rect.HasPoint(_mouse)) { act(); break; }
            QueueRedraw();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        if (!IsOpen) return;
        _messageAge += (float)delta;
        var view = GetViewportRect().Size;
        _scale = Math.Min(view.X / RefW, view.Y / RefH);
        _offset = (view - new Vector2(RefW, RefH) * _scale) / 2;
        QueueRedraw();
    }

    private void Say(string m) { _message = m; _messageAge = 0; }

    private void Button(Rect2 r, string label, Action act, bool enabled = true, bool primary = false)
    {
        bool hover = enabled && r.HasPoint(_mouse);
        string art = "frames/button_" + (primary ? "primary_" : "") + (!enabled ? "disabled" : hover && Input.IsMouseButtonPressed(MouseButton.Left) ? "pressed" : hover ? "hover" : "normal");
        if (!UiArt.Frame(this, art, r))
        {
            DrawRect(r, !enabled ? new Color(1, 1, 1, .04f) : primary ? new Color(UiStyle.Olive, hover ? .95f : .7f) : hover ? new Color(1, 1, 1, .16f) : new Color(1, 1, 1, .08f));
            DrawRect(r, new Color(1, 1, 1, enabled ? .25f : .08f), false, 1);
        }
        UiStyle.Text(this, r.Position + new Vector2(0, r.Size.Y / 2 + 6), label, 15, enabled ? UiStyle.Ink : UiStyle.Faint, HorizontalAlignment.Center, r.Size.X, bold: primary);
        if (enabled) _buttons.Add((r, act));
    }

    public override void _Draw()
    {
        if (!IsOpen) return;
        _buttons.Clear();
        if (!UiArt.Tile(this, "frames/screen_backdrop", new Rect2(Vector2.Zero, GetViewportRect().Size), new Color(1, 1, 1, .94f)))
            DrawRect(new Rect2(Vector2.Zero, GetViewportRect().Size), new Color(.02f, .03f, .02f, .84f));
        DrawSetTransform(_offset, 0, Vector2.One * _scale);
        UiArt.Frame(this, "frames/radio_header", new Rect2(40, 28, 1520, 92));
        UiStyle.Text(this, new Vector2(70, 78), "FIELD RADIO", 34, UiStyle.Ink, bold: true);
        string[] tabs = { "1   OPERATIONS", "2   BUILD", "3   RADIO LOG", "4   SOLDIERS", "5   VALLEY" };
        for (int i = 0; i < tabs.Length; i++)
        {
            var r = new Rect2(330 + i * 166, 50, 158, 38);
            bool on = _page == i;
            if (!UiArt.Frame(this, on ? "frames/tab_selected" : r.HasPoint(_mouse) ? "frames/tab_hover" : "frames/tab_normal", r))
            {
                DrawRect(r, on ? new Color(UiStyle.Olive, .55f) : r.HasPoint(_mouse) ? UiStyle.Faint : new Color(0, 0, 0, 0));
                if (on) DrawRect(new Rect2(r.Position + new Vector2(0, 35), new Vector2(r.Size.X, 3)), UiStyle.Amber);
            }
            UiStyle.Text(this, r.Position + new Vector2(0, 25), tabs[i], 15, on ? UiStyle.Ink : UiStyle.Dim, HorizontalAlignment.Center, r.Size.X, bold: on);
            int page = i;
            _buttons.Add((r, () => _page = page));
        }
        int supplies = Structures.Supplies();
        UiStyle.Text(this, new Vector2(1180, 66), $"SUPPLIES: {supplies}", 14, UiStyle.Dim, HorizontalAlignment.Right, 350);
        UiStyle.Text(this, new Vector2(1180, 88), $"OPERATIONS DONE: {HomeBase.Saved?.Operations ?? 0}   ·   DAY {DeadRecon.World.Region.Day}", 14, UiStyle.Dim, HorizontalAlignment.Right, 350);
        if (!UiArt.Frame(this, "frames/divider", new Rect2(70, 124, 1460, 4))) DrawLine(new Vector2(70, 108), new Vector2(1530, 108), UiStyle.Faint, 1);
        if (_page == 0) DrawOperations(); else if (_page == 1) DrawBuild(supplies); else if (_page == 2) DrawLog(); else if (_page == 3) DrawSoldiers(); else DrawValley();
        if (_messageAge < 3.5f) UiStyle.Text(this, new Vector2(0, 820), _message, 17, new Color(UiStyle.Amber, Math.Clamp(3.5f - _messageAge, 0, 1)), HorizontalAlignment.Center, RefW);
        UiStyle.Text(this, new Vector2(70, 868), "Click to choose  ·  1-5: pages  ·  Tab or Esc: close", 13, UiStyle.Dim);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    private void DrawOperations()
    {
        var current = Mission.Current;
        bool busy = current != null && current.Kind != Mission.Op.None && current.State is Mission.Phase.Intel or Mission.Phase.Extract or Mission.Phase.Briefing;
        UiStyle.Text(this, new Vector2(70, 150), busy ? $"You're on {current!.OperationName}. Picking another calls it off." : "HQ has three jobs for you. Pick one; you'll set off from here.", 16, UiStyle.Dim);
        int i = 0;
        foreach (var (kind, seed) in Offers())
        {
            var r = new Rect2(70 + i * 490, 190, 460, 560);
            // Typed orders on a paper card when the art is there (dark ink on khaki); else the old dark panel.
            bool paper = UiArt.Frame(this, "frames/op_card", r);
            if (!paper)
            {
                DrawRect(r, UiStyle.Panel);
                DrawRect(new Rect2(r.Position, new Vector2(r.Size.X, 3)), new Color(UiStyle.Amber, .7f));
            }
            Color ink = paper ? new Color(.13f, .11f, .07f) : UiStyle.Ink, dim = paper ? new Color(.13f, .11f, .07f, .72f) : UiStyle.Dim, amber = paper ? new Color(.55f, .24f, .08f) : UiStyle.Amber;
            UiArt.Icon(this, UiArt.Op(kind), new Rect2(r.Position + new Vector2(r.Size.X - 84, 22), new Vector2(56, 56)), paper ? new Color(.13f, .11f, .07f, .85f) : UiStyle.Ink);
            UiStyle.Text(this, r.Position + new Vector2(24, 48), Mission.NameFor(seed).ToUpper(), 20, ink, bold: true);
            var ch = DeadRecon.Missions.Chains.OfferFor(seed) is { } co ? (DeadRecon.Missions.Chains.Get(co.Id), co.Part) : (null, 0);
            var ev = DeadRecon.Missions.EventOps.For(seed);
            UiStyle.Text(this, r.Position + new Vector2(24, 78), ch.Item1 is { } cc ? $"{cc.Name.ToUpper()}  ·  PART {ch.Item2 + 1} OF {cc.Parts.Length}  ·  {Mission.Describe(kind).ToUpper()}"
                : ev != null ? $"FROM THE VALLEY  ·  {Mission.Describe(kind).ToUpper()}" : Mission.Describe(kind).ToUpper(), 14, amber, bold: true);
            var setting = Mission.SettingText(kind, Mission.SettingFor(kind, seed, ch.Item1 != null || ev != null));
            string blurb = ch.Item1 is { } c2 ? c2.Parts[ch.Item2].Radio + (ch.Item2 == c2.Parts.Length - 1 ? $"  (Finishing it pays {c2.FinalPay} more.)" : "") : ev?.Radio ?? setting?.Blurb ?? Mission.Info[kind].Blurb;
            DrawMultilineString(UiStyle.Font, r.Position + new Vector2(24, 120), blurb, HorizontalAlignment.Left, r.Size.X - 48, 16, -1, ink);
            float hour = Mission.TwistsFor(kind, seed).Hour;
            UiStyle.Text(this, r.Position + new Vector2(24, 300), $"SETS OFF   {(int)hour:00}:{(int)(hour % 1 * 60):00}  ({TimeOfDay.Describe(hour)})", 14, dim);
            UiStyle.Text(this, r.Position + new Vector2(24, 326), $"WHERE      {ev?.Where ?? setting?.Where ?? Mission.Info[kind].Where}", 14, dim);
            UiStyle.Text(this, r.Position + new Vector2(24, 352), $"PAY        {Mission.Reward(kind)} building supplies", 14, dim);
            var tw = Mission.TwistsFor(kind, seed, Mission.SettingFor(kind, seed, ch.Item1 != null || ev != null));
            DrawMultilineString(UiStyle.Font, r.Position + new Vector2(24, 384), "EXPECT     " + string.Join(", ", tw.Lines()), HorizontalAlignment.Left, r.Size.X - 48, 14, -1, dim);
            if (tw.Bonuses.Count > 0)
                DrawMultilineString(UiStyle.Font, r.Position + new Vector2(24, 430), "BONUS      " + string.Join("; ", tw.Bonuses.Select(b => $"{Mission.Describe(b)} (+{Mission.BonusPay(b)})")), HorizontalAlignment.Left, r.Size.X - 48, 14, -1, amber);
            var (k2, s2) = (kind, seed);
            Button(new Rect2(r.Position + new Vector2(24, r.Size.Y - 70), new Vector2(r.Size.X - 48, 46)), "TAKE THIS ONE", () => { Close(); StartOperation(k2, s2); }, primary: true);
            i++;
        }
    }

    private void DrawBuild(int supplies)
    {
        int builders = DeadRecon.People.Squad.Roster.Count(x => x.Task == "build" && !x.Squad);
        UiStyle.Text(this, new Vector2(70, 150), $"Pick something, then place it at camp (plan mode). Builders: {builders}. Supplies come from enemy crates and as pay.", 16, UiStyle.Dim);
        int i = 0;
        foreach (var b in Structures.Catalogue.Values)
        {
            var r = new Rect2(70 + (i % 2) * 735, 185 + (i / 2) * 120, 715, 104);
            if (!UiArt.Frame(this, "frames/panel_canvas", r)) DrawRect(r, UiStyle.Panel);
            float tx = UiArt.Icon(this, UiArt.Build(b.Id), new Rect2(r.Position + new Vector2(16, 14), new Vector2(114, 76))) ? 140 : 20;
            UiStyle.Text(this, r.Position + new Vector2(tx, 36), b.Name.ToUpper(), 18, UiStyle.Ink, bold: true);
            DrawMultilineString(UiStyle.Font, r.Position + new Vector2(tx, 60), b.What, HorizontalAlignment.Left, 490 - tx, 14, -1, UiStyle.Dim);
            int count = Structures.All.Count(p => p.Id == b.Id);
            UiStyle.Text(this, r.Position + new Vector2(500, 36), $"{b.Cost} supplies{(count > 0 ? $"  ·  {count} at camp" : "")}", 14, supplies >= b.Cost ? UiStyle.Ink : UiStyle.Dim);
            var bb = b;
            Button(new Rect2(r.Position + new Vector2(500, 52), new Vector2(195, 40)), "PLAN", () => { Close(); Structures.Current?.Plan(bb.Id); }, enabled: supplies >= b.Cost, primary: true);
            i++;
        }
    }

    private void DrawSoldiers()
    {
        var roster = DeadRecon.People.Squad.Roster.ToList();
        if (roster.Count == 0)
        {
            UiStyle.Text(this, new Vector2(70, 160), "Nobody here but you. Rescue prisoners (an operation on page 1) and they'll join your camp.", 16, UiStyle.Dim);
            return;
        }
        int going = roster.Count(x => x.Squad);
        UiStyle.Text(this, new Vector2(70, 150), $"Your people. Up to {DeadRecon.People.Squad.Max} come with you on the next operation ({going} picked). The rest do their jobs here.", 16, UiStyle.Dim);
        var armory = HomeBase.Saved?.Armory ?? new List<string>();
        int i = 0;
        foreach (var s in roster)
        {
            var r = new Rect2(70, 185 + i * 76, 1460, 66);
            if (!UiArt.Frame(this, s.Squad ? "frames/panel_canvas_accent" : "frames/panel_canvas", r)) DrawRect(r, s.Squad ? new Color(UiStyle.Olive, .35f) : UiStyle.Panel);
            UiStyle.Text(this, r.Position + new Vector2(20, 40), s.Name, 18, UiStyle.Ink, bold: true);
            var soldier = s;
            int row = i;
            Button(new Rect2(r.Position + new Vector2(360, 13), new Vector2(240, 40)), s.Squad ? "COMING WITH YOU" : "STAYS AT CAMP", () =>
            {
                if (!soldier.Squad && roster.Count(x => x.Squad) >= DeadRecon.People.Squad.Max) { Say($"The squad's full ({DeadRecon.People.Squad.Max})."); return; }
                soldier.Squad = !soldier.Squad; HomeBase.SaveNow();
            }, primary: s.Squad);
            string[] tasks = { "rest", "guard", "build" };
            Button(new Rect2(r.Position + new Vector2(620, 13), new Vector2(220, 40)), $"JOB: {s.Task.ToUpper()}", () =>
            {
                soldier.Task = tasks[(Array.IndexOf(tasks, soldier.Task) + 1) % tasks.Length]; HomeBase.SaveNow();
                foreach (var c in DeadRecon.People.Comrade.All.Where(c => c.Person == soldier.Name && c.Orders == DeadRecon.People.Comrade.Order.Base))
                { c.Task = soldier.Task; c.Post = DeadRecon.People.Squad.PostFor(soldier, row); }
            });
            Button(new Rect2(r.Position + new Vector2(860, 13), new Vector2(420, 40)), $"GUN: {WeaponDef.Get(s.Weapon).Name.ToUpper()}", () =>
            {
                int at = armory.IndexOf(soldier.Weapon);
                soldier.Weapon = armory.Count > 0 ? armory[(at + 1) % armory.Count] : soldier.Weapon; HomeBase.SaveNow();
            }, enabled: armory.Count > 1);
            i++;
        }
        UiStyle.Text(this, new Vector2(70, 185 + i * 76 + 30), "Guns: any gun you've carried home is in the armory. Squad orders in the field: F1-F3 one, F4 all, then 1 follow · 2 hold · 3 go there · 4 weapons free/hold fire.", 14, UiStyle.Dim);
    }

    /// <summary>Page 5: the valley as the region remembers it. The sides and how they see you, the places nearest home
    /// and their moods, and what happened lately (docs/LIVING_WORLD_PLAN.md, "Making it readable").</summary>
    private void DrawValley()
    {
        // The sides.
        var left = new Rect2(70, 140, 520, 640);
        if (!UiArt.Frame(this, "frames/panel_canvas", left)) DrawRect(left, UiStyle.Panel);
        UiStyle.Text(this, left.Position + new Vector2(24, 40), "THE SIDES", 18, UiStyle.Ink, bold: true);
        UiStyle.Text(this, left.Position + new Vector2(24, 62), "How each of them sees you, and what moved it last", 13, UiStyle.Dim);
        float y = left.Position.Y + 106;
        foreach (var side in new[] { Region.Side.Garrison, Region.Side.Villages, Region.Side.Boatmen, Region.Side.Bands, Region.Side.HQ })
        {
            float v = Region.Standing(side);
            var col = v < -35 ? UiStyle.Danger : v < 15 ? UiStyle.Amber : UiStyle.Good;
            UiStyle.Text(this, new Vector2(left.Position.X + 24, y), Region.Name(side).ToUpper(), 15, UiStyle.Ink, bold: true);
            UiStyle.Text(this, new Vector2(left.Position.X + 24, y), $"{(v > 0 ? "+" : "")}{v:0}", 15, col, HorizontalAlignment.Right, left.Size.X - 48);
            var track = new Rect2(left.Position.X + 24, y + 10, left.Size.X - 48, 6);
            if (!UiArt.Frame(this, "frames/bar_track", track)) DrawRect(track, UiStyle.Faint);
            float mid = track.Position.X + track.Size.X / 2, w = track.Size.X / 2 * Math.Abs(v) / 100;
            var fill = new Rect2(v >= 0 ? mid : mid - w, track.Position.Y, w, track.Size.Y);
            if (w > .5f && !UiArt.Frame(this, "frames/bar_fill", fill, col)) DrawRect(fill, col);
            DrawLine(new Vector2(mid, track.Position.Y - 3), new Vector2(mid, track.End.Y + 3), UiStyle.Dim, 1);
            string why = side == Region.Side.Villages ? "the average of every village (each has its own)" : Region.StandingWhy(side);
            UiStyle.Text(this, new Vector2(left.Position.X + 24, y + 36), why, 13, UiStyle.Dim);
            y += 74;
        }
        UiStyle.Text(this, new Vector2(left.Position.X + 24, y + 10), "BETWEEN THEM", 15, UiStyle.Ink, bold: true);
        y += 36;
        foreach (var (a, b) in new[] { (Region.Side.Garrison, Region.Side.Bands), (Region.Side.Garrison, Region.Side.Villages), (Region.Side.Villages, Region.Side.Boatmen), (Region.Side.Villages, Region.Side.Bands) })
        {
            float r = Region.Relation(a, b);
            UiStyle.Text(this, new Vector2(left.Position.X + 24, y), $"{Region.Name(a)} and {Region.Name(b).Replace("The ", "the ")}: {Region.Relationship(r)}", 13, UiStyle.Dim);
            y += 22;
        }

        // The places nearest home.
        var right = new Rect2(610, 140, 920, 400);
        if (!UiArt.Frame(this, "frames/panel_canvas", right)) DrawRect(right, UiStyle.Panel);
        UiStyle.Text(this, right.Position + new Vector2(24, 40), "NEAREST PLACES", 18, UiStyle.Ink, bold: true);
        var home = HomeBase.Saved is { } hb ? new Vector3(hb.X, 0, hb.Z) : Player.GlobalPosition;
        if (Settlements.Current is { } towns)
        {
            float x0 = right.Position.X + 24;
            y = right.Position.Y + 76;
            UiStyle.Text(this, new Vector2(x0, y), "PLACE", 12, UiStyle.Dim); UiStyle.Text(this, new Vector2(x0 + 270, y), "MOOD", 12, UiStyle.Dim);
            UiStyle.Text(this, new Vector2(x0 + 520, y), "YOU", 12, UiStyle.Dim); UiStyle.Text(this, new Vector2(x0 + 700, y), "", 12, UiStyle.Dim);
            y += 26;
            foreach (var site in towns.Sites.Where(s => s.IsSettlement || s.Kind == "outpost").OrderBy(s => Flat(s.Centre - home)).Take(10))
            {
                var p = Region.At(site.Index);
                bool army = site.Kind == "outpost";
                float km = Flat(site.Centre - home) / 1000;
                UiStyle.Text(this, new Vector2(x0, y), site.Name, 15, UiStyle.Ink, bold: true);
                UiStyle.Text(this, new Vector2(x0 + 170, y), $"{km:0.0} km", 13, UiStyle.Dim);
                var mood = p?.Mood ?? Region.Mood.Calm;
                var moodCol = mood switch { Region.Mood.Calm => UiStyle.Dim, Region.Mood.Celebrating => UiStyle.Good, Region.Mood.Nervous or Region.Mood.Alert => UiStyle.Amber, _ => UiStyle.Danger };
                UiStyle.Text(this, new Vector2(x0 + 270, y), Region.Describe(mood, army) + (p is { Why: not "" } ? $" ({p.Why})" : ""), 13, moodCol, HorizontalAlignment.Left, 240);
                if (army)
                    UiStyle.Text(this, new Vector2(x0 + 520, y), p == null ? "" : p.Men == 0 ? "empty" : $"{p.Men} men{(p.Prisoners.Count > 0 ? $"  ·  {p.Prisoners.Count} prisoner{(p.Prisoners.Count > 1 ? "s" : "")}" : "")}", 13, p?.Men == 0 ? UiStyle.Good : UiStyle.Dim);
                else
                    UiStyle.Text(this, new Vector2(x0 + 520, y), DeadRecon.People.Support.Describe(DeadRecon.People.Support.LevelAt(site.Index)), 13, UiStyle.Dim);
                y += 28;
            }
        }

        // What happened lately.
        var lately = new Rect2(610, 556, 920, 224);
        if (!UiArt.Frame(this, "frames/panel_canvas", lately)) DrawRect(lately, UiStyle.Panel);
        UiStyle.Text(this, lately.Position + new Vector2(24, 40), "LATELY", 18, UiStyle.Ink, bold: true);
        y = lately.Position.Y + 74;
        int rows = 6;
        if (Settlements.Current is { } valley)
            foreach (var a in Region.Active.Where(a => a.Site < valley.Sites.Count).Take(2))
            {
                string where = valley.Sites[a.Site].Name;
                string what = a.Kind switch
                {
                    Region.ActKind.Tax => $"Soldiers are taking the rice in {where}.",
                    Region.ActKind.Arrest => $"Soldiers in {where} are looking for {a.Detail}.",
                    Region.ActKind.Reprisal => $"Soldiers are punishing {where}.",
                    _ => $"A jeep is on the road to {where}.",
                };
                UiStyle.Text(this, new Vector2(lately.Position.X + 24, y), $"NOW  ({Math.Max(1, a.End - Region.Now)} h left)", 13, UiStyle.Danger, bold: true);
                UiStyle.Text(this, new Vector2(lately.Position.X + 160, y), what, 14, UiStyle.Ink, HorizontalAlignment.Left, 740, bold: true);
                y += 25; rows--;
            }
        if (Region.History.Count == 0) UiStyle.Text(this, new Vector2(lately.Position.X + 24, y), "Nothing worth a rumour yet. Give it time, or give them a reason.", 14, UiStyle.Dim);
        foreach (var n in Region.History.Reverse().Take(rows))
        {
            UiStyle.Text(this, new Vector2(lately.Position.X + 24, y), Region.Clock(n), 13, UiStyle.Amber);
            UiStyle.Text(this, new Vector2(lately.Position.X + 160, y), n.Text, 14, UiStyle.Ink, HorizontalAlignment.Left, 740);
            y += 25;
        }
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    private void DrawLog()
    {
        var r = new Rect2(70, 140, 1460, 640);
        if (!UiArt.Frame(this, "frames/panel_canvas", r)) DrawRect(r, UiStyle.Panel);
        if (Chatter.Log.Count == 0) { UiStyle.Text(this, r.Position + new Vector2(24, 44), "Just static so far. Stay near the radio and it'll start talking.", 16, UiStyle.Dim); return; }
        float y = r.Position.Y + 40;
        foreach (var (clock, who, text) in Enumerable.Reverse(Chatter.Log).Take(14))
        {
            UiStyle.Text(this, new Vector2(r.Position.X + 24, y), clock, 14, UiStyle.Dim);
            UiStyle.Text(this, new Vector2(r.Position.X + 100, y), who.ToUpper(), 14, UiStyle.Amber, bold: true);
            UiStyle.Text(this, new Vector2(r.Position.X + 230, y), text, 15, UiStyle.Ink);
            y += 42;
        }
    }
}
