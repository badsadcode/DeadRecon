using System.Linq;
using System.Threading.Tasks;
using BadWorld.Godot;
using DeadRecon.World;
using Godot;

namespace DeadRecon.BadWorld;

/// <summary>
/// <c>--badworldtest=x,z</c>: stand at (x, z), let the world stream in, print which of Tom's BadWORLD changes were
/// applied (the kit's <see cref="BadWorldReport"/>) and the landmarks nearby, then quit (exit 1 on conflicts).
/// </summary>
public static class BadWorldTest
{
    public static async Task Run(Node main, Node3D walker, BakedWorld world, string at)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var p = at.Split(',');
        float x = float.Parse(p[0], inv), z = float.Parse(p[1], inv);
        for (int f = 0; f < 5; f++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
        walker.GlobalPosition = new Vector3(x, world.HeightAt(x, z) + 1.8f, z);
        for (int f = 0; f < 240; f++)
        {
            await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
            if (f > 60 && (TreeScatter.Current?.Pending ?? 0) == 0) break;
        }
        int conflicts = BadWorldReport.Print(main.GetChildren().OfType<BadWorldPlaced>().FirstOrDefault());
        // Sculpting: the ground here (with Tom's height changes, if any) and how much they add.
        var heights = BadWorldOverrides.HeightsFor(global::BadWorld.Bridge.HeightEdits.GridOf(BadWorldLink.TerrainGrid(world)));
        GD.Print($"[badworldtest] ground at {x:0},{z:0}: {world.HeightAt(x, z):0.00} m (sculpting adds {heights?.At(x, z) ?? 0:+0.00;-0.00;0} m)");

        // Markers (before the village check below, which reloads the overrides): soldiers standing at each guard post Tom changed or placed, and who lives in the nearest village.
        var guards = main.GetChildren().OfType<DeadRecon.AI.Guard>().ToList();
        void Post(string id, global::BadWorld.Bridge.Xform at)
        {

            var p0 = BadWorldGodot.ToGodot(at).Origin;
            int near = guards.Count(g => new Vector2(g.GlobalPosition.X - p0.X, g.GlobalPosition.Z - p0.Z).Length() < 16);
            GD.Print($"[badworldtest] guard post {id}: {near} soldiers within 16 m of {p0.X:0},{p0.Z:0}");
        }
        foreach (var c in BadWorldOverrides.Set.Overrides.Changes.Where(c => c.Id.Contains("/post") || c.Id.EndsWith("/rest")))
            if (BadWorldOverrides.Applied.ContainsKey(c.Id) && c.Set is { } set) Post(c.Id, set.Xform);
        foreach (var pl in BadWorldOverrides.Set.Placed.Where(pl => pl.Asset == BadWorldLink.GuardPost.Id)) Post(pl.Id, pl.Xform);
        if (main.GetChildren().OfType<DeadRecon.People.VillageLife>().FirstOrDefault() is { } life && Settlements.Current is { } t2
            && t2.Sites.Where(s => s.Kind != "outpost").OrderBy(s => new Vector2(s.Centre.X - x, s.Centre.Z - z).Length()).FirstOrDefault() is { } home)
            GD.Print($"[badworldtest] {home.Name} people: {string.Join(", ", life.PeopleOf(home.Index).Select(v => $"{v.Name} {v.Job}"))}");
        // Villages: Tom's house changes must touch only those houses. Build the nearest village with the changes and
        // without, and compare every house door.
        if (main.GetChildren().OfType<Villages>().FirstOrDefault() is { } villages && Settlements.Current is { } towns
            && towns.Sites.Where(s => s.Kind != "outpost").OrderBy(s => new Vector2(s.Centre.X - x, s.Centre.Z - z).Length()).FirstOrDefault() is { } site)
        {
            var with = villages.DoorsOf(site);
            string path = BadWorldOverrides.Path!;
            BadWorldOverrides.Disable();
            var without = villages.DoorsOf(site);
            BadWorldOverrides.Load(path);
            bool Same(Vector3 a, Vector3 b) => a.DistanceTo(b) < .01f;
            int gone = without.Count(d => !with.Exists(e => Same(d, e))), added = with.Count(d => !without.Exists(e => Same(d, e)));
            GD.Print($"[badworldtest] village {site.Name}: {without.Count} house doors as generated, {with.Count} with changes; " +
                     $"{without.Count - gone} unchanged, {gone} gone or moved, {added} new (moved)");
        }
        foreach (var s in Landmarks.Spots.Where(s => new Vector2(s.At.X - x, s.At.Z - z).Length() < 600))
            GD.Print($"[badworldtest] landmark {s.Id} at {s.At.X:0.0},{s.At.Y:0.0},{s.At.Z:0.0} yaw {Mathf.RadToDeg(s.Yaw):0}°");
        main.GetTree().Quit(conflicts == 0 ? 0 : 1);
    }
}
