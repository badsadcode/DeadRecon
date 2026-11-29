using System;
using System.Collections.Generic;
using Godot;

namespace DeadRecon.UI;

/// <summary>
/// Everything said within earshot: guards chatting, your squad, villagers. The speech bubbles are easy to miss
/// (behind you, in the trees), so every line you could have heard also lands here. Recent lines show on the HUD
/// for a few seconds and fade; <b>Y</b> opens the history. (Later the multiplayer chat box can live here too.)
/// </summary>
public static class TalkLog
{
    public enum Who { Enemy, Squad, Villager, Radio }

    public readonly record struct Entry(string Speaker, string Line, Who Kind, double At, string Clock);

    public const int Keep = 80;
    private static readonly List<Entry> _entries = new();
    public static IReadOnlyList<Entry> Entries => _entries;

    /// <summary>Where your ears are (set every frame by the HUD).</summary>
    public static Vector3 Listener;
    public static bool HasListener;

    /// <summary>History open (Y).</summary>
    public static bool Open;

    public static double Now => Time.GetTicksMsec() / 1000.0;

    /// <summary>How far each kind of voice carries (about where their voice still plays).</summary>
    private static float Range(Who k) => k switch { Who.Enemy => 45, Who.Squad => 60, Who.Villager => 40, _ => float.MaxValue };

    /// <summary>Someone said something at <paramref name="where"/>: log it if you could hear it.</summary>
    public static void Heard(string speaker, string line, Who kind, Vector3 where)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        if (HasListener && kind != Who.Radio && Listener.DistanceTo(where) > Range(kind)) return;
        Add(speaker, line, kind);
    }

    public static void Add(string speaker, string line, Who kind)
    {
        double now = Now;
        // The same person repeating himself within a couple of seconds (two code paths, one line): once is enough.
        for (int i = _entries.Count - 1; i >= 0 && now - _entries[i].At < 2; i--)
            if (_entries[i].Speaker == speaker && _entries[i].Line == line) return;
        _entries.Add(new Entry(speaker, line, kind, now, DeadRecon.World.TimeOfDay.Current?.Clock ?? ""));
        if (_entries.Count > Keep) _entries.RemoveAt(0);
    }

    public static void Clear() => _entries.Clear();

    public static Color Colour(Who k) => k switch
    {
        Who.Enemy => new Color(1f, .62f, .55f),
        Who.Squad => new Color(.62f, .95f, .62f),
        Who.Villager => new Color(1f, .86f, .55f),
        _ => new Color(.6f, .8f, 1f),
    };
}
