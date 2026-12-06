// BadWORLD Godot kit (see BadWorldGodot.cs).
#nullable enable   // games may compile this with nullable references off
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using BadWorld.Bridge;
using Godot;

namespace BadWorld.Godot;

/// <summary>
/// Helps a game write its generated world as a BadWORLD foundation (docs/formats/FOUNDATION.md):
/// <code>
/// if (BadWorldExporter.FromCommandLine() is { } export)        // --badworld-export=&lt;dir&gt; [--badworld-region=x0,z0,x1,z1]
/// {
///     export.Begin("mygame", "main", seed: "42", fallbackRegion: new Rect2(0, 0, 2000, 2000));
///     export.Terrain(origin, tilesX, tilesZ, samples, spacing, (x, z) => height, (x, z) => waterOrNaN);
///     export.SceneAsset("mygame:prop/crate", "Crate", "props", "res://assets/crate.glb");
///     export.NodeAsset("mygame:poi/7", "Old mine", "places", builtNode, placeable: false);
///     export.Add("trees", "mygame:tree/12_40", "mygame:tree/pine", transform);
///     export.Save();   // then quit
/// }
/// </code>
/// Objects outside <see cref="Region"/> are skipped by <see cref="Add"/>, so generators can just report everything.
/// </summary>
public sealed class BadWorldExporter
{
    private FoundationWriter? _w;
    private int _objects;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    public string OutputFolder { get; }
    public string RegionArg { get; }
    /// <summary>The x, z rectangle to export objects from (terrain is always exported whole).</summary>
    public Rect2 Region { get; private set; }
    public FoundationWriter Writer => _w ?? throw new InvalidOperationException("Call Begin first.");

    private BadWorldExporter(string folder, string region) { OutputFolder = System.IO.Path.GetFullPath(folder); RegionArg = region; }

    /// <summary>An exporter if the game was started with <c>--badworld-export=&lt;dir&gt;</c>, else null.</summary>
    public static BadWorldExporter? FromCommandLine()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) => args.FirstOrDefault(a => a.StartsWith($"--{name}="))?.Split('=', 2)[1];
        return Arg("badworld-export") is { Length: > 0 } dir ? new BadWorldExporter(dir, Arg("badworld-region") ?? "") : null;
    }

    public void Begin(string game, string world, string? seed, Rect2 fallbackRegion, string? note = null, string? north = null)
    {
        BadWorldOverrides.Disable();   // BadWORLD must see the world as the code makes it
        Region = ParseRegion(RegionArg) ?? fallbackRegion;
        _w = new FoundationWriter(OutputFolder, game, world, new GeneratorInfo
        {
            Tool = ProjectSettings.GetSetting("application/config/name", game).AsString(),
            Version = ProjectSettings.GetSetting("application/config/version", "dev").AsString(),
            Commit = GitCommit(),
            Seed = seed,
        });
        var f = _w.Foundation;
        f.Space.North = north;
        f.Space.Note = note;
        f.Bounds = new Bounds
        {
            Min = new Vec3d(Region.Position.X, -1000, Region.Position.Y),
            Max = new Vec3d(Region.End.X, 10000, Region.End.Y),
        };
    }

    public bool InRegion(float x, float z) => x >= Region.Position.X && z >= Region.Position.Y && x <= Region.End.X && z <= Region.End.Y;

    /// <summary>Terrain the game already has as uint16 tiles on disk (referenced in place, nothing copied).</summary>
    public void TerrainFiles(TerrainSpec spec) => Writer.Foundation.Terrain = spec;

    /// <summary>
    /// Terrain sampled from the game's height function into uint16 tiles. <paramref name="water"/> returns the
    /// water surface height, or NaN where dry. Tiles share edge samples (FOUNDATION.md).
    /// </summary>
    public void Terrain(Vector2 origin, int tilesX, int tilesZ, int samples, float spacing,
                        Func<float, float, float> height, Func<float, float, float>? water = null)
    {
        // Encoding from the actual range, so precision is as good as uint16 allows (about 1 cm per 600 m).
        float lo = float.MaxValue, hi = float.MinValue;
        int cells = samples - 1;
        for (int z = 0; z <= tilesZ * cells; z += 4)
        for (int x = 0; x <= tilesX * cells; x += 4)
        {
            float h = height(origin.X + x * spacing, origin.Y + z * spacing);
            lo = Math.Min(lo, h); hi = Math.Max(hi, h);
        }
        lo -= 50; hi += 50;
        var enc = new HeightEncoding { Type = "uint16-le", Min = Math.Floor(lo), Step = Math.Max((hi - lo) / 65000.0, 0.001) };
        var spec = new TerrainSpec
        {
            Origin = [origin.X, origin.Y], Samples = samples, Spacing = spacing, TilesX = tilesX, TilesZ = tilesZ,
            Encoding = enc, Height = "terrain/h_{x}_{z}.r16", Water = water is null ? null : "terrain/w_{x}_{z}.r16",
        };
        System.Threading.Tasks.Parallel.For(0, tilesX * tilesZ, t =>
        {
            int tx = t % tilesX, tz = t / tilesX;
            var h = new ushort[samples * samples];
            var w = water is null ? null : new ushort[samples * samples];
            for (int j = 0; j < samples; j++)
            for (int i = 0; i < samples; i++)
            {
                float x = origin.X + (tx * cells + i) * spacing, z = origin.Y + (tz * cells + j) * spacing;
                h[j * samples + i] = enc.Encode(height(x, z));
                if (w is not null)
                {
                    float wl = water!(x, z);
                    w[j * samples + i] = float.IsNaN(wl) ? (ushort)0 : Math.Max((ushort)1, enc.Encode(wl));
                }
            }
            Writer.WriteTile(spec.HeightPath(tx, tz), h);
            if (w is not null) Writer.WriteTile(spec.WaterPath(tx, tz)!, w);
        });
        Writer.Foundation.Terrain = spec;
    }

    /// <summary>An asset that is a scene file in the game (glb/gltf): referenced in place, with its bounds.</summary>
    public void SceneAsset(string id, string name, string category, string resPath, bool placeable = true)
    {
        Aabb? box = null;
        if (ResourceLoader.Load<PackedScene>(resPath)?.Instantiate<Node3D>() is { } n) { box = BadWorldGodot.MeshBounds(n); n.Free(); }
        string? file = resPath.EndsWith(".glb") || resPath.EndsWith(".gltf")
            ? System.IO.Path.GetRelativePath(OutputFolder, ProjectSettings.GlobalizePath(resPath)).Replace('\\', '/')
            : null;   // .tscn: BadWORLD can't read it; export it with NodeAsset instead
        Writer.AddAsset(new AssetDef
        {
            Id = id, Name = name, Category = category, File = file, EnginePath = resPath, Placeable = placeable,
            Bounds = box is { } b ? BadWorldGodot.ToBounds(b) : null,
        });
    }

    /// <summary>
    /// An asset built in code: <paramref name="node"/> (in its own space, origin at the pivot) is written to a GLB
    /// in the foundation. Collision bodies are left out. The node is freed.
    /// </summary>
    public void NodeAsset(string id, string name, string category, Node3D node, bool placeable = true)
    {
        string file = $"meshes/{BadWorldGodot.Slug(id.Replace(':', '_').Replace('/', '_'))}.glb";
        // glTF export works on nodes outside the scene tree (adding one during _Ready fails anyway).
        var box = BadWorldGodot.MeshBounds(node);
        bool ok = WriteGlb(node, System.IO.Path.Combine(Writer.StagingFolder, file));
        if (node.IsInsideTree()) node.QueueFree(); else node.Free();
        Writer.AddAsset(new AssetDef
        {
            Id = id, Name = name, Category = category, File = ok ? file : null, Placeable = placeable,
            Bounds = box is { } b ? BadWorldGodot.ToBounds(b) : null,
        });
    }

    /// <summary>A mesh built in code (a procedural tree): wrapped in a node and written like <see cref="NodeAsset"/>.</summary>
    public void MeshAsset(string id, string name, string category, Mesh mesh, bool placeable = true) =>
        NodeAsset(id, name, category, WithStandardMaterials(new MeshInstance3D { Mesh = mesh }), placeable);

    /// <summary>
    /// glTF can't carry Godot shader materials: give a node's meshes plain materials that keep what BadWORLD
    /// can show (vertex colours, a base colour or albedo texture if the shader has one).
    /// </summary>
    public static Node3D WithStandardMaterials(Node3D root)
    {
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>().Prepend(root as MeshInstance3D).Where(m => m is not null))
        {
            if (mi!.Mesh is null) continue;
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                var mat = mi.GetActiveMaterial(s);
                if (mat is not ShaderMaterial) continue;   // standard materials export as they are
                var std = new StandardMaterial3D { VertexColorUseAsAlbedo = true };
                if (mat is ShaderMaterial sm)
                {
                    foreach (var name in new[] { "albedo_texture", "texture_albedo", "albedo_tex", "base_texture" })
                        if (sm.GetShaderParameter(name).Obj is Texture2D tex) { std.AlbedoTexture = tex; break; }
                    if (sm.GetShaderParameter("albedo").Obj is Color c) std.AlbedoColor = c;
                }
                mi.SetSurfaceOverrideMaterial(s, std);
            }
        }
        return root;
    }

    /// <summary>
    /// glTF has no triplanar or world-space texturing: give such materials the average colour of their texture
    /// instead (a stretched texture looks worse than a flat colour). Also drops nodes glTF can't use for a static
    /// model: particles, lights, and multimeshes (crops, grass: thousands of instances).
    /// </summary>
    public static Node3D ForGltf(Node3D root)
    {
        foreach (var n in root.FindChildren("*", "", true, false).ToList())
            if (n is GpuParticles3D or CpuParticles3D or Light3D or MultiMeshInstance3D) { n.GetParent().RemoveChild(n); n.Free(); }
        var cache = new System.Collections.Generic.Dictionary<Material, Material>();
        foreach (var mi in root.FindChildren("*", nameof(MeshInstance3D), true, false).Cast<MeshInstance3D>().Prepend(root as MeshInstance3D).Where(m => m?.Mesh is not null))
            for (int s = 0; s < mi!.Mesh.GetSurfaceCount(); s++)
            {
                if (mi.GetActiveMaterial(s) is not StandardMaterial3D m || !m.Uv1Triplanar) continue;
                if (!cache.TryGetValue(m, out var flat))
                {
                    var c = m.AlbedoColor;
                    if (m.AlbedoTexture?.GetImage() is { } img && !img.IsEmpty())
                    {
                        img = (Image)img.Duplicate();
                        if (img.IsCompressed()) img.Decompress();
                        img.Resize(1, 1, Image.Interpolation.Lanczos);
                        c *= img.GetPixel(0, 0);
                    }
                    cache[m] = flat = new StandardMaterial3D { AlbedoColor = c, Roughness = m.Roughness, Metallic = m.Metallic, VertexColorUseAsAlbedo = m.VertexColorUseAsAlbedo };
                }
                mi.SetSurfaceOverrideMaterial(s, flat);
            }
        return root;
    }

    /// <summary>Add a generated object; skipped if outside <see cref="Region"/>. Ids must be stable and unique.</summary>
    public bool Add(string layer, string id, string asset, Transform3D xform, string? name = null, params string[] tags)
    {
        if (!InRegion(xform.Origin.X, xform.Origin.Z)) return false;
        Writer.Add(layer, new Placement { Id = id, Asset = asset, Xform = BadWorldGodot.ToXform(xform), Name = name, Tags = tags.Length > 0 ? tags.ToList() : null });
        _objects++;
        return true;
    }

    /// <summary>
    /// Like <see cref="Add"/>, for objects the game can't fully change: <paramref name="locks"/> lists the edits
    /// BadWORLD must not offer (<see cref="Placement.LockMove"/>, <see cref="Placement.LockDelete"/>, <see cref="Placement.LockReplace"/>).
    /// </summary>
    public bool AddLocked(string layer, string id, string asset, Transform3D xform, string? name, string[] locks, params string[] tags)
    {
        if (!InRegion(xform.Origin.X, xform.Origin.Z)) return false;
        Writer.Add(layer, new Placement
        {
            Id = id, Asset = asset, Xform = BadWorldGodot.ToXform(xform), Name = name,
            Tags = tags.Length > 0 ? tags.ToList() : null, Locks = locks.Length > 0 ? locks.ToList() : null,
        });
        _objects++;
        return true;
    }

    /// <summary>
    /// Add a generated gameplay marker (an NPC spawn, a patrol path...) of a type defined with
    /// <see cref="BadWorldMarkers.Define"/>. <paramref name="props"/>: its values (missing fields take the defaults);
    /// <paramref name="points"/>: a path's points. Skipped if outside <see cref="Region"/>.
    /// </summary>
    public bool AddMarker(string layer, string id, string type, Transform3D xform, System.Collections.Generic.IReadOnlyDictionary<string, string>? props = null,
                          System.Collections.Generic.IEnumerable<Vector3>? points = null, string? name = null, params string[] locks)
    {
        if (!InRegion(xform.Origin.X, xform.Origin.Z)) return false;
        if (BadWorldMarkers.TypeOf(type) is null) throw new InvalidOperationException($"Marker type {type} isn't defined: call BadWorldMarkers.Define first.");
        var all = BadWorldMarkers.Defaults(type);
        if (props is not null) foreach (var (k, v) in props) all[k] = v;
        Writer.Add(layer, new Placement
        {
            Id = id, Asset = type, Xform = BadWorldGodot.ToXform(xform), Name = name, Props = all,
            Points = points?.Select(p => new Vec3d(p.X, p.Y, p.Z)).ToList(), Locks = locks.Length > 0 ? locks.ToList() : null,
        });
        _objects++;
        return true;
    }

    public void Spline(string id, string kind, System.Collections.Generic.IEnumerable<Vector3> points, System.Collections.Generic.IEnumerable<float>? widths = null) =>
        Writer.AddSpline(new Spline
        {
            Id = id, Kind = kind, Points = points.Select(p => new Vec3d(p.X, p.Y, p.Z)).ToList(), Widths = widths?.ToList(),
        });

    /// <summary>
    /// Set when the game adds Tom's height changes wherever it reads ground height (<see cref="BadWorldOverrides.HeightsFor"/>):
    /// BadWORLD offers sculpting only then.
    /// </summary>
    public bool AppliesHeightEdits { get; set; }

    public void Save()
    {
        if (Writer.Foundation.Terrain is { } spec) spec.HeightEdits = AppliesHeightEdits;
        // Every marker type the game defined, used or not: Tom can place them.
        foreach (var t in BadWorldMarkers.Types.OrderBy(t => t.Id, StringComparer.Ordinal)) Writer.AddMarkerType(t);
        Writer.Save();
        GD.Print($"[badworld] exported {_objects:N0} objects, {Writer.Foundation.Assets.Count} assets, {Writer.Splines.Splines.Count} splines " +
                 $"for region {Region.Position} .. {Region.End} to {OutputFolder} in {_clock.Elapsed.TotalSeconds:0.0} s");
    }

    private static Rect2? ParseRegion(string arg)
    {
        var v = arg.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => float.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        if (v.Length != 4) return null;
        var min = new Vector2(Math.Min(v[0], v[2]), Math.Min(v[1], v[3]));
        var max = new Vector2(Math.Max(v[0], v[2]), Math.Max(v[1], v[3]));
        return new Rect2(min, max - min);
    }

    private static string? GitCommit()
    {
        try
        {
            var output = new global::Godot.Collections.Array();
            int code = OS.Execute("git", ["-C", ProjectSettings.GlobalizePath("res://"), "rev-parse", "--short", "HEAD"], output);
            return code == 0 && output.Count > 0 ? output[0].AsString().Trim() : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Write a node's meshes to a GLB (collision bodies left out: BadWORLD only draws).</summary>
    public static bool WriteGlb(Node3D node, string path)
    {
        foreach (var body in node.FindChildren("*", nameof(CollisionObject3D), true, false).ToList())
        {
            body.GetParent().RemoveChild(body);
            body.Free();
        }
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var doc = new GltfDocument();
        var state = new GltfState();
        if (doc.AppendFromScene(node, state) != Error.Ok) { GD.PushWarning($"[badworld] couldn't convert {node.Name} to glTF"); return false; }
        if (doc.WriteToFilesystem(state, path) != Error.Ok) { GD.PushWarning($"[badworld] couldn't write {path}"); return false; }
        return true;
    }
}
