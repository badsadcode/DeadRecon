using System;
using Godot;

namespace DeadRecon.UI;

/// <summary>
/// The front door: shown once when the game starts (and after "Quit to title"), over the real jungle at wherever
/// you'll start. The world loads behind it; once it's ready the game holds still and the camera turns slowly.
/// Continue (or Begin), New game (archives your saves first), Options, Credits, Quit.
/// </summary>
public partial class TitleScreen : CanvasLayer
{
    /// <summary>Show it on the next scene load (the first of the session, or "Quit to title").</summary>
    public static bool ShowNext = true;
    public static bool IsOpen { get; private set; }

    public DeadRecon.Player.Walker Walker = null!;
    /// <summary>True once the world under you has loaded.</summary>
    public Func<bool> Ready = () => true;

    private Control _root = null!, _menu = null!, _confirm = null!, _credits = null!;
    private OptionsPanel _options = null!;
    private Button _continue = null!, _newGame = null!;
    private Label _loading = null!;
    private float _yaw, _pitch = -4, _t;
    private bool _readyShown, _wasSlung;
    /// <summary>The game's own screens (HUD, briefing, debug text), hidden while the title's up.</summary>
    private readonly System.Collections.Generic.List<CanvasLayer> _hidden = new();

    public override void _Ready()
    {
        Layer = 20;
        ProcessMode = ProcessModeEnum.Always;
        IsOpen = true;
        ShowNext = false;
        Input.MouseMode = Input.MouseModeEnum.Visible;

        _root = new Control { Theme = UiArt.Theme, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        // A dark wash over the left of the screen, where the words go; the jungle shows through on the right.
        var wash = new TextureRect
        {
            Texture = new GradientTexture2D
            {
                Gradient = new Gradient { Colors = new[] { new Color(.02f, .03f, .02f, .92f), new Color(.02f, .03f, .02f, .55f), new Color(.02f, .03f, .02f, 0) }, Offsets = new[] { 0f, .45f, 1f } },
                FillFrom = new Vector2(0, .5f), FillTo = new Vector2(1, .5f), Width = 256, Height = 4,
            },
            StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        wash.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(wash);

        _menu = new VBoxContainer { Position = new Vector2(90, 120), CustomMinimumSize = new Vector2(440, 0) };
        _menu.AddThemeConstantOverride("separation", 12);
        _root.AddChild(_menu);
        var title = new Label { Text = "DEAD RECON" };
        title.AddThemeFontSizeOverride("font_size", 84);
        title.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, .7f));
        title.AddThemeConstantOverride("shadow_offset_x", 3); title.AddThemeConstantOverride("shadow_offset_y", 3);
        _menu.AddChild(title);
        var tag = new Label { Text = "A JUNGLE, A RADIO, AND A LOT OF GRUMPY MEN WITH RIFLES", Modulate = new Color(1, .85f, .55f, .85f) };
        tag.AddThemeFontSizeOverride("font_size", 15);
        _menu.AddChild(tag);
        _menu.AddChild(new Control { CustomMinimumSize = new Vector2(0, 40) });

        bool saved = Saves.Exist();
        _continue = MenuButton(saved ? "Continue" : "Begin", Continue);
        _newGame = MenuButton("New game", () => Show(_confirm));
        _newGame.Visible = saved;
        MenuButton("Options", () => Show(_options));
        MenuButton("Credits", () => Show(_credits));
        MenuButton("Quit", () => GetTree().Quit());
        _loading = new Label { Text = "Loading the jungle...", Modulate = new Color(1, 1, 1, .6f) };
        _menu.AddChild(_loading);
        _continue.Disabled = true;

        var foot = new Label { Text = "Bad Ideas Works  ·  where bad ideas receive suspiciously serious engineering", Modulate = new Color(1, 1, 1, .45f) };
        foot.AddThemeFontSizeOverride("font_size", 13);
        foot.AnchorTop = foot.AnchorBottom = 1;
        foot.OffsetLeft = 90; foot.OffsetTop = -56; foot.OffsetBottom = -30;
        _root.AddChild(foot);

        // The panels that open over the menu.
        _options = new OptionsPanel();
        _options.Closed += () => Show(_menu);
        _confirm = Sheet(
            "START OVER?",
            "Your camp, your squad, your kit and everything the valley remembers are put away in a backup folder, and a new game begins: just you, a rifle, and a camp to find.\n\n(The backup is in %APPDATA%\\DeadRecon\\backups. Copy the files back to undo.)",
            ("Start over", NewGame), ("Keep my game", () => Show(_menu)));
        _credits = Sheet(
            "CREDITS",
            "Bad Ideas Works\n\nTom: founder, design, the questionable ideas\nSage (Claude): engineering\nNoor (ChatGPT): ideas, plans, cheering\nCodex: interface art, building textures\n\nGuns by BadGun, people by BadCharacters, trees by the Noor family of tools.\nMade with Godot " + Engine.GetVersionInfo()["string"] + ".",
            ("Back", () => Show(_menu)));
        foreach (var panel in new Control[] { _options, _confirm, _credits })
        {
            var centre = new CenterContainer { Visible = false };
            centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            centre.AddChild(panel);
            _root.AddChild(centre);
        }
        _yaw = Walker.RotationDegrees.Y;
        _wasSlung = Walker.Holstered;
        Walker.Holstered = true;   // (no rifle across the view)
        CallDeferred(MethodName.HideTheGame);
    }

    /// <summary>Every other screen layer goes quiet while the title's up (they're all built by now).</summary>
    private void HideTheGame()
    {
        foreach (var n in GetTree().Root.FindChildren("*", "CanvasLayer", true, false))
            if (n is CanvasLayer l && l != this && l.Visible && l.Layer < Layer) { l.Visible = false; _hidden.Add(l); }
    }

    private void ShowTheGame()
    {
        foreach (var l in _hidden) if (IsInstanceValid(l)) l.Visible = true;
        _hidden.Clear();
        Walker.Holstered = _wasSlung;
    }

    public override void _ExitTree() => IsOpen = false;

    private Button MenuButton(string text, Action pressed)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(320, 48), SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        b.AddThemeFontSizeOverride("font_size", 20);
        b.Pressed += pressed;
        _menu.AddChild(b);
        return b;
    }

    private Control Sheet(string heading, string body, params (string Text, Action Do)[] buttons)
    {
        var sheet = new PanelContainer { Theme = UiArt.Theme, CustomMinimumSize = new Vector2(640, 0) };
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 14);
        sheet.AddChild(box);
        var h = new Label { Text = heading };
        h.AddThemeFontSizeOverride("font_size", 28);
        box.AddChild(h);
        box.AddChild(new Label { Text = body, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(600, 0) });
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        foreach (var (text, act) in buttons)
        {
            var b = new Button { Text = text, CustomMinimumSize = new Vector2(200, 44) };
            b.Pressed += act;
            row.AddChild(b);
        }
        box.AddChild(row);
        return sheet;
    }

    /// <summary>One thing at a time: the menu, or one panel over it.</summary>
    private void Show(Control which)
    {
        _menu.Visible = which == _menu;
        foreach (var panel in new Control[] { _options, _confirm, _credits })
            ((Control)panel.GetParent()).Visible = panel == which;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _t += dt;
        if (!_readyShown && Ready())
        {
            // Loaded: hold the world still behind the menu.
            _readyShown = true;
            _continue.Disabled = false;
            _loading.Visible = false;
            GetTree().Paused = true;
        }
        // A slow look around.
        _yaw += dt * 2.2f;
        Walker.Look(_yaw, _pitch + MathF.Sin(_t * .15f) * 2);
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    public override void _Input(InputEvent e)
    {
        // Esc backs out of a panel; nothing else reaches the game while the title's up.
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape })
        {
            if (!_menu.Visible) Show(_menu);
            GetViewport().SetInputAsHandled();
        }
    }

    private void Continue()
    {
        IsOpen = false;
        ShowTheGame();
        GetTree().Paused = false;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        Walker.FireLockedUntilRelease = true;   // the click on Continue must not fire
        QueueFree();
    }

    private void NewGame()
    {
        if (!Saves.NewGame()) { Show(_menu); _loading.Text = "Couldn't back up your saves, so nothing was changed."; _loading.Visible = true; return; }
        IsOpen = false;
        GetTree().Paused = false;
        ShowNext = false;
        GetTree().ReloadCurrentScene();
    }
}
