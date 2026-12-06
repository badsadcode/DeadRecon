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
        // (The grid comes from BadWorldLink.TerrainGrid, which the game also uses to apply Tom's sculpting.)
        var grid = BadWorldLink.TerrainGrid(world);
        export.TerrainFiles(new TerrainSpec
        {
            Origin = grid.Origin, Samples = grid.Samples, Spacing = grid.Spacing, TilesX = grid.TilesX, TilesZ = grid.TilesZ,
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
            // Landmarks keep only a heading (Spot.Yaw): they can't be tilted. They're built at their own size: no
            // scaling. Height is Tom's (Spot.Lift: built that far above the ground).
            export.AddLocked("landmarks", BadWorldLink.LandmarkId(s.Id), Landmarks.AssetId(s),
                BadWorldGodot.Placed(s.At, s.Yaw), s.Name, [Placement.LockTilt, Placement.LockScale], s.Kind.ToString().ToLowerInvariant());
        }
        builder.QueueFree();

        // Villages and checkpoints: built as in the game, each one model. View-only for now: a village is laid out
        // by one random sequence (moving or removing a house would reshuffle the rest), and its fields, roads and
        // tree clearings belong to the settle pass, so they're locked against every edit.
        export.Writer.NameLayer("villages", "Villages");
        var villages = new Villages { World = world, Towns = towns, Viewer = new Node3D() };
        main.AddChild(villages);
        string[] all = [Placement.LockMove, Placement.LockDelete, Placement.LockReplace, Placement.LockTilt, Placement.LockScale];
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
                // A house is built from a heading: no tilting; and at its own size: no scaling. Height is Tom's
                // (Villages builds a changed house as if the ground under it were at his height).
                export.AddLocked("houses", BadWorldLink.HouseId(site.Index, index), asset, BadWorldGodot.Placed(at, yaw), $"{site.Name} house {index + 1}", [Placement.LockTilt, Placement.LockScale], site.Kind);
            }
        }
        villages.QueueFree();

        Markers(export, main, world, towns);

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

        // The game adds Tom's height changes to the ground at load (BadWorldLink.ApplyHeights): he can sculpt.
        export.AppliesHeightEdits = true;
        export.Save();
    }

    /// <summary>
    /// Gameplay markers: where villagers live and work, guard posts (checkpoints, the garrison's towers, gates,
    /// officer and yard, soldiers resting at landmarks) and patrol routes, each as the game generates it.
    /// </summary>
    private static void Markers(BadWorldExporter export, Node main, BakedWorld world, Settlements towns)
    {
        // Markers are spots: a heading at most (no tilt) and no size (no scale). Height is Tom's when he moves one.
        string[] noTilt = [Placement.LockTilt, Placement.LockScale];
        export.Writer.NameLayer("villagers", "Villagers");
        export.Writer.NameLayer("guards", "Guard posts");
        export.Writer.NameLayer("patrols", "Patrol routes");

        // Villagers: the village's own plan (VillageLife.Residents), from the layout the game builds.
        var faces = DeadRecon.AI.SoldierBody.Catalogue("res://assets/villagers/blocky");
        bool headman = faces.Any(f => f.Contains("headman"));
        int faceCount = faces.Count(f => !f.Contains("headman"));
        var villages = new Villages { World = world, Towns = towns, Viewer = new Node3D() };
        main.AddChild(villages);
        foreach (var site in towns.Sites.Where(s => s.Kind != "outpost" && export.InRegion(s.Centre.X, s.Centre.Z)))
        {
            var layout = villages.ExportLayout(site);
            var fields = towns.Fields.FindAll(f => f.Site == site.Index);
            foreach (var r in DeadRecon.People.VillageLife.Residents(site, layout, fields, headman, System.Math.Max(1, faceCount), world))
                export.AddMarker("villagers", BadWorldLink.VillagerId(site.Index, r.Index), BadWorldLink.Villager.Id, BadWorldLink.At(r.HomeAt(layout)),
                    BadWorldLink.Props(("role", DeadRecon.People.VillageLife.RoleName(r.Role))), [r.WorkAt], $"{site.Name}: {DeadRecon.People.VillageLife.RoleName(r.Role)} {r.Index + 1}", noTilt);
        }
        villages.QueueFree();

        // Checkpoints: one post each, its men at full strength.
        foreach (var site in towns.Sites.Where(s => s.Kind == "outpost"))
        {
            var (at, men) = DeadRecon.AI.Patrols.CheckpointPost(site, world);
            export.AddMarker("guards", BadWorldLink.CheckpointPostId(site.Index), BadWorldLink.GuardPost.Id, BadWorldLink.At(at),
                BadWorldLink.Props(("men", men), ("sentry", true), ("wander", 14f)), null, $"{site.Name} checkpoint", noTilt);
        }
        // The garrison's posts.
        if (Garrison.Site is { } gs)
        {
            var g = new Garrison { World = world };
            foreach (var (post, at, sentry, role, men, wander) in g.Posts())
                export.AddMarker("guards", BadWorldLink.GarrisonPostId(post), BadWorldLink.GuardPost.Id, BadWorldLink.At(at, gs.Yaw),
                    BadWorldLink.Props(("men", men), ("sentry", sentry), ("wander", wander)), null, $"{gs.Name}: {post}", noTilt);
            g.Free();
        }
        // Soldiers resting at landmarks (they turn up some of the time).
        foreach (var s in Landmarks.Spots.Where(s => Landmarks.SoldiersRest(s.Kind)))
            export.AddMarker("guards", BadWorldLink.LandmarkPostId(s.Id), BadWorldLink.GuardPost.Id, BadWorldLink.At(s.At, s.Yaw),
                BadWorldLink.Props(("men", 3), ("sentry", false), ("wander", 7f)), null, $"{s.Name}: soldiers resting", noTilt);
        // Patrol routes: one per long road.
        foreach (var (road, points) in DeadRecon.AI.Patrols.RoadRoutes(towns))
            export.AddMarker("patrols", BadWorldLink.PatrolRouteId(road), BadWorldLink.Patrol.Id, BadWorldLink.At(points[0]),
                BadWorldLink.Props(("men", 0), ("vehicle", "any")), points, $"Road {road} patrol", noTilt);
    }
}
