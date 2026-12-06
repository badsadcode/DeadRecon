#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace BadWorld.Bridge;

/// <summary>
/// Tom's terrain sculpting: height changes in metres, <b>added</b> to the generated ground. Kept on the foundation
/// terrain's sample grid, in blocks of <see cref="Block"/>² samples, and only where something changed. Because they
/// are differences, they survive the game changing its terrain code (a hill Tom flattened stays flattened by the same
/// amount). Format spec: docs/formats/OVERRIDES.md ("Height changes").
/// <code>
/// // game: wherever it reads ground height (drawing, collision, placement, water)
/// h = GeneratedHeight(x, z) + set.Heights?.At(x, z) ?? 0;
/// </code>
/// </summary>
public sealed class HeightEdits
{
    public const int Block = 64;
    private const string Magic = "BWHE";
    private readonly Dictionary<(int Bx, int Bz), float[]> _blocks = new();

    public HeightGrid Grid { get; }

    public HeightEdits(HeightGrid grid) { Grid = grid; }

    /// <summary>For the terrain a foundation describes (one grid across all its tiles; tiles share their edge samples).</summary>
    public static HeightGrid GridOf(TerrainSpec spec) => new()
    {
        Origin = [spec.Origin[0], spec.Origin[1]], Spacing = spec.Spacing,
        SamplesX = spec.TilesX * (spec.Samples - 1) + 1, SamplesZ = spec.TilesZ * (spec.Samples - 1) + 1,
    };

    public bool IsEmpty => _blocks.Count == 0;
    public int BlockCount => _blocks.Count;
    public IEnumerable<(int Bx, int Bz)> Blocks => _blocks.Keys;

    /// <summary>The change at one sample of the grid (0 where nothing changed or outside).</summary>
    public float Sample(int gx, int gz) =>
        _blocks.TryGetValue((gx >= 0 ? gx / Block : -1, gz >= 0 ? gz / Block : -1), out var b) ? b[(gz % Block) * Block + gx % Block] : 0f;

    /// <summary>Set the change at one sample (outside the grid: ignored).</summary>
    public void Set(int gx, int gz, float metres)
    {
        if (gx < 0 || gz < 0 || gx >= Grid.SamplesX || gz >= Grid.SamplesZ) return;
        var key = (gx / Block, gz / Block);
        if (!_blocks.TryGetValue(key, out var b))
        {
            if (metres == 0) return;
            _blocks[key] = b = new float[Block * Block];
        }
        b[(gz % Block) * Block + gx % Block] = metres;
    }

    /// <summary>The change at a world position (bilinear between samples, like the ground itself); 0 outside.</summary>
    public double At(double x, double z)
    {
        if (_blocks.Count == 0) return 0;
        double fx = (x - Grid.Origin[0]) / Grid.Spacing, fz = (z - Grid.Origin[1]) / Grid.Spacing;
        if (fx < 0 || fz < 0 || fx > Grid.SamplesX - 1 || fz > Grid.SamplesZ - 1) return 0;
        int gx = Math.Min((int)fx, Grid.SamplesX - 2), gz = Math.Min((int)fz, Grid.SamplesZ - 2);
        double ux = fx - gx, uz = fz - gz;
        return (Sample(gx, gz) * (1 - ux) + Sample(gx + 1, gz) * ux) * (1 - uz) + (Sample(gx, gz + 1) * (1 - ux) + Sample(gx + 1, gz + 1) * ux) * uz;
    }

    /// <summary>
    /// Add the changes to one tile of heights in metres (Samples × Samples, rows of X, as in the foundation). For games
    /// whose runtime terrain uses the exported grid; others use <see cref="At"/>.
    /// </summary>
    public void AddTo(float[] heights, int tileX, int tileZ, int samples)
    {
        if (_blocks.Count == 0) return;
        int cells = samples - 1, x0 = tileX * cells, z0 = tileZ * cells;
        for (int j = 0; j < samples; j++)
        for (int i = 0; i < samples; i++)
            heights[j * samples + i] += Sample(x0 + i, z0 + j);
    }

    /// <summary>Drop blocks with no change left (after sculpting back to the original).</summary>
    public void Trim()
    {
        foreach (var key in _blocks.Where(kv => kv.Value.All(v => Math.Abs(v) < 0.005f)).Select(kv => kv.Key).ToList()) _blocks.Remove(key);
    }

    // ------------------------------------------------------------------ file

    /// <summary>
    /// Binary file: "BWHE", int32 version 1, int32 block size, float32 step (metres per unit), int32 block count; then
    /// per block int32 bx, int32 bz and block² int16 values (rows of X), little-endian. Values are rounded to the step.
    /// </summary>
    public byte[] ToBytes(float step = 0.01f)
    {
        Trim();
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms, Encoding.ASCII);
        w.Write(Encoding.ASCII.GetBytes(Magic));
        w.Write(1); w.Write(Block); w.Write(step); w.Write(_blocks.Count);
        foreach (var (key, b) in _blocks.OrderBy(kv => kv.Key.Bz).ThenBy(kv => kv.Key.Bx))
        {
            w.Write(key.Bx); w.Write(key.Bz);
            foreach (var v in b) w.Write((short)Math.Clamp(Math.Round(v / step), short.MinValue, short.MaxValue));
        }
        w.Flush();
        return ms.ToArray();
    }

    public static HeightEdits FromBytes(byte[] data, HeightGrid grid)
    {
        using var r = new BinaryReader(new MemoryStream(data), Encoding.ASCII);
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != Magic) throw new InvalidDataException("Not a BadWORLD height changes file.");
        int version = r.ReadInt32(), block = r.ReadInt32();
        if (version != 1 || block != Block) throw new InvalidDataException($"Height changes version {version}, block {block}: not supported.");
        float step = r.ReadSingle();
        int count = r.ReadInt32();
        var e = new HeightEdits(grid);
        for (int n = 0; n < count; n++)
        {
            var key = (r.ReadInt32(), r.ReadInt32());
            var b = new float[Block * Block];
            for (int k = 0; k < b.Length; k++) b[k] = r.ReadInt16() * step;
            e._blocks[key] = b;
        }
        return e;
    }
}

/// <summary>The sample grid height changes are kept on (the foundation terrain's, across all tiles).</summary>
public sealed class HeightGrid
{
    /// <summary>World X, Z of sample (0, 0).</summary>
    public double[] Origin { get; set; } = [0, 0];
    public double Spacing { get; set; } = 2;
    public int SamplesX { get; set; }
    public int SamplesZ { get; set; }

    /// <summary>Same grid? (Otherwise the changes would land in the wrong places: the game skips them all.)</summary>
    public bool SameAs(HeightGrid o) =>
        Math.Abs(Origin[0] - o.Origin[0]) < 1e-6 && Math.Abs(Origin[1] - o.Origin[1]) < 1e-6 && Math.Abs(Spacing - o.Spacing) < 1e-9
        && SamplesX == o.SamplesX && SamplesZ == o.SamplesZ;

    public override string ToString() => $"{SamplesX}×{SamplesZ} samples every {Spacing} m from ({Origin[0]}, {Origin[1]})";
}

/// <summary>In the overrides file: where Tom's height changes are, and the grid they were made on.</summary>
public sealed class HeightEditsRef
{
    /// <summary>The binary file, relative to the overrides file's folder.</summary>
    public string File { get; set; } = "";
    public HeightGrid Grid { get; set; } = new();
    /// <summary>Number of 64×64 blocks (for people reading the JSON).</summary>
    public int Blocks { get; set; }
    /// <summary>Biggest raise and lower in metres (for people reading the JSON).</summary>
    [JsonPropertyName("range")] public double[]? Range { get; set; }
}
