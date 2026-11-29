using System;
using Godot;

namespace DeadRecon.UI;

/// <summary>
/// Esc: pause the game. Resume, Options (the same panel as the title screen's), abandon the operation, quit to the
/// title, quit to the desktop.
/// </summary>
public partial class PauseMenu : CanvasLayer
{
    /// <summary>Raised when the debug-info checkbox changes, so the scene can show/hide its debug text.</summary>
    public event Action? Changed;
    public bool Open => _root.Visible;
    public DeadRecon.Player.Walker? Walker;

    private Control _root = null!;
    private Control _sheet = null!;

    public override void _Ready()
    {
        Layer = 10;
        ProcessMode = ProcessModeEnum.Always; // keeps working while the game is paused

        _root = new ColorRect { Color = new Color(.03f, .05f, .03f, .78f), Visible = false, Theme = UiArt.Theme };
        _root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        var box = new VBoxContainer { CustomMinimumSize = new Vector2(440, 0) };
        box.AddThemeConstantOverride("separation", 12);
        var centre = new CenterContainer();
        centre.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var sheet = new PanelContainer();   // the painted canvas panel (UiArt.Theme)
        _sheet = sheet;
        sheet.AddChild(box);
        centre.AddChild(sheet);
        _root.AddChild(centre);

        var title = new Label { Text = "PAUSED", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 36);
        box.AddChild(title);

        Button(box, "Resume", Close);
        Button(box, "Options", () => { sheet.Visible = false; _optionsHolder.Visible = true; });
        if (DeadRecon.Missions.Mission.Current is { Kind: not DeadRecon.Missions.Mission.Op.None })
            Button(box, "Abandon this operation", () => { Close(); DeadRecon.Missions.OperationSave.Clear(); GetTree().ReloadCurrentScene(); });
        box.AddChild(new HSeparator());
        Button(box, "Quit to title", () =>
        {
            DeadRecon.Missions.Mission.Current?.SaveIfSafe();
            TitleScreen.ShowNext = true;
            GetTree().Paused = false;
            GetTree().ReloadCurrentScene();
        });
        Button(box, "Quit to desktop", () =>
        {
            // Mid-operation: saved if it's safe; otherwise you carry on from the last safe moment.
            DeadRecon.Missions.Mission.Current?.SaveIfSafe();
            GetTree().Quit();
        });

        // The options sheet replaces the pause sheet while it's open.
        var options = new OptionsPanel();
        options.Changed += () => Changed?.Invoke();
        options.Closed += () => { _optionsHolder.Visible = false; sheet.Visible = true; };
        _optionsHolder = new CenterContainer { Visible = false };
        _optionsHolder.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _optionsHolder.AddChild(options);
        _root.AddChild(_optionsHolder);
    }

    private CenterContainer _optionsHolder = null!;

    private static void Button(Container parent, string text, Action pressed)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(0, 40) };
        b.Pressed += pressed;
        parent.AddChild(b);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (TitleScreen.IsOpen) return;
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape })
        {
            if (_optionsHolder.Visible) { _optionsHolder.Visible = false; _sheet.Visible = true; }
            else if (Open) Close(); else Show();
            GetViewport().SetInputAsHandled();
        }
    }

    public new void Show()
    {
        _root.Visible = true;
        _sheet.Visible = true; _optionsHolder.Visible = false;
        GetTree().Paused = true;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    public void Close()
    {
        _root.Visible = false;
        GetTree().Paused = false;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        if (Walker != null) Walker.FireLockedUntilRelease = true; // the click on Resume must not fire
    }
}
