using System;
using System.Collections.Generic;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// Banks of mist lying in the valleys and on the slopes, the way Tom's photos of the Vietnamese jungle have them:
/// patches, not a veil over everything. The world is cut into 300 m cells; each rolls (by a fixed hash) whether it
/// has a bank, likelier in a valley, less on a slope, rarely a wisp on a ridge. A bank is a few huge soft billboards
/// and a flat sheet (for views from above), drawn with mist.gdshader. How many show depends on the hour (thickest in
/// the morning, some through the day) and the rain; each bank has its own threshold, so they come and go one by one.
/// </summary>
public partial class MistBanks : Node3D
{
    public BakedWorld World = null!;
    public Node3D Viewer = null!;

    private const float Cell = 300;
    private const int Reach = 7;   // cells each way: ~2 km
    private readonly Dictionary<(int, int), Node3D?> _cells = new();
    private ShaderMaterial _bill = null!, _flat = null!;
    private QuadMesh _quad = null!;
    private double _since = 1;

    public static float Amount { get; private set; }
    public static MistBanks? Current { get; private set; }
    public override void _ExitTree() { if (Current == this) Current = null; }

    public override void _Ready()
    {
        Current = this;
        var shader = GD.Load<Shader>("res://game/World/mist.gdshader");
        var noise = new NoiseTexture2D
        {
            Width = 256, Height = 256, Seamless = true, GenerateMipmaps = true,
            Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin, Frequency = .012f, FractalOctaves = 4, Seed = 17 },
        };
        _bill = new ShaderMaterial { Shader = shader };
        _bill.SetShaderParameter("noise_tex", noise);
        _bill.SetShaderParameter("billboard", true);
        _flat = (ShaderMaterial)_bill.Duplicate();
        _flat.SetShaderParameter("billboard", false);
        _quad = new QuadMesh { Size = Vector2.One };
    }

    private static uint Hash(int x, int z, uint salt)
    {
        uint h = (uint)(x * 73856093) ^ (uint)(z * 19349663) ^ salt * 83492791u;
        h ^= h >> 13; h *= 1274126177u; h ^= h >> 16;
        return h;
    }
    private static float Unit(uint h) => (h & 0xFFFFFF) / (float)0x1000000;

    public override void _Process(double delta)
    {
        // Light and amount every frame (cheap), cells once a second.
        var tod = TimeOfDay.Current;
        float hour = tod?.Hour ?? 10, dark = tod?.Darkness ?? 0, rain = Weather.Current?.Intensity ?? 0;
        float morning = Math.Clamp(1 - MathF.Abs(hour - 7) / 3.5f, 0, 1);
        float evening = Math.Clamp(1 - MathF.Abs(hour - 19) / 2.5f, 0, 1) * .7f;
        float baseline = Mathf.Lerp(.35f, .5f, dark);
        Amount = Math.Clamp(Math.Max(baseline, Math.Max(morning, evening)) + .6f * rain, 0, 1);
        var fog = tod?.Environment.FogLightColor ?? new Color(.6f, .66f, .66f);
        var lit = fog.Lerp(new Color(.93f, .95f, .96f), .55f * (1 - dark)) * Mathf.Lerp(.3f, 1f, 1 - dark);
        lit = lit.Lerp(new Color(.6f, .63f, .66f) * Mathf.Lerp(.3f, 1f, 1 - dark), rain * .6f);
        foreach (var m in new[] { _bill, _flat })
        {
            m.SetShaderParameter("tint", new Vector3(lit.R, lit.G, lit.B));
            m.SetShaderParameter("amount", Amount);
        }

        _since += delta;
        if (_since < 1) return;
        _since = 0;
        var p = Viewer.GlobalPosition;
        int cx = (int)MathF.Floor(p.X / Cell), cz = (int)MathF.Floor(p.Z / Cell);
        var keep = new HashSet<(int, int)>();
        for (int dz = -Reach; dz <= Reach; dz++)
            for (int dx = -Reach; dx <= Reach; dx++)
            {
                if (dx * dx + dz * dz > Reach * Reach) continue;
                var key = (cx + dx, cz + dz);
                keep.Add(key);
                if (!_cells.ContainsKey(key)) _cells[key] = Bank(key.Item1, key.Item2);
            }
        var drop = new List<(int, int)>();
        foreach (var (key, node) in _cells) if (!keep.Contains(key)) { node?.QueueFree(); drop.Add(key); }
        foreach (var k in drop) _cells.Remove(k);
        // Each bank shows while the amount is above its own threshold (faded in over a band).
        foreach (var node in _cells.Values)
        {
            if (node == null) continue;
            float t = (float)node.GetMeta("threshold");
            float s = Math.Clamp((Amount - t) / .2f, 0, 1);
            node.Visible = s > .01f;
            if (node.Visible) foreach (var c in node.GetChildren()) if (c is GeometryInstance3D g) g.SetInstanceShaderParameter("strength", s * (float)g.GetMeta("share"));
        }
    }

    /// <summary>The bank for this cell, or none. Where it sits says what it is: valley fog, slope cloud, ridge wisp.</summary>
    private Node3D? Bank(int i, int j)
    {
        float x = (i + .2f + .6f * Unit(Hash(i, j, 1))) * Cell, z = (j + .2f + .6f * Unit(Hash(i, j, 2))) * Cell;
        if (MathF.Abs(x) > World.Half - 50 || MathF.Abs(z) > World.Half - 50) return null;
        float h = World.HeightAt(x, z), ring = 0;
        for (int k = 0; k < 8; k++) { float a = k * MathF.Tau / 8; ring += World.HeightAt(x + MathF.Cos(a) * 150, z + MathF.Sin(a) * 150); }
        float relief = ring / 8 - h;   // + in a hollow, - on a rise
        string kind = relief > 6 ? "valley" : relief < -10 ? "ridge" : "slope";
        float chance = kind switch { "valley" => .6f, "slope" => .25f, _ => .1f };
        if (Unit(Hash(i, j, 3)) > chance) return null;

        var root = new Node3D { Name = $"Mist_{i}_{j}" };
        root.SetMeta("threshold", .05f + .85f * Unit(Hash(i, j, 4)) * (kind == "valley" ? .7f : 1));
        AddChild(root);
        // Over the treetops (the canopy is 25-40 m): in the forest, mist under it only shows through gaps, as white
        // blotches. Valley mist lies lowest, over the canopy; slope cloud and ridge wisps a little higher.
        float baseY = h + kind switch { "valley" => 20f, "slope" => 26f, _ => 24f };
        float wide = kind switch { "valley" => 1.3f, "slope" => 1f, _ => .7f };
        int cards = 3 + (int)(Unit(Hash(i, j, 5)) * 3);
        for (int c = 0; c < cards; c++)
        {
            float w = (90 + 100 * Unit(Hash(i, j, 10u + (uint)c))) * wide, ht = 28 + 22 * Unit(Hash(i, j, 20u + (uint)c));
            float ox = (Unit(Hash(i, j, 30u + (uint)c)) - .5f) * 90 * wide, oz = (Unit(Hash(i, j, 40u + (uint)c)) - .5f) * 90 * wide;
            float gy = World.HeightAt(x + ox, z + oz);
            var mi = new MeshInstance3D
            {
                Mesh = _quad, MaterialOverride = _bill, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                ExtraCullMargin = 60,
            };
            root.AddChild(mi);
            mi.GlobalPosition = new Vector3(x + ox, Math.Max(baseY, gy + 20) + ht * .3f, z + oz);
            mi.Scale = new Vector3(w, ht, 1);
            mi.SetInstanceShaderParameter("seed", Unit(Hash(i, j, 50u + (uint)c)) * 10);
            mi.SetMeta("share", .7f + .3f * Unit(Hash(i, j, 60u + (uint)c)));
        }
        // The sheet over it, seen from hills and the air.
        var sheet = new MeshInstance3D
        {
            Mesh = _quad, MaterialOverride = _flat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Rotation = new Vector3(-MathF.PI / 2, Unit(Hash(i, j, 70)) * MathF.Tau, 0),
        };
        root.AddChild(sheet);
        float sw = 240 * wide;
        sheet.GlobalPosition = new Vector3(x, baseY + 12, z);
        sheet.Scale = new Vector3(sw, sw * (.6f + .4f * Unit(Hash(i, j, 71))), 1);
        sheet.SetInstanceShaderParameter("seed", Unit(Hash(i, j, 72)) * 10);
        sheet.SetMeta("share", .8f);
        return root;
    }

    /// <summary>Tests: the nearest bank to <paramref name="near"/> that shows at the current amount.</summary>
    public Vector3? TestNearest(Vector3 near)
    {
        Vector3? best = null;
        foreach (var n in _cells.Values)
            if (n is { Visible: true } && (best == null || n.GetChild<Node3D>(0).GlobalPosition.DistanceTo(near) < best.Value.DistanceTo(near)))
                best = n.GetChild<Node3D>(0).GlobalPosition;
        return best;
    }
}
