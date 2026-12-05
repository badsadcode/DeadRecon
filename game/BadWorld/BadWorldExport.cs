using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using BadWorld.Bridge;
using DeadRecon.World;
using Godot;

namespace DeadRecon.BadWorld;

/// <summary>
/// <c>--badworld-export=&lt;dir&gt; [--badworld-region=x0,z0,x1,z1]</c>: write the generated world as a BadWORLD
/// foundation and quit. Runs the same generators as the game (with Tom's overrides off, so BadWORLD sees what the
/// code makes) and writes:
/// <list type="bullet">
/// <item>terrain: the baked height and water tiles, referenced where they are (no copy);</item>
/// <item>trees in the region (every layer), landmarks (built and exported as GLB), rivers and roads;</item>
/// <item>the models Tom can place: tree kinds and everything under res://assets/props.</item>
/// </list>
/// </summary>
public static class BadWorldExport
{
    public static void Run(Node main, BakedWorld world, Settlements towns, TreeScatter trees, string worldDir, string outDir, string regionArg)
    {
        var clock = Stopwatch.StartNew();
        outDir = Path.GetFullPath(outDir);
        var region = ParseRegion(regionArg, world);
        var recipe = ReadWorldJson(worldDir);
        var w = new FoundationWriter(outDir, BadWorldLink.Game, world.Name, new GeneratorInfo
        {
            Tool = "DeadRecon",
            Version = ProjectSettings.GetSetting("application/config/version", "dev").AsString(),
            Commit = GitCommit(),
            Seed = recipe.Seed,
        });
        var f = w.Foundation;
        f.Space.North = "-Z";
        f.Space.Note = "DeadRecon coordinates: the baked region centred on the origin, +X east, +Z south, Y up, metres.";
        f.Bounds = new Bounds { Min = new Vec3d(region.Position.X, -100, region.Position.Y), Max = new Vec3d(region.End.X, 2000, region.End.Y) };

        // Terrain: the baked tiles, referenced in place.
        string rel = Path.GetRelativePath(outDir, worldDir).Replace('\\', '/');
        f.Terrain = new TerrainSpec
        {
            Origin = [-world.Half, -world.Half], Samples = world.TileSamples, Spacing = world.Spacing,
            TilesX = world.TilesPerSide, TilesZ = world.TilesPerSide,
            Encoding = new HeightEncoding { Type = "uint16-le", Min = recipe.Min, Step = recipe.Step },
            Height = $"{rel}/tiles/h_{{x}}_{{z}}.r16", Water = $"{rel}/tiles/w_{{x}}_{{z}}.r16",
        };

        // Only the world's own clearings (landmarks, the garrison): this run's mission camp, landing zone and the
        // player's home base are gameplay state, and would make each export differ. Placing again is deterministic.
        TreeScatter.Clearings.Clear();
        Landmarks.Place(world, towns);
        Garrison.Place(world, towns);

        // Trees
        foreach (var (asset, name, file, pool, box) in trees.KindsForExport())
            w.AddAsset(new AssetDef
            {
                Id = asset, Name = name, Category = $"trees/{pool}", File = file.Length > 0 ? Relative(outDir, file) : null,
                EnginePath = file, Bounds = ToBounds(box),
            });
        w.NameLayer("trees", "Trees");
        int treeCount = 0;
        foreach (var (id, layer, asset, xf) in trees.TreesIn(region.Position, region.End))
        {
            var x = BadWorldLink.ToXform(xf);
            w.Add("trees", new Placement { Id = id, Asset = asset, Xform = x, Tags = [layer] });
            treeCount++;
        }

        // Landmarks: built from code, so each is exported as its own GLB.
        w.NameLayer("landmarks", "Landmarks");
        var builder = new Landmarks { World = world, Towns = towns, Viewer = new Node3D() };
        main.AddChild(builder);
        Directory.CreateDirectory(Path.Combine(w.StagingFolder, "meshes"));
        int landmarkCount = 0;
        foreach (var s in Landmarks.Spots)
        {
            if (!region.HasPoint(new Vector2(s.At.X, s.At.Z))) continue;
            string file = $"meshes/landmark_{s.Id}.glb";
            var node = builder.BuildForExport(s);
            builder.AddChild(node);
            var bounds = PlacedObjects.Bounds(node);
            bool written = WriteGlb(node, Path.Combine(w.StagingFolder, file));
            node.QueueFree();
            w.AddAsset(new AssetDef
            {
                Id = Landmarks.AssetId(s), Name = s.Name, Category = "landmarks", File = written ? file : null,
                Placeable = false, Bounds = bounds is { } b ? ToBounds(b) : null,
            });
            w.Add("landmarks", new Placement
            {
                Id = BadWorldLink.LandmarkId(s.Id), Asset = Landmarks.AssetId(s), Name = s.Name, Tags = [s.Kind.ToString().ToLowerInvariant()],
                Xform = BadWorldLink.ToXform(new Transform3D(new Basis(Vector3.Up, s.Yaw), s.At)),
            });
            landmarkCount++;
        }
        builder.QueueFree();

        // Props Tom can place.
        foreach (var (asset, path) in BadWorldLink.Props())
        {
            Aabb? box = null;
            if (ResourceLoader.Load<PackedScene>(path)?.Instantiate<Node3D>() is { } inst) { box = PlacedObjects.Bounds(inst); inst.Free(); }
            w.AddAsset(new AssetDef
            {
                Id = asset, Name = Path.GetFileNameWithoutExtension(path).Replace('_', ' '), Category = "props",
                File = Relative(outDir, path), EnginePath = path, Bounds = box is { } b ? ToBounds(b) : null,
            });
        }

        // Rivers and roads (whole world: they're cheap and show where you are).
        int r = 0;
        foreach (var line in RiverRibbons.Lines)
            w.AddSpline(new Spline
            {
                Id = $"deadrecon:river/{r++}", Kind = "river",
                Points = Enumerable.Range(0, line.X.Length).Select(k => new Vec3d(line.X[k], line.S[k], line.Z[k])).ToList(),
                Widths = line.W.ToList(),
            });
        int rd = 0;
        foreach (var road in towns.Roads)
            w.AddSpline(new Spline
            {
                Id = $"deadrecon:road/{rd++}", Kind = road.Kind == "" ? "road" : $"road/{road.Kind}",
                Points = road.Points.Select(p => new Vec3d(p.X, p.Y, p.Z)).ToList(),
                Widths = road.Points.Select(_ => road.Width).ToList(),
            });

        w.Save();
        GD.Print($"[badworld] exported {treeCount:N0} trees, {landmarkCount} landmarks, {f.Assets.Count} assets, {r} rivers, {rd} roads " +
                 $"for region {region.Position} .. {region.End} to {outDir} in {clock.Elapsed.TotalSeconds:0.0} s");
    }

    /// <summary>x0,z0,x1,z1 in metres; default: 1.5 km around the origin.</summary>
    private static Rect2 ParseRegion(string arg, BakedWorld world)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var v = arg.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(p => float.Parse(p, inv)).ToArray();
        if (v.Length != 4) v = [-750, -750, 750, 750];
        float h = world.Half;
        var min = new Vector2(Math.Clamp(Math.Min(v[0], v[2]), -h, h), Math.Clamp(Math.Min(v[1], v[3]), -h, h));
        var max = new Vector2(Math.Clamp(Math.Max(v[0], v[2]), -h, h), Math.Clamp(Math.Max(v[1], v[3]), -h, h));
        return new Rect2(min, max - min);
    }

    private sealed record WorldInfo(string? Seed, double Min, double Step);

    private static WorldInfo ReadWorldJson(string dir)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "world.json")));
        var root = doc.RootElement;
        var enc = root.GetProperty("encoding");
        string? seed = root.TryGetProperty("recipe", out var rec) && rec.TryGetProperty("Seed", out var sd) ? sd.ToString() : null;
        return new WorldInfo(seed, enc.GetProperty("min").GetDouble(), enc.GetProperty("step").GetDouble());
    }

    private static string? GitCommit()
    {
        try
        {
            var output = new Godot.Collections.Array();
            int code = OS.Execute("git", ["-C", ProjectSettings.GlobalizePath("res://"), "rev-parse", "--short", "HEAD"], output);
            return code == 0 && output.Count > 0 ? output[0].AsString().Trim() : null;
        }
        catch (Exception) { return null; }
    }

    private static string Relative(string from, string resPath) =>
        Path.GetRelativePath(from, ProjectSettings.GlobalizePath(resPath)).Replace('\\', '/');

    private static Bounds ToBounds(Aabb b) => new()
    {
        Min = new Vec3d(b.Position.X, b.Position.Y, b.Position.Z),
        Max = new Vec3d(b.End.X, b.End.Y, b.End.Z),
    };

    /// <summary>Write a node's meshes to a GLB (collision bodies left out: BadWORLD only draws).</summary>
    private static bool WriteGlb(Node3D node, string path)
    {
        foreach (var body in node.FindChildren("*", nameof(CollisionObject3D), true, false).ToList())
        {
            body.GetParent().RemoveChild(body);
            body.Free();
        }
        var doc = new GltfDocument();
        var state = new GltfState();
        if (doc.AppendFromScene(node, state) != Error.Ok) { GD.PushWarning($"[badworld] couldn't convert {node.Name} to glTF"); return false; }
        if (doc.WriteToFilesystem(state, path) != Error.Ok) { GD.PushWarning($"[badworld] couldn't write {path}"); return false; }
        return true;
    }
}
