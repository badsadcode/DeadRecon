using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DeadRecon.Gear;

/// <summary>
/// Puts a rifle together from Tom's BadGun rifle plus BadGun attachments (res://assets/weapons/attachments), the same
/// way for the first-person gun, the gunsmith's preview and the HUD/backpack icons.
/// <para>BadGun attachments are re-centred on their mount point and keep +Y up, +Z forward, so fitting one is a plain
/// move to the rifle's socket. This rifle predates attachments: it has SOCKET_Optic and a Muzzle part, and the
/// underbarrel and side-rail mounts are worked out from its support-hand and barrel positions.</para>
/// </summary>
public static class RifleBuilder
{
    public const string RifleScene = "res://assets/weapons/guns/BadGun_rifle_jungle_1960s_97232.glb";
    private const string AttachmentDir = "res://assets/weapons/attachments/";

    public sealed class Rifle
    {
        public Node3D Model = null!;
        /// <summary>Muzzle tip (flash, smoke, where bullets start when not scoped).</summary>
        public Node3D? Muzzle;
        /// <summary>Eye position when aiming, in model space.</summary>
        public Vector3 Ads;
        public Node3D? Trigger, Magazine, Charging, Eject;
        public SpotLight3D? Light;
        /// <summary>Where the laser starts (model child) when a laser is fitted.</summary>
        public Node3D? Laser;
    }

    /// <summary>What each optic does when you aim.</summary>
    public sealed record OpticStats(float Fov, int Reticle, bool HideGun);   // Reticle: 0 scope, 1 red dot, 2 holo
    /// <summary>Reticle -1: iron sights (no overlay, the gun stays).</summary>
    public static OpticStats Optic(string id, WeaponDef? w = null) => id switch
    {
        "optic_stock" when w != null && w.Sight == "irons" => new(45, -1, false),
        "optic_stock" when w != null => new(w.ScopeFov, 0, true),
        "optic_scope" => new(17, 0, true),
        "optic_reddot" => new(50, 1, false),
        "optic_holo" => new(44, 2, false),
        _ => new(11, 0, true),
    };

    /// <summary>Recoil, noise (gunshot hearing radius) and flash, multipliers.</summary>
    public static (float Recoil, float Noise, float Flash, float Sway) Handling(Loadout l)
    {
        var w = WeaponDef.Get(l.Weapon);
        float recoil = w.Recoil, noise = w.Noise, flash = w.Noise < .5f ? 0 : 1, sway = 1;
        if (l.Muzzle == "muzzle_suppressor") { recoil *= .9f; noise = Math.Min(noise, .3f); flash = 0; }
        if (l.Muzzle == "muzzle_compensator") { recoil *= .65f; noise = Math.Max(noise, 1.15f); flash = 1.3f; }
        if (l.Underbarrel == "grip_vgrip") { recoil *= .85f; sway *= .85f; }
        if (l.Optic == "optic_stock") sway *= 1.05f;
        return (recoil, noise, flash, sway);
    }

    public static Rifle? Build(Loadout l, bool lights = true)
    {
        var w = WeaponDef.Get(l.Weapon);
        string scene = ResourceLoader.Exists(w.Model) ? w.Model : RifleScene;
        if (!ResourceLoader.Exists(scene)) return null;
        var r = new Rifle { Model = ResourceLoader.Load<PackedScene>(scene).Instantiate<Node3D>() };
        var m = r.Model;
        r.Trigger = m.FindChild("Trigger", true, false) as Node3D;
        r.Magazine = m.FindChild("Magazine", true, false) as Node3D;
        r.Charging = m.FindChild("ChargingHandle", true, false) as Node3D;
        r.Eject = m.FindChild("SOCKET_Eject", true, false) as Node3D;
        r.Muzzle = m.FindChild("SOCKET_Muzzle", true, false) as Node3D;
        r.Ads = m.FindChild("SOCKET_ADS", true, false) is Node3D ads ? InModel(m, ads).Origin : new Vector3(0, .06f, -.17f);

        var opticSocket = m.FindChild("SOCKET_Optic", true, false) is Node3D os ? InModel(m, os).Origin : new Vector3(0, .03f, .07f);
        var muzzlePart = m.FindChild("Muzzle", true, false) as Node3D;
        var barrelEnd = m.FindChild("SOCKET_Barrel_End", true, false) is Node3D be ? InModel(m, be).Origin
                      : muzzlePart != null ? InModel(m, muzzlePart).Origin : new Vector3(0, 0, .36f);
        var support = m.FindChild("SOCKET_Hand_Support", true, false) is Node3D hs ? InModel(m, hs).Origin : new Vector3(0, -.04f, .14f);
        // No underbarrel/side sockets on this rifle: clamp to the handguard's measured skin instead.
        Vector3 under, side;
        if (m.FindChild("Handguard", true, false) is Node3D hg)
        {
            var box = InModel(m, hg) * Bounds(hg);
            var c = box.GetCenter();
            under = new Vector3(0, box.Position.Y, c.Z - box.Size.Z * .12f);
            side = new Vector3(box.Position.X, c.Y, c.Z + box.Size.Z * .1f);
        }
        else { under = new Vector3(0, support.Y + .012f, support.Z + .05f); side = new Vector3(-.028f, 0, (support.Z + barrelEnd.Z) / 2); }
        if (m.FindChild("SOCKET_Underbarrel", true, false) is Node3D ub) under = InModel(m, ub).Origin;
        if (m.FindChild("SOCKET_Side", true, false) is Node3D sd) side = InModel(m, sd).Origin;

        // BadGun's attachments were made for the battle rifle: size them to this gun (its muzzle's diameter, its
        // receiver's width, its handguard's height against the battle rifle's), within reason.
        var (muzzleScale, opticScale, railScale) = Scales(m);
        // With BadGun's data on both sides, the sizes are exact: this gun's measurements against what each part was made for.
        float Exact(string id, Func<Interchange.Measure, float> pick, float fallback)
        {
            if (w.Data?.Size is not { } mine || !ItemDef.All.TryGetValue(id, out var def) || Interchange.PartAt(w.AttachmentPath(def))?.DesignedFor is not { } made) return fallback;
            float a = pick(mine), b = pick(made);
            return a > .001f && b > .001f ? Math.Clamp(a / b, .7f, 1.4f) : fallback;
        }

        // Optic: the factory scope is part of the rifle; anything else replaces it.
        if (l.Optic != "optic_stock" && Attach(m, w, l.Optic, opticSocket, Exact(l.Optic, x => x.ReceiverWidth, opticScale)) is { } optic)
        {
            if (m.FindChild("Optic", true, false) is Node3D stock) stock.Visible = false;
            // ...and the front sight post goes too: with a dot or holo it sat right in the middle of the window.
            if (m.FindChild("FrontSight", true, false) is Node3D post) post.Visible = false;
            if (optic.FindChild("SOCKET_ADS", true, false) is Node3D oa) r.Ads = opticSocket + InModel(optic, oa).Origin;
            // Red dots and holos: eye further back than old exports' socket, so the sight is a window, not the whole view.
            // (New ones say where the eye goes: their SOCKET_ADS sits at the optic's eye relief already.)
            if (Optic(l.Optic, w).Reticle != 0 && Interchange.PartAt(w.AttachmentPath(ItemDef.All[l.Optic])) == null) r.Ads += new Vector3(0, 0, -.09f);
        }
        // Muzzle device.
        if (l.Muzzle != "muzzle_stock" && Attach(m, w, l.Muzzle, barrelEnd, Exact(l.Muzzle, x => x.MuzzleOd, muzzleScale)) is { } muzzle)
        {
            if (muzzlePart != null) muzzlePart.Visible = false;
            if (muzzle.FindChild("SOCKET_Muzzle", true, false) is Node3D tip) r.Muzzle = tip;
        }
        if (l.Underbarrel != null) Attach(m, w, l.Underbarrel, under, Exact(l.Underbarrel, x => x.HandguardHeight, railScale));
        if (l.Side != null && Attach(m, w, l.Side, side, Exact(l.Side, x => x.HandguardHeight, railScale)) is { } sideNode && lights)
        {
            // Where the light or laser comes out: the part's own socket (SOCKET_Light / SOCKET_Laser), else its front.
            var box = Bounds(sideNode);
            var front = sideNode.FindChild(l.Side == "side_flashlight" ? "SOCKET_Light" : "SOCKET_Laser", true, false) is Node3D emit
                ? InModel(sideNode, emit).Origin : new Vector3(box.GetCenter().X, box.GetCenter().Y, box.End.Z);
            if (l.Side == "side_flashlight")
            {
                r.Light = new SpotLight3D
                {
                    Position = front, LightColor = new Color(1f, .95f, .85f), LightEnergy = 7, SpotRange = 55, SpotAngle = 17,
                    SpotAngleAttenuation = .6f, ShadowEnabled = true, Visible = false, LightVolumetricFogEnergy = 1.5f,
                };
                r.Light.RotationDegrees = new Vector3(0, 180, 0);   // spot lights shine down -Z; the gun faces +Z
                sideNode.AddChild(r.Light);
            }
            else
            {
                r.Laser = new Node3D { Position = front, RotationDegrees = new Vector3(0, 180, 0) };
                sideNode.AddChild(r.Laser);
            }
        }
        // A long magazine sticks out further.
        Paint(m, l.Paint, w.Data?.FinishByMaterial);
        return r;
    }

    private static (float Muzzle, float Receiver, float Guard)? _reference;

    /// <summary>A part's size across (smallest of width and height) and its height, in model space.</summary>
    private static (float Across, float Wide, float High)? Measure(Node3D model, string part)
    {
        if (model.FindChild(part, true, false) is not Node3D n) return null;
        var size = (InModel(model, n) * Bounds(n)).Size;
        return (Math.Min(size.X, size.Y), size.X, size.Y);
    }

    /// <summary>How much to scale BadGun's (battle-rifle-sized) attachments on this gun: muzzle devices by the muzzle's
    /// diameter, optics by the receiver's width, rail parts by the handguard's height, each against the battle rifle.</summary>
    public static (float Muzzle, float Optic, float Rail) Scales(Node3D model)
    {
        if (_reference == null && ResourceLoader.Exists(RifleScene))
        {
            var r = ResourceLoader.Load<PackedScene>(RifleScene).Instantiate<Node3D>();
            _reference = (Measure(r, "Muzzle")?.Across ?? .034f, Measure(r, "Receiver")?.Wide ?? .073f, Measure(r, "Handguard")?.High ?? .059f);
            r.Free();
        }
        var rf = _reference ?? (.034f, .073f, .059f);
        float S(float? mine, float reference, float lo, float hi) => mine is { } v && v > .001f ? Math.Clamp(v / reference, lo, hi) : 1;
        return (S(Measure(model, "Muzzle")?.Across, rf.Muzzle, .8f, 1.4f),
                S(Measure(model, "Receiver")?.Wide, rf.Receiver, .85f, 1.2f),
                S(Measure(model, "Handguard")?.High, rf.Guard, .8f, 1.25f));
    }

    /// <summary>Instantiate an attachment and put its mount on a model-space point, sized by <paramref name="scale"/>.</summary>
    private static Node3D? Attach(Node3D model, WeaponDef gun, string id, Vector3 at, float scale = 1)
    {
        if (!ItemDef.All.TryGetValue(id, out var def) || def.Model.StartsWith("rifle:")) return null;
        string path = gun.AttachmentPath(def);   // ("{family}" in the name: the muzzle device made for this gun's size)
        if (!ResourceLoader.Exists(path)) { GD.PushWarning($"No attachment model at {path}"); return null; }
        var node = ResourceLoader.Load<PackedScene>(path).Instantiate<Node3D>();
        node.Position = at;
        node.Scale = Vector3.One * scale;
        model.AddChild(node);
        return node;
    }

    /// <summary>Paint: tints the body, stock, grip and magazine (each instance gets its own materials).</summary>
    /// <summary>Repaint: furniture and polymer take the colour (wood paint: the wooden furniture), metal never does.
    /// <paramref name="finish"/> (BadGun's paint regions, per material) decides; old exports go by material names.</summary>
    public static void Paint(Node3D model, string paint, Dictionary<string, string>? finish = null)
    {
        Color? colour = null;
        foreach (var p in Loadout.Paints) if (p.Id == paint) colour = p.Colour;
        if (colour is not { } c) return;
        foreach (var mi in FindAll<MeshInstance3D>(model))
        {
            if (mi.Mesh == null) continue;
            for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++)
            {
                if (mi.Mesh.SurfaceGetMaterial(s) is not StandardMaterial3D mat) continue;
                string name = mat.ResourceName;
                bool wood = paint == "wood";
                bool paintIt = finish != null && finish.TryGetValue(name, out var f)
                    ? (wood ? f is "wood" or "furniture" : f is "furniture" or "polymer")
                    : wood ? name is "MAT_Stock" or "MAT_Grip" : name is "MAT_Body" or "MAT_Stock" or "MAT_Grip" or "MAT_Magazine";
                if (!paintIt) continue;
                var copy = (StandardMaterial3D)mat.Duplicate();
                copy.AlbedoColor = new Color(c, mat.AlbedoColor.A);
                if (wood) copy.Roughness = .7f;
                mi.SetSurfaceOverrideMaterial(s, copy);
            }
        }
    }

    /// <summary>A single part as its own model (icons for the factory scope, flash hider and magazine).</summary>
    public static Node3D? Part(string name, string? scene = null)
    {
        scene = scene != null && ResourceLoader.Exists(scene) ? scene : RifleScene;
        if (!ResourceLoader.Exists(scene)) return null;
        var m = ResourceLoader.Load<PackedScene>(scene).Instantiate<Node3D>();
        if (m.FindChild(name, true, false) is not Node3D part) { m.Free(); return null; }
        // Lift the part out of the rifle (its parent part would come along otherwise), keep where it sat.
        var xf = InModel(m, part);
        part.GetParent().RemoveChild(part);
        m.Free();
        var holder = new Node3D();
        holder.AddChild(part);
        part.Transform = xf;
        return holder;
    }

    /// <summary>The model for an item (null for items drawn as flat icons).</summary>
    public static Node3D? ModelFor(ItemDef def)
    {
        if (def.Kind == ItemKind.Magazine)
        {
            // The gun's own magazine model (BadGun's <gun>_magazine.glb), else the magazine part cut out of a gun that
            // takes it (the shotgun's shells: its tube).
            var gun = WeaponDef.All.Values.FirstOrDefault(w => w.Ammo == def.Ammo && ResourceLoader.Exists(w.Model));
            string own = gun != null ? gun.Model[..^4] + "_magazine.glb" : "";
            if (own != "" && ResourceLoader.Exists(own)) return ResourceLoader.Load<PackedScene>(own).Instantiate<Node3D>();
            return Part("Magazine", gun?.Model);
        }
        if (def.Model.StartsWith("rifle:")) return Part(def.Model[6..]);
        if (def.Model == "") return null;
        if (def.Model.StartsWith("res://")) return ResourceLoader.Exists(def.Model) ? ResourceLoader.Load<PackedScene>(def.Model).Instantiate<Node3D>() : null;
        string path = AttachmentDir + def.Model.Replace("{family}", "rifle") + ".glb";
        return ResourceLoader.Exists(path) ? ResourceLoader.Load<PackedScene>(path).Instantiate<Node3D>() : null;
    }

    private static bool IsAncestor(Node a, Node of) { for (var n = of.GetParent(); n != null; n = n.GetParent()) if (n == a) return true; return false; }

    public static Transform3D InModel(Node3D model, Node3D node)
    {
        var xf = Transform3D.Identity;
        for (Node? n = node; n != null && n != model; n = n.GetParent())
            if (n is Node3D n3) xf = n3.Transform * xf;
        return xf;
    }

    /// <summary>Bounding box of the visible meshes, in <paramref name="root"/>'s space.</summary>
    public static Aabb Bounds(Node3D root)
    {
        Aabb? box = null;
        foreach (var mi in FindAll<MeshInstance3D>(root))
        {
            if (mi.Mesh == null || !VisibleIn(mi, root)) continue;
            var b = InModel(root, mi) * mi.Mesh.GetAabb();
            box = box is { } x ? x.Merge(b) : b;
        }
        return box ?? new Aabb(Vector3.Zero, Vector3.One * .1f);
    }

    private static bool VisibleIn(Node3D n, Node3D root)
    {
        for (Node? p = n; p != null && p != root; p = p.GetParent()) if (p is Node3D p3 && !p3.Visible) return false;
        return true;
    }

    public static IEnumerable<T> FindAll<T>(Node root) where T : Node
    {
        if (root is T t) yield return t;
        foreach (var c in root.GetChildren()) foreach (var x in FindAll<T>(c)) yield return x;
    }
}
