using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BadWorld.Bridge;
using Godot;

namespace DeadRecon.BadWorld;

/// <summary>
/// DeadRecon's side of the BadWORLD round-trip (see BadWORLD's docs/GAME_ROUNDTRIP.md).
/// <para>Tom edits the world in BadWORLD; his changes are saved to <c>content/world/&lt;world&gt;.overrides.json</c>
/// (with a readable CHANGES.md next to it). At load, each generator asks <see cref="Resolve"/> about every object it
/// is about to make: keep it, skip it (deleted), or use Tom's transform/model. Objects Tom placed by hand are
/// spawned by <see cref="PlacedObjects"/>.</para>
/// <para>Ids must stay stable: they come from each generator's own deterministic inputs (<see cref="TreeId"/>,
/// <see cref="LandmarkId"/>). A change whose object moved or vanished is a conflict: skipped and logged, never
/// applied to another object.</para>
/// <para>Coordinates: BadWORLD uses DeadRecon's own (region centred on the origin, +X east, +Z south, Y up, metres),
/// and the same quaternion order (x, y, z, w), so no conversion beyond types.</para>
/// </summary>
public static class BadWorldLink
{
    public const string Game = "deadrecon";
    private static OverrideSet _set = OverrideSet.Empty;
    private static readonly HashSet<string> _reported = new();
    /// <summary>Objects whose model Tom replaced with something their generator can't draw (a tree swapped for
    /// sandbags): the generator skips them and <see cref="PlacedObjects"/> spawns the new model instead.</summary>
    public static readonly List<(string Id, string Asset, Xform Xform)> Foreign = new();

    public static bool Active => !ReferenceEquals(_set, OverrideSet.Empty);
    /// <summary>Changes applied so far this run, by id (for tests and the debug log).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Outcome> Applied = new();
    public static OverrideSet Set => _set;

    /// <summary>The overrides file for a world, as a res:// path.</summary>
    public static string OverridesPath(string world) => $"res://content/world/{world}.overrides.json";

    /// <summary>Read the world's overrides (none: nothing changes). Call before any generator runs.</summary>
    public static void Load(string world)
    {
        _set = OverrideSet.Empty;
        _reported.Clear();
        Applied.Clear();
        lock (Foreign) Foreign.Clear();
        if (OS.GetCmdlineUserArgs().Any(a => a == "--nooverrides")) { GD.Print("[badworld] overrides off (--nooverrides)"); return; }
        string path = OverridesPath(world);
        if (!Godot.FileAccess.FileExists(path)) return;
        try
        {
            _set = new OverrideSet(Overrides.Parse(Godot.FileAccess.GetFileAsString(path), path));
            var o = _set.Overrides;
            GD.Print($"[badworld] {path}: {o.Changes.Count} changes, {o.Placed.Count} placed objects, {o.Notes.Count} notes");
        }
        catch (Exception ex)
        {
            // A broken file must never stop the game: play the generated world and say why.
            GD.PushWarning($"[badworld] couldn't read {path}: {ex.Message}. Playing the world as generated.");
        }
    }

    // ------------------------------------------------------------------ ids

    public static string TreeId(string layer, uint ax, uint az) => $"{Game}:tree/{layer}/{ax}_{az}";
    public static string LandmarkId(string spotId) => $"{Game}:landmark/{spotId}";
    public static string TreeAsset(string kindName) => $"{Game}:tree/{Slug(kindName)}";
    public static string PropAsset(string fileName) => $"{Game}:prop/{Slug(Path.GetFileNameWithoutExtension(fileName))}";

    public static string Slug(string s)
    {
        var chars = s.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        return string.Join("_", new string(chars).Split('_', StringSplitOptions.RemoveEmptyEntries));
    }

    // ------------------------------------------------------------------ resolving

    /// <summary>Ask about one generated object. Thread-safe. Conflicts are logged once each.</summary>
    public static Resolution Resolve(string id, Transform3D generated, string asset)
    {
        if (!_set.Touches(id)) return new Resolution(Outcome.Keep, default, asset);
        var r = _set.Resolve(id, ToXform(generated), asset);
        if (r.Outcome != Outcome.Keep) Applied[id] = r.Outcome;
        foreach (var c in _set.Conflicts)
            lock (_reported)
                if (_reported.Add(c.Id)) GD.PushWarning($"[badworld] change to {c.Id} not applied: {c.Reason}");
        return r;
    }

    /// <summary>Remember an object that now needs a model its generator can't draw.</summary>
    public static void AddForeign(string id, string asset, Xform x) { lock (Foreign) Foreign.Add((id, asset, x)); }

    // ------------------------------------------------------------------ conversions

    public static Xform ToXform(Transform3D t)
    {
        var scale = t.Basis.Scale;
        var q = t.Basis.Orthonormalized().GetRotationQuaternion();
        return new Xform(new Vec3d(t.Origin.X, t.Origin.Y, t.Origin.Z),
            new System.Numerics.Quaternion(q.X, q.Y, q.Z, q.W), new System.Numerics.Vector3(scale.X, scale.Y, scale.Z));
    }

    public static Transform3D ToGodot(Xform x)
    {
        var q = new Quaternion(x.Rotation.X, x.Rotation.Y, x.Rotation.Z, x.Rotation.W).Normalized();
        var basis = new Basis(q) * Basis.FromScale(new Vector3(x.Scale.X, x.Scale.Y, x.Scale.Z));
        return new Transform3D(basis, new Vector3((float)x.Position.X, (float)x.Position.Y, (float)x.Position.Z));
    }

    /// <summary>Yaw (radians about +Y) of a transform's rotation.</summary>
    public static float YawOf(Transform3D t) => t.Basis.Orthonormalized().GetEuler().Y;

    // ------------------------------------------------------------------ assets the game can spawn by id

    private static Dictionary<string, string>? _props;

    /// <summary>Every model under res://assets/props, by asset id (<see cref="PropAsset"/>).</summary>
    public static IReadOnlyDictionary<string, string> Props()
    {
        if (_props is not null) return _props;
        _props = new Dictionary<string, string>();
        void Scan(string dir)
        {
            using var d = DirAccess.Open(dir);
            if (d is null) return;
            foreach (var sub in d.GetDirectories()) Scan($"{dir}/{sub}");
            foreach (var f in d.GetFiles())
            {
                string file = f.EndsWith(".remap") ? f[..^6] : f;   // exported builds list imported files as .remap
                if (file.EndsWith(".glb") || file.EndsWith(".gltf")) _props[PropAsset(file)] = $"{dir}/{file}";
            }
        }
        Scan("res://assets/props");
        return _props;
    }

    /// <summary>Trees by asset id, filled by TreeScatter as it loads its kinds.</summary>
    public static readonly Dictionary<string, string> Trees = new();

    public static string? ScenePath(string asset) =>
        Props().TryGetValue(asset, out var p) ? p : Trees.TryGetValue(asset, out var t) ? t : null;
}

/// <summary>
/// Spawns what Tom placed by hand in BadWORLD (and models he swapped in that their generator can't draw).
/// Each gets a simple box collider from its bounds so you can't walk through sandbags.
/// </summary>
public partial class PlacedObjects : Node3D
{
    private readonly HashSet<string> _spawned = new();
    private double _since;

    public override void _Ready()
    {
        int made = 0;
        foreach (var p in BadWorldLink.Set.Placed) if (Spawn(p.Id, p.Asset, p.Xform)) made++;
        if (made > 0) GD.Print($"[badworld] placed {made} objects from BadWORLD");
    }

    /// <summary>Swapped-in models are found as their trees' cells plant (streaming), so keep looking.</summary>
    public override void _Process(double delta)
    {
        _since += delta;
        if (_since < .5) return;
        _since = 0;
        List<(string, string, Xform)> pending;
        lock (BadWorldLink.Foreign) pending = BadWorldLink.Foreign.Where(f => !_spawned.Contains(f.Id)).ToList();
        foreach (var (id, asset, xform) in pending) Spawn(id, asset, xform);
    }

    private bool Spawn(string id, string asset, Xform xform)
    {
        if (!_spawned.Add(id)) return false;
        if (BadWorldLink.ScenePath(asset) is not { } path || !ResourceLoader.Exists(path))
        {
            GD.PushWarning($"[badworld] {id}: no model for {asset}; not placed");
            return false;
        }
        var scene = ResourceLoader.Load<PackedScene>(path).Instantiate<Node3D>();
        scene.Name = id.Replace(':', '_').Replace('/', '_');
        scene.Transform = BadWorldLink.ToGodot(xform);
        AddChild(scene);
        if (!HasBody(scene) && Bounds(scene) is { } box && box.Size.Y > .3f)
        {
            var body = new StaticBody3D();
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
            scene.AddChild(body);
        }
        return true;
    }

    private static bool HasBody(Node n) => n is CollisionObject3D || n.GetChildren().Any(HasBody);

    /// <summary>Bounds of every mesh under a node, in the node's own space.</summary>
    public static Aabb? Bounds(Node3D root)
    {
        Aabb? box = null;
        void Walk(Node n, Transform3D xf)
        {
            if (n is Node3D n3 && n != root) xf *= n3.Transform;
            if (n is MeshInstance3D mi && mi.Mesh is { } m)
            {
                var b = xf * m.GetAabb();
                box = box is { } a ? a.Merge(b) : b;
            }
            foreach (var c in n.GetChildren()) Walk(c, xf);
        }
        Walk(root, Transform3D.Identity);
        return box;
    }
}
