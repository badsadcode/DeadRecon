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
/// physics body of their own get collision by the asset's setting (<see cref="AssetDef.Collision"/>, set in BadWORLD
/// for models Tom imported; <see cref="CollisionFor"/> for others): none, a box around the bounds (the default), the
/// convex hull of each mesh, or each mesh's own triangles (a tent you can walk into).
/// </summary>
public partial class BadWorldPlaced : Node3D
{
    /// <summary>Make a model for an asset id, or null if the game doesn't know it.</summary>
    /// <remarks>Not <c>required</c>: Godot creates nodes through a parameterless constructor.</remarks>
    public Func<string, Node3D?> Make { get; init; } = _ => null;
    /// <summary>Give objects that have no physics body of their own the collision their asset asks for.</summary>
    public bool AddColliders { get; init; } = true;
    /// <summary>Collision for assets that aren't Tom's imports (the game's own models placed by hand); null: a box.</summary>
    public Func<string, string?> CollisionFor { get; init; } = _ => null;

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
        if (AddColliders && !HasBody(node))
            AddCollision(node, BadWorldOverrides.Set.Overrides.Assets.Find(a => a.Id == asset)?.Collision ?? CollisionFor(asset));
        return true;
    }

    /// <summary>Collision for a model with none of its own: <c>none</c>, <c>box</c> (default), <c>convex</c> or <c>mesh</c>.</summary>
    public static void AddCollision(Node3D node, string? mode)
    {
        switch (mode ?? AssetDef.CollisionBox)
        {
            case AssetDef.CollisionNone: return;
            case AssetDef.CollisionConvex:
                foreach (var mi in Meshes(node)) mi.CreateConvexCollision(true, false);
                return;
            case AssetDef.CollisionMesh:
                foreach (var mi in Meshes(node)) mi.CreateTrimeshCollision();
                return;
            default:
                // A thin box (a rug, a decal) isn't worth stopping the player for.
                if (BadWorldGodot.MeshBounds(node) is { } box && box.Size.Y > .3f)
                {
                    var body = new StaticBody3D();
                    body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
                    node.AddChild(body);
                }
                return;
        }
    }

    private static IEnumerable<MeshInstance3D> Meshes(Node n) =>
        (n is MeshInstance3D { Mesh: not null } mi ? [mi] : Enumerable.Empty<MeshInstance3D>()).Concat(n.GetChildren().SelectMany(Meshes)).ToList();

    /// <summary>
    /// A model Tom brought in with BadWORLD (overrides "assets"): its file was copied into the game. Once Godot has
    /// imported it (the editor was opened) it loads as a scene; before that, straight from the glTF file.
    /// </summary>
    public static Node3D? Imported(string asset)
    {
        if (BadWorldOverrides.Set.Overrides.Assets.Find(a => a.Id == asset)?.File is not { } file) return null;
        string res = "res://" + file;
        if (ResourceLoader.Exists(res))
        {
            // Godot's importer already made bodies for -col names (and removed the suffixes); Noor extras it doesn't know.
            var scene = ResourceLoader.Load<PackedScene>(res).Instantiate<Node3D>();
            BuildCollisionNodes(scene);
            return scene;
        }
        var doc = new GltfDocument();
        var state = new GltfState();
        if (doc.AppendFromFile(ProjectSettings.GlobalizePath(res), state) != Error.Ok) return null;
        if (doc.GenerateScene(state) is not Node3D root) return null;
        BuildCollisionNodes(root);
        return root;
    }

    /// <summary>
    /// Collision nodes in a glTF loaded at runtime (Godot's importer does this for imported scenes; a runtime glTF
    /// load doesn't): <c>-colonly</c> / <c>-convcolonly</c> become a body and are hidden, <c>-col</c> / <c>-convcol</c>
    /// become a body and stay drawn, and nodes with Noor Interchange's <c>extras.noor.collision</c> (if Godot kept the
    /// extras as metadata) become that shape and are hidden.
    /// </summary>
    public static void BuildCollisionNodes(Node root)
    {
        foreach (var mi in Meshes(root))
        {
            string name = mi.Name.ToString();
            string? kind = null;
            bool keep = false;
            if (name.EndsWith("-colonly", StringComparison.OrdinalIgnoreCase)) kind = "mesh";
            else if (name.EndsWith("-convcolonly", StringComparison.OrdinalIgnoreCase)) kind = "convex";
            else if (name.EndsWith("-col", StringComparison.OrdinalIgnoreCase)) { kind = "mesh"; keep = true; }
            else if (name.EndsWith("-convcol", StringComparison.OrdinalIgnoreCase)) { kind = "convex"; keep = true; }
            else kind = NoorCollision(mi);
            if (kind is null) continue;
            switch (kind)
            {
                case "convex": mi.CreateConvexCollision(true, false); break;
                case "box" or "sphere" or "capsule":
                {
                    var aabb = mi.GetAabb();
                    Shape3D shape = kind switch
                    {
                        "sphere" => new SphereShape3D { Radius = Math.Max(aabb.Size.X, Math.Max(aabb.Size.Y, aabb.Size.Z)) / 2 },
                        "capsule" => new CapsuleShape3D { Radius = Math.Max(aabb.Size.X, aabb.Size.Z) / 2, Height = aabb.Size.Y },
                        _ => new BoxShape3D { Size = aabb.Size },
                    };
                    var body = new StaticBody3D();
                    body.AddChild(new CollisionShape3D { Shape = shape, Position = aabb.GetCenter() });
                    mi.AddChild(body);
                    break;
                }
                default: mi.CreateTrimeshCollision(); break;
            }
            if (!keep) mi.Visible = false;   // physics doesn't care; the player shouldn't see a collision hull
        }
    }

    private static string? NoorCollision(Node n)
    {
        if (!n.HasMeta("extras")) return null;
        var extras = n.GetMeta("extras");
        if (extras.VariantType != Variant.Type.Dictionary) return null;
        var d = extras.AsGodotDictionary();
        if (!d.ContainsKey("noor") || d["noor"].VariantType != Variant.Type.Dictionary) return null;
        var noor = d["noor"].AsGodotDictionary();
        if (!noor.ContainsKey("collision")) return null;
        var c = noor["collision"];
        return c.VariantType == Variant.Type.String ? c.AsString() : "mesh";
    }

    private static bool HasBody(Node n) => n is CollisionObject3D || n.GetChildren().Any(HasBody);
}
