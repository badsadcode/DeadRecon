using System.Linq;
using Godot;
using System.Collections.Generic;
using System;
using System.IO;
using System.Text.Json;

namespace DeadRecon.World;

/// <summary>
/// The baked world as written by tools/WorldBaker: height and water tiles on one global sample grid.
/// Read-only after <see cref="Load"/>, so any thread may sample it.
/// <para>Godot coordinates: the region is centred on the origin, +X east, +Z south, Y up, metres.
/// "Global sample" (gx, gz) counts samples from the region's north-west corner.</para>
/// </summary>
public sealed class BakedWorld
{
    public string Name { get; private init; } = "";
    public float Spacing { get; private init; }        // metres between samples
    public int TileSamples { get; private init; }      // samples per tile side (tiles share edges)
    public int TilesPerSide { get; private init; }
    public int SamplesPerSide => TilesPerSide * (TileSamples - 1) + 1;
    public float Size => (SamplesPerSide - 1) * Spacing;
    public float Half => Size * .5f;

    private float _min, _step;
    private ushort[][] _height = Array.Empty<ushort[]>(), _water = Array.Empty<ushort[]>();

    public static BakedWorld Load(string dir)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "world.json")));
        var root = doc.RootElement;
        if (root.GetProperty("format").GetString() != "deadrecon.world/1") throw new InvalidDataException("Unknown world format.");
        var tiles = root.GetProperty("tiles");
        var enc = root.GetProperty("encoding");
        var w = new BakedWorld
        {
            Name = root.GetProperty("name").GetString() ?? "",
            Spacing = (float)tiles.GetProperty("spacing").GetDouble(),
            TileSamples = tiles.GetProperty("samples").GetInt32(),
            TilesPerSide = tiles.GetProperty("perSide").GetInt32(),
        };
        w._min = (float)enc.GetProperty("min").GetDouble();
        w._step = (float)enc.GetProperty("step").GetDouble();
        int count = w.TilesPerSide * w.TilesPerSide;
        w._height = new ushort[count][];
        w._water = new ushort[count][];
        for (int tz = 0; tz < w.TilesPerSide; tz++)
        for (int tx = 0; tx < w.TilesPerSide; tx++)
        {
            w._height[tz * w.TilesPerSide + tx] = ReadTile(Path.Combine(dir, "tiles", $"h_{tx}_{tz}.r16"), w.TileSamples);
            w._water[tz * w.TilesPerSide + tx] = ReadTile(Path.Combine(dir, "tiles", $"w_{tx}_{tz}.r16"), w.TileSamples);
        }
        w.MarkRivers(w.EndAtLakes(RiverRibbons.Load(dir)));
        w.FillWaterHoles();
        return w;
    }

    /// <summary>
    /// The generator marks some riverbed samples dry although their ground is below the water right beside them
    /// (Tom: gaps in the river, bare bed showing through strips of water). Flood them: a dry sample lower than a wet
    /// neighbour's surface takes that surface (the lowest such neighbour, so water never climbs), a few passes so
    /// strips two or three samples wide fill too. Shared tile edges are written in both tiles.
    /// </summary>
    private void FillWaterHoles()
    {
        int n = SamplesPerSide, filled = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int pass = 0; pass < 4; pass++)
        {
            var add = new System.Collections.Concurrent.ConcurrentBag<(int, int, ushort)>();
            System.Threading.Tasks.Parallel.For(1, n - 1, gz =>
            {
                for (int gx = 1; gx < n - 1; gx++)
                {
                    if (Raw(_water, gx, gz) != 0) continue;
                    // Not beside the carved rivers: their banks start at the waterline, and flooding them doubled the
                    // river's width with flat sheets (Tom's dump, 26 Nov). Lakes and pools only.
                    if (_nearRiver.Length > 0 && _nearRiver[gz * n + gx]) continue;
                    ushort ground = Raw(_height, gx, gz), best = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        ushort v = Raw(_water, gx + (k == 0 ? 1 : k == 1 ? -1 : 0), gz + (k == 2 ? 1 : k == 3 ? -1 : 0));
                        if (v > ground + 1 && (best == 0 || v < best)) best = v;   // at least 5 cm of water over it
                    }
                    if (best != 0) add.Add((gx, gz, best));
                }
            });
            if (add.IsEmpty) break;
            foreach (var (gx, gz, v) in add) { SetWater(gx, gz, v); filled++; }
        }
        Godot.GD.Print($"[world] filled {filled} holes in the rivers ({clock.ElapsedMilliseconds} ms)");
    }

    private bool[] _river = Array.Empty<bool>(), _nearRiver = Array.Empty<bool>();

    /// <summary>Samples a river ribbon covers (RiverRibbons draws their water; the grid water leaves them out).</summary>
    public bool IsRiver(int gx, int gz)
    {
        int n = SamplesPerSide;
        return _river.Length > 0 && gx >= 0 && gz >= 0 && gx < n && gz < n && _river[gz * n + gx];
    }

    /// <summary>A river that flows into a lake ends where the lake begins: from the first point whose water is the
    /// lake's (well below the river's own surface, for several points running), the lake draws the water.</summary>
    private List<RiverRibbons.Line> EndAtLakes(List<RiverRibbons.Line> lines)
    {
        bool Lake(RiverRibbons.Line l, int i)
        {
            var (fx, fz) = ToSample(l.X[i], l.Z[i]);
            float w = Water((int)MathF.Round(fx), (int)MathF.Round(fz));
            return !float.IsNaN(w) && w < l.S[i] - .3f;
        }
        var list = new List<RiverRibbons.Line>();
        foreach (var l in lines)
        {
            int end = l.X.Length;
            for (int i = 0; i + 5 < l.X.Length; i++)
                if (Enumerable.Range(i, 5).All(j => Lake(l, j))) { end = i + 1; break; }
            if (end >= l.X.Length) { list.Add(l); continue; }
            if (end < 3) continue;
            T[] Cut<T>(T[] a) => a[..end];
            // Its last 20 m ease down to the lake's level, so it runs into the lake instead of ending in a step.
            var surface = Cut(l.S);
            var (lx, lz) = ToSample(l.X[end - 1], l.Z[end - 1]);
            float lake = Water((int)MathF.Round(lx), (int)MathF.Round(lz));
            if (!float.IsNaN(lake))
                for (int j = Math.Max(0, end - 10); j < end; j++)
                {
                    float t = (j - (end - 10)) / 9f;
                    surface[j] = MathF.Min(surface[j], surface[j] + (lake + .02f - surface[j]) * Math.Clamp(t, 0, 1));
                }
            list.Add(new RiverRibbons.Line(Cut(l.X), Cut(l.Z), surface, Cut(l.W), Cut(l.D)));
            GD.Print($"[rivers] a river ends in a lake after {end * 2} m of its {l.X.Length * 2} m");
        }
        RiverRibbons.Lines = list;
        return list;
    }

    private void MarkRivers(List<RiverRibbons.Line> lines)
    {
        if (lines.Count == 0) return;
        int n = SamplesPerSide;
        _river = new bool[n * n];
        _nearRiver = new bool[n * n];
        foreach (var l in lines)
            for (int i = 0; i < l.X.Length; i++)
            {
                float r = l.W[i] / 2 + 2.5f, near = l.W[i] / 2 + 20;
                var (fx, fz) = ToSample(l.X[i], l.Z[i]);
                int rr = (int)MathF.Ceiling(near / Spacing);
                for (int dz = -rr; dz <= rr; dz++)
                for (int dx = -rr; dx <= rr; dx++)
                {
                    int gx = (int)MathF.Round(fx) + dx, gz = (int)MathF.Round(fz) + dz;
                    if (gx < 0 || gz < 0 || gx >= n || gz >= n) continue;
                    float wx = SampleToWorld(gx) - l.X[i], wz = SampleToWorld(gz) - l.Z[i];
                    float d2 = wx * wx + wz * wz;
                    if (d2 <= near * near) _nearRiver[gz * n + gx] = true;
                    // (Not lake water at another level: the lake draws that, or there'd be a hole in it.)
                    float wl = Water(gx, gz);
                    if (d2 <= r * r && (float.IsNaN(wl) || MathF.Abs(wl - l.S[i]) < .35f)) _river[gz * n + gx] = true;
                }
            }
    }

    private void SetWater(int gx, int gz, ushort v)
    {
        int cells = TileSamples - 1;
        for (int tz = Math.Max(0, (gz - 1) / cells); tz <= Math.Min(TilesPerSide - 1, gz / cells); tz++)
        for (int tx = Math.Max(0, (gx - 1) / cells); tx <= Math.Min(TilesPerSide - 1, gx / cells); tx++)
        {
            int lx = gx - tx * cells, lz = gz - tz * cells;
            if (lx < 0 || lz < 0 || lx > cells || lz > cells) continue;
            _water[tz * TilesPerSide + tx][lz * TileSamples + lx] = v;
        }
    }

    /// <summary>
    /// Raise (or lower) the ground at a global sample by <paramref name="metres"/>, in every tile that holds it (tiles
    /// share their edge samples). For Tom's sculpting from BadWORLD, applied once right after loading, so drawing,
    /// collision, placement and water all read the reshaped ground through <see cref="Ground"/>.
    /// </summary>
    public void AddGround(int gx, int gz, float metres)
    {
        if (gx < 0 || gz < 0 || gx >= SamplesPerSide || gz >= SamplesPerSide || metres == 0) return;
        int cells = TileSamples - 1;
        int v = Math.Clamp(Raw(_height, gx, gz) + (int)MathF.Round(metres / _step), 0, ushort.MaxValue);
        for (int tz = Math.Max(0, (gz - 1) / cells); tz <= Math.Min(TilesPerSide - 1, gz / cells); tz++)
        for (int tx = Math.Max(0, (gx - 1) / cells); tx <= Math.Min(TilesPerSide - 1, gx / cells); tx++)
        {
            int lx = gx - tx * cells, lz = gz - tz * cells;
            if (lx < 0 || lz < 0 || lx > cells || lz > cells) continue;
            _height[tz * TilesPerSide + tx][lz * TileSamples + lx] = (ushort)v;
        }
    }

    private static ushort[] ReadTile(string path, int samples)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length != samples * samples * 2) throw new InvalidDataException($"Tile has the wrong size: {path}");
        var data = new ushort[samples * samples];
        Buffer.BlockCopy(bytes, 0, data, 0, bytes.Length);
        return data;
    }

    private ushort Raw(ushort[][] layer, int gx, int gz)
    {
        int last = SamplesPerSide - 1, cells = TileSamples - 1;
        gx = Math.Clamp(gx, 0, last); gz = Math.Clamp(gz, 0, last);
        int tx = Math.Min(gx / cells, TilesPerSide - 1), tz = Math.Min(gz / cells, TilesPerSide - 1);
        return layer[tz * TilesPerSide + tx][(gz - tz * cells) * TileSamples + gx - tx * cells];
    }

    /// <summary>Ground height (m) at a global sample (clamped to the region).</summary>
    public float Ground(int gx, int gz) => _min + Raw(_height, gx, gz) * _step;

    /// <summary>Water surface (m) at a global sample, or NaN where dry.</summary>
    public float Water(int gx, int gz)
    {
        ushort v = Raw(_water, gx, gz);
        return v == 0 ? float.NaN : _min + v * _step;
    }

    public bool IsWet(int gx, int gz) => Raw(_water, gx, gz) != 0;

    /// <summary>Global sample coordinate (fractional) of a Godot world position.</summary>
    public (float gx, float gz) ToSample(float x, float z) => ((x + Half) / Spacing, (z + Half) / Spacing);

    public float SampleToWorld(int g) => g * Spacing - Half;

    /// <summary>Model export (--exportmodels): every builder sees flat ground at height 0.</summary>
    public static bool Flat;

    /// <summary>Bilinear ground height at a Godot world position.</summary>
    public float HeightAt(float x, float z)
    {
        if (Flat) return 0;
        var (fx, fz) = ToSample(x, z);
        int ix = (int)MathF.Floor(fx), iz = (int)MathF.Floor(fz);
        float u = fx - ix, v = fz - iz;
        float a = Ground(ix, iz), b = Ground(ix + 1, iz), c = Ground(ix, iz + 1), d = Ground(ix + 1, iz + 1);
        return (a * (1 - u) + b * u) * (1 - v) + (c * (1 - u) + d * u) * v;
    }

    /// <summary>True if any sample within <paramref name="radius"/> samples is water.</summary>
    public bool NearWater(int gx, int gz, int radius)
    {
        for (int dz = -radius; dz <= radius; dz += Math.Max(1, radius))
        for (int dx = -radius; dx <= radius; dx += Math.Max(1, radius))
            if (IsWet(gx + dx, gz + dz)) return true;
        return false;
    }
}
