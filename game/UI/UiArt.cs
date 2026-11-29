using System;
using System.Collections.Generic;
using Godot;

namespace DeadRecon.UI;

/// <summary>
/// The painted interface (assets/ui, made from docs/UI_ART_BRIEF.md; sizes and insets in assets/ui/asset_list.md).
/// Every screen draws itself in code, so this is a toolbox for <c>_Draw</c>: textures by name, a 9-slice frame drawn
/// crisply from the @2x art at logical size, icons fitted into boxes, and a Godot <see cref="Theme"/> for the few
/// screens built from controls (pause menu, briefing). If a file is missing everything falls back to flat colour, so
/// mods and half-finished art never break a screen.
/// </summary>
public static class UiArt
{
    private const string Root = "res://assets/ui/";
    private static readonly Dictionary<string, Texture2D?> Cache = new();

    /// <summary>A texture by its path under assets/ui without ".png" ("frames/panel_canvas"). Prefers @2x.</summary>
    public static Texture2D? Tex(string name, bool hiRes = true)
    {
        string key = hiRes ? name + "@2x" : name;
        if (Cache.TryGetValue(key, out var t)) return t;
        t = null;
        foreach (var path in hiRes ? new[] { Root + name + "@2x.png", Root + name + ".png" } : new[] { Root + name + ".png" })
            if (ResourceLoader.Exists(path)) { t = GD.Load<Texture2D>(path); break; }
        Cache[key] = t;
        return t;
    }

    /// <summary>9-slice insets (left, top, right, bottom) in logical pixels, from asset_list.md.</summary>
    private static readonly Dictionary<string, (int L, int T, int R, int B)> Insets = new()
    {
        ["frames/panel_canvas"] = (24, 24, 24, 24), ["frames/panel_canvas_accent"] = (24, 24, 24, 24),
        ["frames/panel_paper"] = (32, 32, 32, 32), ["frames/panel_hud"] = (10, 10, 10, 10),
        ["frames/tooltip"] = (8, 8, 8, 8), ["frames/map_frame"] = (48, 48, 48, 48),
        ["frames/radio_header"] = (24, 0, 24, 0), ["frames/divider"] = (16, 0, 16, 0),
        ["frames/tab_normal"] = (12, 10, 12, 10), ["frames/tab_hover"] = (12, 10, 12, 10), ["frames/tab_selected"] = (12, 10, 12, 10),
        ["frames/button_normal"] = (12, 12, 12, 12), ["frames/button_hover"] = (12, 12, 12, 12),
        ["frames/button_pressed"] = (12, 12, 12, 12), ["frames/button_disabled"] = (12, 12, 12, 12),
        ["frames/button_primary_normal"] = (12, 12, 12, 12), ["frames/button_primary_hover"] = (12, 12, 12, 12),
        ["frames/button_primary_pressed"] = (12, 12, 12, 12), ["frames/button_primary_disabled"] = (12, 12, 12, 12),
        ["frames/keycap"] = (8, 8, 8, 8), ["frames/bar_track"] = (4, 0, 4, 0), ["frames/bar_fill"] = (4, 0, 4, 0),
        ["frames/breath_track"] = (3, 0, 3, 0), ["frames/breath_fill"] = (3, 0, 3, 0),
        ["frames/op_card"] = (36, 48, 36, 36), ["frames/stamp_frame"] = (16, 16, 16, 16),
        ["kit/grid_frame"] = (10, 10, 10, 10), ["kit/item_back"] = (8, 8, 8, 8),
        ["kit/item_outline_normal"] = (8, 8, 8, 8), ["kit/item_outline_hot"] = (8, 8, 8, 8),
        ["kit/drop_ok"] = (8, 8, 8, 8), ["kit/drop_blocked"] = (8, 8, 8, 8), ["kit/picture_box"] = (16, 16, 16, 16),
        ["kit/choice_card_normal"] = (12, 12, 12, 12), ["kit/choice_card_hover"] = (12, 12, 12, 12), ["kit/choice_card_current"] = (12, 12, 12, 12),
        ["kit/swatch_frame_normal"] = (6, 6, 6, 6), ["kit/swatch_frame_current"] = (6, 6, 6, 6),
        ["theme/slider_track"] = (6, 0, 6, 0), ["theme/popup_panel"] = (8, 8, 8, 8), ["theme/focus"] = (8, 8, 8, 8),
    };

    /// <summary>
    /// Draw a 9-slice frame filling <paramref name="r"/>: corners at their logical size, edges and middle stretched.
    /// Source is the @2x art (margins doubled) so it stays sharp on the scaled pages. False if the art isn't there.
    /// </summary>
    public static bool Frame(CanvasItem c, string name, Rect2 r, Color? modulate = null)
    {
        var tex = Tex(name);
        if (tex == null) return false;
        (int L, int T, int R, int B) m = Insets.TryGetValue(name, out var ins) ? ins : (0, 0, 0, 0);
        var ts = tex.GetSize();
        float s = ts.X / LogicalWidth(name, tex);   // texture pixels per logical pixel (2 for @2x)
        // Squeeze the borders if the box is smaller than them.
        float kx = Math.Min(1, r.Size.X / Math.Max(1, m.L + m.R)), ky = Math.Min(1, r.Size.Y / Math.Max(1, m.T + m.B));
        float[] dx = { r.Position.X, r.Position.X + m.L * kx, r.End.X - m.R * kx, r.End.X };
        float[] dy = { r.Position.Y, r.Position.Y + m.T * ky, r.End.Y - m.B * ky, r.End.Y };
        float[] sx = { 0, m.L * s, ts.X - m.R * s, ts.X };
        float[] sy = { 0, m.T * s, ts.Y - m.B * s, ts.Y };
        var col = modulate ?? Colors.White;
        for (int j = 0; j < 3; j++)
            for (int i = 0; i < 3; i++)
            {
                var dst = new Rect2(dx[i], dy[j], dx[i + 1] - dx[i], dy[j + 1] - dy[j]);
                var src = new Rect2(sx[i], sy[j], sx[i + 1] - sx[i], sy[j + 1] - sy[j]);
                if (dst.Size.X <= 0 || dst.Size.Y <= 0 || src.Size.X <= 0 || src.Size.Y <= 0) continue;
                c.DrawTextureRectRegion(tex, dst, src, col);
            }
        return true;
    }

    /// <summary>Logical width of a piece: the @1x file's width (the @2x is twice it).</summary>
    private static float LogicalWidth(string name, Texture2D hi)
    {
        var lo = Tex(name, hiRes: false);
        return lo != null && lo != hi ? lo.GetSize().X : hi.GetSize().X / 2;
    }

    /// <summary>A repeating texture (backdrop, paper grain) over a rectangle, at logical scale.</summary>
    public static bool Tile(CanvasItem c, string name, Rect2 r, Color? modulate = null)
    {
        var tex = Tex(name);
        if (tex == null) return false;
        if (c.TextureRepeat != CanvasItem.TextureRepeatEnum.Enabled) c.TextureRepeat = CanvasItem.TextureRepeatEnum.Enabled;
        float s = tex.GetSize().X / LogicalWidth(name, tex);
        c.DrawTextureRectRegion(tex, r, new Rect2(Vector2.Zero, r.Size * s), modulate ?? Colors.White);
        return true;
    }

    /// <summary>An icon fitted (aspect kept) and centred in a box.</summary>
    public static bool Icon(CanvasItem c, Texture2D? tex, Rect2 box, Color? modulate = null)
    {
        if (tex == null) return false;
        var img = tex.GetSize();
        float k = Math.Min(box.Size.X / img.X, box.Size.Y / img.Y);
        var size = img * k;
        c.DrawTextureRect(tex, new Rect2(box.GetCenter() - size / 2, size), false, modulate ?? Colors.White);
        return true;
    }

    /// <summary>A small icon at its logical size, its left edge at <paramref name="at"/> and centred on that line.</summary>
    public static float IconAt(CanvasItem c, Texture2D? tex, Vector2 at, float size, Color modulate)
    {
        if (tex == null) return 0;
        c.DrawTextureRect(tex, new Rect2(at - new Vector2(0, size / 2), new Vector2(size, size)), false, modulate);
        return size;
    }

    // ---------------------------------------------------------------- what goes with what

    public static Texture2D? Item(string id) => Tex("icons/items/" + id);
    public static Texture2D? Weapon(string id) => Tex("icons/weapons/" + id);
    public static Texture2D? Hud(string id) => Tex("icons/hud/" + id);
    public static Texture2D? Map(string id) => Tex("map/" + id);
    public static Texture2D? Op(DeadRecon.Missions.Mission.Op op) => Tex("radio/op_" + op.ToString().ToLowerInvariant());
    public static Texture2D? Build(string id) => Tex("radio/build_" + id);

    public static Texture2D? Weather(DeadRecon.World.Weather.Kind k, bool wet) => Hud(k switch
    {
        DeadRecon.World.Weather.Kind.Clear => wet ? "weather_clear_wet" : "weather_clear",
        DeadRecon.World.Weather.Kind.Drizzle => "weather_drizzle",
        DeadRecon.World.Weather.Kind.Storm => "weather_storm",
        _ => "weather_rain",
    });

    public static Texture2D? TimeOfDay(float hour) => Hud(hour switch
    {
        < 5 or >= 20 => "time_night",
        < 7.5f => "time_dawn",
        < 11 => "time_morning",
        < 14 => "time_midday",
        < 17.5f => "time_afternoon",
        _ => "time_dusk",
    });

    // ---------------------------------------------------------------- cursors

    private static bool _cursorsSet;

    /// <summary>Back to the system cursors (on the way out: the painted ones are textures the engine holds).</summary>
    public static void ClearCursors()
    {
        if (!_cursorsSet) return;
        _cursorsSet = false;
        foreach (var shape in new[] { Input.CursorShape.Arrow, Input.CursorShape.PointingHand, Input.CursorShape.Drag, Input.CursorShape.Cross })
            Input.SetCustomMouseCursor(null, shape);
    }

    /// <summary>The painted pointer for menus (hotspot 2,2) and the hand for dragging (16,16).</summary>
    public static void SetCursors()
    {
        if (_cursorsSet) return;
        _cursorsSet = true;
        if (Tex("cursor/cursor_pointer", hiRes: false) is { } arrow) Input.SetCustomMouseCursor(arrow, Input.CursorShape.Arrow, new Vector2(2, 2));
        if (Tex("cursor/cursor_grab", hiRes: false) is { } grab) Input.SetCustomMouseCursor(grab, Input.CursorShape.PointingHand, new Vector2(16, 16));
        if (Tex("cursor/cursor_drag", hiRes: false) is { } drag) Input.SetCustomMouseCursor(drag, Input.CursorShape.Drag, new Vector2(16, 16));
        if (Tex("cursor/cursor_map", hiRes: false) is { } cross) Input.SetCustomMouseCursor(cross, Input.CursorShape.Cross, new Vector2(16, 16));
    }

    // ---------------------------------------------------------------- a Theme for control-built screens

    private static Theme? _theme;

    private static StyleBox Box(string name, float pad = 10, Color? fallback = null)
    {
        var tex = Tex(name, hiRes: false);
        if (tex == null) return new StyleBoxFlat { BgColor = fallback ?? UiStyle.Panel, ContentMarginLeft = pad, ContentMarginRight = pad, ContentMarginTop = pad, ContentMarginBottom = pad };
        (int L, int T, int R, int B) m = Insets.TryGetValue(name, out var ins) ? ins : (0, 0, 0, 0);
        return new StyleBoxTexture
        {
            Texture = tex,
            TextureMarginLeft = m.L, TextureMarginTop = m.T, TextureMarginRight = m.R, TextureMarginBottom = m.B,
            ContentMarginLeft = Math.Max(pad, m.L * .6f), ContentMarginRight = Math.Max(pad, m.R * .6f),
            ContentMarginTop = Math.Max(4, m.T * .4f), ContentMarginBottom = Math.Max(4, m.B * .4f),
        };
    }

    /// <summary>The pause menu and briefing look: the field-kit buttons, panels, sliders and checkboxes.</summary>
    public static Theme Theme
    {
        get
        {
            if (_theme != null) return _theme;
            var t = new Theme { DefaultFont = UiStyle.Font, DefaultFontSize = 17 };
            foreach (var type in new[] { "Button", "OptionButton", "CheckBox" })
            {
                t.SetColor("font_color", type, UiStyle.Ink);
                t.SetColor("font_hover_color", type, Colors.White);
                t.SetColor("font_pressed_color", type, UiStyle.Amber);
                t.SetColor("font_disabled_color", type, UiStyle.Faint);
                t.SetColor("font_focus_color", type, UiStyle.Ink);
            }
            foreach (var type in new[] { "Button", "OptionButton" })
            {
                t.SetStylebox("normal", type, Box("frames/button_normal"));
                t.SetStylebox("hover", type, Box("frames/button_hover"));
                t.SetStylebox("pressed", type, Box("frames/button_pressed"));
                t.SetStylebox("disabled", type, Box("frames/button_disabled"));
                t.SetStylebox("focus", type, Box("theme/focus"));
            }
            if (Tex("theme/option_arrow", false) is { } arrow) t.SetIcon("arrow", "OptionButton", arrow);
            var empty = new StyleBoxEmpty();
            foreach (var s in new[] { "normal", "hover", "pressed", "disabled", "focus", "hover_pressed" }) t.SetStylebox(s, "CheckBox", empty);
            if (Tex("theme/check_on", false) is { } on) t.SetIcon("checked", "CheckBox", on);
            if (Tex("theme/check_off", false) is { } off) t.SetIcon("unchecked", "CheckBox", off);
            t.SetStylebox("slider", "HSlider", Box("theme/slider_track", 0));
            t.SetStylebox("grabber_area", "HSlider", Box("frames/bar_fill", 0));
            t.SetStylebox("grabber_area_highlight", "HSlider", Box("frames/bar_fill", 0));
            if (Tex("theme/slider_grabber", false) is { } g) t.SetIcon("grabber", "HSlider", g);
            if (Tex("theme/slider_grabber_hover", false) is { } gh) t.SetIcon("grabber_highlight", "HSlider", gh);
            t.SetStylebox("panel", "PopupMenu", Box("theme/popup_panel"));
            var sheet = Box("frames/panel_canvas_accent", 28);
            sheet.ContentMarginTop = sheet.ContentMarginBottom = 22;   // room under the amber edge
            t.SetStylebox("panel", "PanelContainer", sheet);
            t.SetStylebox("panel", "Panel", sheet);
            t.SetColor("font_color", "Label", UiStyle.Ink);
            t.SetColor("font_color", "PopupMenu", UiStyle.Ink);
            t.SetColor("font_hover_color", "PopupMenu", UiStyle.Amber);
            return _theme = t;
        }
    }
}
