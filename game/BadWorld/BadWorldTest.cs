using System.Linq;
using System.Threading.Tasks;
using BadWorld.Bridge;
using DeadRecon.World;
using Godot;

namespace DeadRecon.BadWorld;

/// <summary>
/// <c>--badworldtest=x,z</c>: stand at (x, z), let the world stream in, then print which of Tom's BadWORLD changes
/// were applied, the conflicts, the landmarks and the placed objects, and quit (exit code 1 if a change conflicted).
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
        var set = BadWorldLink.Set;
        GD.Print($"[badworldtest] overrides: {set.Overrides.Changes.Count} changes, {set.Placed.Count} placed, {set.Notes.Count} notes");
        foreach (var (id, outcome) in BadWorldLink.Applied.OrderBy(k => k.Key)) GD.Print($"[badworldtest] applied {outcome}: {id}");
        foreach (var c in set.Changes().Where(c => !BadWorldLink.Applied.ContainsKey(c.Id)))
            GD.Print($"[badworldtest] not seen this run (outside the planted area?): {c.Id}");
        foreach (var c in set.Conflicts) GD.Print($"[badworldtest] CONFLICT {c.Id}: {c.Reason}");
        foreach (var s in Landmarks.Spots.Where(s => new Vector2(s.At.X - x, s.At.Z - z).Length() < 600))
            GD.Print($"[badworldtest] landmark {s.Id} at {s.At.X:0.0},{s.At.Y:0.0},{s.At.Z:0.0} yaw {Mathf.RadToDeg(s.Yaw):0}°");
        var placed = main.GetChildren().OfType<PlacedObjects>().FirstOrDefault();
        foreach (var n in placed?.GetChildren().OfType<Node3D>() ?? [])
            GD.Print($"[badworldtest] placed {n.Name} at {n.GlobalPosition.X:0.0},{n.GlobalPosition.Y:0.0},{n.GlobalPosition.Z:0.0}");
        main.GetTree().Quit(set.Conflicts.Count == 0 ? 0 : 1);
    }

    private static System.Collections.Generic.IEnumerable<ObjectChange> Changes(this OverrideSet set) => set.Overrides.Changes;
}
