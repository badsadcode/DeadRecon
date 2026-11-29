using System.Collections.Generic;
using Godot;

namespace DeadRecon.World;

/// <summary>
/// The building textures (docs/BUILDING_TEXTURES_BRIEF.md): tileable 1024 px surfaces in
/// res://assets/textures/buildings, mapped in world space (triplanar), so nothing built from boxes needs UVs.
/// Each one says how many metres one tile covers. Missing files return null and the caller keeps its old look.
/// </summary>
public static class Surfaces
{
    private const string Dir = "res://assets/textures/buildings/";
    private static readonly Dictionary<string, Texture2D?> Cache = new();

    /// <summary>The texture, or null if it isn't there.</summary>
    public static Texture2D? Tex(string name)
    {
        if (Cache.TryGetValue(name, out var t)) return t;
        string path = Dir + name + ".png";
        t = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
        Cache[name] = t;
        return t;
    }

    /// <summary>A triplanar world-space material: <paramref name="metres"/> per tile, multiplied by
    /// <paramref name="tint"/> (white for the full-colour textures; a colour for the "tinted" ones). Null if the
    /// texture is missing.</summary>
    public static StandardMaterial3D? Make(string name, float metres, Color? tint = null, float rough = .9f, float metal = 0, bool alpha = false)
    {
        if (Tex(name) is not { } tex) return null;
        var m = new StandardMaterial3D
        {
            AlbedoTexture = tex, AlbedoColor = tint ?? Colors.White, Roughness = rough, Metallic = metal,
            Uv1Triplanar = true, Uv1WorldTriplanar = true, Uv1Scale = Vector3.One / metres,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
        };
        if (alpha) m.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        return m;
    }

    /// <summary>The tint that turns a light, near-neutral texture (average brightness ~<paramref name="mean"/>) into
    /// <paramref name="colour"/> on average.</summary>
    public static Color TintFor(Color colour, float mean = .8f) =>
        new(Mathf.Min(1, colour.R / mean), Mathf.Min(1, colour.G / mean), Mathf.Min(1, colour.B / mean), colour.A);
}
