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
        foreach (var s in Landmarks.Spots.Where(s => new Vector2(s.At.X - x, s.At.Z - z).Length() < 600))
            GD.Print($"[badworldtest] landmark {s.Id} at {s.At.X:0.0},{s.At.Y:0.0},{s.At.Z:0.0} yaw {Mathf.RadToDeg(s.Yaw):0}°");
        main.GetTree().Quit(conflicts == 0 ? 0 : 1);
    }
}
