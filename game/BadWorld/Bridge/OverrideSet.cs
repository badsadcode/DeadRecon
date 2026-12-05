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

    public OverrideSet(Overrides overrides)
    {
        Overrides = overrides;
        _changes = overrides.Changes.ToDictionary(c => c.Id, StringComparer.Ordinal);
    }

    /// <summary>No file: no changes.</summary>
    public static OverrideSet Load(string path) =>
        new(File.Exists(path) ? Overrides.Load(path) : new Overrides());

    public static readonly OverrideSet Empty = new(new Overrides());

    /// <summary>Is there any change for this id? (cheap; lets generators skip work)</summary>
    public bool Touches(string id) => _changes.ContainsKey(id);

    public Resolution Resolve(string id, Xform generated, string asset)
    {
        if (!_changes.TryGetValue(id, out var change)) return new(Outcome.Keep, generated, asset);
        lock (_lock) _seen.Add(id);

        double moved = generated.Position.DistanceTo(change.Expect.Position);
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
