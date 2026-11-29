using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.Base;
using DeadRecon.Player;
using DeadRecon.World;
using Godot;

namespace DeadRecon.Vehicles;

/// <summary>
/// Where the jeeps are: parked at checkpoints (one each) and at some enemy camps; and yours, wherever you left them
/// (saved with home, so a jeep you stole is still there for the next job: every operation reloads the world).
/// </summary>
public static class VehicleSaves
{
    /// <summary>Jeeps you've driven: x, y, z, yaw (from the home save).</summary>
    public static List<float[]> Yours => HomeBase.Saved?.Jeeps ?? _noHome;
    private static readonly List<float[]> _noHome = new();

    /// <summary>A jeep of yours is leaving the scene (reload, quit): remember where it is.</summary>
    public static void Remember(Jeep j)
    {
        var list = Yours;
        // Replace the record nearest to where this one started (one record per jeep), else add.
        var p = j.GlobalPosition;
        list.RemoveAll(r => r.Length > 4 && j.HasMeta("start") && new Vector3(r[0], r[1], r[2]).DistanceTo((Vector3)j.GetMeta("start")) < 3);
        list.Add(new[] { p.X, p.Y, p.Z, j.Rotation.Y, 1 });
        if (list.Count > 4) list.RemoveAt(0);   // you're not running a car park
        HomeBase.SaveNow();
    }

    /// <summary>Put the jeeps in the world: yours, one at each checkpoint (not if one of yours is already near), and
    /// maybe one at the camp.</summary>
    public static void Spawn(Node parent, Walker player, BakedWorld world, TerrainStreamer terrain, Settlements? towns, Vector3? camp, int seed)
    {
        Jeep.All.Clear();
        var rng = new RandomNumberGenerator { Seed = (ulong)seed * 3 + 11 };
        Jeep Make(Vector3 at, float yaw, bool yours)
        {
            var j = new Jeep { Player = player, World = world, Terrain = terrain, Yours = yours };
            parent.AddChild(j);
            at.Y = world.HeightAt(at.X, at.Z) + .6f;
            j.GlobalPosition = at;
            j.Rotation = new Vector3(0, yaw, 0);
            j.SetMeta("start", at);
            return j;
        }
        var mine = Yours.Select(r => Make(new Vector3(r[0], r[1], r[2]), r[3], true)).ToList();
        if (towns != null)
            foreach (var s in towns.Sites.Where(s => s.Kind == "outpost"))
            {
                // On the road, 14 m past the barrier, pointing along it (Godot's vehicles face +Z): jeeps are for roads;
                // parked facing the jungle, it drove straight into the first tree.
                var best = (Road: -1, I: -1, D: float.MaxValue);
                for (int r = 0; r < towns.Roads.Count; r++)
                    for (int i = 1; i < towns.Roads[r].Points.Length - 1; i++)
                    {
                        float d = (towns.Roads[r].Points[i] - s.Centre).LengthSquared();
                        if (d < best.D) best = (r, i, d);
                    }
                if (best.Road < 0) continue;
                var pts = towns.Roads[best.Road].Points;
                int dirSign = rng.Randf() < .5f ? 1 : -1;
                int k = best.I;
                for (int step = 0; step < 40 && k + dirSign > 0 && k + dirSign < pts.Length - 1 && (pts[k] - s.Centre).Length() < 14; step++) k += dirSign;
                var at = pts[k];
                var along = (pts[Math.Clamp(k + dirSign, 0, pts.Length - 1)] - pts[k]) with { Y = 0 };
                float yaw = along.LengthSquared() > .01f ? MathF.Atan2(along.X, along.Z) : 0;
                if (mine.Any(m => m.GlobalPosition.DistanceTo(at) < 40)) continue;
                Make(at, yaw, false);
            }
        if (camp is { } c && rng.Randf() < .5f) Make(c + new Vector3(16, 0, -12), rng.Randf() * Mathf.Tau, false);
        GD.Print($"[jeep] {Jeep.All.Count} jeeps ({mine.Count} yours)");
    }
}
