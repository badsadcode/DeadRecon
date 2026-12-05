// BadWORLD Godot kit (see BadWorldGodot.cs).
#nullable enable   // games may compile this with nullable references off
using System.Linq;
using BadWorld.Bridge;
using Godot;

namespace BadWorld.Godot;

/// <summary>Prints which of Tom's changes this run applied: for a game's test mode (e.g. <c>--badworldtest</c>).</summary>
public static class BadWorldReport
{
    /// <returns>Number of conflicts (0 = everything that came up was applied cleanly).</returns>
    public static int Print(BadWorldPlaced? placed = null)
    {
        var set = BadWorldOverrides.Set;
        GD.Print($"[badworldtest] {BadWorldOverrides.Path}: {set.Overrides.Changes.Count} changes, {set.Placed.Count} placed, {set.Notes.Count} notes");
        foreach (var (id, outcome) in BadWorldOverrides.Applied.OrderBy(k => k.Key)) GD.Print($"[badworldtest] applied {outcome}: {id}");
        foreach (var c in set.Overrides.Changes.Where(c => !BadWorldOverrides.Applied.ContainsKey(c.Id) && set.Conflicts.All(k => k.Id != c.Id)))
            GD.Print($"[badworldtest] not generated this run (outside the streamed area?): {c.Id}");
        foreach (var c in set.Conflicts) GD.Print($"[badworldtest] CONFLICT {c.Id}: {c.Reason}");
        foreach (var n in placed?.GetChildren().OfType<Node3D>() ?? Enumerable.Empty<Node3D>())
            GD.Print($"[badworldtest] placed {n.Name} at {n.GlobalPosition.X:0.0}, {n.GlobalPosition.Y:0.0}, {n.GlobalPosition.Z:0.0}");
        return set.Conflicts.Count;
    }
}
