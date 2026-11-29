using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.World;
using Godot;

namespace DeadRecon.AI;

/// <summary>
/// Enemy upgrade 2 (docs/MISSIONS_PLAN.md, section 4), still fair: they only know what they saw or heard.
/// <list type="bullet">
/// <item><b>Suppression</b>: your bullets cracking past them (within ~3 m) make them duck: they peek less and shoot
/// worse. Your squad's covering fire works the same way.</item>
/// <item><b>Pairs</b>: in a fight, one moves up to the next tree while the others cover him (they fire at where you
/// were, to keep your head down). Then the next.</item>
/// <item><b>Searching in a line</b>: several searchers spread out side by side and sweep, instead of bunching.</item>
/// <item><b>Night</b>: torches (you can see them coming; they see what the beam falls on), and a flare over a contact
/// that lights everything round it for half a minute.</item>
/// </list>
/// </summary>
public partial class Guard
{
    // ================================================================= suppression

    /// <summary>0..1: how hard he's being shot at.</summary>
    public float Suppressed { get; private set; }
    private float _duckLine;

    /// <summary>A shot of yours went from <paramref name="from"/> along <paramref name="dir"/>: if it passed close, he
    /// flinches.</summary>
    public static void ShotPassed(Vector3 from, Vector3 dir, float range = 250)
    {
        foreach (var g in All)
        {
            if (g.State is Mood.Dead || g.Out || g.Captive) continue;
            var chest = g.GlobalPosition + Vector3.Up * 1.2f;
            float along = (chest - from).Dot(dir);
            if (along < 2 || along > range) continue;
            float miss = (from + dir * along).DistanceTo(chest);
            if (miss > 3) continue;
            g.Suppressed = Math.Min(1, g.Suppressed + .18f + .25f * (1 - miss / 3));
            g.LoseHeart(.015f);
            if (g.State is Mood.Patrol or Mood.Suspicious or Mood.Investigate) { g._lastKnown = from; g.EnterAlert(); }
            else g._lastKnown = g._lastKnown.Lerp(from, .3f);   // roughly where it's coming from
        }
    }

    private void TacticsTick(float dt)
    {
        Suppressed = Math.Max(0, Suppressed - dt * .22f);
        _duckLine -= dt;
        if (Suppressed > .6f && _duckLine <= 0 && State == Mood.Alert) { _duckLine = 8; Bark("pinned"); }
        Torch(dt);
    }

    // ================================================================= pairs: one moves, the others cover

    /// <summary>The one guard (per fight) moving up right now.</summary>
    private static Guard? _mover;
    private float _boundIn = 4;
    public bool Bounding => _mover == this;
    /// <summary>Someone near him is moving up: keep the enemy's head down.</summary>
    private bool Covering => _mover != null && _mover != this && IsInstanceValid(_mover) && _mover.State == Mood.Alert
                             && _mover.GlobalPosition.DistanceTo(GlobalPosition) < 35;

    /// <summary>In cover and it's been a while: if nobody else is moving and a friend can cover him, move up to a
    /// tree closer to where you were.</summary>
    private void MaybeBound(float dt, Vector3 here)
    {
        if (_mover != null && (!IsInstanceValid(_mover) || _mover.State != Mood.Alert)) _mover = null;
        if (_mover == this) return;
        _boundIn -= dt;
        if (_boundIn > 0 || _mover != null || Suppressed > .4f || Morale < .4f || _seen) return;
        if (Flat(_lastKnown - here) < 12) return;   // close enough: hold
        bool friend = All.Any(g => g != this && g.State == Mood.Alert && g._cover != null && g.GlobalPosition.DistanceTo(here) < 30);
        if (!friend) { _boundIn = 3; return; }
        if (FindCover(advance: true) is not { } next) { _boundIn = 5; return; }
        _cover = next; _peeking = false;
        _mover = this;
        Bark("moving");
        foreach (var g in All)
            if (g != this && g.State == Mood.Alert && g.GlobalPosition.DistanceTo(here) < 30) { g.Bark("covering"); break; }
        GD.Print($"[guard] {Name} moves up ({Flat(_lastKnown - here):0} m -> {Flat(_lastKnown - next):0} m from you)");
    }

    /// <summary>Reached the new cover (or gave up on it): next time, someone else moves.</summary>
    private void BoundDone()
    {
        if (_mover == this) _mover = null;
        _boundIn = _rng.RandfRange(6, 11);
    }

    // ================================================================= searching in a line

    /// <summary>His place in the line: searchers of the same spot spread out side by side, 7 m apart.</summary>
    private Vector3 LineOffset()
    {
        var mates = All.Where(g => g != this && g.State == Mood.Search && g._lastKnown.DistanceTo(_lastKnown) < 15).ToList();
        int k = mates.Count;
        if (k == 0) return Vector3.Zero;
        var toward = (_lastKnown - GlobalPosition) with { Y = 0 };
        if (toward.LengthSquared() < .01f) return Vector3.Zero;
        var side = new Vector3(-toward.Z, 0, toward.X).Normalized();
        float slot = (k + 1) / 2 * 7f * (k % 2 == 1 ? 1 : -1);
        return side * slot;
    }

    // ================================================================= night: torches and flares

    private SpotLight3D? _torch;
    /// <summary>A flare over a contact: where, and how long it still burns.</summary>
    public static Vector3 FlareAt;
    public static float FlareLeft;
    private static float _flareCool;
    private static OmniLight3D? _flareLight;
    private static ulong _flareFrame;

    private void Torch(float dt)
    {
        float dark = TimeOfDay.Current?.Darkness ?? 0;
        bool on = dark > .45f && State is not (Mood.Dead or Mood.Captive) && !Out;
        if (on && _torch == null)
        {
            _torch = new SpotLight3D { LightColor = new Color(1, .93f, .78f), LightEnergy = 3.5f, SpotRange = 32, SpotAngle = 20, SpotAttenuation = .8f, ShadowEnabled = false };
            AddChild(_torch);
            _torch.Position = new Vector3(.2f, 1.45f, -.25f);
        }
        if (_torch != null)
        {
            _torch.Visible = on;
            // The beam looks where he looks; a little sway when he walks.
            _torch.Rotation = new Vector3((_head?.Rotation.X ?? 0) - .12f + MathF.Sin(_walkPhase * .5f) * .03f, MathF.Sin(_walkPhase * .37f) * .05f, 0);
        }
        // The flare and its cool-down tick once a frame, by whichever guard gets there first (any live one).
        ulong frame = Engine.GetProcessFrames();
        if (_flareFrame == frame) return;
        _flareFrame = frame;
        _flareCool -= dt;
        if (FlareLeft > 0)
        {
            FlareLeft -= dt;
            if (_flareLight != null && IsInstanceValid(_flareLight))
            {
                _flareLight.LightEnergy = 9 * Math.Clamp(FlareLeft / 4, 0, 1) * (.85f + .15f * MathF.Sin((float)Time.GetTicksMsec() * .03f));
                _flareLight.GlobalPosition = FlareAt + Vector3.Up * (12 + FlareLeft * .6f);   // drifts down
                if (FlareLeft <= 0) { _flareLight.QueueFree(); _flareLight = null; }
            }
        }
    }

    /// <summary>Is the player lit right now (his torch beam on you, or under a flare)? Then the dark doesn't hide you.</summary>
    private bool PlayerLitForMe(Vector3 eye)
    {
        var you = Target.Chest;
        if (FlareLeft > 0 && new Vector2(you.X - FlareAt.X, you.Z - FlareAt.Z).Length() < 55) return true;
        if (_torch is { Visible: true })
        {
            var to = you - eye; float d = to.Length();
            if (d < 28 && (-GlobalTransform.Basis.Z).Dot(to / d) > .94f) return true;
        }
        return false;
    }

    /// <summary>A contact at night: someone sends up a flare (one at a time, a minute apart).</summary>
    private void MaybeFlare()
    {
        if ((TimeOfDay.Current?.Darkness ?? 0) < .45f || _flareCool > 0 || FlareLeft > 0) return;
        _flareCool = 60; FlareLeft = 28; FlareAt = _lastKnown;
        _flareLight = new OmniLight3D { LightColor = new Color(1, .55f, .45f), LightEnergy = 9, OmniRange = 70, OmniAttenuation = 1.2f, ShadowEnabled = true };
        GetTree().CurrentScene.AddChild(_flareLight);
        _flareLight.GlobalPosition = FlareAt + Vector3.Up * 30;
        Bark("flare");
        GD.Print($"[guard] {Name} sends up a flare");
    }
}
