using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using BadWorld.Bridge;
using BadWorld.Godot;
using DeadRecon.World;
using Godot;

namespace DeadRecon.BadWorld;

/// <summary>
/// <c>--badworld-export=&lt;dir&gt; [--badworld-region=x0,z0,x1,z1]</c>: write DeadRecon's generated world as a
/// BadWORLD foundation (with the kit's <see cref="BadWorldExporter"/>) and quit:
/// the baked terrain tiles (referenced in place), trees in the region, landmarks (built, written as GLB), rivers,
/// roads, and the props Tom can place.
/// </summary>
public static class BadWorldExport
{
    public static void Run(BadWorldExporter export, Node main, BakedWorld world, Settlements towns, TreeScatter trees, string worldDir)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(worldDir, "world.json")));
        var root = doc.RootElement;
        var enc = root.GetProperty("encoding");
        string? seed = root.TryGetProperty("recipe", out var rec) && rec.TryGetProperty("Seed", out var sd) ? sd.ToString() : null;

        export.Begin(BadWorldLink.Game, world.Name, seed, new Rect2(-750, -750, 1500, 1500),
            note: "DeadRecon coordinates: the baked region centred on the origin, +X east, +Z south, Y up, metres.", north: "-Z");

        // Terrain: the baked tiles, referenced where they are.
        string rel = Path.GetRelativePath(export.OutputFolder, worldDir).Replace('\\', '/');
        export.TerrainFiles(new TerrainSpec
        {
            Origin = [-world.Half, -world.Half], Samples = world.TileSamples, Spacing = world.Spacing,
            TilesX = world.TilesPerSide, TilesZ = world.TilesPerSide,
            Encoding = new HeightEncoding { Type = "uint16-le", Min = enc.GetProperty("min").GetDouble(), Step = enc.GetProperty("step").GetDouble() },
            Height = $"{rel}/tiles/h_{{x}}_{{z}}.r16", Water = $"{rel}/tiles/w_{{x}}_{{z}}.r16",
        });

        // Only the world's own clearings (landmarks, the garrison): this run's mission camp, landing zone and the
        // player's home base are gameplay state, and would make each export differ. Placing again is deterministic.
        TreeScatter.Clearings.Clear();
        Landmarks.Place(world, towns);
        Garrison.Place(world, towns);

        foreach (var (asset, name, file, pool, box) in trees.KindsForExport())
        {
            if (file.Length > 0) export.SceneAsset(asset, name, $"trees/{pool}", file);
            else export.Writer.AddAsset(new AssetDef { Id = asset, Name = name, Category = $"trees/{pool}", Bounds = BadWorldGodot.ToBounds(box) });
        }
        export.Writer.NameLayer("trees", "Trees");
        foreach (var (id, layer, asset, xf) in trees.TreesIn(export.Region.Position, export.Region.End))
            export.Add("trees", id, asset, xf, null, layer);

        // Landmarks: built from code, each exported as its own model.
        export.Writer.NameLayer("landmarks", "Landmarks");
        var builder = new Landmarks { World = world, Towns = towns, Viewer = new Node3D() };
        main.AddChild(builder);
        foreach (var s in Landmarks.Spots.Where(s => export.InRegion(s.At.X, s.At.Z)))
        {
            var node = builder.BuildForExport(s);
            builder.AddChild(node);
            export.NodeAsset(Landmarks.AssetId(s), s.Name, "landmarks", node, placeable: false);
            // Landmarks keep only a heading (Spot.Yaw) and follow the ground: they can't be tilted.
            export.AddLocked("landmarks", BadWorldLink.LandmarkId(s.Id), Landmarks.AssetId(s),
                BadWorldGodot.Placed(s.At, s.Yaw), s.Name, [Placement.LockTilt, Placement.LockHeight], s.Kind.ToString().ToLowerInvariant());
        }
        builder.QueueFree();

        // Villages and checkpoints: built as in the game, each one model. View-only for now: a village is laid out
        // by one random sequence (moving or removing a house would reshuffle the rest), and its fields, roads and
        // tree clearings belong to the settle pass, so they're locked against every edit.
        export.Writer.NameLayer("villages", "Villages");
        var villages = new Villages { World = world, Towns = towns, Viewer = new Node3D() };
        main.AddChild(villages);
        string[] all = [Placement.LockMove, Placement.LockDelete, Placement.LockReplace];
        export.Writer.NameLayer("houses", "Houses");
        foreach (var site in towns.Sites.Where(s => export.InRegion(s.Centre.X, s.Centre.Z)))
        {
            // The village without its houses (plaza, well, stalls, fields) stays locked; each house is its own
            // object Tom can delete, move, turn or swap for a prop (Villages builds every house from its own
            // random draws, so changing one leaves the rest as they were).
            var houses = new List<(int Index, Vector3 At, float Yaw, Node3D Model)>();
            var node = BadWorldExporter.ForGltf(villages.BuildForExport(site, out var origin, houses));
            string id = BadWorldLink.VillageId(site.Index);
            export.NodeAsset(id, site.Name, site.Kind == "outpost" ? "checkpoints" : "villages", node, placeable: false);
            export.AddLocked("villages", id, id, BadWorldGodot.Placed(origin, 0), site.Name, all, site.Kind);
            foreach (var (index, at, yaw, model) in houses)
            {
                string asset = BadWorldLink.HouseAsset(site.Index, index);
                export.NodeAsset(asset, $"{site.Name} house {index + 1}", "houses", BadWorldExporter.ForGltf(model), placeable: false);
                // A house is built from a heading (stilts and stairs stand on the ground): no tilting.
                export.AddLocked("houses", BadWorldLink.HouseId(site.Index, index), asset, BadWorldGodot.Placed(at, yaw), $"{site.Name} house {index + 1}", [Placement.LockTilt, Placement.LockHeight], site.Kind);
            }
        }
        villages.QueueFree();

        foreach (var (asset, path) in BadWorldLink.Props())
            export.SceneAsset(asset, Path.GetFileNameWithoutExtension(path).Replace('_', ' '), "props", path);

        int r = 0;
        foreach (var line in RiverRibbons.Lines)
            export.Spline($"{BadWorldLink.Game}:river/{r++}", "river",
                Enumerable.Range(0, line.X.Length).Select(k => new Vector3(line.X[k], line.S[k], line.Z[k])), line.W);
        int rd = 0;
        foreach (var road in towns.Roads)
            export.Spline($"{BadWorldLink.Game}:road/{rd++}", road.Kind == "" ? "road" : $"road/{road.Kind}",
                road.Points, road.Points.Select(_ => road.Width));

        export.Save();
    }
}
