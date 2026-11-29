using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

namespace DeadRecon.Gear;

/// <summary>
/// What BadGun says about its exports: the <c>&lt;name&gt;.noor.json</c> next to each GLB (Noor Interchange v0.4; the
/// weapon data in its <c>badgun</c> block until the spec adopts it, see docs/BADGUN_REQUESTS.md). Physical facts come
/// from here: mounts, what an attachment is for, measurements, magazines, paint regions. Gameplay (rate of fire,
/// damage, zoom) stays in the game's own weapons table, which also covers any model exported without data.
/// </summary>
public static class Interchange
{
    public sealed record Measure(float MuzzleOd, float ReceiverWidth, float HandguardHeight);

    public sealed record Gun(
        string Family, string Action, string FeedType, int Capacity, string Ammo, string? MagazineFamily, bool Detachable,
        string SightsKind, float Magnification, Dictionary<string, string> Mounts, Measure? Size,
        Dictionary<string, string> FinishByMaterial)
    {
        /// <summary>What a magazine has to match to go in: the magazine family, or the cartridge for loose rounds.</summary>
        public string Feeds => MagazineFamily ?? Ammo;
    }

    public sealed record Part(string Slot, string[] Mount, string DesignedForFamily, Measure? DesignedFor, string[] NotFor, string? Reticle, float Magnification);

    private static readonly Dictionary<string, Gun?> Guns = new();
    private static readonly Dictionary<string, Part?> Parts = new();

    /// <summary>The weapon data next to a GLB (res://…/X.glb → X.noor.json), or null.</summary>
    public static Gun? GunAt(string glb)
    {
        if (Guns.TryGetValue(glb, out var g)) return g;
        g = null;
        if (Block(glb) is { } b && b.TryGetProperty("weapon", out var w))
        {
            var feed = w.GetProperty("feed");
            var mounts = new Dictionary<string, string>();
            if (w.TryGetProperty("mounts", out var m)) foreach (var p in m.EnumerateObject()) mounts[p.Name] = p.Value.GetString() ?? "none";
            var finish = new Dictionary<string, string>();
            if (b.TryGetProperty("parts", out var parts))
                foreach (var part in parts.EnumerateArray())
                    if (part.TryGetProperty("finishByMaterial", out var fm))
                        foreach (var p in fm.EnumerateObject()) finish[p.Name] = p.Value.GetString() ?? "";
            g = new Gun(
                Str(w, "family", "rifle"), Str(w, "action", "auto"), Str(feed, "type", "box"),
                feed.TryGetProperty("capacity", out var cap) ? cap.GetInt32() : 0, Str(feed, "ammo", ""),
                feed.TryGetProperty("magazine", out var mag) && mag.ValueKind == JsonValueKind.String ? mag.GetString() : null,
                feed.TryGetProperty("detachable", out var det) && det.GetBoolean(),
                w.TryGetProperty("sights", out var s) ? Str(s, "kind", "irons") : "irons",
                w.TryGetProperty("sights", out var s2) && s2.TryGetProperty("magnification", out var mg) ? (float)mg.GetDouble() : 1,
                mounts, w.TryGetProperty("measure", out var me) ? ReadMeasure(me) : null, finish);
        }
        Guns[glb] = g;
        return g;
    }

    /// <summary>The attachment data next to a GLB, or null.</summary>
    public static Part? PartAt(string glb)
    {
        if (Parts.TryGetValue(glb, out var p)) return p;
        p = null;
        if (Block(glb) is { } b && b.TryGetProperty("attachment", out var a))
        {
            string[] Arr(string key) => a.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array
                ? v.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x != "").ToArray() : Array.Empty<string>();
            var df = a.TryGetProperty("designed_for", out var d) ? d : default;
            var optic = a.TryGetProperty("optic", out var o) ? o : default;
            p = new Part(Str(a, "slot", ""), Arr("mount"), df.ValueKind == JsonValueKind.Object ? Str(df, "family", "rifle") : "rifle",
                df.ValueKind == JsonValueKind.Object ? ReadMeasure(df) : null, Arr("not_for"),
                optic.ValueKind == JsonValueKind.Object ? Str(optic, "reticle", "") : null,
                optic.ValueKind == JsonValueKind.Object && optic.TryGetProperty("magnification", out var mg) ? (float)mg.GetDouble() : 1);
        }
        Parts[glb] = p;
        return p;
    }

    private static Measure ReadMeasure(JsonElement e) => new(F(e, "muzzle_od"), F(e, "receiver_width"), F(e, "handguard_height"));
    private static float F(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? (float)v.GetDouble() : 0;
    private static string Str(JsonElement e, string key, string fallback) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;

    /// <summary>The manifest's <c>badgun</c> block (where BadGun keeps weapon data until the spec has it).</summary>
    private static JsonElement? Block(string glb)
    {
        string path = glb.EndsWith(".glb") ? glb[..^4] + ".noor.json" : glb + ".noor.json";
        if (!FileAccess.FileExists(path)) return null;
        try
        {
            using var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
            using var doc = JsonDocument.Parse(f.GetAsText());
            return doc.RootElement.TryGetProperty("badgun", out var b) ? b.Clone() : null;
        }
        catch (Exception e) { GD.PushWarning($"Couldn't read {path}: {e.Message}"); return null; }
    }
}
