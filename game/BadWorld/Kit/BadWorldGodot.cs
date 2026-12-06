// BadWORLD Godot kit: copied into games by integrations/godot/install.ps1. Don't edit the copy in a game; change it
// in the BadWORLD repo and install again. Godot 4.x, C#. Depends on Godot and BadWorld.Bridge only.
#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.Linq;
using BadWorld.Bridge;
using Godot;

namespace BadWorld.Godot;

/// <summary>Conversions between Godot and BadWORLD types, plus small helpers every game needs.</summary>
/// <remarks>
/// BadWORLD and Godot agree on axes: right-handed, +Y up, metres, quaternions x, y, z, w. Positions are passed
/// through unchanged, so a game's own world coordinates are BadWORLD's coordinates (whatever its origin is).
/// </remarks>
public static class BadWorldGodot
{
    public static Xform ToXform(Transform3D t)
    {
        var scale = t.Basis.Scale;
        var q = t.Basis.Orthonormalized().GetRotationQuaternion();
        return new Xform(new Vec3d(t.Origin.X, t.Origin.Y, t.Origin.Z),
            new System.Numerics.Quaternion(q.X, q.Y, q.Z, q.W), new System.Numerics.Vector3(scale.X, scale.Y, scale.Z));
    }

    public static Transform3D ToGodot(Xform x)
    {
        var q = new Quaternion(x.Rotation.X, x.Rotation.Y, x.Rotation.Z, x.Rotation.W).Normalized();
        var basis = new Basis(q) * Basis.FromScale(new Vector3(x.Scale.X, x.Scale.Y, x.Scale.Z));
        return new Transform3D(basis, new Vector3((float)x.Position.X, (float)x.Position.Y, (float)x.Position.Z));
    }

    /// <summary>A transform from a position, yaw (radians about +Y) and uniform scale: the common case.</summary>
    public static Transform3D Placed(Vector3 position, float yaw, float scale = 1) =>
        new(new Basis(Vector3.Up, yaw).Scaled(new Vector3(scale, scale, scale)), position);

    /// <summary>Yaw (radians about +Y) of a transform's rotation.</summary>
    public static float YawOf(Transform3D t) => t.Basis.Orthonormalized().GetEuler().Y;

    /// <summary>Uniform scale of a transform (the Y axis length; generated objects are rarely skewed).</summary>
    public static float ScaleOf(Transform3D t) => t.Basis.Scale.Y;

    public static Bounds ToBounds(Aabb b) => new()
    {
        Min = new Vec3d(b.Position.X, b.Position.Y, b.Position.Z),
        Max = new Vec3d(b.End.X, b.End.Y, b.End.Z),
    };

    /// <summary>Lower-case id part from a display name: "Moso bamboo A" → "moso_bamboo_a".</summary>
    public static string Slug(string s)
    {
        var chars = s.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray();
        return string.Join("_", new string(chars).Split('_', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Bounds of every mesh under a node, in the node's own space.</summary>
    /// <summary>
    /// Bounds of every mesh under <paramref name="root"/>, in the root's own space, measured from the vertices: exact
    /// whatever the node transforms are. (A mesh's own box, turned into the root's space and measured again, grows with
    /// every turn: a house built at its village heading and turned back measured twice its size.)
    /// </summary>
    public static Aabb? MeshBounds(Node root)
    {
        Vector3 lo = new(float.MaxValue, float.MaxValue, float.MaxValue), hi = -lo;
        bool any = false;
        void Walk(Node n, Transform3D xf)
        {
            if (n is Node3D n3 && n != root) xf *= n3.Transform;
            if (n is MeshInstance3D mi && mi.Mesh is { } m)
                for (int s = 0; s < m.GetSurfaceCount(); s++)
                {
                    var arrays = m.SurfaceGetArrays(s);
                    if (arrays.Count <= (int)Mesh.ArrayType.Vertex || arrays[(int)Mesh.ArrayType.Vertex].VariantType != Variant.Type.PackedVector3Array) continue;
                    foreach (var v in arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                    {
                        var p = xf * v;
                        lo = lo.Min(p); hi = hi.Max(p);
                        any = true;
                    }
                }
            foreach (var c in n.GetChildren()) Walk(c, xf);
        }
        Walk(root, Transform3D.Identity);
        return any ? new Aabb(lo, hi - lo) : null;
    }

    /// <summary>Every scene file (.glb, .gltf, .tscn) under a res:// folder, recursively.</summary>
    public static IEnumerable<string> ScenesUnder(string resDir)
    {
        using var d = DirAccess.Open(resDir);
        if (d is null) yield break;
        foreach (var sub in d.GetDirectories())
            foreach (var f in ScenesUnder($"{resDir}/{sub}")) yield return f;
        foreach (var f in d.GetFiles())
        {
            string file = f.EndsWith(".remap") ? f[..^6] : f;   // exported builds list imported files as .remap
            if (file.EndsWith(".glb") || file.EndsWith(".gltf") || file.EndsWith(".tscn")) yield return $"{resDir}/{file}";
        }
    }
}
