// BadWORLD Godot kit (see BadWorldGodot.cs).
#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BadWorld.Bridge;
using Godot;

namespace BadWorld.Godot;

/// <summary>
/// Gameplay markers: where NPCs spawn, live and patrol, loot, triggers... The game describes each kind once
/// (<see cref="Define"/>), its spawners ask about each marker they make (<see cref="Resolve"/>) and spawn the ones
/// Tom added (<see cref="Placed"/>). BadWORLD knows nothing about what the markers mean.
/// <code>
/// static readonly MarkerType Guards = BadWorldMarkers.Define(new MarkerType { Id = "mygame:guard_post", Name = "Guard post",
///     Color = "#d9443b", Fields = [new MarkerField { Name = "count", Type = "int", Default = "2", Min = 1, Max = 8 }] });
///
/// var r = BadWorldMarkers.Resolve(id, transform, Guards.Id, props);       // in the spawner
/// if (r.Outcome == Outcome.Delete) continue;
/// SpawnGuards(r.Transform, r.Int("count", 2));
///
/// foreach (var m in BadWorldMarkers.Placed()) Spawn(m);                  // Tom's new markers, once at load
/// </code>
/// </summary>
public static class BadWorldMarkers
{
    private static readonly Dictionary<string, MarkerType> _types = new(StringComparer.Ordinal);

    /// <summary>Describe a kind of marker (once, at startup; the exporter writes every defined type).</summary>
    public static MarkerType Define(MarkerType type)
    {
        lock (_types) _types[type.Id] = type;
        return type;
    }

    public static IReadOnlyList<MarkerType> Types { get { lock (_types) return _types.Values.ToList(); } }
    public static bool IsMarker(string asset) { lock (_types) return _types.ContainsKey(asset); }
    public static MarkerType? TypeOf(string asset) { lock (_types) return _types.GetValueOrDefault(asset); }

    /// <summary>Every field at its default.</summary>
    public static Dictionary<string, string> Defaults(string type) =>
        TypeOf(type)?.Fields.ToDictionary(f => f.Name, f => f.Default, StringComparer.Ordinal) ?? new(StringComparer.Ordinal);

    /// <summary>
    /// Ask about one generated marker: kept, deleted, or changed (moved, properties set, path redrawn). Properties
    /// Tom didn't touch keep the game's values. Conflicts are skipped and logged like any object's.
    /// </summary>
    public static GodotMarker Resolve(string id, Transform3D generated, string type, IReadOnlyDictionary<string, string>? props = null,
                                      IReadOnlyList<Vector3>? points = null)
    {
        props ??= Defaults(type);
        var r = BadWorldOverrides.Resolve(id, generated, type);
        if (r.Outcome != Outcome.Change) return new GodotMarker(id, type, r.Outcome, generated, props, points);
        var change = BadWorldOverrides.Set.Overrides.Changes.Find(c => c.Id == id);
        var merged = new Dictionary<string, string>(props, StringComparer.Ordinal);
        if (change?.Props is { } p) foreach (var (k, v) in p) merged[k] = v;
        var pts = change?.Points is { Count: > 0 } cp ? cp.Select(ToGodot).ToList() : points;
        return new GodotMarker(id, type, Outcome.Change, BadWorldGodot.ToGodot(r.Xform), merged, pts);
    }

    /// <summary>Markers Tom added (of defined types), with every property filled in (his values over the defaults).</summary>
    public static IEnumerable<GodotMarker> Placed()
    {
        foreach (var p in BadWorldOverrides.Set.Placed)
        {
            if (!IsMarker(p.Asset)) continue;
            var props = Defaults(p.Asset);
            if (p.Props is { } given) foreach (var (k, v) in given) props[k] = v;
            yield return new GodotMarker(p.Id, p.Asset, Outcome.Keep, BadWorldGodot.ToGodot(p.Xform), props, p.Points?.Select(ToGodot).ToList());
        }
    }

    internal static Vector3 ToGodot(Vec3d v) => new((float)v.X, (float)v.Y, (float)v.Z);
}

/// <summary>A marker as the game spawns it: where, its properties (strings, written invariantly) and path points.</summary>
public sealed record GodotMarker(string Id, string Type, Outcome Outcome, Transform3D Transform,
                                 IReadOnlyDictionary<string, string> Props, IReadOnlyList<Vector3>? Points)
{
    public string Text(string name, string fallback = "") => Props.TryGetValue(name, out var v) ? v : fallback;
    public int Int(string name, int fallback = 0) =>
        Props.TryGetValue(name, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;
    public float Float(string name, float fallback = 0) =>
        Props.TryGetValue(name, out var v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : fallback;
    public bool Bool(string name, bool fallback = false) => Props.TryGetValue(name, out var v) ? v == "true" : fallback;
}
