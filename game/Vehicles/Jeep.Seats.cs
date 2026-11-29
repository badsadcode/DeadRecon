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
    private float _endWait;

    public bool AiDriving => Driving != this && Route != null && HasDriver && !Halted && !EngineDead;

    /// <summary>Something's wrong: brake, and everyone out.</summary>
    public void Halt(string why)
    {
        if (Halted || Route == null) return;
        Halted = true;
        GD.Print($"[jeep] enemy jeep halts: {why}");
    }

    private (float Throttle, float Steer, bool Handbrake) AiControls(float dt, float speed)
    {
        var pts = Route!;
        RouteIndex = Math.Clamp(RouteIndex, 0, pts.Count - 1);
        var target = pts[RouteIndex];
        var local = ToLocal(target);
        if (new Vector2(local.X, local.Z).Length() < 7)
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
        float cruise = Math.Abs(angle) > .45f ? 5 : 9;
        var ahead = GlobalPosition + GlobalTransform.Basis.Z * 8;
        if (!Player.Dead && Player.Seat == null && Player.GlobalPosition.DistanceTo(ahead) < 5) { Halt("someone in the road"); return (0, 0, true); }
        float throttle = speed < cruise - 1 ? 1 : speed > cruise + 1 ? -.3f : .25f;
        return (throttle, Math.Clamp(angle * 1.6f, -1, 1), false);
    }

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
