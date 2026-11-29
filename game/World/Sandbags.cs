using System;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// Tom's sandbag runs (res://assets/props/sandbags/sandbags_01..03.glb: three bags high, about 0.4 m, roughly 2 m long; 01 rough and
/// straight, 02 neat and straight, 03 curved). <see cref="Run"/> lays them along a line, following the ground, as many
/// runs high as you ask (two make a waist-high wall), with a random variant per section, sometimes turned round, and
/// a collision box per section. Missing files: <see cref="Available"/> is false and callers keep their old boxes.
/// </summary>
public static class Sandbags
{
    private static readonly string[] Files = { "res://assets/props/sandbags/sandbags_01.glb", "res://assets/props/sandbags/sandbags_02.glb", "res://assets/props/sandbags/sandbags_03.glb" };
    private static PackedScene?[]? _scenes;
    private static Aabb[] _boxes = Array.Empty<Aabb>();

    /// <summary>One run's height (the models are a little over 0.39 m).</summary>
    public const float RowHeight = .39f;

    public static bool Available => Load() && _scenes![0] != null && _scenes[1] != null;

    private static bool Load()
    {
        if (_scenes != null) return true;
        _scenes = new PackedScene?[Files.Length];
        _boxes = new Aabb[Files.Length];
        for (int i = 0; i < Files.Length; i++)
        {
            if (!ResourceLoader.Exists(Files[i])) continue;
            _scenes[i] = ResourceLoader.Load<PackedScene>(Files[i]);
            var probe = _scenes[i]!.Instantiate<Node3D>();
            _boxes[i] = DeadRecon.Gear.RifleBuilder.Bounds(probe);   // (the meshes sit off the file's origin: measured, then re-centred)
            probe.Free();
        }
        return true;
    }

    /// <summary>One section, re-centred: the bottom centre of its bags at the origin, running along local X.</summary>
    public static Node3D Section(int variant, out float length)
    {
        Load();
        int v = Math.Clamp(variant, 0, Files.Length - 1);
        if (_scenes![v] == null) v = 0;
        var box = _boxes[v];
        var holder = new Node3D { Name = $"Sandbags{v + 1}" };
        var model = _scenes[v]!.Instantiate<Node3D>();
        model.Position = -new Vector3(box.GetCenter().X, box.Position.Y, box.GetCenter().Z);
        holder.AddChild(model);
        length = box.Size.X;
        return holder;
    }

    /// <summary>Sandbags from <paramref name="a"/> to <paramref name="b"/> (world or parent space, whatever
    /// <paramref name="ground"/> answers in), <paramref name="rows"/> runs high. Sections are stretched a little
    /// (within 15%) so they meet the ends exactly. Collision boxes go on <paramref name="body"/> if given.
    /// <paramref name="curved"/>: use the curved run too (rings and corners).</summary>
    public static void Run(Node3D parent, Vector3 a, Vector3 b, int rows, Func<float, float, float> ground, ulong seed, StaticBody3D? body = null, bool curved = false)
    {
        if (!Available) return;
        var rng = new RandomNumberGenerator { Seed = seed };
        var flat = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        float total = flat.Length();
        if (total < .2f) return;
        var dir = flat / total;
        float yaw = MathF.Atan2(-dir.Z, dir.X);   // local +X along the run
        int n = Math.Max(1, (int)MathF.Round(total / 2.1f));
        float each = total / n;
        for (int row = 0; row < rows; row++)
            for (int i = 0; i < n; i++)
            {
                int pick = curved && rng.Randf() < .3f && _scenes![2] != null ? 2 : rng.RandiRange(0, 1);
                var section = Section(pick, out float length);
                var mid = a + dir * (each * (i + .5f));
                float flip = rng.Randf() < .5f ? MathF.PI : 0;
                section.Rotation = new Vector3(0, yaw + flip + rng.RandfRange(-.03f, .03f), 0);
                section.Scale = new Vector3(Math.Clamp(each / Math.Max(.5f, length), .85f, 1.15f), 1, 1);
                // Each section sits on the ground under its middle (the upper row on the one below).
                section.Position = new Vector3(mid.X, ground(mid.X, mid.Z) + row * RowHeight - .02f, mid.Z);
                parent.AddChild(section);
                if (body != null && row == 0)
                {
                    var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(each, RowHeight * rows, .38f) } };
                    body.AddChild(shape);
                    shape.Transform = new Transform3D(new Basis(Vector3.Up, yaw), section.Position + Vector3.Up * (RowHeight * rows / 2));
                }
            }
    }

    /// <summary>Tint for blueprints: every mesh gets its own see-through copy of its material.</summary>
    public static void Ghost(Node3D root, Func<StandardMaterial3D> make)
    {
        foreach (var mi in DeadRecon.Gear.RifleBuilder.FindAll<MeshInstance3D>(root)) mi.MaterialOverride = make();
    }
}
