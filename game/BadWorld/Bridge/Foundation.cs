#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json.Serialization;
using System.Threading;

namespace BadWorld.Bridge;

/// <summary>
/// What a game exports for BadWORLD to show: terrain, the assets it uses, and every object its generators placed,
/// each with a stable id. Read-only for BadWORLD; Tom's changes go into <see cref="Overrides"/>.
/// Format spec: docs/formats/FOUNDATION.md.
/// </summary>
public sealed class Foundation
{
    public const string FormatId = "badworld.foundation/1";

    public string Format { get; set; } = FormatId;
    /// <summary>Game id, also the prefix of its object ids (<c>deadrecon</c>).</summary>
    public string Game { get; set; } = "";
    /// <summary>Which world of the game (<c>jungle</c>).</summary>
    public string World { get; set; } = "";
    public GeneratorInfo Generator { get; set; } = new();
    /// <summary>
    /// When it was exported. Not written by <see cref="FoundationWriter"/> (two exports of the same world must be the
    /// same bytes); when it's missing, <see cref="Load"/> takes foundation.json's file time.
    /// </summary>
    public DateTimeOffset? Exported { get; set; }
    public SpaceInfo Space { get; set; } = new();
    /// <summary>Area this export covers (it may be a region of a larger world).</summary>
    public Bounds Bounds { get; set; } = new();
    public TerrainSpec? Terrain { get; set; }
    public List<AssetDef> Assets { get; set; } = new();
    /// <summary>The kinds of gameplay markers this game exports (NPC spawns, patrols, loot...), described once.</summary>
    public List<MarkerType> MarkerTypes { get; set; } = new();
    public List<LayerRef> Layers { get; set; } = new();
    /// <summary>Optional file of splines (rivers, roads), relative to the foundation folder.</summary>
    public string? Splines { get; set; }

    public const string FileName = "foundation.json";

    public static Foundation Load(string folder)
    {
        var f = Json.Read<Foundation>(Path.Combine(folder, FileName));
        if (f.Format != FormatId) throw new InvalidDataException($"Unknown foundation format '{f.Format}' (expected {FormatId}).");
        f.Exported ??= File.GetLastWriteTimeUtc(Path.Combine(folder, FileName));
        return f;
    }

    public ObjectLayer LoadLayer(string folder, LayerRef layer)
    {
        var l = Json.Read<ObjectLayer>(Path.Combine(folder, layer.File));
        if (l.Format != ObjectLayer.FormatId) throw new InvalidDataException($"{layer.File}: unknown format '{l.Format}'.");
        return l;
    }

    public SplineSet? LoadSplines(string folder) =>
        Splines is null ? null : Json.Read<SplineSet>(Path.Combine(folder, Splines));
}

public sealed class GeneratorInfo
{
    /// <summary>The game or tool that generated the world.</summary>
    public string Tool { get; set; } = "";
    public string Version { get; set; } = "";
    public string? Commit { get; set; }
    /// <summary>World seed, as a string: seeds are unsigned 64-bit and JSON numbers are not safe above 2^53.</summary>
    public string? Seed { get; set; }
}

public sealed class SpaceInfo
{
    public string Units { get; set; } = "meters";
    public string Up { get; set; } = "+Y";
    public string Handedness { get; set; } = "right";
    /// <summary>Which axis points north, if the game has one (DeadRecon: -Z).</summary>
    public string? North { get; set; }
    public string? Note { get; set; }
}

public sealed class Bounds
{
    public Vec3d Min { get; set; }
    public Vec3d Max { get; set; }
    public bool ContainsXZ(Vec3d p) => p.X >= Min.X && p.X <= Max.X && p.Z >= Min.Z && p.Z <= Max.Z;
}

/// <summary>
/// Heightfield tiles on one regular grid. Neighbouring tiles share their edge samples, so a tile of
/// <see cref="Samples"/> samples covers (Samples - 1) * Spacing metres.
/// </summary>
public sealed class TerrainSpec
{
    /// <summary>World X, Z of the first sample of tile (0, 0): the minimum-X, minimum-Z corner.</summary>
    public double[] Origin { get; set; } = [0, 0];
    public int Samples { get; set; } = 513;
    public double Spacing { get; set; } = 2;
    public int TilesX { get; set; }
    public int TilesZ { get; set; }
    public HeightEncoding Encoding { get; set; } = new();
    /// <summary>Height tile path pattern, relative to the foundation folder: <c>terrain/h_{x}_{z}.r16</c>.</summary>
    public string Height { get; set; } = "terrain/h_{x}_{z}.r16";
    /// <summary>Optional water surface tiles, same encoding; the raw value 0 means dry.</summary>
    public string? Water { get; set; }
    /// <summary>
    /// The game adds Tom's height changes wherever it reads ground height (<see cref="HeightEdits"/>). Without it
    /// BadWORLD doesn't offer sculpting: changes the game ignores would only mislead.
    /// </summary>
    public bool HeightEdits { get; set; }

    [JsonIgnore] public double TileSize => (Samples - 1) * Spacing;
    public string HeightPath(int x, int z) => Height.Replace("{x}", x.ToString()).Replace("{z}", z.ToString());
    public string? WaterPath(int x, int z) => Water?.Replace("{x}", x.ToString()).Replace("{z}", z.ToString());
}

public sealed class HeightEncoding
{
    /// <summary>Only <c>uint16-le</c> for now: metres = min + value * step.</summary>
    public string Type { get; set; } = "uint16-le";
    public double Min { get; set; } = -100;
    public double Step { get; set; } = 0.05;
    public double Decode(ushort v) => Min + v * Step;
    public ushort Encode(double metres) => (ushort)Math.Clamp(Math.Round((metres - Min) / Step), 0, ushort.MaxValue);
}

/// <summary>A model the game uses, so BadWORLD can draw it and offer it for placing.</summary>
public sealed class AssetDef
{
    /// <summary>Stable asset id (<c>deadrecon:tree/jungle_01</c>).</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Shelf category: trees, rocks, props, buildings...</summary>
    public string Category { get; set; } = "";
    /// <summary>GLB or glTF file, relative to the foundation folder (it may point into the game: <c>../../assets/x.glb</c>).</summary>
    public string? File { get; set; }
    /// <summary>The model's bounds at scale 1, for picking, proxies and placement before the mesh loads.</summary>
    public Bounds? Bounds { get; set; }
    /// <summary>How the game refers to it, if different (<c>res://assets/trees/x.glb</c>).</summary>
    public string? EnginePath { get; set; }
    /// <summary>Can Tom place more of these by hand? False for things only a generator should make.</summary>
    public bool Placeable { get; set; } = true;
    /// <summary>
    /// What's solid when the game spawns it by hand-placement and the model has no collision of its own:
    /// <see cref="CollisionNone"/>, <see cref="CollisionBox"/> (the default when null), <see cref="CollisionConvex"/> or
    /// <see cref="CollisionMesh"/> (the words of Noor Interchange's <c>extras.noor.collision</c>). Models that bring
    /// their own collision nodes (<c>-colonly</c>, <c>-convcolonly</c>, <c>-col</c>, <c>extras.noor.collision</c>) use those.
    /// </summary>
    public string? Collision { get; set; }

    public const string CollisionNone = "none", CollisionBox = "box", CollisionConvex = "convex", CollisionMesh = "mesh";
    public static readonly string[] CollisionModes = [CollisionNone, CollisionBox, CollisionConvex, CollisionMesh];
}

public sealed class LayerRef
{
    /// <summary>Layer id (<c>trees</c>, <c>landmarks</c>).</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Objects file, relative to the foundation folder.</summary>
    public string File { get; set; } = "";
    /// <summary>The objects in it, for the outline before the file is read.</summary>
    public int Count { get; set; }
}

public sealed class ObjectLayer
{
    public const string FormatId = "badworld.objects/1";
    public string Format { get; set; } = FormatId;
    public string Layer { get; set; } = "";
    public List<Placement> Objects { get; set; } = new();
}

/// <summary>One generated object. Keys are short because a forest has a hundred thousand of them.</summary>
public sealed class Placement
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("asset")] public string Asset { get; set; } = "";
    [JsonPropertyName("p")] public Vec3d Position { get; set; }
    [JsonPropertyName("r")] public Quaternion Rotation { get; set; } = Quaternion.Identity;
    [JsonPropertyName("s")] public Vector3 Scale { get; set; } = Vector3.One;
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("tags")] public List<string>? Tags { get; set; }
    /// <summary>
    /// What the game can't apply to this object: <c>move</c>, <c>delete</c>, <c>replace</c> (e.g. a town other
    /// systems refer to can be moved but not deleted). BadWORLD doesn't offer those edits.
    /// </summary>
    [JsonPropertyName("locks")] public List<string>? Locks { get; set; }
    /// <summary>Markers: property values by field name, written invariantly ("3", "true", "1.5", "rifle").</summary>
    [JsonPropertyName("props")] public Dictionary<string, string>? Props { get; set; }
    /// <summary>Path markers (patrols, routes): the points, in world space.</summary>
    [JsonPropertyName("points")] public List<Vec3d>? Points { get; set; }

    [JsonIgnore]
    public Xform Xform
    {
        get => new(Position, Rotation, Scale);
        set { Position = value.Position; Rotation = value.Rotation; Scale = value.Scale; }
    }

    public const string LockMove = "move", LockDelete = "delete", LockReplace = "replace";
    /// <summary>The game can only turn this object about the up axis (it stores a heading, not a full rotation).</summary>
    public const string LockTilt = "tilt";
    /// <summary>The game can't scale this object (it builds it at its own size).</summary>
    public const string LockScale = "scale";
    /// <summary>The game can scale this object evenly only (one size, not width, height and depth apart).</summary>
    public const string LockScaleAxes = "scale-axes";
    /// <summary>The game stands this object on the ground wherever it is: its height can't be set (it keeps its
    /// generated height above the ground when moved).</summary>
    public const string LockHeight = "height";
}

public sealed class SplineSet
{
    public const string FormatId = "badworld.splines/1";
    public string Format { get; set; } = FormatId;
    public List<Spline> Splines { get; set; } = new();
}

/// <summary>A river, road or path: a polyline with an optional width per point.</summary>
public sealed class Spline
{
    public string Id { get; set; } = "";
    /// <summary><c>river</c>, <c>road</c>, <c>track</c>...</summary>
    public string Kind { get; set; } = "";
    public List<Vec3d> Points { get; set; } = new();
    public List<float>? Widths { get; set; }
}

/// <summary>
/// A kind of gameplay marker (an NPC spawn, a guard post, a patrol route, loot...). The game describes it once;
/// BadWORLD draws its markers as pins (or lines, for paths) and builds inspector fields from <see cref="Fields"/>.
/// A marker is an object whose <see cref="Placement.Asset"/> is a marker type id.
/// </summary>
public sealed class MarkerType
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Pin colour, "#rrggbb".</summary>
    public string Color { get; set; } = "#e9a23b";
    /// <summary><c>point</c> (a place and a heading) or <c>path</c> (a place plus points: patrols, routes).</summary>
    public string Shape { get; set; } = "point";
    /// <summary>Can Tom add markers of this kind? (The game must be able to spawn them from data.)</summary>
    public bool Placeable { get; set; } = true;
    public List<MarkerField> Fields { get; set; } = new();
    public string? Description { get; set; }

    public const string Point = "point", Path = "path";
}

/// <summary>One property of a marker type. Values are strings written invariantly.</summary>
public sealed class MarkerField
{
    public string Name { get; set; } = "";
    public string? Label { get; set; }
    /// <summary><c>int</c>, <c>float</c>, <c>bool</c>, <c>text</c> or <c>enum</c>.</summary>
    public string Type { get; set; } = "text";
    public string Default { get; set; } = "";
    /// <summary>Allowed values for <c>enum</c>.</summary>
    public List<string>? Options { get; set; }
    public double? Min { get; set; }
    public double? Max { get; set; }
    public string? Help { get; set; }

    /// <summary>Is this a value this field accepts? (Numbers in range, an option of an enum, true/false.)</summary>
    public bool Accepts(string value)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        switch (Type)
        {
            case "int":
                if (!long.TryParse(value, System.Globalization.NumberStyles.Integer, inv, out long i)) return false;
                return (Min is null || i >= Min) && (Max is null || i <= Max);
            case "float":
                if (!double.TryParse(value, System.Globalization.NumberStyles.Float, inv, out double d) || !double.IsFinite(d)) return false;
                return (Min is null || d >= Min) && (Max is null || d <= Max);
            case "bool": return value is "true" or "false";
            case "enum": return Options?.Contains(value) == true;
            default: return true;
        }
    }
}
