using System;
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
        // Collision on the nearest object Tom placed by hand: a ray down onto it, and rays across it at knee, waist and
        // head height (a box blocks them all; a frame of posts, or a tent's open door, lets some through).
        if (BadWorldOverrides.Set.Placed.Where(pl => !BadWorldMarkers.IsMarker(pl.Asset))
                .OrderBy(pl => new Vector2((float)pl.Xform.Position.X - x, (float)pl.Xform.Position.Z - z).Length()).FirstOrDefault() is { } near)
        {
            await main.ToSignal(main.GetTree(), SceneTree.SignalName.PhysicsFrame);
            var space = ((Node3D)main.GetChildren().OfType<BadWorldPlaced>().First()).GetWorld3D().DirectSpaceState;
            var o0 = BadWorldGodot.ToGodot(near.Xform).Origin;
            string Ray(Vector3 a, Vector3 b)
            {
                var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(a, b));
                return hit.Count == 0 ? "through" : $"hit at {((Vector3)hit["position"]).DistanceTo(a):0.00} m";
            }
            var def_ = BadWorldOverrides.Set.Overrides.Assets.Find(a => a.Id == near.Asset);
            string asset = def_?.Collision ?? "(default box)";
            // Sized by the model's bounds times Tom's scale: the ray across runs from just outside it to just outside the other side.
            float sc = (float)near.Xform.Scale.X;
            float top = def_?.Bounds is { } bb ? (float)bb.Max.Y * sc : 3, half = def_?.Bounds is { } b2 ? (float)Math.Max(b2.Max.X, -b2.Min.X) * sc + 2 : 4;
            string down = Ray(o0 + Vector3.Up * (top + 8), o0 - Vector3.Up);
            GD.Print($"[badworldtest] collision of {near.Id} ({asset}, scale {sc:0.00}): model top expected {top:0.00} m up; down onto it {down} (from {top + 8:0.0} m up); " +
                     $"across at 0.5 m {Ray(o0 + new Vector3(half, .5f, 0), o0 + new Vector3(-half, .5f, 0))}, at 1.0 m {Ray(o0 + new Vector3(half, 1, 0), o0 + new Vector3(-half, 1, 0))}, " +
                     $"at 1.6 m {Ray(o0 + new Vector3(half, 1.6f, 0), o0 + new Vector3(-half, 1.6f, 0))} (ray {2 * half:0.0} m long)");
        }

        // --badworldshot=<png>: a picture of the nearest object Tom placed by hand or changed, from about 13 m away (to see it stands right).
        if (OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--badworldshot="))?.Split('=', 2)[1] is { Length: > 0 } shot
            && BadWorldOverrides.Set.Placed.Where(pl => !BadWorldMarkers.IsMarker(pl.Asset)).Select(pl => BadWorldGodot.ToGodot(pl.Xform).Origin)
                .Concat(BadWorldOverrides.Set.Overrides.Changes.Where(c => c.Set != null).Select(c => BadWorldGodot.ToGodot(c.Set!.Xform).Origin))   // (or the nearest object he changed)
                .OrderBy(q => new Vector2(q.X - x, q.Z - z).Length()).Cast<Vector3?>().FirstOrDefault() is { } target)
        {
            var cam = main.GetViewport().GetCamera3D();
            float far = 9 * (float)Math.Max(1, BadWorldOverrides.Set.Placed.Where(pl => !BadWorldMarkers.IsMarker(pl.Asset)).Select(pl => pl.Xform.Scale.X).DefaultIfEmpty(1).Max());
            var eye = target + new Vector3(far, far / 2, far);
            eye.Y = MathF.Max(eye.Y, world.HeightAt(eye.X, eye.Z) + 1.7f);
            walker.GlobalPosition = eye - Vector3.Up * 1.6f;
            if (walker is DeadRecon.Player.Walker w) { w.SetFlying(true); var d = target + Vector3.Up - (eye); w.Look(Mathf.RadToDeg(MathF.Atan2(-d.X, -d.Z)), Mathf.RadToDeg(MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()))); }
            for (int f = 0; f < 90; f++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
            await main.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            main.GetViewport().GetTexture().GetImage().SavePng(shot);
            GD.Print($"[badworldtest] picture of the placed object at {target.X:0.0},{target.Y:0.0},{target.Z:0.0} (ground there {world.HeightAt(target.X, target.Z):0.0}): {shot}");
            // ...and one from the ground beside it (to see what it stands on, or doesn't).
            var side = target + new Vector3(far * 1.4f, 0, 0);
            side.Y = world.HeightAt(side.X, side.Z) + .2f;
            walker.GlobalPosition = side;
            if (walker is DeadRecon.Player.Walker w2) { w2.SetFlying(true); var d2 = target + Vector3.Up * 2 - (side + Vector3.Up * 1.6f); w2.Look(Mathf.RadToDeg(MathF.Atan2(-d2.X, -d2.Z)), Mathf.RadToDeg(MathF.Atan2(d2.Y, new Vector2(d2.X, d2.Z).Length()))); }
            for (int f = 0; f < 60; f++) await main.ToSignal(main.GetTree(), SceneTree.SignalName.ProcessFrame);
            await main.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            main.GetViewport().GetTexture().GetImage().SavePng(shot.Replace(".png", "_side.png"));
        }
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
            foreach (var d in with.Where(d => !without.Exists(e => Same(d, e))))
                GD.Print($"[badworldtest]   changed house door at {d.X:0.0},{d.Y:0.00},{d.Z:0.0}: {d.Y - world.HeightAt(d.X, d.Z):+0.00;-0.00;0.00} m above the ground there");
        }
        foreach (var s in Landmarks.Spots.Where(s => new Vector2(s.At.X - x, s.At.Z - z).Length() < 600))
            GD.Print($"[badworldtest] landmark {s.Id} at {s.At.X:0.0},{s.At.Y:0.0},{s.At.Z:0.0} yaw {Mathf.RadToDeg(s.Yaw):0}°, lifted {s.Lift:+0.00;-0.00;0} m");
        main.GetTree().Quit(conflicts == 0 ? 0 : 1);
    }
}
