using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// Shows the baked world around a viewer: one mesh per baked tile, rebuilt at a coarser sample step the further
/// away it is (built on worker threads), plus water surfaces and, close to the viewer, collision.
/// Neighbouring tiles at different steps can leave hairline cracks; each tile hangs a "skirt" below its edge to hide them.
/// </summary>
public partial class TerrainStreamer : Node3D
{
    public BakedWorld World = null!;
    public Node3D Viewer = null!;

    /// <summary>Sample step per detail level (1 = every baked sample) and the distance (m) up to which it is used.</summary>
    private static readonly (int Step, float Until)[] Levels = { (1, 350), (2, 1200), (4, 3000), (8, float.MaxValue) };
    private const float CollisionIn = 300, CollisionOut = 500;
    private const int MaxBuilding = 4;

    private sealed class Tile
    {
        public int Tx, Tz;
        public int Step = -1, Building = -1;
        public MeshInstance3D? Ground, Water;
        public StaticBody3D? Body;
    }

    private sealed record Built(Tile Tile, int Step, MeshData Ground, MeshData? Water);

    private readonly List<Tile> _tiles = new();
    private readonly ConcurrentQueue<Built> _done = new();
    private int _building;
    private double _sinceUpdate = 1;
    private Material _groundMaterial = null!;
    private ShaderMaterial _waterMaterial = null!;
    /// <summary>The water material (river.gdshader), shared with the river ribbons.</summary>
    public ShaderMaterial WaterMaterial => _waterMaterial;
    // River's procedural ripple normals and foam (ProceduralTextures.cs), made once.
    private static readonly Lazy<ImageTexture> RippleLarge = new(() => ProceduralTextures.WaterNormals(512, 11, 4, 7f));
    private static readonly Lazy<ImageTexture> RippleSmall = new(() => ProceduralTextures.WaterNormals(512, 23, 8, 10f));
    private static readonly Lazy<ImageTexture> FoamTex = new(() => ProceduralTextures.Foam(512, 37));

    public int TilesAtFullDetail { get; private set; }
    public bool HasTextures { get; private set; }

    /// <summary>Weather: 0 dry .. 1 soaked (darker, shinier ground, puddles in flat spots, murkier water).</summary>
    public void SetWetness(float wet)
    {
        ((ShaderMaterial)_groundMaterial).SetShaderParameter("wetness", wet);
        _waterMaterial.SetShaderParameter("rain", Weather.Current?.Intensity ?? wet);
    }

    /// <summary>0 = painted placeholder ground, 1 = Tom's photo textures (toggle in game to compare).</summary>
    public float TextureMix
    {
        get => _textureMix;
        set { _textureMix = HasTextures ? value : 0; ((ShaderMaterial)_groundMaterial).SetShaderParameter("texture_mix", _textureMix); }
    }
    private float _textureMix;
    public bool Settled => _building == 0 && _done.IsEmpty && _tiles.TrueForAll(t => t.Step == Desired(t));

    public override void _Ready()
    {
        var ground = new ShaderMaterial { Shader = GD.Load<Shader>("res://game/World/terrain.gdshader") };
        // Tom's ground textures (assets/textures). Missing ones leave the painted look in place.
        var textures = new (string Param, string File)[]
        {
            ("loam_tex", "forest_loam_roots"), ("litter_tex", "wet_leaf_litter"), ("moss_tex", "creeping_groundcover"),
            ("rock_tex", "mossy_limestone"), ("mud_tex", "laterite_mud"), ("pebble_tex", "river_pebbles"),
        };
        bool all = true;
        foreach (var (param, file) in textures)
        {
            string path = $"res://assets/textures/{file}.png";
            if (ResourceLoader.Exists(path)) ground.SetShaderParameter(param, GD.Load<Texture2D>(path));
            else all = false;
        }
        HasTextures = all;
        if (!all) GD.PushWarning("Some ground textures are missing from res://assets/textures; using the painted ground.");
        if (Settlements.Current?.Mask is { } mask)
        {
            ground.SetShaderParameter("settle_mask", ImageTexture.CreateFromImage(mask));
            ground.SetShaderParameter("has_settle", true);
            ground.SetShaderParameter("settle_half", World.Half);
            ground.SetShaderParameter("settle_spacing", World.Spacing);
            ground.SetShaderParameter("settle_px", (float)mask.GetWidth());
        }
        _groundMaterial = ground;
        TextureMix = all ? 1 : 0;
        // Rivers: badsadcode/river's water (river.gdshader), fed per vertex by BuildWater.
        // Drawn first of everything see-through: the ribbons are long, and Godot orders transparent things by their
        // centres, so a river whose middle was nearer than a smoke column got drawn over the smoke.
        _waterMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://game/World/river.gdshader"), RenderPriority = -10 };
        _waterMaterial.SetShaderParameter("ripple_large", RippleLarge.Value);
        _waterMaterial.SetShaderParameter("ripple_small", RippleSmall.Value);
        _waterMaterial.SetShaderParameter("foam_tex", FoamTex.Value);
        for (int tz = 0; tz < World.TilesPerSide; tz++)
        for (int tx = 0; tx < World.TilesPerSide; tx++)
            _tiles.Add(new Tile { Tx = tx, Tz = tz });
    }

    /// <summary>Is there collision under this world position yet? (the walker waits for it)</summary>
    public bool HasCollisionAt(Vector3 p)
    {
        int cells = World.TileSamples - 1;
        var (gx, gz) = World.ToSample(p.X, p.Z);
        int tx = Math.Clamp((int)gx / cells, 0, World.TilesPerSide - 1), tz = Math.Clamp((int)gz / cells, 0, World.TilesPerSide - 1);
        return _tiles[tz * World.TilesPerSide + tx].Body != null;
    }

    public override void _Process(double delta)
    {
        for (int i = 0; i < 2 && _done.TryDequeue(out var built); i++) Apply(built);

        _sinceUpdate += delta;
        if (_sinceUpdate < .2) return;
        _sinceUpdate = 0;

        var order = new List<Tile>(_tiles);
        order.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
        int full = 0;
        foreach (var t in order)
        {
            int want = Desired(t);
            if (want == 1) full++;
            if (want != t.Step && t.Building < 0 && _building < MaxBuilding)
            {
                t.Building = want;
                _building++;
                var tile = t;
                Task.Run(() =>
                {
                    try { _done.Enqueue(new Built(tile, want, BuildGround(tile, want), BuildWater(tile, Math.Max(want, 2)))); }
                    catch (Exception e) { GD.PushError($"Terrain tile {tile.Tx},{tile.Tz}: {e}"); }
                });
            }
            float d = Distance(t);
            if (d < CollisionIn && t.Body == null) AddCollision(t);
            else if (d > CollisionOut && t.Body != null) { t.Body.QueueFree(); t.Body = null; }
        }
        TilesAtFullDetail = full;
    }

    private int Desired(Tile t)
    {
        float d = Distance(t);
        foreach (var (step, until) in Levels) if (d < until) return step;
        return Levels[^1].Step;
    }

    /// <summary>Horizontal distance from the viewer to the tile's square (0 inside it).</summary>
    private float Distance(Tile t)
    {
        float size = (World.TileSamples - 1) * World.Spacing;
        float x0 = t.Tx * size - World.Half, z0 = t.Tz * size - World.Half;
        var p = Viewer.GlobalPosition;
        float dx = Math.Max(0, Math.Max(x0 - p.X, p.X - (x0 + size)));
        float dz = Math.Max(0, Math.Max(z0 - p.Z, p.Z - (z0 + size)));
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private void Apply(Built b)
    {
        _building--;
        var t = b.Tile;
        t.Building = -1;
        t.Step = b.Step;
        t.Ground ??= AddChildMesh(_groundMaterial, GeometryInstance3D.ShadowCastingSetting.On);
        t.Ground.Mesh = b.Ground.ToMesh();
        if (b.Water is { } water)
        {
            t.Water ??= AddChildMesh(_waterMaterial, GeometryInstance3D.ShadowCastingSetting.Off);
            t.Water.Mesh = water.ToMesh();
        }
        else if (t.Water != null) { t.Water.QueueFree(); t.Water = null; }
    }

    private MeshInstance3D AddChildMesh(Material material, GeometryInstance3D.ShadowCastingSetting shadows)
    {
        var mi = new MeshInstance3D { MaterialOverride = material, CastShadow = shadows };
        AddChild(mi);
        return mi;
    }

    // ---------------------------------------------------------------- mesh building (worker threads)

    private MeshData BuildGround(Tile t, int step)
    {
        int cells = World.TileSamples - 1, n = cells / step + 1;
        int gx0 = t.Tx * cells, gz0 = t.Tz * cells;
        int perimeter = 4 * (n - 1);
        var m = new MeshData(n * n + perimeter, (n - 1) * (n - 1) * 6 + perimeter * 6);
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int gx = gx0 + i * step, gz = gz0 + j * step;
            var normal = Normal(gx, gz, step);
            m.Add(new Vector3(World.SampleToWorld(gx), World.Ground(gx, gz), World.SampleToWorld(gz)), normal, GroundColor(gx, gz, normal), Weights(gx, gz, normal));
        }
        for (int j = 0; j < n - 1; j++)
        for (int i = 0; i < n - 1; i++)
        {
            int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
            m.Tri(a, b, c); m.Tri(b, d, c);
        }
        // Skirt: walk the edge, drop a copy of each edge vertex, join with a vertical strip.
        var ring = new List<int>(perimeter);
        for (int i = 0; i < n - 1; i++) ring.Add(i);                         // north, west -> east
        for (int j = 0; j < n - 1; j++) ring.Add(j * n + n - 1);             // east, north -> south
        for (int i = n - 1; i > 0; i--) ring.Add((n - 1) * n + i);           // south, east -> west
        for (int j = n - 1; j > 0; j--) ring.Add(j * n);                     // west, south -> north
        float drop = 2 + step * World.Spacing * 2;
        int first = m.Count;
        foreach (int v in ring) m.Add(m.Pos[v] - new Vector3(0, drop, 0), m.Nrm[v], m.Col[v], m.Uv[v]);
        for (int k = 0; k < ring.Count; k++)
        {
            int k2 = (k + 1) % ring.Count;
            int p = ring[k], q = ring[k2], pb = first + k, qb = first + k2;
            m.Tri(p, q, pb); m.Tri(q, qb, pb);
        }
        return m;
    }

    /// <summary>Flat-ish water quads over every cell that touches water; dry corners take the wet corners' level.</summary>
    private MeshData? BuildWater(Tile t, int step)
    {
        int cells = World.TileSamples - 1, n = cells / step;
        int gx0 = t.Tx * cells, gz0 = t.Tz * cells;
        var quads = new List<(int gx, int gz, Vector4 levels)>();
        Span<float> lv = stackalloc float[4];
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
        {
            int gx = gx0 + i * step, gz = gz0 + j * step;
            lv[0] = World.Water(gx, gz); lv[1] = World.Water(gx + step, gz);
            lv[2] = World.Water(gx, gz + step); lv[3] = World.Water(gx + step, gz + step);
            float sum = 0; int wet = 0;
            foreach (float l in lv) if (!float.IsNaN(l)) { sum += l; wet++; }
            if (wet == 0) continue;
            // Rivers are drawn as ribbons along their lines (RiverRibbons); the grid does lakes, pools and the sea.
            if (World.IsRiver(gx, gz) || World.IsRiver(gx + step, gz) || World.IsRiver(gx, gz + step) || World.IsRiver(gx + step, gz + step)) continue;
            float avg = sum / wet;
            // A dry corner: the water's level, but tucked just under the ground there, so the sheet meets the bank
            // instead of ending in a floating edge over lower ground (Tom: gaps and slabs along the rivers).
            int[] cx = { 0, step, 0, step }, cz = { 0, 0, step, step };
            for (int k = 0; k < 4; k++)
                if (float.IsNaN(lv[k])) lv[k] = Math.Min(avg, World.Ground(gx + cx[k], gz + cz[k]) - .04f);
            quads.Add((gx, gz, new Vector4(lv[0], lv[1], lv[2], lv[3])));
        }
        if (quads.Count == 0) return null;
        var m = new MeshData(quads.Count * 4, quads.Count * 6);
        float s = step * World.Spacing;
        var field = new Dictionary<(int, int), (Color, Vector2)>();
        (Color, Vector2) F(int gx, int gz, float level)
        {
            if (!field.TryGetValue((gx, gz), out var f)) field[(gx, gz)] = f = WaterField(gx, gz, level);
            return f;
        }
        foreach (var (gx, gz, l) in quads)
        {
            float x = World.SampleToWorld(gx), z = World.SampleToWorld(gz);
            int a = m.Count;
            var (c0, u0) = F(gx, gz, l.X); var (c1, u1) = F(gx + step, gz, l.Y);
            var (c2, u2) = F(gx, gz + step, l.Z); var (c3, u3) = F(gx + step, gz + step, l.W);
            m.Add(new Vector3(x, l.X, z), Vector3.Up, c0, u0);
            m.Add(new Vector3(x + s, l.Y, z), Vector3.Up, c1, u1);
            m.Add(new Vector3(x, l.Z, z + s), Vector3.Up, c2, u2);
            m.Add(new Vector3(x + s, l.W, z + s), Vector3.Up, c3, u3);
            m.Tri(a, a + 1, a + 2); m.Tri(a + 1, a + 3, a + 2);
        }
        return m;
    }

    /// <summary>
    /// What river.gdshader needs at a water sample, from the baked water surface (vertex COLOR: current x and z,
    /// ±3 m/s as 0..1; depth, 0..8 m as 0..1; foam. UV.x: distance to the bank in metres, negative in the water).
    /// The current follows River's physics (its FlowSolver's Manning law: v = h^(2/3) √S / n), with the surface slope S
    /// fitted over ~40 m: the generator's surfaces come in steps, and over a few metres every step looked like a rapid
    /// (Tom: foam everywhere). Foam only where the water is really fast for its depth (Froude number), and the steps
    /// themselves get the shader's falling-water streaks.
    /// </summary>
    private (Color, Vector2) WaterField(int gx, int gz, float level)
    {
        const float Manning = .045f;           // a rough, rocky jungle river
        float depth = Math.Clamp(level - World.Ground(gx, gz), 0, 8);
        float sx = 0, sxx = 0, sz = 0, szz = 0;
        for (int j = -20; j <= 20; j += 4)
        for (int i = -20; i <= 20; i += 4)
        {
            if (i == 0 && j == 0) continue;
            float w = World.Water(gx + i, gz + j);
            if (float.IsNaN(w)) continue;
            float dh = w - level;
            sx += dh * i; sxx += i * i;
            sz += dh * j; szz += j * j;
        }
        float slopeX = sxx > 0 ? sx / sxx / World.Spacing : 0, slopeZ = szz > 0 ? sz / szz / World.Spacing : 0;
        float slope = Math.Min(MathF.Sqrt(slopeX * slopeX + slopeZ * slopeZ), .08f);
        float h = Math.Max(depth, .15f);
        float speed = slope < 1e-4f ? 0 : Math.Min(MathF.Pow(h, 2f / 3f) * MathF.Sqrt(slope) / Manning, 2.8f);
        float vx = slope > 0 ? -slopeX / slope * speed : 0, vz = slope > 0 ? -slopeZ / slope * speed : 0;
        // The bank: the nearest dry sample, looking out in eight directions up to 12 m.
        float shore = -12;
        for (int r = 1; r <= 6 && shore < -11; r++)
            for (int d = 0; d < 8; d++)
            {
                int dx = d switch { 0 or 1 or 7 => 1, 3 or 4 or 5 => -1, _ => 0 } * r, dz = d switch { 1 or 2 or 3 => 1, 5 or 6 or 7 => -1, _ => 0 } * r;
                if (!float.IsNaN(World.Water(gx + dx, gz + dz))) continue;
                shore = -r * World.Spacing * (d % 2 == 1 ? 1.41f : 1);
                break;
            }
        float froude = speed / MathF.Sqrt(9.81f * h);
        // (shallow riffles, under ~40 cm, stay glassy ripples: they foamed white in Tom's screenshot)
        float foam = Smooth(1.1f, 1.8f, froude) * .6f * Smooth(.25f, .6f, depth);
        return (new Color(vx / 6 + .5f, vz / 6 + .5f, depth / 8, foam), new Vector2(shore, 0));
    }

    private static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0, 1); return t * t * (3 - 2 * t); }

    private Vector3 Normal(int gx, int gz, int step)
    {
        float dx = World.Ground(gx + step, gz) - World.Ground(gx - step, gz);
        float dz = World.Ground(gx, gz + step) - World.Ground(gx, gz - step);
        float span = 2 * step * World.Spacing;
        return new Vector3(-dx / span, 1, -dz / span).Normalized();
    }

    /// <summary>Placeholder ground colours: jungle floor, steep rock, mud along water, a little noise.</summary>
    private Color GroundColor(int gx, int gz, Vector3 normal)
    {
        float h = World.Ground(gx, gz);
        float noise = ValueNoise(gx / 3f, gz / 3f);
        float blotch = ValueNoise(gx / 40f, gz / 40f) * .65f + ValueNoise(gx / 9f + 77, gz / 9f) * .35f;
        var floor = new Color(.09f, .13f, .05f).Lerp(new Color(.16f, .17f, .08f), blotch);
        var rock = new Color(.30f, .29f, .25f).Lerp(new Color(.22f, .23f, .19f), noise);
        var mud = new Color(.21f, .16f, .10f);
        float steep = Mathf.SmoothStep(.82f, .62f, normal.Y);
        var c = floor.Lerp(rock, steep);
        if (World.NearWater(gx, gz, 3)) c = c.Lerp(mud, .75f);
        if (h > 1300) c = c.Lerp(rock, Mathf.Clamp((h - 1300) / 300, 0, .6f));
        return c;
    }

    /// <summary>Smooth 0..1 value noise (bilinear between hashed lattice points, smoothstep-eased).</summary>
    private static float ValueNoise(float x, float z)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float u = x - ix, v = z - iz;
        u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v);
        float L(int a, int b) => (Hash((uint)a, (uint)b) & 1023) / 1023f;
        return Mathf.Lerp(Mathf.Lerp(L(ix, iz), L(ix + 1, iz), u), Mathf.Lerp(L(ix, iz + 1), L(ix + 1, iz + 1), u), v);
    }

    /// <summary>Texture blend weights for the ground shader, in UV: x = rock (steep), y = wet (near water).</summary>
    private Vector2 Weights(int gx, int gz, Vector3 normal)
    {
        float rock = Mathf.SmoothStep(.84f, .64f, normal.Y);
        float wet = World.NearWater(gx, gz, 1) ? 1f : World.NearWater(gx, gz, 3) ? .65f : World.NearWater(gx, gz, 6) ? .3f : 0f;
        return new Vector2(rock, wet);
    }

    private static uint Hash(uint x, uint z)
    {
        uint h = x * 374761393u + z * 668265263u;
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    // ---------------------------------------------------------------- collision (main thread)

    private void AddCollision(Tile t)
    {
        int n = World.TileSamples, cells = n - 1;
        int gx0 = t.Tx * cells, gz0 = t.Tz * cells;
        float s = World.Spacing;
        var data = new float[n * n];
        for (int j = 0; j < n; j++)
        for (int i = 0; i < n; i++)
            data[j * n + i] = World.Ground(gx0 + i, gz0 + j) / s; // the shape is scaled by the spacing below
        var shape = new HeightMapShape3D { MapWidth = n, MapDepth = n, MapData = data };
        var body = new StaticBody3D();
        body.AddToGroup("terrain");   // (vehicles checking for things they're stuck in ignore the ground itself)
        var col = new CollisionShape3D { Shape = shape, Scale = new Vector3(s, s, s) };
        body.AddChild(col);
        body.Position = new Vector3(World.SampleToWorld(gx0) + cells * s * .5f, 0, World.SampleToWorld(gz0) + cells * s * .5f);
        AddChild(body);
        t.Body = body;
    }
}

/// <summary>Plain vertex/index arrays, filled on a worker thread and turned into a mesh on the main thread.</summary>
public sealed class MeshData
{
    public readonly Vector3[] Pos, Nrm;
    public readonly Color[] Col;
    public readonly Vector2[] Uv;
    public readonly int[] Idx;
    public int Count, IndexCount;

    public MeshData(int vertices, int indices)
    {
        Pos = new Vector3[vertices]; Nrm = new Vector3[vertices]; Col = new Color[vertices]; Uv = new Vector2[vertices]; Idx = new int[indices];
    }

    public void Add(Vector3 p, Vector3 n, Color c, Vector2 uv = default) { Pos[Count] = p; Nrm[Count] = n; Col[Count] = c; Uv[Count] = uv; Count++; }
    public void Tri(int a, int b, int c) { Idx[IndexCount++] = a; Idx[IndexCount++] = b; Idx[IndexCount++] = c; }

    public ArrayMesh ToMesh()
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = Count == Pos.Length ? Pos : Pos[..Count];
        arrays[(int)Mesh.ArrayType.Normal] = Count == Nrm.Length ? Nrm : Nrm[..Count];
        arrays[(int)Mesh.ArrayType.Color] = Count == Col.Length ? Col : Col[..Count];
        arrays[(int)Mesh.ArrayType.TexUV] = Count == Uv.Length ? Uv : Uv[..Count];
        arrays[(int)Mesh.ArrayType.Index] = IndexCount == Idx.Length ? Idx : Idx[..IndexCount];
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
