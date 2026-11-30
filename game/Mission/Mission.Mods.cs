using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.AI;
using DeadRecon.Gear;
using DeadRecon.World;
using Godot;

namespace DeadRecon.Missions;

/// <summary>
/// Modifiers and bonus objectives (docs/MISSIONS_PLAN.md, section 3): the same mission, a different evening. Rolled
/// from the operation's seed, so the radio card, the briefing and a saved operation coming back all agree.
/// </summary>
public partial class Mission
{
    public enum Bonus { NoAlarm, NoKills, Stash, Officer, BeforeDark }

    /// <summary>One operation's twists.</summary>
    public sealed record Twists(
        string Time, float Hour, DeadRecon.World.Weather.Kind Weather, string Garrison, int ExtraGuards, bool Dog, bool Jumpy,
        float? Deadline, List<Bonus> Bonuses)
    {
        /// <summary>The briefing's / radio card's lines, short.</summary>
        public IEnumerable<string> Lines()
        {
            yield return $"{Time}{(Weather != DeadRecon.World.Weather.Kind.Clear ? $", {Weather.ToString().ToLower()}" : "")}";
            if (Garrison != "") yield return Garrison;
            if (Dog) yield return "a guard dog";
            if (Jumpy) yield return "on edge: they were hit last week";
            if (Deadline is { } d) yield return $"be done by {(int)d:00}:00";
        }
    }

    public static Twists TwistsFor(Op kind, int seed, string setting = "")
    {
        var rng = new RandomNumberGenerator { Seed = (ulong)seed * 4099 + 17 };
        bool camp = HasCamp(kind) && setting == "";
        // Time: mostly day, sometimes dawn mist, sometimes night.
        float r = rng.Randf();
        var (time, hour) = r < .12f ? ("dawn, in the mist", 5.6f) : r < .78f ? ("daylight", TimeOfDay.StartHourFor(seed) is var h && h is > 7 and < 17 ? h : 9.5f)
                         : r < .88f ? ("dusk", 17.6f) : ("night", 21.5f + rng.Randf());
        // Weather: mostly clear; rain hides your steps, a storm hides nearly everything.
        float w = rng.Randf();
        var weather = w < .62f ? DeadRecon.World.Weather.Kind.Clear : w < .8f ? DeadRecon.World.Weather.Kind.Drizzle : w < .93f ? DeadRecon.World.Weather.Kind.Rain : DeadRecon.World.Weather.Kind.Storm;
        // Garrison (camps): light, normal or heavy; difficulty nudges it.
        int diff = DeadRecon.UI.Settings.Difficulty switch { DeadRecon.UI.Settings.Level.Recruit => -1, DeadRecon.UI.Settings.Level.Veteran => 1, _ => 0 };
        int g = camp ? Math.Clamp((rng.Randf() < .25f ? -1 : rng.Randf() < .7f ? 0 : 1) + diff, -1, 2) : 0;
        string garrison = !camp ? "" : g switch { -1 => "a light garrison", 0 => "", 1 => "a heavy garrison", _ => "a heavy garrison, and more on the way" };
        int extraGuards = g switch { -1 => 0, 0 => rng.RandiRange(0, 1), 1 => 2, _ => 3 };
        float dogChance = DeadRecon.UI.Settings.Difficulty switch { DeadRecon.UI.Settings.Level.Recruit => .3f, DeadRecon.UI.Settings.Level.Veteran => 1f, _ => .6f };
        bool dog = camp && rng.Randf() < dogChance;
        bool jumpy = camp && rng.Randf() < .2f;
        // (A day is 48 real minutes: an hour is two. Nine hours is 18 minutes: tight, not impossible.)
        float? deadline = kind is Op.Drop or Op.Pilot or Op.Intel or Op.Cache && hour is > 5 and < 13 && rng.Randf() < .3f ? MathF.Floor(hour) + 9 : null;
        // One or two bonus objectives that make sense for this operation.
        var options = new List<Bonus>();
        if (camp) options.Add(Bonus.Stash);
        // (Not on loud jobs: sending their intel over their own radio, or blowing things up, IS an alarm.)
        if (camp && kind is not (Op.Intel or Op.Cache or Op.Fuel or Op.Mast)) options.Add(Bonus.NoAlarm);
        if (kind is not (Op.Ambush or Op.Defend or Op.Officer)) options.Add(Bonus.NoKills);
        if (camp && kind is not (Op.Officer or Op.Capture)) options.Add(Bonus.Officer);
        if (hour is > 6 and < 12) options.Add(Bonus.BeforeDark);   // at least 14 real minutes before 19:00
        var bonuses = new List<Bonus>();
        for (int k = 0; k < (rng.Randf() < .4f ? 2 : 1) && options.Count > 0; k++)
        {
            var b = options[rng.RandiRange(0, options.Count - 1)];
            options.Remove(b); bonuses.Add(b);
            if (b == Bonus.NoKills) options.Remove(Bonus.Officer);
            if (b == Bonus.Officer) options.Remove(Bonus.NoKills);
        }
        return new Twists(time, hour, weather, garrison, extraGuards, dog, jumpy, deadline, bonuses);
    }

    public static string Describe(Bonus b) => b switch
    {
        Bonus.NoAlarm => "nobody raises the alarm",
        Bonus.NoKills => "nobody dies (knock them out, tie them up)",
        Bonus.Stash => "find the camp's hidden stash",
        Bonus.Officer => "a visiting officer's briefcase (he keeps it close)",
        Bonus.BeforeDark => "home before dark (19:00)",
        _ => "",
    };

    public static int BonusPay(Bonus b) => b switch { Bonus.NoAlarm => 3, Bonus.NoKills => 4, Bonus.Stash => 2, Bonus.Officer => 3, Bonus.BeforeDark => 2, _ => 0 };

    public Twists Mods { get; private set; } = null!;
    private bool _stashFound, _caseTaken;
    private Guard? _briefcaseMan;

    /// <summary>The bonus objectives' props: a hidden stash in the bushes near the camp; the officer's briefcase on
    /// one of the patrollers (search him: keys and orders style).</summary>
    private void BuildBonuses()
    {
        if (Mods.Bonuses.Contains(Bonus.Stash) && Camped)
        {
            float a = _rng.Randf() * MathF.Tau, d = _rng.RandfRange(24, 34);
            var at = Ground(Camp + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * d, .25f);
            Prop(this, new BoxMesh { Size = new Vector3(.6f, .4f, .45f) }, Mat(.25f, .27f, .16f), at, _rng.Randf(), new Vector3(.6f, .4f, .45f));
            Kit.AddLoot(at, "Open the hidden stash", kit =>
            {
                _stashFound = true;
                int got = 0;
                for (int k = 0; k < 3; k++) if (kit.Add(ItemDef.Supplies, 1, quiet: true)) got++;
                kit.Add(ItemDef.Bandage, 1, quiet: true);
                return $"Their stash: {got} building supplies, a dressing, and someone's love letters. Bonus objective done.";
            });
        }
    }

    /// <summary>After the guards exist: who carries the briefcase.</summary>
    public void AssignBonusCarriers()
    {
        if (!Mods.Bonuses.Contains(Bonus.Officer)) return;
        _briefcaseMan = Guards.Take(_campGuards).Where(g => g != RadioOperator && g != Officer).OrderBy(_ => _rng.Randf()).FirstOrDefault();
    }

    private void BonusTick()
    {
        if (_briefcaseMan is { } m && IsInstanceValid(m) && !_caseTaken && (m.State == Guard.Mood.Dead || m.Out)
            && Player.GlobalPosition.DistanceTo(m.GlobalPosition) < 2.4f && !Player.Dead)
        {
            DeadRecon.UI.Hud.Prompt("F   Take his briefcase");
            if (Input.IsPhysicalKeyPressed(Key.F) && Input.MouseMode == Input.MouseModeEnum.Captured)
            {
                _caseTaken = true;
                Kit.Current?.AddIntel("a briefcase");
                Hud("Got the briefcase. It's locked. HQ loves a locked briefcase. Bonus objective done.");
            }
        }
        // A deadline: the job's off if it's not done in time (the convoy left, the crate's been taken...).
        if (Mods.Deadline is { } dl && State == Phase.Intel && (TimeOfDay.Current?.Hour ?? 0) >= dl && (TimeOfDay.Current?.Hour ?? 0) < dl + 6)
            Fail(Kind switch { Op.Drop => "They got to the crate first.", Op.Pilot => "They found the pilot first.", _ => "Too late. Whatever it was, it's gone now." });
    }

    /// <summary>Which bonus objectives you made, on completing.</summary>
    private List<Bonus> BonusesMade()
    {
        var made = new List<Bonus>();
        var camp = Guards.Take(_campGuards).Where(IsInstanceValid).ToList();
        foreach (var b in Mods.Bonuses)
        {
            bool ok = b switch
            {
                Bonus.NoAlarm => !camp.Any(g => g.TimesAlerted > 0) && !Loud,
                Bonus.NoKills => !Guards.Any(g => IsInstanceValid(g) && g.State == Guard.Mood.Dead),
                Bonus.Stash => _stashFound,
                Bonus.Officer => _caseTaken,
                Bonus.BeforeDark => (TimeOfDay.Current?.Hour ?? 0) < 19,
                _ => false,
            };
            if (ok) made.Add(b);
        }
        return made;
    }

    /// <summary>The twists' text for the briefing.</summary>
    private string TwistText()
    {
        var parts = Mods.Lines().ToList();
        string bonus = Mods.Bonuses.Count == 0 ? "" : "\nBonus: " + string.Join("; ", Mods.Bonuses.Select(b => $"{Describe(b)} (+{BonusPay(b)})"));
        return $"Conditions: {string.Join(", ", parts)}.{bonus}";
    }
}
