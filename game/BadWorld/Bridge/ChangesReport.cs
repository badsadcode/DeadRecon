#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace BadWorld.Bridge;

/// <summary>
/// Writes CHANGES.md next to the overrides: what Tom changed, in words, for Sage (or any developer) to read
/// without opening BadWORLD.
/// </summary>
public static class ChangesReport
{
    public static string Build(Overrides o, Foundation? foundation, IReadOnlyList<Conflict>? conflicts = null)
    {
        var inv = CultureInfo.InvariantCulture;
        string P(Vec3d p) => string.Format(inv, "({0:0.0}, {1:0.0}, {2:0.0})", p.X, p.Y, p.Z);
        string AssetName(string id) =>
            (foundation?.Assets.Find(a => a.Id == id)?.Name ?? foundation?.MarkerTypes.Find(t => t.Id == id)?.Name) is { Length: > 0 } n ? $"{n} (`{id}`)" : $"`{id}`";
        string Props(Dictionary<string, string>? p) => p is null || p.Count == 0 ? "" : " (" + string.Join(", ", p.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} = {kv.Value}")) + ")";

        var sb = new StringBuilder();
        sb.AppendLine($"# World changes: {o.Game} / {o.World}");
        sb.AppendLine();
        sb.AppendLine("Written by BadWORLD. The data is in the overrides JSON next to this file; this is the readable summary.");
        if (o.BasedOn is { } b)
            sb.AppendLine(string.Format(inv, "Edited on the export from {0} {1}{2}, made {3:yyyy-MM-dd HH:mm} UTC.",
                b.Tool, b.Version, b.Commit is null ? "" : $" ({b.Commit})", b.Exported));
        sb.AppendLine();
        sb.AppendLine($"**{o.Changes.Count(c => c.Delete)} deleted · {o.Changes.Count(c => !c.Delete)} changed · {o.Placed.Count} placed · {o.Notes.Count} notes**");
        sb.AppendLine();

        if (conflicts is { Count: > 0 })
        {
            sb.AppendLine("## ⚠ Conflicts (not applied)");
            sb.AppendLine();
            foreach (var c in conflicts) sb.AppendLine($"- `{c.Id}`: {c.Reason}");
            sb.AppendLine();
        }

        var notes = o.Notes.Where(n => n.Status != "done").ToList();
        if (notes.Count > 0)
        {
            sb.AppendLine("## Notes");
            sb.AppendLine();
            foreach (var n in notes)
            {
                sb.AppendLine($"### {(n.Title.Length > 0 ? n.Title : "Note")}");
                sb.AppendLine($"At {P(n.Position)}{(n.Target is null ? "" : $", about `{n.Target}`")}.");
                sb.AppendLine();
                if (n.Text.Length > 0) { sb.AppendLine(n.Text.Trim()); sb.AppendLine(); }
            }
        }

        var deleted = o.Changes.Where(c => c.Delete).ToList();
        if (o.Heights is { } h)
        {
            sb.AppendLine("## Ground reshaped");
            sb.AppendLine();
            double area = HeightEdits.Block * h.Grid.Spacing;
            sb.AppendLine(string.Format(inv, "Tom sculpted the terrain in {0} area{1} of {2:0} × {2:0} m{3}. The height changes are in `{4}`, " +
                "added to the generated ground (wherever the game reads ground height: drawing, collision, placement, water).",
                h.Blocks, h.Blocks == 1 ? "" : "s", area,
                h.Range is { Length: 2 } r ? string.Format(inv, ", from {0:0.##} m to +{1:0.##} m", r[0], r[1]) : "", h.File));
            sb.AppendLine();
        }
        if (deleted.Count > 0)
        {
            sb.AppendLine("## Deleted");
            sb.AppendLine();
            foreach (var c in deleted)
                sb.AppendLine($"- `{c.Id}` at {P(c.Expect.Position)}{Comment(c.Comment)}");
            sb.AppendLine();
        }

        var changed = o.Changes.Where(c => !c.Delete).ToList();
        if (changed.Count > 0)
        {
            sb.AppendLine("## Changed");
            sb.AppendLine();
            foreach (var c in changed)
            {
                var parts = new List<string>();
                if (c.Set is { } s)
                {
                    var d = s.Position - c.Expect.Position;
                    if (d.Length > 0.001) parts.Add(string.Format(inv, "moved {0:0.0} m to {1}", d.Length, P(s.Position)));
                    float yaw = YawDegrees(s.Rotation);
                    if (MathF.Abs(yaw) > 0.05f) parts.Add(string.Format(inv, "turned to {0:0}° yaw", yaw));
                    if (s.Scale != System.Numerics.Vector3.One) parts.Add(string.Format(inv, "scale {0:0.##}", s.Scale.Y));
                }
                if (c.Asset is not null) parts.Add($"model replaced by {AssetName(c.Asset)}");
                if (c.Props is { Count: > 0 }) parts.Add("set " + string.Join(", ", c.Props.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} = {kv.Value}")));
                if (c.Points is { Count: > 0 }) parts.Add($"path redrawn ({c.Points.Count} points)");
                sb.AppendLine($"- `{c.Id}`: {(parts.Count == 0 ? "transform set (same as generated)" : string.Join(", ", parts))}{Comment(c.Comment)}");
            }
            sb.AppendLine();
        }

        if (o.Placed.Count > 0)
        {
            sb.AppendLine("## Placed by hand");
            sb.AppendLine();
            foreach (var p in o.Placed)
                sb.AppendLine($"- {AssetName(p.Asset)} at {P(p.Position)}{Props(p.Props)}{(p.Name is null ? "" : $", \"{p.Name}\"")}{Comment(p.Comment)} (`{p.Id}`)");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Comment(string? c) => string.IsNullOrWhiteSpace(c) ? "" : $" — {c.Trim()}";

    /// <summary>Yaw (rotation about +Y) in degrees, for readable reports.</summary>
    public static float YawDegrees(System.Numerics.Quaternion q)
    {
        float siny = 2 * (q.W * q.Y + q.X * q.Z), cosy = 1 - 2 * (q.Y * q.Y + q.X * q.X);
        return MathF.Atan2(siny, cosy) * 180f / MathF.PI;
    }
}
