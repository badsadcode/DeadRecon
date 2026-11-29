using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace DeadRecon.Vehicles;

/// <summary>Someone who can sit in a jeep (a squadmate, a guard). <see cref="Ride"/> with nulls: out again.</summary>
public interface IRider { void Ride(Jeep? jeep, Node3D? seat); }

/// <summary>
/// Seats (phase 2): the driver's (you, or an enemy driver), the passenger's, two on the back bench; Private Sausage
/// rides in the back between them. While seated a rider is carried along and doesn't walk or collide.
/// And the enemy's jeeps: an AI driver follows a road, slows for bends, and stops to let everyone out when there's
/// trouble (an alarm, a shot, something in the road).
/// </summary>
public partial class Jeep
{
    private readonly List<Node3D> _seats = new();
    private readonly Dictionary<int, Node3D> _occupied = new();
    public Node3D Cargo { get; private set; } = null!;
    public IEnumerable<Node3D> Riders => _occupied.Values.Where(IsInstanceValid);
    public int FreeSeats => 4 - _occupied.Count - (Driving == this ? 1 : 0);

    private void BuildSeats()
    {
        // The model's turned round: the driver sits at +X (left-hand drive), the back bench is toward -Z.
        _seats.Add(_seat);
        foreach (var p in new[] { new Vector3(-.4f, .62f, -.15f), new Vector3(.45f, .66f, -1.05f), new Vector3(-.45f, .66f, -1.05f) })
        {
            var s = new Node3D { Position = p }; AddChild(s); _seats.Add(s);
        }
        Cargo = new Node3D { Position = new Vector3(0, .55f, -1.5f) }; AddChild(Cargo);
    }

    /// <summary>Climb in (the driver's seat if asked and free; else the first free other seat).</summary>
    public bool Board(Node3D who, bool driver = false)
    {
        if (Wrecked || _occupied.ContainsValue(who)) return false;
        int idx = -1;
        if (driver && !_occupied.ContainsKey(0) && Driving != this) idx = 0;
        else for (int k = 1; k < _seats.Count; k++) if (!_occupied.ContainsKey(k)) { idx = k; break; }
        if (idx < 0) return false;
        _occupied[idx] = who;
        (who as IRider)?.Ride(this, _seats[idx]);
        return true;
    }

    /// <summary>Out, beside the jeep (driver's side for the front, behind for the back).</summary>
    public void Unseat(Node3D who)
    {
        var key = _occupied.FirstOrDefault(kv => kv.Value == who).Key;
        if (!_occupied.Remove(key) && !_occupied.Values.Contains(who)) { (who as IRider)?.Ride(null, null); return; }
        (who as IRider)?.Ride(null, null);
        if (!IsInstanceValid(who)) return;
        var b = GlobalTransform.Basis;
        var at = GlobalPosition + key switch { 0 => b.X * 1.7f, 1 => -b.X * 1.7f, 2 => b.X * 1.6f - b.Z * 1.3f, _ => -b.X * 1.6f - b.Z * 1.3f };
        at.Y = World.HeightAt(at.X, at.Z) + .2f;
        who.GlobalPosition = at;
    }

    public bool HasDriver => _occupied.TryGetValue(0, out var d) && IsInstanceValid(d);

    // ================================================================= the enemy's driver

    /// <summary>A road to drive (an enemy jeep): its points, where it is along them, which way.</summary>
    public List<Vector3>? Route;
    public int RouteIndex;
    public bool RouteBack;
    /// <summary>Stopping to let everyone out (and then standing there).</summary>
    public bool Halted { get; private set; }
    private float _endWait, _stuck, _reversing;

    /// <summary>Convoys: the jeep in front (keep a gap behind it), and the whole column (one halts, all halt).</summary>
    public Jeep? Follow;
    public List<Jeep>? Convoy;
    /// <summary>Paint (a staff car is darker) and the pennants that say who's in it. Set before it's added.</summary>
    public Color? Paint;
    public bool StaffCar;

    /// <summary>Make a column: each follows the one before, and they stop together.</summary>
    public static void LinkConvoy(List<Jeep> jeeps)
    {
        for (int k = 0; k < jeeps.Count; k++) { jeeps[k].Convoy = jeeps; jeeps[k].Follow = k > 0 ? jeeps[k - 1] : null; }
    }

    /// <summary>A point <paramref name="back"/> metres behind <paramref name="idx"/> along a route (for lining up a column).</summary>
    public static Vector3 BackAlong(List<Vector3> route, int idx, float back, bool reversed = false)
    {
        int step = reversed ? 1 : -1;
        var p = route[idx];
        for (int i = idx; back > 0; i += step)
        {
            int j = i + step;
            if (j < 0 || j >= route.Count) { var d = (route[idx] - route[Math.Clamp(idx - step, 0, route.Count - 1)]) with { Y = 0 }; return p - (d.LengthSquared() > .01f ? d.Normalized() : Vector3.Forward) * back; }
            var seg = route[j] - p; seg.Y = 0;
            float len = seg.Length();
            if (len >= back) return p + seg / len * back;
            back -= len; p = route[j];
        }
        return p;
    }

    public bool AiDriving => Driving != this && Route != null && HasDriver && !Halted && !EngineDead;

    /// <summary>Something's wrong: brake, and everyone out.</summary>
    public void Halt(string why)
    {
        if (Halted || Route == null) return;
        Halted = true;
        GD.Print($"[jeep] {Name} halts: {why}");
        if (Convoy != null) foreach (var j in Convoy) if (j != this && IsInstanceValid(j)) j.Halt("the convoy stopped");
    }

    private (float Throttle, float Steer, bool Handbrake) AiControls(float dt, float speed)
    {
        var pts = Route!;
        RouteIndex = Math.Clamp(RouteIndex, 0, pts.Count - 1);
        var target = pts[RouteIndex];
        var local = ToLocal(target);
        if (new Vector2(local.X, local.Z).Length() < 4.5f || (local.Z < 0 && new Vector2(local.X, local.Z).Length() < 12))   // (passed it: don't circle back)
        {
            int next = RouteIndex + (RouteBack ? -1 : 1);
            if (next < 0 || next >= pts.Count)
            {
                // End of the road: wait, then turn round (out of sight: a three-point turn in the jungle is a comedy).
                _endWait += dt;
                if (_endWait > 8 && Player.GlobalPosition.DistanceTo(GlobalPosition) > 90)
                {
                    RouteBack = !RouteBack; _endWait = 0;
                    Rotation = new Vector3(0, Rotation.Y + MathF.PI, 0);
                    LinearVelocity = Vector3.Zero;
                }
                return (0, 0, true);
            }
            RouteIndex = next;
        }
        // Steer at the next point (+X is the jeep's left); slow for bends; stop for someone in the road.
        float angle = MathF.Atan2(local.X, local.Z);
        float cruise = Math.Abs(angle) > .9f ? 3 : Math.Abs(angle) > .45f ? 5 : 9;
        var ahead = GlobalPosition + GlobalTransform.Basis.Z * 8;
        if (!Player.Dead && Player.Seat == null && Player.GlobalPosition.DistanceTo(ahead) < 5) { Halt("someone in the road"); return (0, 0, true); }
        // In a column: wait for the one behind if it's dropped back...
        if (Convoy != null && Convoy.IndexOf(this) is var me && me >= 0 && me + 1 < Convoy.Count && IsInstanceValid(Convoy[me + 1])
            && !Convoy[me + 1].Wrecked && GlobalPosition.DistanceTo(Convoy[me + 1].GlobalPosition) > 32) cruise = Math.Min(cruise, 4);
        // ...and keep 14-22 m behind the jeep in front (a wreck in front: stop).
        if (Follow != null && IsInstanceValid(Follow))
        {
            if (Follow.Wrecked) { Halt("the jeep in front blew up"); return (0, 0, true); }
            float gap = GlobalPosition.DistanceTo(Follow.GlobalPosition);
            if (gap < 14) return (speed > .5f ? -1 : 0, Math.Clamp(angle * 1.6f, -1, 1), speed < 2);
            if (gap < 22) cruise = Math.Min(cruise, Follow.LinearVelocity.Length());
            else if (gap > 34) cruise += 2;
        }
        float throttle = speed < cruise - 1 ? 1 : speed > cruise + 1 ? -.3f : .25f;
        // Stuck (wedged on a bank, nose in a tree): back up a few metres, steering the other way, and try again.
        if (_reversing > 0) { _reversing -= dt; return (-.7f, -Math.Clamp(angle * 1.6f, -1, 1), false); }
        _stuck = throttle > 0 && speed < .6f ? _stuck + dt : 0;
        if (_stuck > 3.5f) { _stuck = 0; _reversing = 1.8f; GD.Print($"[jeep] {Name} is stuck: backing up"); }
        AiDebug = $"thr {throttle:0.0} ang {Mathf.RadToDeg(angle):0} cruise {cruise:0} spd {speed:0.0} tgt {new Vector2(local.X, local.Z).Length():0}m";
        return (throttle, Math.Clamp(angle * 1.6f, -1, 1), false);
    }

    /// <summary>For tests: what the AI driver did last frame.</summary>
    public string AiDebug = "";

    /// <summary>Halted and stopped: the guards get out (and go and look).</summary>
    private void Dismount()
    {
        if (!Halted || LinearVelocity.Length() > 1.2f) return;
        foreach (var r in Riders.ToList())
        {
            Unseat(r);
            if (r is DeadRecon.AI.Guard g) g.Respond(Player.GlobalPosition);
        }
    }
}
