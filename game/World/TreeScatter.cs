using System;
using System.Collections.Generic;
using System.Linq;
using BadWorld.Bridge;
using DeadRecon.BadWorld;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// Plants the jungle trees from assets/trees on the baked ground, deterministically (same world = same trees).
/// Two layers from the same tree models: the <b>canopy</b> (full-size trees, a few giants) and the <b>understory</b>
/// (saplings at a quarter to half size, darker, drawn one detail level lower). Every tree gets a slight colour shift.
/// The land is cut into square cells; each cell uses a few variants, one MultiMesh per (variant, layer), and the whole
/// cell switches level of detail together.
/// </summary>
public partial class TreeScatter : Node3D
{
    public BakedWorld World = null!;
    public Node3D Viewer = null!;

    private const float CellSize = 256;          // metres per streaming cell
    private const int VariantsPerCell = 3;
    private const float MaxSlopeNormalY = .74f;  // no trees on ground steeper than ~42 degrees
    private const float MaxHeight = 1450;
    private const float TreeHeight = 17; // the NoorForm jungle trees are 16-17.5 m at scale 1
    /// <summary>Distance (m, viewer to cell square) up to which each tree LOD is used; beyond the last, no trees.</summary>
    private static readonly float[] LodUntil = { 35, 140, 380, 2800 };

    private sealed record Layer(string Name, float Spacing, float Fill, float MinScale, float MaxScale, float GiantChance,
                                int LodBias, float Shade, int HideFromLod, uint Salt, string Pool = "noor", bool ByWater = false,
                                string Where = "");

    private static readonly Layer[] Layers =
    {
        new("canopy", Spacing: 8.5f, Fill: .9f, MinScale: .75f, MaxScale: 1.45f, GiantChance: .06f, LodBias: 0, Shade: 1f, HideFromLod: -1, Salt: 0),
        // Saplings are small: in billboard range (past ~380 m) they are pixels under the canopy, so they aren't drawn.
        new("understory", Spacing: 6f, Fill: .55f, MinScale: .22f, MaxScale: .45f, GiantChance: 0, LodBias: 1, Shade: .72f, HideFromLod: 3, Salt: 1000),
        // Tom's tree pack (assets/trees/vietnam): dipterocarp giants, figs and rosewoods at their real size, one every
        // ~26 m, standing out of the NoorForm canopy; mangroves and fan palms along the water.
        new("big", Spacing: 26f, Fill: .62f, MinScale: .8f, MaxScale: 1.05f, GiantChance: 0, LodBias: 0, Shade: .74f, HideFromLod: -1, Salt: 2000, Pool: "big"),
        new("waterside", Spacing: 7f, Fill: .5f, MinScale: .8f, MaxScale: 1.1f, GiantChance: 0, LodBias: 0, Shade: .72f, HideFromLod: 3, Salt: 3000, Pool: "wet", ByWater: true),
        // Second pack (Tom: "bamboos, palms, and those new trees"): moso bamboo in groves (patches, likelier near the
        // rivers; the jungle thins inside them), coconut, royal and areca palms in a ring round the villages, and the odd
        // flame of the forest for a splash of red. Sal and neem join the "big" pool.
        // Bamboo is dense: its lighter model up close, flat cards from 35 m (LodBias 1), shadows only near you.
        // The smaller pack trees (here and below) aren't drawn past 380 m: specks under the canopy, ~1000 draw calls.
        new("bamboo", Spacing: 5.5f, Fill: .75f, MinScale: .85f, MaxScale: 1.15f, GiantChance: 0, LodBias: 1, Shade: .8f, HideFromLod: 3, Salt: 4000, Pool: "bamboo", Where: "grove"),
        new("palms", Spacing: 8f, Fill: .6f, MinScale: .85f, MaxScale: 1.1f, GiantChance: 0, LodBias: 0, Shade: .82f, HideFromLod: 3, Salt: 5000, Pool: "palm", Where: "village"),
        new("flowering", Spacing: 70f, Fill: .35f, MinScale: .9f, MaxScale: 1.1f, GiantChance: 0, LodBias: 0, Shade: .85f, HideFromLod: 3, Salt: 6000, Pool: "accent"),
    };

    /// <summary>A tree model: its detail levels, sizes at scale 1 and which layer pool it belongs to.</summary>
    /// <summary>--perftest: tree pools left out (--skippools=bamboo,palm), to see what each costs.</summary>
    private static readonly HashSet<string> SkipPools = new(OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--skippools="))?.Substring(12).Split(',') ?? Array.Empty<string>());

    private sealed record Kind(ArrayMesh[] Lods, float TrunkR, float FootR, float Height, float CrownR, string Pool, string Name, string File = "");
    private readonly List<Kind> _kinds = new();

    private readonly List<ArrayMesh[]> _variants = new(); // [variant][lod]
    private readonly List<float> _trunkRadius = new();    // per variant, measured from the model at body height (scale 1)
    private readonly List<float> _footRadius = new();     // per variant, the root flare near the ground (scale 1)
    private static readonly List<(BaseMaterial3D Mat, float Rough, Color Albedo)> WetMaterials = new();
    /// <summary>The trees' own shaders (leaves.gdshader, bark.gdshader): wet and wind are uniforms.</summary>
    private static readonly List<ShaderMaterial> TreeShaders = new();
    private static Shader? _leafShader, _barkShader;

    /// <summary>Places with no trees (mission camp, landing zone): centre (x, z) and radius. Set before planting.</summary>
    public static readonly List<(Vector2 Centre, float Radius)> Clearings = new();
    public static bool InClearing(float x, float z, float scale = 1)
    {
        foreach (var (c, r) in Clearings) if (new Vector2(x - c.X, z - c.Y).Length() < r * scale) return true;
        return false;
    }

    /// <summary>Weather: wet bark and leaves are darker and glossier.</summary>
    /// <summary>Other materials that should get darker and shinier in the rain (village walls, roofs...).</summary>
    public static void RegisterWet(BaseMaterial3D m) => WetMaterials.Add((m, m.Roughness, m.AlbedoColor));

    /// <summary>Weather: 0 calm .. 1 storm. Trees sway, branches bow, leaves shiver (Noor wind channels).</summary>
    public void SetWind(float strength)
    {
        foreach (var m in TreeShaders) m.SetShaderParameter("wind", strength);
    }

    /// <summary>Tests: no wind movement at all (has_wind off).</summary>
    public void SetPhaseFrozen(bool frozen) { foreach (var m in TreeShaders) m.SetShaderParameter("has_wind", !frozen); }

    public void SetWetness(float wet)
    {
        foreach (var m in TreeShaders) m.SetShaderParameter("wet", wet);
        foreach (var (mat, rough, albedo) in WetMaterials)
        {
            mat.Roughness = Mathf.Lerp(rough, .28f, wet);
            mat.AlbedoColor = albedo * new Color(1 - .22f * wet, 1 - .2f * wet, 1 - .18f * wet, 1);
        }
    }
    private readonly Dictionary<(int, int), Cell> _cells = new();
    private double _sinceUpdate = 1;
    private int _cellsPerSide;

    public int TreesShown { get; private set; }
    public int VariantCount => _variants.Count;
    /// <summary>Cells in range not planted yet (0 = the view is complete).</summary>
    public int Pending { get; private set; } = 1;

    /// <summary>One tree that bullets can hurt: where it lives in the MultiMesh, and how much it has left.</summary>
    private sealed class TreeRef
    {
        public (uint, uint, uint) Key;          // stable identity (grid cell + layer salt): survives unloading
        public Part? Part;
        public int Index;
        public Foliage.Plant Plant;
        public float Toughness, Scale, HeightScale, Yaw, TrunkTop, ModelHeight = TreeHeight;
        public Vector3 Base;
        public bool Felled;
        /// <summary>Damage per 0.5 m height band of the trunk: grouped shots cut, scattered shots only scar.</summary>
        public readonly Dictionary<int, float> Bands = new();
    }

    // Felled trees stay felled (and keep their stump) when their cell is unloaded and planted again: key -> cut height.
    private static readonly Dictionary<(uint, uint, uint), float> FelledTrees = new();
    private const float BandHeight = .5f, Spill = .45f;   // a hit also weakens the bands just above and below by Spill
    private const float WoodToughness = 1100;              // per band: toughness * scale^2 -> sapling ~3-7 grouped hits, big tree ~20-70

    private sealed class Part
    {
        public int Variant;
        public Layer Layer = null!;
        public MultiMeshInstance3D Node = null!;
        public Transform3D[] Trees = Array.Empty<Transform3D>();
        public Color[] Tints = Array.Empty<Color>();
    }

    public static TreeScatter? Current { get; private set; }

    /// <summary>Clear trees from a circle now (home being set up): the cells it touches are replanted without them.</summary>
    public void ClearArea(Vector2 centre, float radius)
    {
        Clearings.Add((centre, radius));
        var drop = new List<(int, int)>();
        foreach (var (key, cell) in _cells)
        {
            var min = new Vector2(key.Item1 * CellSize - World.Half, key.Item2 * CellSize - World.Half);
            var nearest = new Vector2(Math.Clamp(centre.X, min.X, min.X + CellSize), Math.Clamp(centre.Y, min.Y, min.Y + CellSize));
            if (nearest.DistanceTo(centre) > radius) continue;
            foreach (var part in cell.Parts) part.Node.QueueFree();
            foreach (var st in cell.Stumps) { Foliage.Remove((int)st.GetMeta("foliage")); st.QueueFree(); }
            DeadRecon.World.Foliage.Remove(cell.Foliage);
            drop.Add(key);
        }
        foreach (var key in drop) _cells.Remove(key);
        _sinceUpdate = 1;
    }

    private sealed class Cell
    {
        public int Lod = -1;
        public readonly List<Part> Parts = new();
        public int Trees;
        public int Foliage;   // handle in World.Foliage (sight blocking)
        public readonly List<Node3D> Stumps = new();
    }

    public override void _Ready()
    {
        Current = this;
        // (Cleared BEFORE loading: they were cleared after, so the weather never reached the trees' materials: wet
        // leaves never darkened and the wind strength never changed. Found 27 Nov, chasing Tom's flashing leaves.)
        WetMaterials.Clear();
        TreeShaders.Clear();
        for (int v = 1; v <= 99; v++)
        {
            var lods = new ArrayMesh[LodUntil.Length];
            bool ok = true;
            for (int l = 0; l < lods.Length && ok; l++)
            {
                string path = $"res://assets/trees/Jungle_tree_{v:00}_LOD{l}.glb";
                if (!ResourceLoader.Exists(path)) { ok = false; break; }
                lods[l] = MeshFromScene(ResourceLoader.Load<PackedScene>(path));
            }
            if (!ok) break;
            _variants.Add(lods);
            _trunkRadius.Add(MeasureTrunk(lods[0], .4f, 1.8f, .85f));
            _footRadius.Add(MeasureTrunk(lods[0], .02f, .45f, .7f));
            // (File: the model BadWORLD draws. LOD2 is light and still looks like the tree.)
            _kinds.Add(new Kind(lods, _trunkRadius[^1], _footRadius[^1], TreeHeight, 3.2f, "noor", $"Jungle tree {v:00}",
                $"res://assets/trees/Jungle_tree_{v:00}_LOD{Math.Min(2, lods.Length - 1)}.glb"));
            BadWorldLink.Trees[BadWorldLink.TreeAsset(_kinds[^1].Name)] = _kinds[^1].File;
        }
        LoadPack();
        Foliage.TrunkHit += OnTrunkHit;
        if (_variants.Count == 0) GD.PushWarning("No trees found in res://assets/trees (Jungle_tree_NN_LODn.glb). The jungle will be bald.");
        _cellsPerSide = (int)MathF.Ceiling(World.Size / CellSize);
    }

    public override void _Process(double delta)
    {
        if (_variants.Count == 0) return;
        _sinceUpdate += delta;
        if (_sinceUpdate < .25) return;
        _sinceUpdate = 0;

        var p = Viewer.GlobalPosition;
        int built = 0, shown = 0;
        int reach = (int)MathF.Ceiling(LodUntil[^1] / CellSize) + 1;
        int ci = (int)MathF.Floor((p.X + World.Half) / CellSize), cj = (int)MathF.Floor((p.Z + World.Half) / CellSize);
        var keep = new HashSet<(int, int)>();
        var wanted = new List<(float d, int i, int j, int lod)>();
        for (int j = cj - reach; j <= cj + reach; j++)
        for (int i = ci - reach; i <= ci + reach; i++)
        {
            if (i < 0 || j < 0 || i >= _cellsPerSide || j >= _cellsPerSide) continue;
            float d = Distance(i, j, p);
            int lod = LodFor(d);
            if (lod < 0) continue;
            keep.Add((i, j));
            wanted.Add((d, i, j, lod));
        }
        wanted.Sort((a, b) => a.d.CompareTo(b.d)); // nearest first: plant (and upgrade) what the viewer sees up close first
        int pending = 0;
        foreach (var (_, i, j, lod) in wanted)
        {
            if (!_cells.TryGetValue((i, j), out var cell))
            {
                if (built >= 6) { pending++; continue; } // spread first-time planting over several updates
                cell = Plant(i, j);
                _cells[(i, j)] = cell;
                built++;
            }
            if (cell.Lod != lod) SetLod(cell, lod);
            shown += cell.Trees;
        }
        Pending = pending;

        var drop = new List<(int, int)>();
        foreach (var (key, cell) in _cells)
            if (!keep.Contains(key)) { foreach (var part in cell.Parts) part.Node.QueueFree(); foreach (var st in cell.Stumps) { Foliage.Remove((int)st.GetMeta("foliage")); st.QueueFree(); } DeadRecon.World.Foliage.Remove(cell.Foliage); drop.Add(key); }
        foreach (var key in drop) _cells.Remove(key);
        TreesShown = shown;
    }

    private static int LodFor(float d)
    {
        for (int l = 0; l < LodUntil.Length; l++) if (d < LodUntil[l]) return l;
        return -1;
    }

    private float Distance(int i, int j, Vector3 p)
    {
        float x0 = i * CellSize - World.Half, z0 = j * CellSize - World.Half;
        float dx = Math.Max(0, Math.Max(x0 - p.X, p.X - (x0 + CellSize)));
        float dz = Math.Max(0, Math.Max(z0 - p.Z, p.Z - (z0 + CellSize)));
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Switch a cell's detail level. Godot 4.7 doesn't redraw a MultiMesh whose mesh is replaced after its instances
    /// were set, so each switch builds a fresh MultiMesh (a few hundred transforms; cheap at 4 Hz).
    /// </summary>
    private void SetLod(Cell cell, int lod)
    {
        cell.Lod = lod;
        foreach (var part in cell.Parts)
        {
            bool hidden = part.Layer.HideFromLod >= 0 && lod >= part.Layer.HideFromLod;
            part.Node.Visible = !hidden;
            if (hidden) { part.Node.Multimesh = null; continue; }
            int l = Math.Min(lod + part.Layer.LodBias, LodUntil.Length - 1);
            part.Node.Multimesh = MakeMultiMesh(_variants[part.Variant][l], part.Trees, part.Tints);
            part.Node.CastShadow = l <= 1 ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        }
    }

    private static MultiMesh MakeMultiMesh(Mesh mesh, Transform3D[] trees, Color[] tints)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = mesh, InstanceCount = trees.Length };
        for (int t = 0; t < trees.Length; t++) { mm.SetInstanceTransform(t, trees[t]); mm.SetInstanceColor(t, tints[t]); }
        return mm;
    }

    private Cell Plant(int i, int j)
    {
        var cell = new Cell();
        var blockers = new List<Foliage.Plant>();
        var refs = new List<(int Slot, TreeRef Ref)>();
        var stumps = new List<(Transform3D Xf, int Variant, float Cut)>();
        var picks = new int[VariantsPerCell];
        float x0 = i * CellSize - World.Half, z0 = j * CellSize - World.Half;

        foreach (var layer in Layers)
        {
            // This layer's trees: three kinds from its pool for this cell.
            if (SkipPools.Contains(layer.Pool)) continue;
            var pool = Enumerable.Range(0, _kinds.Count).Where(v => _kinds[v].Pool == layer.Pool).ToList();
            if (pool.Count == 0) continue;
            for (int k = 0; k < VariantsPerCell; k++) picks[k] = pool[(int)(Hash((uint)i, (uint)j, 11u + (uint)k + layer.Salt) % (uint)pool.Count)];
            var trees = new List<Transform3D>[VariantsPerCell];
            var tints = new List<Color>[VariantsPerCell];
            for (int k = 0; k < VariantsPerCell; k++) { trees[k] = new(); tints[k] = new(); }
            int per = (int)(CellSize / layer.Spacing);
            for (int b = 0; b < per; b++)
            for (int a = 0; a < per; a++)
            {
                if (!TryCandidate(layer, i, j, a, b, x0, z0, out var cand)) continue;
                uint ax = cand.Ax, az = cand.Az, s = layer.Salt;
                float x = cand.X, z = cand.Z, scale = cand.Scale, yaw = cand.Yaw, baseY = cand.BaseY;
                var basis = cand.Basis;
                int k2 = cand.Slot;
                var kind = _kinds[picks[k2]];
                // Tom's changes from BadWORLD: delete, move, turn, rescale, or a different model.
                if (BadWorldLink.Active)
                {
                    var tf = new Transform3D(basis, new Vector3(x, baseY - .3f * scale, z));
                    var r = BadWorldLink.Resolve(BadWorldLink.TreeId(layer.Name, ax, az), tf, BadWorldLink.TreeAsset(kind.Name));
                    if (r.Outcome == Outcome.Delete) continue;
                    if (r.Outcome == Outcome.Change)
                    {
                        if (r.Asset != BadWorldLink.TreeAsset(kind.Name))
                        {
                            // Another model: this cell's batches can't draw it, so it's spawned as a placed object.
                            BadWorldLink.AddForeign(BadWorldLink.TreeId(layer.Name, ax, az), r.Asset, r.Xform);
                            continue;
                        }
                        var moved = BadWorldLink.ToGodot(r.Xform);
                        basis = moved.Basis;
                        scale = basis.Scale.X;
                        yaw = BadWorldLink.YawOf(moved);
                        x = moved.Origin.X; z = moved.Origin.Z;
                        baseY = moved.Origin.Y + .3f * scale;
                    }
                }
                var key = (ax, az, s);
                if (FelledTrees.TryGetValue(key, out float cutAt))
                {
                    stumps.Add((new Transform3D(basis, new Vector3(x, baseY - .3f * scale, z)), picks[k2], cutAt));
                    continue;
                }
                var treeRef = new TreeRef
                {
                    Key = key, Index = trees[k2].Count, Toughness = WoodToughness * scale * scale, Scale = scale,
                    HeightScale = basis.Y.Length(), Yaw = yaw, Base = new Vector3(x, baseY, z), TrunkTop = kind.Height * scale * .62f,
                    ModelHeight = kind.Height,
                };
                trees[k2].Add(new Transform3D(basis, new Vector3(x, baseY - .3f * scale, z)));
                // For AI sight and bullets: trunk up to where the crown starts, crown as a leafy cylinder. Model is ~17 m tall.
                float height = kind.Height * scale, trunkR = _trunkRadius[picks[k2]] * scale;
                treeRef.Plant = new Foliage.Plant(x, z, baseY, Math.Max(trunkR, .06f), height * .62f,
                                                  height * .55f, height, kind.CrownR * scale, layer.Name == "understory" ? .55f : .35f, treeRef, FootRadius: _footRadius[picks[k2]] * scale);
                blockers.Add(treeRef.Plant);
                refs.Add((k2, treeRef));
                tints[k2].Add(Tint(Hash(ax, az, s + 10), layer.Shade));
            }
            for (int k = 0; k < VariantsPerCell; k++)
            {
                if (trees[k].Count == 0) continue;
                var node = new MultiMeshInstance3D();
                AddChild(node);
                var part = new Part { Variant = picks[k], Layer = layer, Node = node, Trees = trees[k].ToArray(), Tints = tints[k].ToArray() };
                cell.Parts.Add(part);
                cell.Trees += trees[k].Count;
                foreach (var (slot, r) in refs) if (slot == k) r.Part = part;
            }
            refs.Clear();
        }
        cell.Foliage = DeadRecon.World.Foliage.Add(blockers);
        foreach (var (xf, variant, cut) in stumps) cell.Stumps.Add(Stump(xf, variant, cut));
        return cell;
    }

    // ================================================================= BadWORLD export

    /// <summary>Tree models for BadWORLD: asset id, name, file, pool, bounds at scale 1.</summary>
    public IEnumerable<(string Asset, string Name, string File, string Pool, Aabb Bounds)> KindsForExport() =>
        _kinds.Select(k => (BadWorldLink.TreeAsset(k.Name), k.Name, k.File, k.Pool, k.Lods[0].GetAabb()));

    /// <summary>
    /// Every tree the game would plant with its base inside the rectangle (x, z), as generated (before Tom's
    /// changes): the same candidates <see cref="Plant"/> uses, without building anything.
    /// </summary>
    public IEnumerable<(string Id, string Layer, string Asset, Transform3D Xform)> TreesIn(Vector2 min, Vector2 max)
    {
        int i0 = Math.Max(0, (int)MathF.Floor((min.X + World.Half) / CellSize)), i1 = Math.Min(_cellsPerSide - 1, (int)MathF.Floor((max.X + World.Half) / CellSize));
        int j0 = Math.Max(0, (int)MathF.Floor((min.Y + World.Half) / CellSize)), j1 = Math.Min(_cellsPerSide - 1, (int)MathF.Floor((max.Y + World.Half) / CellSize));
        var picks = new int[VariantsPerCell];
        for (int j = j0; j <= j1; j++)
        for (int i = i0; i <= i1; i++)
        {
            float x0 = i * CellSize - World.Half, z0 = j * CellSize - World.Half;
            foreach (var layer in Layers)
            {
                if (SkipPools.Contains(layer.Pool)) continue;
                var pool = Enumerable.Range(0, _kinds.Count).Where(v => _kinds[v].Pool == layer.Pool).ToList();
                if (pool.Count == 0) continue;
                for (int k = 0; k < VariantsPerCell; k++) picks[k] = pool[(int)(Hash((uint)i, (uint)j, 11u + (uint)k + layer.Salt) % (uint)pool.Count)];
                int per = (int)(CellSize / layer.Spacing);
                for (int b = 0; b < per; b++)
                for (int a = 0; a < per; a++)
                {
                    if (!TryCandidate(layer, i, j, a, b, x0, z0, out var c)) continue;
                    if (c.X < min.X || c.X > max.X || c.Z < min.Y || c.Z > max.Y) continue;
                    var kind = _kinds[picks[c.Slot]];
                    yield return (BadWorldLink.TreeId(layer.Name, c.Ax, c.Az), layer.Name, BadWorldLink.TreeAsset(kind.Name),
                        new Transform3D(c.Basis, new Vector3(c.X, c.BaseY - .3f * c.Scale, c.Z)));
                }
            }
        }
    }

    /// <summary>One tree candidate of a layer: the sample (a, b) of cell (i, j). False where no tree grows.</summary>
    /// <remarks>Shared by <see cref="Plant"/> and the BadWORLD export, so both see exactly the same trees.</remarks>
    private readonly record struct Candidate(uint Ax, uint Az, float X, float Z, float BaseY, float Scale, float Yaw, Basis Basis, int Slot);

    private bool TryCandidate(Layer layer, int i, int j, int a, int b, float x0, float z0, out Candidate cand)
    {
        cand = default;
        int per = (int)(CellSize / layer.Spacing);
        uint ax = (uint)(i * per + a), az = (uint)(j * per + b), s = layer.Salt;
        if (Unit(Hash(ax, az, s + 1)) > layer.Fill) return false;
        float x = x0 + (a + Unit(Hash(ax, az, s + 2))) * layer.Spacing;
        float z = z0 + (b + Unit(Hash(ax, az, s + 3))) * layer.Spacing;
        if (x < -World.Half || z < -World.Half || x > World.Half || z > World.Half) return false;
        var (fx, fz) = World.ToSample(x, z);
        int gx = (int)MathF.Round(fx), gz = (int)MathF.Round(fz);
        float y = World.Ground(gx, gz);
        if (y > MaxHeight || InClearing(x, z)) return false;
        // Waterside trees only along the water (within ~12 m, not in it); everything else keeps 4 m back.
        if (layer.ByWater ? !World.NearWater(gx, gz, 6) || World.NearWater(gx, gz, 0) : World.NearWater(gx, gz, 2)) return false;
        var towns = Settlements.Current;
        if (layer.Where == "village")
        {
            // Palms on the village's open edge: past the houses (radius + 3 m), inside the clearing (1.15 x radius) and a
            // little beyond it, where the jungle trees are held back (below). Not on roads or fields.
            var site = towns?.SiteAt(x, z, 1.4f);
            if (site == null || site.Kind == "outpost") return false;
            float rr = new Vector2(x - site.Centre.X, z - site.Centre.Z).Length();
            if (rr < site.Radius + 3 || towns!.NearRoad(x, z, 3) || towns.FieldAt(x, z) > .02f) return false;
        }
        else if (towns?.KeepClear(x, z, 2.5f) == true) return false;   // roads and villages
        // The jungle's own trees stand back from the village a little further, so its palms show.
        if (layer.Pool == "noor" && towns?.SiteAt(x, z, 1.3f) is { Kind: not "outpost" }) return false;
        // Bamboo only in its groves; the jungle's own trees thin out in a grove's heart.
        float grove = layer.Where == "grove" || layer.Pool == "noor" ? Grove(x, z, World.NearWater(gx, gz, 15)) : 0;
        if (layer.Where == "grove" && grove < 0) return false;
        if (layer.Pool == "noor" && grove > .06f) return false;
        // Palms round the villages: just outside their houses, out to 1.8 times their radius.
        if (layer.Where == "village" && Settlements.Current?.SiteAt(x, z, 1.8f) is not { Kind: not "outpost" }) return false;
        float dx = World.Ground(gx + 1, gz) - World.Ground(gx - 1, gz), dz = World.Ground(gx, gz + 1) - World.Ground(gx, gz - 1);
        float ny = 1 / MathF.Sqrt(1 + (dx * dx + dz * dz) / (4 * World.Spacing * World.Spacing));
        if (ny < MaxSlopeNormalY) return false;

        float scale = layer.MinScale + (layer.MaxScale - layer.MinScale) * Unit(Hash(ax, az, s + 4));
        if (Unit(Hash(ax, az, s + 7)) < layer.GiantChance) scale = 1.7f + .5f * Unit(Hash(ax, az, s + 8)); // emergent giants
        float yaw = Unit(Hash(ax, az, s + 5)) * MathF.Tau;
        var basis = new Basis(Vector3.Up, yaw).Scaled(new Vector3(scale, scale * (.9f + .25f * Unit(Hash(ax, az, s + 9))), scale));
        int k2 = (int)(Hash(ax, az, s + 6) % VariantsPerCell);
        float baseY = World.HeightAt(x, z);
        cand = new Candidate(ax, az, x, z, baseY, scale, yaw, basis, k2);
        return true;
    }

    // ================================================================= bullets vs trees

    public override void _ExitTree() => Foliage.TrunkHit -= OnTrunkHit;

    /// <summary>Raised when a tree comes down: (base position, falling direction).</summary>
    public event Action<Vector3, Vector3>? TreeFelled;
    public int TreesFelled { get; private set; }

    private void OnTrunkHit(Foliage.Plant plant, Vector3 at, Vector3 direction, float damage)
    {
        if (plant.Tag is not TreeRef r || r.Felled || r.Part == null) return;
        float h = at.Y - r.Base.Y;
        int band = (int)MathF.Floor(h / BandHeight);
        void Add(int b, float d) => r.Bands[b] = (r.Bands.TryGetValue(b, out var v) ? v : 0) + d;
        Add(band, damage);
        Add(band - 1, damage * Spill);
        Add(band + 1, damage * Spill);
        if (r.Bands[band] >= r.Toughness)
        {
            // Cut through the middle of the band, but leave at least a knee-high stump and some log to fall.
            float cut = Math.Clamp((band + .5f) * BandHeight, .35f, r.TrunkTop - 1f);
            Fell(r, direction, cut);
        }
    }

    /// <summary>For tests: the most damaged band of a trunk as a share of what cuts it (0..1), or -1.</summary>
    public float WorstBand(Foliage.Plant plant)
    {
        if (plant.Tag is not TreeRef r || r.Bands.Count == 0) return plant.Tag is TreeRef ? 0 : -1;
        float worst = 0;
        foreach (var v in r.Bands.Values) worst = Math.Max(worst, v);
        return worst / r.Toughness;
    }

    private void Fell(TreeRef r, Vector3 direction, float cutHeight)
    {
        r.Felled = true;
        FelledTrees[r.Key] = cutHeight;
        TreesFelled++;
        var part = r.Part!;
        // Hide it in the MultiMesh (now and for every later LOD rebuild).
        var gone = new Transform3D(Basis.Identity.Scaled(Vector3.One * .0001f), r.Base - Vector3.Up * 50);
        part.Trees[r.Index] = gone;
        part.Node.Multimesh?.SetInstanceTransform(r.Index, gone);
        Foliage.RemovePlant(r.Plant);

        var scene = GetTree().CurrentScene;
        float s = r.Scale, height = r.ModelHeight * r.HeightScale, cut = cutHeight;
        var treeXf = new Transform3D(new Basis(Vector3.Up, r.Yaw).Scaled(new Vector3(s, r.HeightScale, s)), r.Base - Vector3.Up * .3f * s);
        float modelCut = (cut + .3f * s) / r.HeightScale;   // the cut height in the tree model's own space
        var dir = new Vector3(direction.X, 0, direction.Z);
        dir = dir.LengthSquared() > 1e-4f ? dir.Normalized() : Vector3.Forward;

        // The falling part: the tree's own full-detail mesh on a rigid body, cut just above the stump.
        var body = new RigidBody3D
        {
            Mass = 40 + 260 * s * s * s, ContinuousCd = true, CanSleep = true,
            CenterOfMassMode = RigidBody3D.CenterOfMassModeEnum.Custom, CenterOfMass = new Vector3(0, height * .55f, 0),
            PhysicsMaterialOverride = new PhysicsMaterial { Friction = .9f, Bounce = .05f },
            ContactMonitor = true, MaxContactsReported = 4,
        };
        body.AddToGroup("wood");
        var mesh = new MeshInstance3D
        {
            Mesh = Sliced(part.Variant, modelCut, above: true),
            Transform = new Transform3D(treeXf.Basis, new Vector3(0, -cut - .3f * s, 0)),
        };
        body.AddChild(mesh);
        float trunkLen = Math.Max(height * .62f - cut, .5f), trunkR = Math.Max(.28f * s, .07f);
        body.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = trunkR, Height = Math.Max(trunkLen, trunkR * 2.2f) }, Position = new Vector3(0, trunkLen * .5f, 0) });
        body.AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 2.4f * s }, Position = new Vector3(0, height * .8f - cut, 0) });
        scene.AddChild(body);
        body.GlobalPosition = r.Base + Vector3.Up * (cut + .05f);
        // Start it tipping toward where the bullets were going (plus a little sideways luck); gravity does the rest.
        // Not an impulse: in its first frame the body's mass isn't computed yet (Godot treats it as 1 kg), which once
        // turned a 19 m tree into a 246 m/s rocket. A starting spin doesn't care about mass.
        var fallDir = (dir + dir.Cross(Vector3.Up) * (float)GD.RandRange(-.25, .25)).Normalized();
        body.AngularVelocity = Vector3.Up.Cross(fallDir) * .45f; // top moves toward fallDir

        // Falling trees hurt whatever they land on (while they're still moving fast).
        double born = Time.GetTicksMsec() / 1000.0;
        body.BodyEntered += other =>
        {
            if (Time.GetTicksMsec() / 1000.0 - born > 6 || body.LinearVelocity.Length() + body.AngularVelocity.Length() * height * .5f < 3) return;
            if (other is DeadRecon.Combat.IDamageable victim)
                victim.TakeHit(60 + 140 * s, other is Node3D n3 ? n3.GlobalPosition + Vector3.Up * 1.7f : body.GlobalPosition, body.GlobalPosition);
        };
        // After it settles, stop simulating it (it stays where it fell).
        GetTree().CreateTimer(20).Timeout += () => { if (IsInstanceValid(body)) body.Freeze = true; };

        var stump = Stump(treeXf, part.Variant, cut);
        foreach (var c in _cells.Values) if (c.Parts.Contains(part)) { c.Stumps.Add(stump); break; }

        var crash = new AudioStreamPlayer3D { Stream = DeadRecon.Combat.Effects.TreeCrash(), UnitSize = 18, MaxDistance = 500, VolumeDb = 4 };
        scene.AddChild(crash);
        crash.GlobalPosition = r.Base + Vector3.Up * 2;
        crash.Play();
        crash.Finished += crash.QueueFree;
        GetTree().CreateTimer(1.9).Timeout += () => DeadRecon.Combat.Hearing.Make(r.Base, 140, this); // the crash, not the creak
        GD.Print($"[trees] felled a tree (scale {s:0.00}, {height:0} m) toward {dir}");
        TreeFelled?.Invoke(r.Base, dir);
    }

    private static StandardMaterial3D? _freshWood;
    private readonly Dictionary<(int, int, bool), ArrayMesh> _slices = new();

    /// <summary>The tree model cut at a height (model space), above or below, with a fresh-wood cap. Cached per 5 cm.</summary>
    private ArrayMesh Sliced(int variant, float modelCut, bool above)
    {
        var key = (variant, (int)MathF.Round(modelCut * 20), above);
        if (_slices.TryGetValue(key, out var mesh)) return mesh;
        _freshWood ??= new StandardMaterial3D { AlbedoColor = new Color(.86f, .74f, .52f), Roughness = .95f };
        return _slices[key] = MeshSlicer.Slice(_variants[variant][0], key.Item2 / 20f, above, _freshWood);
    }

    /// <summary>What's left standing: the model below the cut, where the tree stood. Still a trunk for bullets and eyes.</summary>
    private Node3D Stump(Transform3D treeXf, int variant, float cut)
    {
        float s = treeXf.Basis.X.Length(), hs = treeXf.Basis.Y.Length();
        var stump = new MeshInstance3D { Mesh = Sliced(variant, (cut + .3f * s) / hs, above: false) };
        AddChild(stump);
        stump.GlobalTransform = treeXf;
        var foot = treeXf.Origin + Vector3.Up * .3f * s;
        stump.SetMeta("foliage", Foliage.Add(new[] { new Foliage.Plant(foot.X, foot.Z, foot.Y, Math.Max(.32f * s, .06f), cut, 0, 0, 0, 0) }));
        return stump;
    }

    /// <summary>
    /// How thick the trunk really is where people bump into it: the trunk surface's vertices between 0.4 and 1.8 m,
    /// 85th percentile of their distance from the axis (so the root flare counts, a stray root doesn't).
    /// </summary>
    private static float MeasureTrunk(ArrayMesh mesh, float y0, float y1, float percentile)
    {
        var d = new List<float>();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var mat = mesh.SurfaceGetMaterial(s);
            if (mat is BaseMaterial3D bm && bm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled) continue; // leaves
            if (mat is ShaderMaterial sm && sm.Shader == _leafShader) continue;
            foreach (var v in mesh.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                if (v.Y > y0 && v.Y < y1) d.Add(new Vector2(v.X, v.Z).Length());
        }
        if (d.Count < 8) return .45f;
        d.Sort();
        float r = d[(int)(d.Count * percentile)];
        return Math.Clamp(r, .15f, 2.5f);
    }

    /// <summary>A small random shift in brightness and hue (yellower or bluer greens), darkened by the layer's shade.</summary>
    private static Color Tint(uint h, float shade)
    {
        float bright = (.82f + .3f * Unit(h)) * shade;
        float warm = Unit(h >> 8) - .5f; // -0.5 .. 0.5
        return new Color(bright * (1 + .18f * warm), bright, bright * (1 - .22f * warm));
    }

    /// <summary>NoorForm's standard material as our tree shader: leaves (cut-out cards) get leaves.gdshader with its
    /// wind and light through the leaves; bark gets bark.gdshader. Textures and colours carried over.</summary>
    private static ShaderMaterial? TreeShader(BaseMaterial3D m)
    {
        _leafShader ??= GD.Load<Shader>("res://game/World/leaves.gdshader");
        _barkShader ??= GD.Load<Shader>("res://game/World/bark.gdshader");
        if (_leafShader == null || _barkShader == null) return null;
        bool leaves = m.Transparency != BaseMaterial3D.TransparencyEnum.Disabled;
        var sm = new ShaderMaterial { Shader = leaves ? _leafShader : _barkShader };
        if (m.AlbedoTexture != null) sm.SetShaderParameter("albedo_tex", m.AlbedoTexture);
        sm.SetShaderParameter("albedo", m.AlbedoColor);
        if (leaves) sm.SetShaderParameter("alpha_cut", m.Transparency == BaseMaterial3D.TransparencyEnum.AlphaScissor ? m.AlphaScissorThreshold : .45f);
        else
        {
            sm.SetShaderParameter("rough", m.Roughness);
            if (m.NormalEnabled && m.NormalTexture != null) { sm.SetShaderParameter("normal_tex", m.NormalTexture); sm.SetShaderParameter("has_normal", true); }
        }
        TreeShaders.Add(sm);
        return sm;
    }

    // ================================================================= Tom's tree pack (catalog.csv + LOD0/LOD1 GLBs)

    /// <summary>The species in assets/trees/vietnam (catalog.csv: file, biome, name, variant, lod, height). Canopy giants,
    /// figs and seasonal-forest trees go in the "big" pool, wetland-margin species in "wet". They come with two detail
    /// levels: the third is the second again, and the far one is a pair of crossed cards baked from the model in game
    /// (<see cref="BakeCards"/>; until then, the second level). No wind data in the models: it's made up from height.</summary>
    private void LoadPack()
    {
        const string dir = "res://assets/trees/vietnam/";
        if (!FileAccess.FileExists(dir + "catalog.csv"))
        {
            // Happened once: Godot imported the CSV as a translation and the export left the file itself out, so the
            // EXE had none of the pack's trees while the editor had them all. catalog.csv.import must say importer="keep".
            if (DirAccess.DirExistsAbsolute(dir)) GD.PushWarning("[trees] assets/trees/vietnam has models but no catalog.csv: the pack's trees are off.");
            return;
        }
        using var f = FileAccess.Open(dir + "catalog.csv", FileAccess.ModeFlags.Read);
        f.GetLine();
        while (!f.EofReached())
        {
            var c = f.GetLine().Split(',');
            if (c.Length < 8 || c[5] != "0") continue;
            string lod0 = dir + c[0], lod1 = dir + c[0].Replace("_LOD0", "_LOD1");
            if (!ResourceLoader.Exists(lod0) || !ResourceLoader.Exists(lod1)) continue;
            string pool = c[1] switch
            {
                "Bamboo grove" => "bamboo", "Village palm" => "palm", "Flowering accent" => "accent",
                _ when c[1].Contains("wetland") => "wet", _ => "big",
            };
            var l0 = MeshFromScene(ResourceLoader.Load<PackedScene>(lod0));
            var l1 = MeshFromScene(ResourceLoader.Load<PackedScene>(lod1));
            var box = l0.GetAabb();
            // The pack's leaves are a brighter, yellower green than the NoorForm jungle: pulled toward it.
            foreach (var mesh in new[] { l0, l1 })
                for (int si = 0; si < mesh.GetSurfaceCount(); si++)
                {
                    if (mesh.SurfaceGetMaterial(si) is not ShaderMaterial sm) continue;
                    if (sm.Shader == _leafShader) sm.SetShaderParameter("albedo", new Color(.7f, .8f, .66f));
                    // ...and some barks are pale (rosewood, crape myrtle, tung): darker and browner, like the jungle's.
                    else if (sm.Shader == _barkShader) sm.SetShaderParameter("albedo", new Color(.5f, .45f, .38f));
                }
            var lods = new[] { l0, l1, l1, l1 };
            _variants.Add(lods);
            // The trunk's core, not its outline: near the top of the range, buttresses, stilt roots and the separate stems
            // of a clump all counted, and bullets stopped on invisible 5 m pillars (Tom: "can't hit anything"). A low
            // percentile finds the ring of the main trunk; a clump (bamboo, clustering palms) has no main trunk, so its
            // stems are thin and shots mostly pass between them.
            float trunk = MeasureTrunk(l0, .4f, 1.8f, .2f) * 1.15f, foot = MeasureTrunk(l0, .02f, .45f, .2f) * 1.15f;
            bool clump = pool == "bamboo" || c[2].Contains("Areca") || c[2].Contains("fan palm");
            if (clump) { trunk = .1f; foot = .12f; }
            if (pool == "bamboo") foot = -1;   // walk through a clump (Tom: "they're like a wall")
            trunk = MathF.Min(trunk, 1.1f); foot = MathF.Min(foot, 1.3f);
            _trunkRadius.Add(trunk); _footRadius.Add(foot);
            _kinds.Add(new Kind(lods, trunk, foot, box.Size.Y, MathF.Max(box.Size.X, box.Size.Z) * .3f, pool, $"{c[2]} {c[4]}", lod1));
            BadWorldLink.Trees[BadWorldLink.TreeAsset(_kinds[^1].Name)] = lod1;
            if (OS.GetCmdlineUserArgs().Any(a => a.StartsWith("--treesizes"))) GD.Print($"[treesize] {c[2]} {c[4]} ({pool}): trunk {trunk:0.00} m, foot {foot:0.00} m, height {box.Size.Y:0.0}, crown {MathF.Max(box.Size.X, box.Size.Z) * .3f:0.0}, tris {l0.GetFaces().Length / 3}");
        }
        GD.Print($"[trees] tree pack: {string.Join(", ", _kinds.Where(k => k.Pool != "noor").GroupBy(k => k.Pool).Select(g => $"{g.Count()} {g.Key}"))}");
        if (_kinds.Any(k => k.Pool != "noor")) CallDeferred(MethodName.StartBake);
    }

    private void StartBake() => _ = BakeCards();

    /// <summary>The far detail level for the pack's trees: the model drawn from the side into a texture (an
    /// orthographic camera in a private little world, lit from the front), on two crossed cards.</summary>
    private async System.Threading.Tasks.Task BakeCards()
    {
        var vp = new SubViewport { Size = new Vector2I(256, 384), TransparentBg = true, OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        AddChild(vp);
        var env = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.ClearColor, BackgroundColor = new Color(0, 0, 0, 0), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(.42f, .46f, .4f), AmbientLightEnergy = .8f };
        vp.AddChild(new WorldEnvironment { Environment = env });
        vp.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-35, 20, 0), LightEnergy = .75f });
        var cam = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Near = .1f, Far = 400 };
        vp.AddChild(cam);
        var holder = new MeshInstance3D();
        vp.AddChild(holder);
        int baked = 0;
        for (int v = 0; v < _kinds.Count; v++)
        {
            var k = _kinds[v];
            if (k.Pool == "noor") continue;
            var box = k.Lods[1].GetAabb();
            float w = MathF.Max(box.Size.X, box.Size.Z), h = box.Size.Y;
            holder.Mesh = k.Lods[1];
            async System.Threading.Tasks.Task<StandardMaterial3D> Render(Vector2I size)
            {
                vp.Size = size;
                vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var img = vp.GetTexture().GetImage();
                img.GenerateMipmaps();
                var m = new StandardMaterial3D
                {
                    AlbedoTexture = ImageTexture.CreateFromImage(img), Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor, AlphaScissorThreshold = .4f,
                    CullMode = BaseMaterial3D.CullModeEnum.Disabled, VertexColorUseAsAlbedo = true, Roughness = 1,
                    TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
                };
                WetMaterials.Add((m, m.Roughness, m.AlbedoColor));
                return m;
            }
            // From the side...
            cam.Size = MathF.Max(h, w * 1.5f) * 1.02f;   // (keeps 2:3; Size is the vertical extent)
            cam.Rotation = Vector3.Zero;
            cam.Position = new Vector3(box.GetCenter().X, box.Position.Y + cam.Size / 2, box.GetCenter().Z + 200);
            var mat = await Render(new Vector2I(256, 384));
            // ...and from above (seen from a hill or a helicopter, crossed cards alone are thin lines).
            cam.Size = w * 1.02f;
            cam.RotationDegrees = new Vector3(-90, 0, 0);
            cam.Position = new Vector3(box.GetCenter().X, box.End.Y + 100, box.GetCenter().Z);
            var topMat = await Render(new Vector2I(256, 256));
            // Two crossed cards, as wide as the camera saw.
            float half = cam.Size / 1.5f / 2, top = cam.Size, y0 = box.Position.Y, cx = box.GetCenter().X, cz = box.GetCenter().Z;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            foreach (var (ax, az) in new[] { (1f, 0f), (0f, 1f) })
            {
                Vector3 P(float s2, float y) => new(cx + ax * s2 * half, y0 + y, cz + az * s2 * half);
                var n = new Vector3(-az, 0, ax);
                void V(float s2, float y, float u, float vv) { st.SetNormal(n); st.SetColor(Colors.White); st.SetUV(new Vector2(u, vv)); st.AddVertex(P(s2, y)); }
                V(-1, 0, 0, 1); V(1, 0, 1, 1); V(1, top, 1, 0);
                V(-1, 0, 0, 1); V(1, top, 1, 0); V(-1, top, 0, 0);
            }
            var card = st.Commit();
            card.SurfaceSetMaterial(0, mat);
            // The crown seen from above, a flat card two-thirds up.
            var st2 = new SurfaceTool();
            st2.Begin(Mesh.PrimitiveType.Triangles);
            float r2 = cam.Size / 2, yTop = y0 + h * .68f;
            void T(float a, float b, float u, float vv) { st2.SetNormal(Vector3.Up); st2.SetColor(Colors.White); st2.SetUV(new Vector2(u, vv)); st2.AddVertex(new Vector3(cx + a * r2, yTop, cz + b * r2)); }
            T(-1, -1, 0, 0); T(1, -1, 1, 0); T(1, 1, 1, 1);
            T(-1, -1, 0, 0); T(1, 1, 1, 1); T(-1, 1, 0, 1);
            st2.Commit(card);
            card.SurfaceSetMaterial(1, topMat);
            k.Lods[3] = card;
            k.Lods[2] = card;   // pack trees: cards from 140 m (they kept a 2-6k triangle model to 380 m: millions per frame)
            baked++;
        }
        vp.QueueFree();
        GD.Print($"[trees] baked far cards for {baked} pack trees");
        // Cells already drawn at the far level: again, with the cards.
        foreach (var cell in _cells.Values) if (cell.Lod >= 1) SetLod(cell, cell.Lod);
    }

    /// <summary>Wind for a model that has none (Tom's pack): sway grows with height, branches bend in the crown,
    /// leaves flutter, a phase per 2 m of crown so it doesn't move as one sheet.</summary>
    private static void MakeWind(Godot.Collections.Array arrays, bool leaves, float height)
    {
        var v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var uv2 = new Vector2[v.Length];
        var custom = new float[v.Length * 2];
        for (int i = 0; i < v.Length; i++)
        {
            float y = Math.Clamp(v[i].Y / MathF.Max(1, height), 0, 1);
            float bend = leaves ? Math.Clamp((y - .3f) / .7f, 0, 1) * .8f : Math.Clamp((y - .45f) / .55f, 0, 1) * .45f;
            uv2[i] = new Vector2(bend, leaves ? 1 : 0);
            uint hx = (uint)(int)MathF.Floor(v[i].X / 2), hz = (uint)(int)MathF.Floor(v[i].Z / 2), hy = (uint)(int)MathF.Floor(v[i].Y / 2);
            uint h = hx * 73856093u ^ hz * 19349663u ^ hy * 83492791u;
            custom[i * 2] = (h & 0xFFFF) / 65535f;
            custom[i * 2 + 1] = MathF.Pow(y, 1.5f) * .6f;
        }
        arrays[(int)Mesh.ArrayType.TexUV2] = uv2;
        arrays[(int)Mesh.ArrayType.Custom0] = custom;
    }

    /// <summary>Merge every MeshInstance3D of an imported tree scene into one mesh (one surface per material).</summary>
    private static ArrayMesh MeshFromScene(PackedScene scene)
    {
        var root = scene.Instantiate<Node>();
        var result = new ArrayMesh();
        float height = 1;
        foreach (var mi0 in root.FindChildren("*", "MeshInstance3D", true, false)) if (mi0 is MeshInstance3D { Mesh: { } m0 }) height = MathF.Max(height, m0.GetAabb().End.Y);
        void Walk(Node node, Transform3D parent)
        {
            var xf = node is Node3D n3 ? parent * n3.Transform : parent;
            if (node is MeshInstance3D { Mesh: { } mesh } mi)
            {
                for (int s = 0; s < mesh.GetSurfaceCount(); s++)
                {
                    var arrays = mesh.SurfaceGetArrays(s);
                    // NoorForm's wind data: TEXCOORD_1 arrives as UV2, TEXCOORD_2 as CUSTOM0. Re-adding a CUSTOM
                    // channel needs its format flags, so they're carried over from the imported surface.
                    long customFlags = 0;
                    if (mesh is ArrayMesh am)
                    {
                        long fmt = (long)am.SurfaceGetFormat(s);
                        int baseShift = (int)Mesh.ArrayFormat.FormatCustomBase, bits = (int)Mesh.ArrayFormat.FormatCustomBits;
                        for (int c = 0; c < 4; c++) customFlags |= fmt & ((long)Mesh.ArrayFormat.FormatCustomMask << (baseShift + c * bits));
                    }
                    for (int c = 0; c < 4; c++)
                        if ((customFlags & ((long)Mesh.ArrayFormat.FormatCustomMask << ((int)Mesh.ArrayFormat.FormatCustomBase + c * (int)Mesh.ArrayFormat.FormatCustomBits))) == 0)
                            arrays[(int)Mesh.ArrayType.Custom0 + c] = default;
                    if (arrays[(int)Mesh.ArrayType.TexUV2].VariantType == Variant.Type.Nil || arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array().Length == 0)
                    {
                        bool leafy = mi.GetActiveMaterial(s) is BaseMaterial3D lm && lm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled;
                        MakeWind(arrays, leafy, height);
                        customFlags = (long)Mesh.ArrayCustomFormat.RgFloat << (int)Mesh.ArrayFormat.FormatCustomBase;
                    }
                    if (xf != Transform3D.Identity)
                    {
                        var v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                        var n = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                        for (int k = 0; k < v.Length; k++) v[k] = xf * v[k];
                        for (int k = 0; k < n.Length; k++) n[k] = (xf.Basis * n[k]).Normalized();
                        arrays[(int)Mesh.ArrayType.Vertex] = v;
                        arrays[(int)Mesh.ArrayType.Normal] = n;
                    }
                    result.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, (Mesh.ArrayFormat)customFlags);
                    var material = mi.GetActiveMaterial(s);
                    if (material is BaseMaterial3D std && TreeShader(std) is { } shaded) material = shaded;
                    else if (material is BaseMaterial3D bm)
                    {
                        bm = (BaseMaterial3D)bm.Duplicate();
                        // Per-tree tint arrives as the instance colour, which only reaches albedo via vertex colour.
                        bm.VertexColorUseAsAlbedo = true;
                        // Leaf cards and billboards: visible from both sides.
                        if (bm.Transparency != BaseMaterial3D.TransparencyEnum.Disabled) bm.CullMode = BaseMaterial3D.CullModeEnum.Disabled;
                        WetMaterials.Add((bm, bm.Roughness, bm.AlbedoColor));
                        material = bm;
                    }
                    result.SurfaceSetMaterial(result.GetSurfaceCount() - 1, material);
                }
            }
            foreach (var child in node.GetChildren()) Walk(child, xf);
        }
        Walk(root, Transform3D.Identity);
        root.Free();
        return result;
    }

    /// <summary>Tests: the heart of the nearest bamboo grove to <paramref name="near"/> (dry ground, out of villages).</summary>
    internal Vector3? TestGrove(Vector3 near)
    {
        for (float r = 0; r < 1500; r += 12)
            for (float a = 0; a < MathF.Tau; a += 12 / MathF.Max(12, r))
            {
                float x = near.X + MathF.Cos(a) * r, z = near.Z + MathF.Sin(a) * r;
                var (fx, fz) = World.ToSample(x, z);
                int gx = (int)MathF.Round(fx), gz = (int)MathF.Round(fz);
                if (World.NearWater(gx, gz, 2) || Settlements.Current?.KeepClear(x, z, 4) == true) continue;
                if (Grove(x, z, World.NearWater(gx, gz, 15)) > .12f) return new Vector3(x, World.HeightAt(x, z), z);
            }
        return null;
    }

    /// <summary>Bamboo groves: slow value noise (~90 m between knots) above a threshold, lower by rivers. Negative
    /// outside a grove, 0 at its edge, rising toward its heart.</summary>
    private static float Grove(float x, float z, bool nearWater)
    {
        float fx = x / 90f + 4096, fz = z / 90f + 4096;
        int ix = (int)fx, iz = (int)fz;
        float u = fx - ix, v = fz - iz;
        u = u * u * (3 - 2 * u); v = v * v * (3 - 2 * v);
        float N(int a, int b) => Unit(Hash((uint)a, (uint)b, 777u));
        float n = (N(ix, iz) * (1 - u) + N(ix + 1, iz) * u) * (1 - v) + (N(ix, iz + 1) * (1 - u) + N(ix + 1, iz + 1) * u) * v;
        return n - (nearWater ? .6f : .74f);
    }

    private static float Unit(uint h) => (h & 0xFFFFFF) / (float)0x1000000;

    private static uint Hash(uint x, uint z, uint salt)
    {
        uint h = x * 374761393u + z * 668265263u + salt * 2246822519u;
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        h *= 2654435761u;
        return h ^ (h >> 15);
    }
}
