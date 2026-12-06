// BadWORLD Godot kit (see BadWorldGodot.cs).
#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using BadWorld.Bridge;
using Godot;

namespace BadWorld.Godot;

/// <summary>
/// The game's side of applying Tom's changes. Load once before generators run; generators call
/// <see cref="Resolve"/> for every object they are about to make; <see cref="BadWorldPlaced"/> spawns the objects
/// placed by hand (and swapped-in models a generator can't draw itself).
/// <code>
/// BadWorldOverrides.Load("res://content/world/main.overrides.json");   // before generating
/// var r = BadWorldOverrides.Resolve(id, transform, assetId);           // in each generator
/// if (r.Outcome == Outcome.Delete) continue;
/// if (r.Outcome == Outcome.Change) transform = BadWorldGodot.ToGodot(r.Xform);
/// </code>
/// Thread-safe: generators on worker threads may call <see cref="Resolve"/>. Conflicts (the object moved or
/// vanished since Tom's edit) are skipped and logged once each, never applied to another object.
/// </summary>
public static class BadWorldOverrides
{
    private static OverrideSet _set = OverrideSet.Empty;
    private static readonly HashSet<string> _reported = new();
    private static readonly List<(string Id, string Asset, Xform Xform)> _foreign = new();

    /// <summary>Changes applied so far this run, by id (tests and the debug log).</summary>
    public static readonly ConcurrentDictionary<string, Outcome> Applied = new();

    public static bool Active => !ReferenceEquals(_set, OverrideSet.Empty);
    public static OverrideSet Set => _set;
    public static string? Path { get; private set; }

    /// <summary>
    /// Read an overrides file (res:// or absolute). No file: the world as generated. A broken file never stops the
    /// game: it's reported and ignored. <c>--nooverrides</c> on the command line turns them off.
    /// </summary>
    public static void Load(string path)
    {
        _set = OverrideSet.Empty;
        Path = path;
        lock (_reported) _reported.Clear();
        lock (_foreign) _foreign.Clear();
        Applied.Clear();
        if (OS.GetCmdlineUserArgs().Contains("--nooverrides")) { GD.Print("[badworld] overrides off (--nooverrides)"); return; }
        // Tests can point at another file (never touching the game's own): --badworld-overrides=<absolute path>.
        if (OS.GetCmdlineUserArgs().FirstOrDefault(x => x.StartsWith("--badworld-overrides="))?.Split('=', 2)[1] is { Length: > 0 } other)
        {
            Path = path = other;
            GD.Print($"[badworld] using {other} instead of the game's overrides (--badworld-overrides)");
        }
        if (!FileAccess.FileExists(path)) return;
        try
        {
            var parsed = Overrides.Parse(FileAccess.GetFileAsString(path), path);
            HeightEdits? heights = null;
            try
            {
                string dir = path.GetBaseDir();
                heights = parsed.LoadHeights(rel => dir.PathJoin(rel) is var f && FileAccess.FileExists(f) ? FileAccess.GetFileAsBytes(f) : null);
            }
            catch (Exception ex) { GD.PushWarning($"[badworld] couldn't read the height changes for {path}: {ex.Message}. Ground as generated."); }
            _set = new OverrideSet(parsed, heights);
            var o = _set.Overrides;
            GD.Print($"[badworld] {path}: {o.Changes.Count} changes, {o.Placed.Count} placed objects, {o.Notes.Count} notes" +
                     (heights is null ? "" : $", ground reshaped in {heights.BlockCount} areas"));
        }
        catch (Exception ex)
        {
            GD.PushWarning($"[badworld] couldn't read {path}: {ex.Message}. Playing the world as generated.");
        }
    }

    /// <summary>Forget the overrides (exporting for BadWORLD must see the world as the code makes it).</summary>
    public static void Disable() { _set = OverrideSet.Empty; Applied.Clear(); _heightsChecked = null; }

    private static HeightEdits? _heightsChecked;
    private static bool _heightsWarned;

    /// <summary>
    /// Tom's terrain sculpting for a terrain with this grid (<see cref="HeightEdits.GridOf"/> of what you export), or null:
    /// none, or made on another grid (then logged once and skipped: they'd land in the wrong places). Add
    /// <see cref="HeightEdits.At"/> wherever the game reads ground height, or <see cref="HeightEdits.AddTo"/> per tile.
    /// </summary>
    public static HeightEdits? HeightsFor(HeightGrid grid)
    {
        var h = _set.Heights;
        if (h is null) return null;
        if (ReferenceEquals(h, _heightsChecked)) return h;
        if (!h.Grid.SameAs(grid))
        {
            if (!_heightsWarned) GD.PushWarning($"[badworld] height changes skipped: made on {h.Grid}, the terrain is now {grid}");
            _heightsWarned = true;
            return null;
        }
        return _heightsChecked = h;
    }

    /// <summary>Is there any change for this id? Cheap: check before building a transform.</summary>
    public static bool Touches(string id) => _set.Touches(id);

    /// <summary>
    /// Ask about one generated object. For <see cref="Outcome.Keep"/> the returned transform is undefined: use your
    /// own. For <see cref="Outcome.Change"/>, if the asset differs from what you can draw, call
    /// <see cref="AddForeign"/> and skip the object.
    /// </summary>
    public static Resolution Resolve(string id, Transform3D generated, string asset)
    {
        if (!_set.Touches(id)) return new Resolution(Outcome.Keep, default, asset);
        var r = _set.Resolve(id, BadWorldGodot.ToXform(generated), asset);
        if (r.Outcome != Outcome.Keep) Applied[id] = r.Outcome;
        foreach (var c in _set.Conflicts)
            lock (_reported)
                if (_reported.Add(c.Id)) GD.PushWarning($"[badworld] change to {c.Id} not applied: {c.Reason}");
        return r;
    }

    /// <summary>An object now needs a model its generator can't draw: <see cref="BadWorldPlaced"/> spawns it.</summary>
    public static void AddForeign(string id, string asset, Xform x) { lock (_foreign) _foreign.Add((id, asset, x)); }

    internal static List<(string Id, string Asset, Xform Xform)> TakeForeign(HashSet<string> done)
    {
        lock (_foreign) return _foreign.Where(f => !done.Contains(f.Id)).ToList();
    }
}

/// <summary>
/// Spawns what Tom placed by hand in BadWORLD, and swapped-in models their generator can't draw. The game says
/// how to make an asset (<see cref="Make"/>: usually load a scene, sometimes build a mesh). Objects without a
/// physics body get a box collider from their bounds, so you can't walk through sandbags.
/// </summary>
public partial class BadWorldPlaced : Node3D
{
    /// <summary>Make a model for an asset id, or null if the game doesn't know it.</summary>
    /// <remarks>Not <c>required</c>: Godot creates nodes through a parameterless constructor.</remarks>
    public Func<string, Node3D?> Make { get; init; } = _ => null;
    /// <summary>Add a box collider to objects that have no physics body of their own.</summary>
    public bool AddColliders { get; init; } = true;

    private readonly HashSet<string> _spawned = new();
    private double _since;

    public override void _Ready()
    {
        int made = 0;
        // Markers have no model: the game spawns them from BadWorldMarkers.Placed().
        foreach (var p in BadWorldOverrides.Set.Placed) if (!BadWorldMarkers.IsMarker(p.Asset) && Spawn(p.Id, p.Asset, p.Xform)) made++;
        if (made > 0) GD.Print($"[badworld] placed {made} objects from BadWORLD");
    }

    /// <summary>Swapped-in models turn up as their generators run (streaming), so keep looking.</summary>
    public override void _Process(double delta)
    {
        _since += delta;
        if (_since < .5) return;
        _since = 0;
        foreach (var (id, asset, xform) in BadWorldOverrides.TakeForeign(_spawned)) Spawn(id, asset, xform);
    }

    /// <summary>Scene paths by asset id: a ready-made <see cref="Make"/> for assets that are scene files.</summary>
    public static Func<string, Node3D?> FromScenes(Func<string, string?> scenePath) => asset =>
        scenePath(asset) is { } path && ResourceLoader.Exists(path) ? ResourceLoader.Load<PackedScene>(path).Instantiate<Node3D>() : null;

    private bool Spawn(string id, string asset, Xform xform)
    {
        if (!_spawned.Add(id)) return false;
        Node3D? node;
        try { node = Make(asset) ?? Imported(asset); }
        catch (Exception ex) { GD.PushWarning($"[badworld] {id}: making {asset} failed: {ex.Message}"); return false; }
        if (node is null) { GD.PushWarning($"[badworld] {id}: the game has no model for {asset}; not placed"); return false; }
        node.Name = id.Replace(':', '_').Replace('/', '_');
        node.Transform = BadWorldGodot.ToGodot(xform);
        AddChild(node);
        if (AddColliders && !HasBody(node) && BadWorldGodot.MeshBounds(node) is { } box && box.Size.Y > .3f)
        {
            var body = new StaticBody3D();
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
            node.AddChild(body);
        }
        return true;
    }

    /// <summary>
    /// A model Tom brought in with BadWORLD (overrides "assets"): its file was copied into the game. Once Godot has
    /// imported it (the editor was opened) it loads as a scene; before that, straight from the glTF file.
    /// </summary>
    public static Node3D? Imported(string asset)
    {
        if (BadWorldOverrides.Set.Overrides.Assets.Find(a => a.Id == asset)?.File is not { } file) return null;
        string res = "res://" + file;
        if (ResourceLoader.Exists(res)) return ResourceLoader.Load<PackedScene>(res).Instantiate<Node3D>();
        var doc = new GltfDocument();
        var state = new GltfState();
        if (doc.AppendFromFile(ProjectSettings.GlobalizePath(res), state) != Error.Ok) return null;
        return doc.GenerateScene(state) as Node3D;
    }

    private static bool HasBody(Node n) => n is CollisionObject3D || n.GetChildren().Any(HasBody);
}
