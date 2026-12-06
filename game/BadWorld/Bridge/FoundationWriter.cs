#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace BadWorld.Bridge;

/// <summary>
/// For games: collects what the generators made and writes a foundation folder.
/// <code>
/// var w = new FoundationWriter(dir, "deadrecon", "jungle", new GeneratorInfo { Tool = "DeadRecon", Version = "0.9" });
/// w.AddAsset(new AssetDef { Id = "deadrecon:tree/jungle_01", ... });
/// w.Add("trees", new Placement { Id = "deadrecon:tree/12_40/3", Asset = "deadrecon:tree/jungle_01", ... });
/// w.Save();
/// </code>
/// Writing goes to a staging folder that replaces the old foundation only when everything is written, so a failed
/// export leaves the previous one intact.
/// </summary>
public sealed class FoundationWriter
{
    private readonly string _folder, _staging;
    private readonly Dictionary<string, ObjectLayer> _layers = new();
    private readonly Dictionary<string, string> _layerNames = new();
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);

    public Foundation Foundation { get; }
    public SplineSet Splines { get; } = new();
    /// <summary>The folder files are being written to until <see cref="Save"/>; terrain tiles go in here.</summary>
    public string StagingFolder => _staging;

    public FoundationWriter(string folder, string game, string world, GeneratorInfo generator)
    {
        _folder = Path.GetFullPath(folder);
        _staging = _folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".staging";
        if (Directory.Exists(_staging)) Directory.Delete(_staging, true);
        Directory.CreateDirectory(_staging);
        Foundation = new Foundation { Game = game, World = world, Generator = generator };   // no time: same world, same bytes
    }

    public void AddAsset(AssetDef asset)
    {
        if (Foundation.Assets.Any(a => a.Id == asset.Id)) return;
        Foundation.Assets.Add(asset);
    }

    public void NameLayer(string layer, string name) => _layerNames[layer] = name;

    /// <summary>Describe a kind of gameplay marker (once per type; markers refer to it by id).</summary>
    public void AddMarkerType(MarkerType type)
    {
        if (Foundation.MarkerTypes.Any(t => t.Id == type.Id)) return;
        Foundation.MarkerTypes.Add(type);
    }

    /// <summary>Add a generated object. Ids must be unique across the whole foundation.</summary>
    public void Add(string layer, Placement p)
    {
        if (string.IsNullOrWhiteSpace(p.Id)) throw new ArgumentException("A placement needs an id.");
        if (!_ids.Add(p.Id)) throw new InvalidOperationException($"Duplicate object id '{p.Id}': ids must be unique and stable.");
        if (!_layers.TryGetValue(layer, out var l)) _layers[layer] = l = new ObjectLayer { Layer = layer };
        l.Objects.Add(p);
    }

    public void AddSpline(Spline s) => Splines.Splines.Add(s);

    /// <summary>Write one terrain tile (row-major, Z rows of X samples) in the spec's encoding.</summary>
    public void WriteTile(string relativePath, ushort[] samples) => TerrainTiles.Write(Path.Combine(_staging, relativePath), samples);

    public void Save()
    {
        foreach (var (id, layer) in _layers.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            // Sorted by id: the same world exports the same bytes, so Git diffs show real changes only.
            layer.Objects.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            string file = $"objects/{id}.json";
            Json.WriteAllTextAtomic(Path.Combine(_staging, file), Json.OnePerLine(
                [new("format", layer.Format), new("layer", layer.Layer)], "objects", layer.Objects));
            Foundation.Layers.Add(new LayerRef
            {
                Id = id, Name = _layerNames.GetValueOrDefault(id, id), File = file, Count = layer.Objects.Count,
            });
        }
        if (Splines.Splines.Count > 0)
        {
            Foundation.Splines = "splines.json";
            Json.Write(Path.Combine(_staging, "splines.json"), Splines);
        }
        Foundation.Assets.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        Json.Write(Path.Combine(_staging, Foundation.FileName), Foundation);

        // Swap: old -> .old, staging -> folder, delete .old. A failure before the swap leaves the old export alone.
        string old = _folder + ".old";
        if (Directory.Exists(old)) Directory.Delete(old, true);
        if (Directory.Exists(_folder)) Directory.Move(_folder, old);
        Directory.Move(_staging, _folder);
        if (Directory.Exists(old)) Directory.Delete(old, true);
    }
}

/// <summary>Raw little-endian uint16 heightfield tiles (<c>.r16</c>).</summary>
public static class TerrainTiles
{
    public static ushort[] Read(string path, int samples)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int count = samples * samples;
        if (bytes.Length != count * 2) throw new InvalidDataException($"{path}: expected {count * 2} bytes for {samples}² samples, found {bytes.Length}.");
        var data = new ushort[count];
        Buffer.BlockCopy(bytes, 0, data, 0, bytes.Length);
        if (!BitConverter.IsLittleEndian) for (int i = 0; i < count; i++) data[i] = (ushort)((data[i] >> 8) | (data[i] << 8));
        return data;
    }

    public static void Write(string path, ushort[] data)
    {
        var bytes = new byte[data.Length * 2];
        Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
        if (!BitConverter.IsLittleEndian) for (int i = 0; i < bytes.Length; i += 2) (bytes[i], bytes[i + 1]) = (bytes[i + 1], bytes[i]);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, bytes);
    }
}
