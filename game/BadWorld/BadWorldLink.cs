using System.Collections.Generic;
using System.IO;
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

    // Short names used by the generators.
    public static bool Active => BadWorldOverrides.Active;
    public static Resolution Resolve(string id, Transform3D generated, string asset) => BadWorldOverrides.Resolve(id, generated, asset);
    public static void AddForeign(string id, string asset, Xform x) => BadWorldOverrides.AddForeign(id, asset, x);
    public static Transform3D ToGodot(Xform x) => BadWorldGodot.ToGodot(x);
    public static Xform ToXform(Transform3D t) => BadWorldGodot.ToXform(t);
    public static float YawOf(Transform3D t) => BadWorldGodot.YawOf(t);
}
