using System;
using System.Collections.Generic;
using DeadRecon.World;
using Godot;

namespace DeadRecon.People;

/// <summary>
/// How each settlement feels about you, -100..100: Hostile, Wary, Friendly, Loyal (docs/LIVING_JUNGLE.md, "Locals and
/// support"). Kept in the <see cref="Region"/> (user://region.json, per world). Changes show as a small HUD line.
/// </summary>
public static class Support
{
    public enum Level { Hostile, Wary, Friendly, Loyal }

    public static event Action<int, float, string>? Changed;
    /// <summary>False in scripted tests: they must not touch the player's saved villages (the Region's flag).</summary>
    public static bool Persist { get => Region.Persist; set => Region.Persist = value; }

    public static Level LevelOf(float v) => v < -35 ? Level.Hostile : v < 15 ? Level.Wary : v < 55 ? Level.Friendly : Level.Loyal;
    public static Level LevelAt(int site) => LevelOf(Get(site));

    /// <summary>Where a village starts: a little wary of armed strangers, some more than others.</summary>
    private static float Initial(int site) => -8 + (site * 7919 % 29);

    public static float Get(int site) => Region.SupportOf(site) ?? Initial(site);

    public static void Change(int site, float delta, string reason)
    {
        if (delta == 0) return;
        float before = Get(site), after = Math.Clamp(before + delta, -100, 100);
        Region.SetSupport(site, after);
        Changed?.Invoke(site, after - before, reason);
        var name = Settlements.Current is { } s && site < s.Sites.Count ? s.Sites[site].Name : $"site {site}";
        string shift = LevelOf(after) != LevelOf(before) ? $"  ({Describe(LevelOf(after))})" : "";
        DeadRecon.UI.Hud.Toast($"{name}: {(delta > 0 ? "+" : "")}{delta:0}  {reason}{shift}");
        GD.Print($"[support] {name} {before:0} -> {after:0} ({reason})");
    }

    /// <summary>Word spreads: a smaller change to every other settlement.</summary>
    public static void Spread(int except, float delta)
    {
        if (Settlements.Current is not { } s) return;
        foreach (var site in s.Sites)
            if (site.IsSettlement && site.Index != except) Region.SetSupport(site.Index, Math.Clamp(Get(site.Index) + delta, -100, 100));
    }

    public static string Describe(Level l) => l switch
    {
        Level.Hostile => "hostile to you", Level.Wary => "wary of you", Level.Friendly => "friendly", _ => "loyal to you",
    };

    /// <summary>Forget everything (tests).</summary>
    public static void Reset() => Region.Reset();
}
