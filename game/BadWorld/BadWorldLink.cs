using System.Collections.Generic;
using System.IO;
using DeadRecon.World;
using BadWorld.Bridge;
using BadWorld.Godot;
using Godot;

namespace DeadRecon.BadWorld;

/// <summary>
/// DeadRecon's side of the BadWORLD round-trip: only what is specific to this game. The generic part (loading
/// overrides, resolving, spawning placed objects, exporting) is the BadWORLD Godot kit in <c>Kit/</c>.
/// <para>Overrides live in <c>content/world/&lt;world&gt;.overrides.json</c> (CHANGES.md next to it).</para>
/// <para>Ids come from each generator's own deterministic inputs: trees by their layer grid cell (the key felled
/// trees already use), landmarks by spot id. Change those rules and Tom's edits there become conflicts: logged and
/// skipped, never applied to another object.</para>
/// </summary>
public static class BadWorldLink
{
    public const string Game = "deadrecon";

    // (Explicit: the marker types below are defined the moment anything here is used, export included.)
    static BadWorldLink() { }

    public static string OverridesPath(string world) => $"res://content/world/{world}.overrides.json";
    public static void Load(string world) => BadWorldOverrides.Load(OverridesPath(world));

    public static string TreeId(string layer, uint ax, uint az) => $"{Game}:tree/{layer}/{ax}_{az}";
    public static string LandmarkId(string spotId) => $"{Game}:landmark/{spotId}";
    public static string VillageId(int site) => $"{Game}:village/{site}";
    /// <summary>The n-th house a village builds (the same numbering burnt houses use).</summary>
    public static string HouseId(int site, int index) => $"{Game}:village/{site}/house/{index}";
    /// <summary>Each house is its own model (sizes, verandas, clutter all differ).</summary>
    public static string HouseAsset(int site, int index) => $"{Game}:house/{site}_{index}";
    public static string TreeAsset(string kindName) => $"{Game}:tree/{BadWorldGodot.Slug(kindName)}";
    public static string PropAsset(string path) => $"{Game}:prop/{BadWorldGodot.Slug(Path.GetFileNameWithoutExtension(path))}";

    /// <summary>Tree models by asset id, filled by TreeScatter as it loads its kinds.</summary>
    public static readonly Dictionary<string, string> Trees = new();

    private static Dictionary<string, string>? _props;

    /// <summary>Every model under res://assets/props, by asset id.</summary>
    public static IReadOnlyDictionary<string, string> Props()
    {
        if (_props is not null) return _props;
        _props = new Dictionary<string, string>();
        foreach (var path in BadWorldGodot.ScenesUnder("res://assets/props")) _props[PropAsset(path)] = path;
        return _props;
    }

    /// <summary>The scene for an asset Tom can place (props, trees), or null.</summary>
    public static string? ScenePath(string asset) =>
        Props().TryGetValue(asset, out var p) ? p : Trees.TryGetValue(asset, out var t) ? t : null;

    /// <summary>The node that spawns hand-placed objects (add it after the generators).</summary>
    public static BadWorldPlaced MakePlacedNode() => new() { Make = BadWorldPlaced.FromScenes(ScenePath) };

    // ================================================================= gameplay markers (GAME_INTEGRATION 4b)

    /// <summary>A villager: where they live (the marker) and where they work (the path's first point).</summary>
    public static readonly MarkerType Villager = BadWorldMarkers.Define(new MarkerType
    {
        Id = $"{Game}:villager", Name = "Villager", Color = "#4fa3d9", Shape = MarkerType.Path,
        Description = "Someone who lives in the nearest village. The marker is their home (where they go at night); " +
                      "the path's first point is where they work: a farmer's field, a vendor's stall, a seat by the fire.",
        Fields =
        [
            new MarkerField { Name = "role", Type = "enum", Default = "homebody", Options = ["farmer", "vendor", "homebody", "headman"],
                              Help = "Farmers work the field nearest their work point; vendors stand at it; the rest sit there." },
        ],
    });

    /// <summary>Soldiers standing guard: checkpoints, the garrison's towers and gates, men resting at landmarks.</summary>
    public static readonly MarkerType GuardPost = BadWorldMarkers.Define(new MarkerType
    {
        Id = $"{Game}:guard_post", Name = "Guard post", Color = "#d9443b", Shape = MarkerType.Point,
        Description = "Soldiers at a spot: the first may stand watch there, the others walk about it. They appear when you come near.",
        Fields =
        [
            new MarkerField { Name = "men", Type = "int", Default = "2", Min = 1, Max = 12, Help = "How many, at full strength." },
            new MarkerField { Name = "sentry", Type = "bool", Default = "true", Help = "The first man stands still, on watch." },
            new MarkerField { Name = "wander", Type = "float", Default = "10", Min = 0, Max = 60, Help = "How far the others walk about (metres)." },
        ],
    });

    /// <summary>A patrol route: soldiers walk (or drive) it back and forth.</summary>
    public static readonly MarkerType Patrol = BadWorldMarkers.Define(new MarkerType
    {
        Id = $"{Game}:patrol", Name = "Patrol route", Color = "#e08a1e", Shape = MarkerType.Path,
        Description = "A route patrols take, back and forth. A few patrols are out at a time, each on one of these routes.",
        Fields =
        [
            new MarkerField { Name = "men", Type = "int", Default = "0", Min = 0, Max = 8, Help = "0: two or three (or a convoy), as the game rolls it." },
            new MarkerField { Name = "vehicle", Type = "enum", Default = "any", Options = ["any", "foot", "jeep"], Help = "On foot, in jeeps, or either." },
        ],
    });

    public static string VillagerId(int site, int index) => $"{Game}:village/{site}/villager/{index}";
    public static string CheckpointPostId(int site) => $"{Game}:checkpoint/{site}/post";
    public static string GarrisonPostId(string post) => $"{Game}:garrison/post/{post}";
    public static string LandmarkPostId(string spotId) => $"{Game}:landmark/{spotId}/rest";
    public static string PatrolRouteId(int road) => $"{Game}:patrol/road/{road}";

    /// <summary>Marker properties as strings (invariant), as the kit wants them.</summary>
    public static Dictionary<string, string> Props(params (string Key, object Value)[] values)
    {
        var d = new Dictionary<string, string>(System.StringComparer.Ordinal);
        foreach (var (k, v) in values)
            d[k] = v switch { bool b => b ? "true" : "false", float f => f.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => System.Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "" };
        return d;
    }

    /// <summary>A heading-only transform for a marker at a place.</summary>
    public static Transform3D At(Vector3 p, float yaw = 0) => new(new Basis(Vector3.Up, yaw), p);

    // ================================================================= terrain sculpting (GAME_INTEGRATION 4c)

    /// <summary>The baked terrain's grid, as the export describes it (the two must agree, or Tom's height changes
    /// are skipped as made on another grid).</summary>
    public static TerrainSpec TerrainGrid(BakedWorld world) => new()
    {
        Origin = [-world.Half, -world.Half], Samples = world.TileSamples, Spacing = world.Spacing,
        TilesX = world.TilesPerSide, TilesZ = world.TilesPerSide,
    };

    /// <summary>
    /// Add Tom's sculpting to the loaded ground (once, before anything reads heights): the terrain mesh, its
    /// collision, trees, houses, roads' ground and water depth all follow, since they read <see cref="BakedWorld.Ground"/>.
    /// </summary>
    public static void ApplyHeights(BakedWorld world)
    {
        var h = BadWorldOverrides.HeightsFor(HeightEdits.GridOf(TerrainGrid(world)));
        if (h is null || h.IsEmpty) return;
        int changed = 0;
        foreach (var (bx, bz) in h.Blocks)
            for (int j = 0; j < HeightEdits.Block; j++)
            for (int i = 0; i < HeightEdits.Block; i++)
            {
                int gx = bx * HeightEdits.Block + i, gz = bz * HeightEdits.Block + j;
                float d = h.Sample(gx, gz);
                if (d == 0) continue;
                world.AddGround(gx, gz, d);
                changed++;
            }
        GD.Print($"[badworld] ground reshaped at {changed:N0} samples ({h.BlockCount} areas)");
    }

    // Short names used by the generators.
    public static bool Active => BadWorldOverrides.Active;
    public static Resolution Resolve(string id, Transform3D generated, string asset) => BadWorldOverrides.Resolve(id, generated, asset);
    public static void AddForeign(string id, string asset, Xform x) => BadWorldOverrides.AddForeign(id, asset, x);
    public static Transform3D ToGodot(Xform x) => BadWorldGodot.ToGodot(x);
    public static Xform ToXform(Transform3D t) => BadWorldGodot.ToXform(t);
    public static float YawOf(Transform3D t) => BadWorldGodot.YawOf(t);
}
