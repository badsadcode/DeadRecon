using System;
using Godot;

namespace DeadRecon.UI;

/// <summary>
/// The options, in four tabs (video, audio, controls, gameplay), shared by the title screen and the pause menu.
/// Every change applies and saves at once (Settings); "Back" closes it.
/// </summary>
public partial class OptionsPanel : PanelContainer
{
    /// <summary>Something changed that the scene shows (debug text): it refreshes.</summary>
    public event Action? Changed;
    public event Action? Closed;

    private Label _difficultyNote = null!;

    public override void _Ready()
    {
        Theme = UiArt.Theme;
        CustomMinimumSize = new Vector2(760, 560);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        AddChild(box);
        var title = new Label { Text = "OPTIONS", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 30);
        box.AddChild(title);

        var tabs = new TabContainer { SizeFlagsVertical = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 430) };
        box.AddChild(tabs);
        Video(Page(tabs, "Video"));
        Audio(Page(tabs, "Audio"));
        Controls(Page(tabs, "Controls"));
        Gameplay(Page(tabs, "Gameplay"));

        var back = new Button { Text = "Back", CustomMinimumSize = new Vector2(0, 42) };
        back.Pressed += () => Closed?.Invoke();
        box.AddChild(back);
    }

    private static VBoxContainer Page(TabContainer tabs, string name)
    {
        var scroll = new ScrollContainer { Name = name, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var page = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        page.AddThemeConstantOverride("separation", 10);
        scroll.AddChild(page);
        tabs.AddChild(scroll);
        return page;
    }

    // ================================================================= the tabs

    private void Video(VBoxContainer p)
    {
        Choice(p, "Window", new[] { "Windowed", "Fullscreen", "Exclusive fullscreen" }, (int)Settings.Window,
            i => { Settings.Window = (Settings.WindowMode)i; Settings.ApplyVideo(this); });
        Check(p, "Vertical sync", Settings.VSync, v => { Settings.VSync = v; Settings.ApplyVideo(this); });
        int[] caps = { 0, 30, 60, 90, 120, 144 };
        Choice(p, "Frame rate limit", new[] { "None", "30", "60", "90", "120", "144" }, Math.Max(0, Array.IndexOf(caps, Settings.MaxFps)),
            i => { Settings.MaxFps = caps[i]; Settings.ApplyVideo(this); });
        Slider(p, "Render scale", .5f, 1, Settings.RenderScale, v => { Settings.RenderScale = v; Settings.ApplyVideo(this); },
            v => v >= .99f ? "100% (native)" : $"{v * 100:0}% (FSR upscaled)", .05f);
        Choice(p, "Shadows", new[] { "Low", "Medium", "High" }, Settings.Shadows, i => { Settings.Shadows = i; Settings.ApplyVideo(this); });
        Slider(p, "Field of view", 60, 90, Settings.Fov, v => Settings.Fov = v, v => $"{v:0}°", 1);
        Check(p, "Light shafts (volumetric fog)", Settings.LightShafts, v => Settings.LightShafts = v);
        Note(p, "Light shafts and shadows cost the most frame rate. Render scale below 100% draws fewer pixels and sharpens them back up (AMD FSR).");
    }

    private void Audio(VBoxContainer p)
    {
        Slider(p, "Volume", 0, 1, Settings.MasterVolume, v => { Settings.MasterVolume = v; DeadRecon.Audio.Ambience.ApplyVolumes(); }, v => $"{v * 100:0}%");
        Slider(p, "Jungle sounds", 0, 1.5f, Settings.AmbienceVolume, v => { Settings.AmbienceVolume = v; DeadRecon.Audio.Ambience.ApplyVolumes(); }, v => $"{v * 100:0}%");
    }

    private void Controls(VBoxContainer p)
    {
        Slider(p, "Mouse sensitivity", .2f, 3, Settings.MouseSensitivity, v => Settings.MouseSensitivity = v, v => $"{v:0.00}x", .05f);
        Check(p, "Invert mouse Y", Settings.InvertY, v => Settings.InvertY = v);
        p.AddChild(new HSeparator());
        var keys = new GridContainer { Columns = 2 };
        keys.AddThemeConstantOverride("h_separation", 26);
        foreach (var (key, what) in KeyList)
        {
            keys.AddChild(new Label { Text = key, Modulate = new Color(1, .85f, .55f) });
            keys.AddChild(new Label { Text = what });
        }
        p.AddChild(keys);
        Note(p, "Changing keys comes later.");
    }

    private void Gameplay(VBoxContainer p)
    {
        var diff = new OptionButton();
        foreach (var l in Enum.GetValues<Settings.Level>()) diff.AddItem(l.ToString());
        diff.Selected = (int)Settings.Difficulty;
        diff.ItemSelected += i => { Settings.Difficulty = (Settings.Level)(int)i; Settings.Save(); _difficultyNote.Text = Settings.Describe(Settings.Difficulty); };
        Row(p, "Difficulty", diff);
        _difficultyNote = new Label { Text = Settings.Describe(Settings.Difficulty), Modulate = new Color(1, 1, 1, .7f), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        p.AddChild(_difficultyNote);
        Choice(p, "Soldier style", new[] { "Blocky", "Smooth" }, Settings.SoldierStyle == "smooth" ? 1 : 0, i => Settings.SoldierStyle = i == 1 ? "smooth" : "blocky");
        Note(p, "(soldier style applies from the next operation)");
        Check(p, "Bullet tracers", Settings.Tracers, v => Settings.Tracers = v);
        Check(p, "Keep the objective on screen (O toggles it in the field)", Settings.PinObjective, v => Settings.PinObjective = v);
        Check(p, "Show debug info (F8)", Settings.ShowDebug, v => Settings.ShowDebug = v);
    }

    public static readonly (string Key, string What)[] KeyList =
    {
        ("W A S D", "move"), ("Shift", "run (Shift while scoped: hold your breath)"), ("Space", "jump"),
        ("C  /  Alt", "crouch (hold)  /  crouch (toggle)  ·  C while running: slide"), ("Q  /  E", "lean"),
        ("Left mouse", "fire"), ("Right mouse", "aim"), ("R", "reload"), ("V", "single shot / automatic"),
        ("1  2  3  /  wheel", "primary  ·  secondary  ·  sidearm"), ("G", "hit them with the rifle"), ("X", "sling the rifle / take it again"),
        ("F", "use, take, talk, search, build (hold)"), ("H", "dressing"), ("L", "weapon light / laser"),
        ("Tab", "kit, gunsmith"), ("M", "map"), ("Y", "talk log"), ("O", "objective on screen"),
        ("F1-F3  /  F4", "pick a soldier  /  the whole squad"), ("then 1  2  3  4", "follow  ·  hold  ·  go there  ·  weapons free"),
        ("Esc", "pause and options"), ("F8  /  F9", "debug info  /  debug dump for Sage"), ("F10", "fly (debug)"),
    };

    // ================================================================= building blocks

    private static void Row(Container parent, string label, Control control)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(220, 0) });
        control.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(control);
        parent.AddChild(row);
    }

    private static void Note(Container parent, string text) =>
        parent.AddChild(new Label { Text = text, Modulate = new Color(1, 1, 1, .55f), AutowrapMode = TextServer.AutowrapMode.WordSmart });

    private void Choice(Container parent, string label, string[] items, int selected, Action<int> set)
    {
        var o = new OptionButton();
        foreach (var it in items) o.AddItem(it);
        o.Selected = Math.Clamp(selected, 0, items.Length - 1);
        o.ItemSelected += i => { set((int)i); Settings.Save(); Changed?.Invoke(); };
        Row(parent, label, o);
    }

    private void Check(Container parent, string text, bool value, Action<bool> set)
    {
        var c = new CheckBox { Text = text, ButtonPressed = value };
        c.Toggled += v => { set(v); Settings.Save(); Changed?.Invoke(); };
        parent.AddChild(c);
    }

    private void Slider(Container parent, string label, float min, float max, float value, Action<float> set, Func<float, string> show, float step = .01f)
    {
        var slider = new HSlider { MinValue = min, MaxValue = max, Step = step, Value = value, CustomMinimumSize = new Vector2(260, 0), SizeFlagsHorizontal = SizeFlags.ExpandFill };
        var text = new Label { Text = show(value), CustomMinimumSize = new Vector2(170, 0) };
        slider.ValueChanged += v => { set((float)v); text.Text = show((float)v); Settings.Save(); Changed?.Invoke(); };
        var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(slider);
        row.AddChild(text);
        Row(parent, label, row);
    }
}
