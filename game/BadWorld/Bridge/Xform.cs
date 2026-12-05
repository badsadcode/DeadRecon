#nullable enable   // games may compile this with nullable references off
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace BadWorld.Bridge;

/// <summary>A world position in metres. Double precision: worlds are kilometres wide and edits must not drift.</summary>
public readonly record struct Vec3d(double X, double Y, double Z)
{
    public static readonly Vec3d Zero = new(0, 0, 0);
    public static Vec3d operator +(Vec3d a, Vec3d b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3d operator -(Vec3d a, Vec3d b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3d operator *(Vec3d a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public double DistanceTo(Vec3d o) => (this - o).Length;
    public Vector3 ToVector3() => new((float)X, (float)Y, (float)Z);
    public static Vec3d From(Vector3 v) => new(v.X, v.Y, v.Z);
    public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
}

/// <summary>
/// Position, rotation and scale of one object. Right-handed, +Y up, metres (see docs/formats/FOUNDATION.md).
/// Rotation is a unit quaternion stored x, y, z, w (the glTF and Godot order).
/// </summary>
public readonly record struct Xform(Vec3d Position, Quaternion Rotation, Vector3 Scale)
{
    public static readonly Xform Identity = new(Vec3d.Zero, Quaternion.Identity, Vector3.One);

    public static Xform At(double x, double y, double z) => new(new Vec3d(x, y, z), Quaternion.Identity, Vector3.One);

    public Xform WithPosition(Vec3d p) => this with { Position = p };

    /// <summary>Rotation about +Y, in radians (yaw), the common case for placed objects.</summary>
    public static Quaternion Yaw(float radians) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, radians);
}
