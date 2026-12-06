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
/// Tom's changes to a game's generated world, kept apart from the generators: changes to generated objects (by
/// stable id), objects placed by hand, and notes. Lives in the game's repository; the game applies it at load.
/// Format spec: docs/formats/OVERRIDES.md.
/// </summary>
public sealed class Overrides
{
    public const string FormatId = "badworld.overrides/1";

    public string Format { get; set; } = FormatId;
    public string Game { get; set; } = "";
    public string World { get; set; } = "";
    /// <summary>The foundation these edits were made on: its generator and export time.</summary>
    public BasedOn? BasedOn { get; set; }
    public List<ObjectChange> Changes { get; set; } = new();
    public List<PlacedObject> Placed { get; set; } = new();
    public List<Note> Notes { get; set; } = new();
    /// <summary>
    /// Models Tom brought into the game from BadWORLD (dragged in from Explorer): BadWORLD copied each file into the
    /// game; <see cref="AssetDef.File"/> is relative to the game's folder (Godot: <c>res://</c> + file).
    /// </summary>
    public List<AssetDef> Assets { get; set; } = new();
    /// <summary>Terrain sculpting: a file of height changes next to this one (see <see cref="HeightEdits"/>).</summary>
    public HeightEditsRef? Heights { get; set; }

    public static Overrides Load(string path) => Parse(File.ReadAllText(path), path);

    /// <summary>From JSON text: for engines that read files through their own file system (Godot's res://).</summary>
    public static Overrides Parse(string json, string source = "overrides")
    {
        var o = System.Text.Json.JsonSerializer.Deserialize<Overrides>(json, Json.Options)
                ?? throw new InvalidDataException($"{source} is empty.");
        if (o.Format != FormatId) throw new InvalidDataException($"Unknown overrides format '{o.Format}' (expected {FormatId}).");
        return o;
    }

    /// <summary>Load, or an empty set for this game and world if the file doesn't exist yet.</summary>
    public static Overrides LoadOrEmpty(string path, string game, string world) =>
        File.Exists(path) ? Load(path) : new Overrides { Game = game, World = world };

    public void Save(string path)
    {
        // Stable order: diffs in Git show what changed, not what moved around in a list.
        Changes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        Placed.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        Notes.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        Assets.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        Json.Write(path, this);
    }

    public ObjectChange? Find(string id) => Changes.Find(c => c.Id == id);
    public bool IsEmpty => Changes.Count == 0 && Placed.Count == 0 && Notes.Count == 0 && Heights is null;

    /// <summary>Read the height changes this file refers to (null if none). <paramref name="readFile"/> gets the path
    /// relative to the overrides file's folder (games with their own file system pass their own reader).</summary>
    public HeightEdits? LoadHeights(Func<string, byte[]?> readFile) =>
        Heights is { File.Length: > 0 } h && readFile(h.File) is { } bytes ? HeightEdits.FromBytes(bytes, h.Grid) : null;
}

public sealed class BasedOn
{
    public string Tool { get; set; } = "";
    public string Version { get; set; } = "";
    public string? Commit { get; set; }
    public DateTimeOffset Exported { get; set; }
}

/// <summary>
/// A change to one generated object. <see cref="Expect"/> is where the generator had put it when Tom made the
/// change; if the generator now puts it somewhere else (or not at all), the change is a conflict and is skipped,
/// never applied to an unrelated object.
/// </summary>
public sealed class ObjectChange
{
    public string Id { get; set; } = "";
    public Expectation Expect { get; set; } = new();
    /// <summary>Remove the object.</summary>
    public bool Delete { get; set; }
    /// <summary>New transform (replaces the generated one).</summary>
    public TransformSet? Set { get; set; }
    /// <summary>Use this asset instead (an asset id from the foundation or the overrides' own assets).</summary>
    public string? Asset { get; set; }
    /// <summary>Why, in Tom's words (optional; shown to Sage in CHANGES.md).</summary>
    public string? Comment { get; set; }
    /// <summary>Markers: properties Tom changed (only those; the rest stay as generated).</summary>
    public Dictionary<string, string>? Props { get; set; }
    /// <summary>Path markers: the new points (all of them), in world space.</summary>
    public List<Vec3d>? Points { get; set; }
}

public sealed class Expectation
{
    [JsonPropertyName("p")] public Vec3d Position { get; set; }
    [JsonPropertyName("asset")] public string? Asset { get; set; }
    /// <summary>How far (metres) the generated position may move before the change counts as a conflict.</summary>
    public double Tolerance { get; set; } = 0.5;
}

public sealed class TransformSet
{
    [JsonPropertyName("p")] public Vec3d Position { get; set; }
    [JsonPropertyName("r")] public Quaternion Rotation { get; set; } = Quaternion.Identity;
    [JsonPropertyName("s")] public Vector3 Scale { get; set; } = Vector3.One;

    [JsonIgnore] public Xform Xform => new(Position, Rotation, Scale);
    public static TransformSet From(Xform x) => new() { Position = x.Position, Rotation = x.Rotation, Scale = x.Scale };
}

/// <summary>An object Tom placed by hand. The game spawns it as is; generators never touch it.</summary>
public sealed class PlacedObject
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("asset")] public string Asset { get; set; } = "";
    [JsonPropertyName("p")] public Vec3d Position { get; set; }
    [JsonPropertyName("r")] public Quaternion Rotation { get; set; } = Quaternion.Identity;
    [JsonPropertyName("s")] public Vector3 Scale { get; set; } = Vector3.One;
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("tags")] public List<string>? Tags { get; set; }
    [JsonPropertyName("comment")] public string? Comment { get; set; }
    /// <summary>A marker Tom placed: its property values (all of them).</summary>
    [JsonPropertyName("props")] public Dictionary<string, string>? Props { get; set; }
    /// <summary>A path marker Tom placed: its points, in world space.</summary>
    [JsonPropertyName("points")] public List<Vec3d>? Points { get; set; }

    [JsonIgnore]
    public Xform Xform
    {
        get => new(Position, Rotation, Scale);
        set { Position = value.Position; Rotation = value.Rotation; Scale = value.Scale; }
    }

    public static string NewId() => "badworld:placed/" + Guid.NewGuid().ToString("N")[..12];
}

/// <summary>A note for Sage (or future Tom): at a place, or about an object.</summary>
public sealed class Note
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";
    [JsonPropertyName("p")] public Vec3d Position { get; set; }
    /// <summary>The object it's about, if any.</summary>
    public string? Target { get; set; }
    /// <summary><c>open</c> or <c>done</c>.</summary>
    public string Status { get; set; } = "open";
    public DateTimeOffset Created { get; set; }

    public static string NewId() => "badworld:note/" + Guid.NewGuid().ToString("N")[..12];
}
