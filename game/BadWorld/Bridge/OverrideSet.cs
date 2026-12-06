#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace BadWorld.Bridge;

/// <summary>What a generator should do with one object it is about to make.</summary>
public enum Outcome
{
    /// <summary>No change from Tom: make it as generated.</summary>
    Keep,
    /// <summary>Tom deleted it: don't make it.</summary>
    Delete,
    /// <summary>Tom changed its transform and/or asset: use <see cref="Resolution.Xform"/> and <see cref="Resolution.Asset"/>.</summary>
    Change,
}

public readonly record struct Resolution(Outcome Outcome, Xform Xform, string Asset);

/// <summary>What a generator should do with one marker: as <see cref="Resolution"/>, plus its properties and points.</summary>
public readonly record struct MarkerResolution(Outcome Outcome, Xform Xform, IReadOnlyDictionary<string, string> Props, IReadOnlyList<Vec3d>? Points);

/// <summary>A change that could not be applied safely.</summary>
public sealed record Conflict(string Id, string Reason);

/// <summary>
/// For games, at load: ask it about every generated object.
/// <code>
/// var set = OverrideSet.Load("world/overrides/jungle.overrides.json");
/// var r = set.Resolve(id, generatedXform, assetId);
/// if (r.Outcome == Outcome.Delete) continue;
/// Spawn(r.Asset, r.Xform);
/// ...
/// foreach (var p in set.Placed) Spawn(p.Asset, p.Xform);
/// foreach (var c in set.Finish()) Log(c);   // changes whose object never came up, and conflicts
/// </code>
/// Thread-safe: generators on worker threads may call <see cref="Resolve"/> at the same time.
/// </summary>
public sealed class OverrideSet
{
    private readonly Dictionary<string, ObjectChange> _changes;
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly List<Conflict> _conflicts = new();
    private readonly object _lock = new();

    public Overrides Overrides { get; }
    public IReadOnlyList<PlacedObject> Placed => Overrides.Placed;
    public IReadOnlyList<Note> Notes => Overrides.Notes;

    /// <summary>Tom's terrain sculpting (null: none). Add <see cref="HeightEdits.At"/> wherever the game reads ground height,
    /// if <see cref="HeightGrid.SameAs"/> the game's terrain grid; otherwise skip them (and log it).</summary>
    public HeightEdits? Heights { get; }

    public OverrideSet(Overrides overrides, HeightEdits? heights = null)
    {
        Overrides = overrides;
        Heights = heights;
        _changes = overrides.Changes.ToDictionary(c => c.Id, StringComparer.Ordinal);
    }

    /// <summary>No file: no changes. Height changes are read from next to the file.</summary>
    public static OverrideSet Load(string path)
    {
        if (!File.Exists(path)) return new(new Overrides());
        var o = Overrides.Load(path);
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return new(o, o.LoadHeights(rel => Path.Combine(dir, rel) is var f && File.Exists(f) ? File.ReadAllBytes(f) : null));
    }

    public static readonly OverrideSet Empty = new(new Overrides());

    /// <summary>Is there any change for this id? (cheap; lets generators skip work)</summary>
    public bool Touches(string id) => _changes.ContainsKey(id);

    public Resolution Resolve(string id, Xform generated, string asset)
    {
        if (!_changes.TryGetValue(id, out var change)) return new(Outcome.Keep, generated, asset);
        lock (_lock) _seen.Add(id);

        double moved = generated.Position.DistanceTo(change.Expect.Position);
        // Ground Tom raised or lowered carries objects standing on it: that's not the generator moving them.
        if (Heights is not null && moved > change.Expect.Tolerance)
        {
            var e = change.Expect.Position;
            moved = Math.Min(moved, generated.Position.DistanceTo(e with { Y = e.Y + Heights.At(e.X, e.Z) }));
        }
        if (moved > change.Expect.Tolerance)
        {
            AddConflict(id, $"the generator now puts it {moved:0.##} m from where it was when edited (tolerance {change.Expect.Tolerance} m); change skipped");
            return new(Outcome.Keep, generated, asset);
        }
        if (change.Expect.Asset is not null && change.Expect.Asset != asset)
        {
            AddConflict(id, $"the generator now makes '{asset}' here, not '{change.Expect.Asset}'; change skipped");
            return new(Outcome.Keep, generated, asset);
        }
        if (change.Delete) return new(Outcome.Delete, generated, asset);
        return new(Outcome.Change, change.Set?.Xform ?? generated, change.Asset ?? asset);
    }

    /// <summary>
    /// Ask about one generated marker. Properties Tom changed replace the generated ones (the rest stay); a new
    /// point list replaces the path. Same conflict rules as <see cref="Resolve"/>.
    /// </summary>
    public MarkerResolution ResolveMarker(string id, Xform generated, string type, IReadOnlyDictionary<string, string> props, IReadOnlyList<Vec3d>? points = null)
    {
        var r = Resolve(id, generated, type);
        if (r.Outcome != Outcome.Change) return new(r.Outcome, r.Xform, props, points);
        var change = _changes[id];
        var merged = new Dictionary<string, string>(props, StringComparer.Ordinal);
        if (change.Props is not null) foreach (var (k, v) in change.Props) merged[k] = v;
        return new(Outcome.Change, r.Xform, merged, change.Points ?? points);
    }

    /// <summary>Markers Tom placed by hand (the game spawns them from their type and properties).</summary>
    public IEnumerable<PlacedObject> PlacedMarkers(Func<string, bool> isMarkerType) => Overrides.Placed.Where(p => isMarkerType(p.Asset));

    /// <summary>
    /// After generation: every conflict, plus every change whose object the generators never asked about
    /// (renamed or removed ids). Call once, when everything that may be overridden has been generated.
    /// </summary>
    public IReadOnlyList<Conflict> Finish()
    {
        lock (_lock)
        {
            foreach (var id in _changes.Keys)
                if (!_seen.Contains(id) && !_conflicts.Any(c => c.Id == id))
                    _conflicts.Add(new Conflict(id, "no generated object has this id any more; change skipped"));
            return _conflicts.ToList();
        }
    }

    /// <summary>Conflicts found so far (without the never-seen ones; see <see cref="Finish"/>).</summary>
    public IReadOnlyList<Conflict> Conflicts { get { lock (_lock) return _conflicts.ToList(); } }

    private void AddConflict(string id, string reason)
    {
        lock (_lock) if (!_conflicts.Any(c => c.Id == id)) _conflicts.Add(new Conflict(id, reason));
    }
}
