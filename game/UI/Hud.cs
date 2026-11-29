using System;
using System.Collections.Generic;
using DeadRecon.AI;
using DeadRecon.Missions;
using DeadRecon.Player;
using DeadRecon.World;
using Godot;

namespace DeadRecon.UI;

/// <summary>
/// The player's HUD, drawn in code: compass strip with the objective, objective line, health and stance, ammo,
/// hold-E prompt with progress, hit marker, and two stealth cues around the crosshair:
/// <list type="bullet">
/// <item>Detection arcs: one per guard who is starting to notice you, pointing at him, filling up and turning
/// white → yellow → red as his suspicion grows. Guards who haven't noticed anything show nothing.</item>
/// <item>Damage direction: a red arc toward whoever just shot you.</item>
/// </list>
/// </summary>
public partial class Hud : Control
{
    public Walker Player = null!;
    public Weapon Rifle = null!;
    public Mission Mission = null!;
    public Weather Weather = null!;

    private readonly List<(float Bearing, float Age)> _hurts = new();
    private float _hitMarker = -1;
    private bool _hitKill;
    private Font _font = null!;
    private static string _title = "", _subtitle = "";
    private static float _titleAge = 99;
    private static string _prompt = "";
    private static readonly List<(string Text, float Age)> _toasts = new();
    private static string _dialogTitle = "", _dialogBody = "";
    private static string[] _dialogOptions = Array.Empty<string>();
    private static bool _dialogOpen;

    /// <summary>An interaction prompt for this frame ("F  Talk to...").</summary>
    public static void Prompt(string text) => _prompt = text;
    /// <summary>A small line that fades after a few seconds (support changes...).</summary>
    public static void Toast(string text) { _toasts.Add((text, 0)); if (_toasts.Count > 4) _toasts.RemoveAt(0); }
    public static void ShowDialog(string title, string body, string[] options) { _dialogTitle = title; _dialogBody = body; _dialogOptions = options; _dialogOpen = true; }
    public static void CloseDialog() => _dialogOpen = false;

    /// <summary>A quiet title card (entering a village...): fades in, holds, fades out.</summary>
    public static void Announce(string title, string subtitle) { _title = title; _subtitle = subtitle; _titleAge = 0; }

    private static readonly Color Ink = new(.93f, .91f, .84f);
    private static readonly Color Shadow = new(0, 0, 0, .65f);
    private static readonly Color Dim = new(.93f, .91f, .84f, .45f);
    private static readonly Color Amber = new(1, .78f, .3f);
    private static readonly Color Danger = new(1, .25f, .2f);
    private static readonly Color JobColour = new(.55f, .85f, .45f);

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        ProcessMode = ProcessModeEnum.Always;   // keeps redrawing under the kit screen (the game is paused there)
        MouseFilter = MouseFilterEnum.Ignore;
        _font = UiStyle.Font;
        UiArt.SetCursors();
        Player.Hurt += (_, from) => _hurts.Add((Bearing(from - Player.GlobalPosition), 0));
        Rifle.HitConfirmed += kill => { _hitMarker = 0; _hitKill = kill; };
    }

    public override void _ExitTree() => UiArt.ClearCursors();

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _titleAge += dt;
        for (int i = _toasts.Count - 1; i >= 0; i--) { var (t, age) = _toasts[i]; if (age + dt > 6) _toasts.RemoveAt(i); else _toasts[i] = (t, age + dt); }
        for (int i = _hurts.Count - 1; i >= 0; i--)
        {
            var (b, age) = _hurts[i];
            age += dt;
            if (age > 1.6f) _hurts.RemoveAt(i); else _hurts[i] = (b, age);
        }
        if (_hitMarker >= 0) { _hitMarker += dt; if (_hitMarker > .3f) _hitMarker = -1; }
        TalkLog.Listener = Player.GlobalPosition; TalkLog.HasListener = true;
        if (TalkLog.Open && (KitScreen.IsOpen || Player.Dead)) TalkLog.Open = false;
        QueueRedraw();
    }

    private static string Short(string name) { var w = name.Split(' '); return (w.Length > 1 ? w[^1] : name).ToUpper(); }

    // The objective line: it shows when it changes, then fades (O keeps it up).
    private const float GoalShowFor = 8;
    private string _goalKey = "";
    private float _goalAge;
    private bool _goalsPinned = Settings.PinObjective;

    /// <summary>Y: open or close the talk history (Esc closes it too). O: keep the objective on screen.</summary>
    public override void _Input(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k || KitScreen.IsOpen || _dialogOpen) return;
        if (k.PhysicalKeycode == Key.Y) { TalkLog.Open = !TalkLog.Open; GetViewport().SetInputAsHandled(); }
        else if (k.PhysicalKeycode == Key.O) { _goalsPinned = !_goalsPinned; _goalAge = 0; GetViewport().SetInputAsHandled(); }
        else if (k.PhysicalKeycode == Key.Escape && TalkLog.Open) { TalkLog.Open = false; GetViewport().SetInputAsHandled(); }
    }

    /// <summary>Split a line to fit a width (the font's own measure).</summary>
    private List<string> WrapText(string s, int size, float width)
    {
        var lines = new List<string>();
        var cur = "";
        foreach (var word in s.Split(' '))
        {
            var t = cur == "" ? word : cur + " " + word;
            if (cur != "" && _font.GetStringSize(t, HorizontalAlignment.Left, -1, size).X > width) { lines.Add(cur); cur = word; }
            else cur = t;
        }
        if (cur != "") lines.Add(cur);
        return lines;
    }

    /// <summary>
    /// The talk log, left of screen above the squad rows: the last few lines anyone said within earshot, fading
    /// after a few seconds. Y opens the whole history (most recent at the bottom).
    /// </summary>
    private void DrawTalk(Vector2 size)
    {
        const int Fs = 15; const float Lh = 19, W = 470, Show = 7, Fade = 1.5f;
        float x = 30, bottom = size.Y - 215;
        var all = TalkLog.Entries;
        double now = TalkLog.Now;
        if (TalkLog.Open)
        {
            // Fit the panel to what there is (up to most of the left side of the screen).
            float limit = Math.Max(150, size.Y * .2f), need = 0;
            for (int i = all.Count - 1; i >= 0 && need < bottom - limit; i--) need += WrapText($"{all[i].Speaker}: {all[i].Line}", Fs, W - 50).Count * Lh;
            float top = Math.Max(limit, bottom - Math.Max(need, Lh));
            if (!UiArt.Frame(this, "frames/panel_hud", new Rect2(x - 12, top - 34, W + 24, bottom - top + 58), new Color(1, 1, 1, .92f)))
                DrawRect(new Rect2(x - 12, top - 34, W + 24, bottom - top + 58), new Color(0, 0, 0, .55f));
            Text(new Vector2(x, top - 12), "WHAT YOU OVERHEARD", 13, Amber);
            Text(new Vector2(x, bottom + 18), "Y / ESC   close", 12, Dim);
            float y = bottom;
            if (all.Count == 0) Text(new Vector2(x, y), "Nobody's said anything you could hear.", Fs, Dim);
            for (int i = all.Count - 1; i >= 0 && y > top + 6; i--)
            {
                var e = all[i];
                var rows = WrapText($"{e.Speaker}: {e.Line}", Fs, W - 50);
                for (int r = rows.Count - 1; r >= 0 && y > top + 6; r--, y -= Lh)
                {
                    if (r == 0) Text(new Vector2(x, y), e.Clock, 11, Dim);
                    Text(new Vector2(x + 44, y), rows[r], Fs, r == 0 ? TalkLog.Colour(e.Kind) : new Color(TalkLog.Colour(e.Kind), .85f));
                }
            }
            return;
        }
        {
            float y = bottom; int shown = 0;
            for (int i = all.Count - 1; i >= 0 && shown < 5; i--, shown++)
            {
                var e = all[i];
                float age = (float)(now - e.At);
                if (age > Show) break;
                float a = Math.Clamp((Show - age) / Fade, 0, 1) * Math.Clamp(age * 4, 0, 1);
                var rows = WrapText($"{e.Speaker}: {e.Line}", Fs, W);
                for (int r = rows.Count - 1; r >= 0; r--, y -= Lh)
                    Text(new Vector2(x, y), rows[r], Fs, new Color(TalkLog.Colour(e.Kind), a));
            }
        }
    }

    /// <summary>Compass bearing (degrees, 0 = north = -Z, 90 = east = +X) of a direction.</summary>
    private static float Bearing(Vector3 d) => (Mathf.RadToDeg(MathF.Atan2(d.X, -d.Z)) + 360) % 360;
    private float Heading => Bearing(-Player.Camera.GlobalTransform.Basis.Z);
    private static float Wrap(float a) => (a + 540) % 360 - 180;

    /// <summary>You're down: how bad, how long, what you can still do, and whether anyone's coming.</summary>
    private void DrawDown(Vector2 size)
    {
        float y = size.Y * .38f;
        Text(new Vector2(0, y), "DOWN", 46, Danger, HorizontalAlignment.Center, size.X);
        string wound = Player.Wound switch
        {
            Walker.WoundLevel.Light => "Light wound. You can still fight.",
            Walker.WoundLevel.Bad => "Bad wound. Crawl. Shout. Hope.",
            _ => "Critical. You can't move. Someone has to come.",
        };
        Text(new Vector2(0, y + 58), wound, 20, Ink, HorizontalAlignment.Center, size.X);
        Text(new Vector2(0, y + 88), $"Bleeding out: {Player.BleedLeft:0} s", 18, Player.BleedLeft < 20 ? Danger : Amber, HorizontalAlignment.Center, size.X);
        string can = Player.SelfDressing ? "Pressing a dressing on it..."
                   : Player.Wound switch
                   {
                       Walker.WoundLevel.Light => "WASD crawl   ·   LMB fire (they'll see you)   ·   H dress it yourself   ·   F shout for help",
                       Walker.WoundLevel.Bad => "WASD crawl   ·   F shout for help (everyone hears)",
                       _ => "Stay still.",
                   };
        Text(new Vector2(0, y + 118), can, 15, Dim, HorizontalAlignment.Center, size.X);
        string? coming = DeadRecon.People.Comrade.Coming is { } who ? $"{who} is coming for you."
                       : DeadRecon.People.Villager.Coming ? "Someone from the village heard you. They're coming."
                       : null;
        if (coming != null) Text(new Vector2(0, y + 150), coming, 18, new Color(.7f, .95f, .7f), HorizontalAlignment.Center, size.X);
    }

    private void Text(Vector2 at, string s, int size, Color c, HorizontalAlignment align = HorizontalAlignment.Left, float width = -1)
    {
        DrawString(_font, at + new Vector2(1.5f, 1.5f), s, align, width, size, Shadow);
        DrawString(_font, at, s, align, width, size, c);
    }

    public override void _Draw()
    {
        {
            var view = GetViewportRect().Size;
            for (int i = 0; i < _toasts.Count; i++)
            {
                var (t, age) = _toasts[i];
                float a = Math.Clamp(age * 3, 0, 1) * Math.Clamp((6 - age) / 1.5f, 0, 1);
                Text(new Vector2(0, view.Y * .34f + i * 22), t, 16, new Color(Amber, a), HorizontalAlignment.Center, view.X);
            }
            if (_prompt != "" && !_dialogOpen) Text(new Vector2(0, view.Y * .62f), _prompt, 18, Ink, HorizontalAlignment.Center, view.X);
            _prompt = "";
            if (_dialogOpen)
            {
                float w = Math.Min(760, view.X - 60), x = (view.X - w) / 2, y = view.Y * .58f;
                float bodyH = _font.GetMultilineStringSize(_dialogBody, HorizontalAlignment.Left, w - 40, 17).Y;
                float h = 84 + bodyH + _dialogOptions.Length * 24;
                if (!UiArt.Frame(this, "frames/panel_canvas_accent", new Rect2(x, y, w, h), new Color(1, 1, 1, .95f)))
                {
                    DrawRect(new Rect2(x, y, w, h), new Color(0, 0, 0, .62f));
                    DrawRect(new Rect2(x, y, w, 2), new Color(Amber, .8f));
                }
                Text(new Vector2(x + 20, y + 28), _dialogTitle, 16, Amber);
                DrawMultilineString(_font, new Vector2(x + 20, y + 56), _dialogBody, HorizontalAlignment.Left, w - 40, 17, -1, Ink);
                for (int i = 0; i < _dialogOptions.Length; i++)
                    Text(new Vector2(x + 20, y + 60 + bodyH + i * 24 + 10), _dialogOptions[i], 16, new Color(Ink, .8f));
                Text(new Vector2(x + 20, y + h - 8), "F: done", 12, Dim);
            }
        }
        if (_titleAge < 5)
        {
            float a = Math.Clamp(_titleAge * 2, 0, 1) * Math.Clamp((5 - _titleAge) / 1.5f, 0, 1);
            var view = GetViewportRect().Size;
            Text(new Vector2(0, view.Y * .24f), _title, 30, new Color(Ink, a), HorizontalAlignment.Center, view.X);
            Text(new Vector2(0, view.Y * .24f + 26), _subtitle.ToUpper(), 14, new Color(Ink, .6f * a), HorizontalAlignment.Center, view.X);
        }

        var size = GetViewportRect().Size;
        var centre = size / 2;
        if (!KitScreen.IsOpen && !Player.Dead) DrawTalk(size);
        if (Player.Down && !KitScreen.IsOpen) { DrawDown(size); return; }
        if (Player.Dead || KitScreen.IsOpen) return;

        DrawCompass(new Vector2(centre.X, 34), 560);
        // Objective line under the compass: shown when it changes (a few seconds, then it fades), or all the time
        // with O. The marker in the world and the map still show where to go.
        string objective = Mission.Objective();
        string jobLine = DeadRecon.People.JobBoard.Current?.Tracked is { Active: true } job
            ? $"JOB: {job.Title}{(job.Marker is { } jm ? $"   {new Vector2(jm.X - Player.GlobalPosition.X, jm.Z - Player.GlobalPosition.Z).Length():0} m" : "")}" : "";
        string goalKey = (objective.LastIndexOf("   ") is var cut and > 0 ? objective[..cut] : objective) + "|" + (jobLine.LastIndexOf("   ") is var cj and > 0 ? jobLine[..cj] : jobLine);
        if (goalKey != _goalKey) { _goalKey = goalKey; _goalAge = 0; }
        _goalAge += (float)GetProcessDeltaTime();
        float goalAlpha = _goalsPinned ? 1 : Math.Clamp((GoalShowFor - _goalAge) / 1.5f, 0, 1);
        if (goalAlpha > 0)
        {
            Text(new Vector2(0, 122), objective, 18, new Color(Ink, goalAlpha), HorizontalAlignment.Center, size.X);
            if (jobLine != "") Text(new Vector2(0, 146), jobLine, 15, new Color(JobColour, goalAlpha), HorizontalAlignment.Center, size.X);
        }

        // Health, stance, dressings (bottom left): a segmented bar, a quiet line of status under it.
        var hp = new Vector2(30, size.Y - 52);
        float frac = Player.Health / Walker.MaxHealth;
        const int Segments = 10;
        for (int s = 0; s < Segments; s++)
        {
            var seg = new Rect2(hp + new Vector2(s * 25, 0), new Vector2(22, 9));
            float fill = Math.Clamp(frac * Segments - s, 0, 1);
            var segCol = frac > .35f ? Ink : Danger;
            if (UiArt.Tex("frames/health_seg_empty") is { } empty && UiArt.Tex("frames/health_seg_full") is { } full)
            {
                DrawTextureRect(empty, seg, false);
                if (fill > 0)
                {
                    var src = new Rect2(Vector2.Zero, new Vector2(full.GetWidth() * fill, full.GetHeight()));
                    DrawTextureRectRegion(full, new Rect2(seg.Position, new Vector2(22 * fill, 9)), src, segCol);
                }
                continue;
            }
            DrawRect(seg, new Color(0, 0, 0, .45f));
            if (fill > 0) DrawRect(new Rect2(seg.Position, new Vector2(22 * fill, 9)), segCol);
        }
        string stance = Player.Flying ? "flying" : Player.Crouching ? "crouched" : Player.Running ? "running" : "standing";
        if (Player.Holstered) stance += "  ·  rifle slung (X)";
        if (UiArt.Hud("stance_standing") != null)
        {
            var at = hp + new Vector2(0, -17);
            void Part(Texture2D? icon, string word)
            {
                if (icon != null) { DrawTextureRect(icon, new Rect2(at - new Vector2(0, 8), new Vector2(16, 16)), false, Dim); at.X += 21; }
                Text(at + new Vector2(0, 5), word, 14, Dim);
                at.X += _font.GetStringSize(word, HorizontalAlignment.Left, -1, 14).X + 18;
            }
            Part(UiArt.Hud(Player.Crouching ? "stance_crouched" : Player.Running ? "stance_running" : "stance_standing"), stance.ToUpper());
            Part(UiArt.Weather(Weather.Target, Weather.Wetness > .3f), Weather.Describe().ToUpper());
            Part(UiArt.TimeOfDay(TimeOfDay.Current?.Hour ?? 12), TimeOfDay.Current?.Clock ?? "");
        }
        else Text(hp + new Vector2(0, -12), $"{stance.ToUpper()}   ·   {Weather.Describe().ToUpper()}   ·   {TimeOfDay.Current?.Clock}", 14, Dim);
        if (DeadRecon.People.Squad.Current is { Team.Count: > 0 } squad)
        {
            int row = 0;
            foreach (var (key, c, picked) in squad.Status)
            {
                var y = hp + new Vector2(0, -40 - row * 20);
                string state = c.Dead ? "KIA" : c.Down ? "DOWN" : c.Orders switch { DeadRecon.People.Comrade.Order.Hold => "holding", DeadRecon.People.Comrade.Order.Move => "moving", _ => "following" };
                var col = c.Dead ? new Color(Ink, .3f) : c.Down ? Danger : picked ? Amber : new Color(.7f, .95f, .7f, .85f);
                var orderIcon = UiArt.Hud(c.Dead ? "squad_kia" : c.Down ? "squad_down" : c.Orders switch { DeadRecon.People.Comrade.Order.Hold => "order_hold", DeadRecon.People.Comrade.Order.Move => "order_move", _ => "order_follow" });
                float ox = 0;
                if (orderIcon != null) { DrawTextureRect(orderIcon, new Rect2(y + new Vector2(0, -12), new Vector2(14, 14)), false, col); ox = 20; }
                Text(y + new Vector2(ox, 0), $"{key}  {c.Person}   {state}{(c.FireAtWill && !c.Dead ? "  ·  weapons free" : "")}", 13, col);
                row++;
            }
            if (squad.Picking) Text(hp + new Vector2(0, -40 - row * 20 - 4), "1 follow   2 hold   3 go there   4 weapons free / hold fire", 13, Amber);
        }
        if (DeadRecon.Gear.Kit.Current is { } kit)
        {
            int dressings = kit.Medical;
            Text(hp + new Vector2(0, 30), kit.Venom > 0 ? $"VENOM!  H x{dressings}" : kit.Healing ? "PATCHING UP..." : $"H   DRESSINGS x{dressings}", 13, kit.Venom > 0 ? Danger : kit.Healing ? Amber : dressings == 0 ? new Color(Danger, .8f) : Dim);
            Text(hp + new Vector2(150, 30), "TAB   KIT", 13, Dim);
            Text(hp + new Vector2(240, 30), "Y   TALK", 13, Dim);
            Text(hp + new Vector2(330, 30), _goalsPinned ? "O   HIDE GOAL" : "O   GOAL", 13, Dim);
        }

        // The rifle (bottom right): a picture of it as fitted, rounds, magazines, mode and what's on it.
        if (Rifle.Loaded)
        {
            var right = new Vector2(size.X - 30, size.Y - 26);
            if (DeadRecon.Gear.Kit.Current is { } k && DeadRecon.Gear.IconBaker.Current?.Get(DeadRecon.Gear.IconBaker.RifleKey(k.Loadout)) is { } pic)
            {
                var sz = pic.GetSize() * (66f / pic.GetSize().Y);
                DrawTextureRect(pic, new Rect2(right - new Vector2(sz.X, 150), sz), false, new Color(1, 1, 1, .8f));
            }
            Text(right - new Vector2(300, 8), $"{Rifle.Ammo}", 44, Rifle.Ammo == 0 ? Danger : Ink, HorizontalAlignment.Right, 210);
            Text(right - new Vector2(84, 10), $"/ {Rifle.MagazineCapacity}", 20, Dim);
            var gunKit = DeadRecon.Gear.Kit.Current;
            int mags = gunKit?.Magazines ?? 0;
            // Spares in what this gun takes: shells by the shell, belts by the box, the rest by the magazine.
            string spare = gunKit == null ? "" : gunKit.Weapon.Feed switch
            {
                "tube" or "single" or "internal" => $"+{gunKit.SpareRounds} {(gunKit.Weapon.Ammo.StartsWith("shell") ? "SHELLS" : "ROUNDS")}",
                "belt" => $"+{mags} BOX{(mags == 1 ? "" : "ES")}", "clip" => $"+{mags} CLIP{(mags == 1 ? "" : "S")}",
                _ => $"+{mags} MAG{(mags == 1 ? "" : "S")}",
            };
            Text(right - new Vector2(300, 62), $"{spare}   ·   {(Rifle.Automatic ? "AUTO" : "SEMI")}", 13, mags == 0 ? new Color(Danger, .85f) : Dim, HorizontalAlignment.Right, 300);
            var tags = new System.Collections.Generic.List<string>();
            if (Rifle.Suppressed) tags.Add("SUPPRESSED");
            if (DeadRecon.Gear.Kit.Current is { LightOn: true } lit && Rifle.HasLight) tags.Add(lit.Loadout.Side == "side_laser" ? "LASER ON" : "LIGHT ON");
            if (tags.Count > 0) Text(right - new Vector2(300, 80), string.Join("   ", tags), 12, Amber, HorizontalAlignment.Right, 300);
            // Your guns: 1 primary, 2 secondary, 3 sidearm (the one in your hands bright).
            if (gunKit != null)
            {
                var row = new System.Collections.Generic.List<(string Text, bool On)>();
                for (int i = 0; i < 3; i++)
                {
                    var g = gunKit.InSlot(i);
                    row.Add(($"{i + 1} {(g == null ? "-" : Short(g.Name))}", i == gunKit.Active && !Player.Holstered));
                }
                float x = right.X;
                for (int i = row.Count - 1; i >= 0; i--)
                {
                    float w = _font.GetStringSize(row[i].Text, HorizontalAlignment.Left, -1, 12).X;
                    x -= w;
                    Text(new Vector2(x, right.Y - 118), row[i].Text, 12, row[i].On ? Ink : new Color(Dim, .7f));
                    x -= 16;
                }
            }
            if (Rifle.Reloading) Text(right - new Vector2(300, 98), "RELOADING", 16, Amber, HorizontalAlignment.Right, 300);
            else if (Rifle.Ammo == 0) Text(right - new Vector2(300, 98), mags > 0 ? "R TO RELOAD" : "OUT OF AMMO", 16, Danger, HorizontalAlignment.Right, 300);
        }

        // Take-the-intel prompt with a progress ring.
        if (Mission.NearIntel)
        {
            var p = centre + new Vector2(0, 70);
            DrawArc(p, 18, 0, MathF.Tau, 32, new Color(0, 0, 0, .4f), 4);
            if (Mission.SearchProgress > 0) DrawArc(p, 18, -MathF.PI / 2, -MathF.PI / 2 + MathF.Tau * Mission.SearchProgress, 32, Amber, 4);
            Text(p + new Vector2(-200, 46), $"Hold F: take {Mission.IntelName}", 18, Ink, HorizontalAlignment.Center, 400);
        }

        // Breath (scope only): a thin bar under the reticle; amber while holding, red when spent.
        if (Rifle.Scoped && (Rifle.HoldingBreath || Rifle.Breath < .999f))
        {
            var b = centre + new Vector2(-60, size.Y * .3f);
            DrawRect(new Rect2(b, new Vector2(120, 5)), new Color(0, 0, 0, .5f));
            DrawRect(new Rect2(b, new Vector2(120 * Rifle.Breath, 5)), Rifle.HoldingBreath ? Amber : Rifle.Breath < .3f ? Danger : Ink);
            Text(b + new Vector2(0, -6), Rifle.HoldingBreath ? "HOLDING BREATH" : "BREATH", 12, Dim, HorizontalAlignment.Center, 120);
        }

        DrawDetection(centre);
        foreach (var (b, age) in _hurts)
        {
            float a = Mathf.DegToRad(Wrap(b - Heading)) - MathF.PI / 2;
            var c = new Color(Danger, (1 - age / 1.6f) * .85f);
            DrawArc(centre, 150, a - .35f, a + .35f, 16, c, 8);
        }

        if (_hitMarker >= 0)
        {
            float s = 9 + _hitMarker * 10;
            var c = new Color(_hitKill ? Danger : Ink, 1 - _hitMarker / .3f);
            DrawLine(centre + new Vector2(-s, -s), centre + new Vector2(-s / 2.5f, -s / 2.5f), c, 2.5f);
            DrawLine(centre + new Vector2(s, -s), centre + new Vector2(s / 2.5f, -s / 2.5f), c, 2.5f);
            DrawLine(centre + new Vector2(-s, s), centre + new Vector2(-s / 2.5f, s / 2.5f), c, 2.5f);
            DrawLine(centre + new Vector2(s, s), centre + new Vector2(s / 2.5f, s / 2.5f), c, 2.5f);
        }
    }

    private void DrawCompass(Vector2 at, float width)
    {
        const float FieldDeg = 130;
        float pxPerDeg = width / FieldDeg, h = Heading;
        DrawRect(new Rect2(at - new Vector2(width / 2, 14), new Vector2(width, 30)), new Color(0, 0, 0, .28f));
        string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        for (int d = 0; d < 360; d += 15)
        {
            float dx = Wrap(d - h) * pxPerDeg;
            if (Math.Abs(dx) > width / 2) continue;
            var x = at + new Vector2(dx, 0);
            if (d % 45 == 0)
            {
                string n = names[d / 45];
                Text(x + new Vector2(-30, 8), n, n.Length == 1 ? 20 : 15, n == "N" ? Amber : Ink, HorizontalAlignment.Center, 60);
            }
            else DrawLine(x + new Vector2(0, -6), x + new Vector2(0, 2), Dim, 1.5f);
        }
        DrawLine(at + new Vector2(0, -16), at + new Vector2(0, -8), Amber, 2);   // heading notch

        if (MapMemory.Current?.Waypoint is { } wp)
        {
            var to = wp - Player.GlobalPosition;
            float dx = Math.Clamp(Wrap(Bearing(to) - h) * pxPerDeg, -width / 2, width / 2);
            var p = at + new Vector2(dx, 26);
            DrawColoredPolygon(new[] { p + new Vector2(0, -7), p + new Vector2(6, 0), p + new Vector2(0, 7), p + new Vector2(-6, 0) }, Ink);
            Text(p + new Vector2(-40, 44), $"{new Vector2(to.X, to.Z).Length():0} m", 13, Ink, HorizontalAlignment.Center, 80);   // a row below the objective's
        }
        if (DeadRecon.People.JobBoard.Current?.Tracked is { Active: true, Marker: { } jobAt })
        {
            float dx = Math.Clamp(Wrap(Bearing(jobAt - Player.GlobalPosition) - h) * pxPerDeg, -width / 2, width / 2);
            var p = at + new Vector2(dx, 26);
            DrawCircle(p, 6, JobColour);
            DrawArc(p, 6, 0, MathF.Tau, 16, new Color(0, 0, 0, .5f), 1.5f);
        }
        if (Mission.Target is { } target)
        {
            var to = target - Player.GlobalPosition;
            float dx = Math.Clamp(Wrap(Bearing(to) - h) * pxPerDeg, -width / 2, width / 2);
            var p = at + new Vector2(dx, 26);
            DrawColoredPolygon(new[] { p + new Vector2(0, -8), p + new Vector2(7, 0), p + new Vector2(0, 8), p + new Vector2(-7, 0) }, Amber);
            Text(p + new Vector2(-40, 26), $"{new Vector2(to.X, to.Z).Length():0} m", 15, Amber, HorizontalAlignment.Center, 80);
        }
    }

    /// <summary>An arc per guard who has started noticing you, toward him; fills and reddens with his suspicion.</summary>
    private void DrawDetection(Vector2 centre)
    {
        foreach (var g in Guard.All)
        {
            if (g.State == Guard.Mood.Dead) continue;
            bool alert = g.State == Guard.Mood.Alert && g.CanSeeTarget;
            float s = alert ? 1 : g.Suspicion;
            if (s < .03f || (g.State == Guard.Mood.Search && !g.CanSeeTarget)) continue;
            float a = Mathf.DegToRad(Wrap(Bearing(g.GlobalPosition - Player.GlobalPosition) - Heading)) - MathF.PI / 2;
            var colour = alert ? Danger : s < .3f ? Ink : s < .7f ? Amber : Amber.Lerp(Danger, (s - .7f) / .3f);
            const float R = 112, Half = .28f;
            float fill = .35f + .65f * s;   // visible from the first flicker of suspicion
            DrawArc(centre, R, a - Half, a + Half, 14, new Color(0, 0, 0, .45f), 10);
            DrawArc(centre, R, a - Half * fill, a + Half * fill, 14, new Color(colour, .6f + .4f * s), 8);
            // A chevron pointing outward at him.
            var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
            var tip = centre + dir * (R + 16);
            var side = new Vector2(-dir.Y, dir.X) * 7;
            DrawPolyline(new[] { tip - dir * 9 + side, tip, tip - dir * 9 - side }, new Color(colour, .4f + .6f * s), 3);
        }
    }
}
