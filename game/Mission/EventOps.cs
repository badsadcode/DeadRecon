using System;
using System.Collections.Generic;
using System.Linq;
using DeadRecon.World;
using Godot;

namespace DeadRecon.Missions;

/// <summary>
/// Operations made from what's happening in the valley (docs/LIVING_WORLD_PLAN.md, build step 3). The radio's cards
/// come from the region's real events: a villager the army arrested (rescue him from a camp behind the checkpoint
/// that holds him), a rice tax (ambush the tax party on the road), a reprisal on its way (hold the village). Same
/// operation templates as ever; the place, the people and the reason come from the event, and the result is written
/// back (<see cref="Won"/>).
/// </summary>
public static class EventOps
{
    public const string Rescue = "rescue", Tax = "tax", Reprisal = "reprisal", GarrisonOp = "garrison";

    /// <summary>What an event operation is about (saved with the operation, so a resumed one remembers).</summary>
    public sealed class EventOp
    {
        public string What { get; set; } = "";
        /// <summary>The village it's for.</summary>
        public int Site { get; set; } = -1;
        /// <summary>The checkpoint involved (the prisoner's, the tax party's).</summary>
        public int From { get; set; } = -1;
        /// <summary>The region's act (tax, reprisal), or 0.</summary>
        public int Act { get; set; }
        /// <summary>Rescues: the prisoner as the region lists him ("Young Kiet of Nonghoi").</summary>
        public string Detail { get; set; } = "";
        public string Radio { get; set; } = "";
        public string Where { get; set; } = "";

        public string PrisonerName => Detail.Split(" of ")[0];
    }

    /// <summary>How far from home an event is worth a card (beyond that it's a long walk; HQ leaves it).</summary>
    public const float Reach = 1700;
    private static readonly Dictionary<int, (Mission.Op Kind, EventOp E)> Offered = new();

    public static EventOp? For(int seed) => Offered.TryGetValue(seed, out var o) ? o.E : null;

    /// <summary>Cards from the valley, most urgent first (reprisals, then taxes, then prisoners). Same answer for the
    /// same valley, so the cards don't shuffle while you look at them.</summary>
    public static List<(Mission.Op Kind, int Seed, EventOp E)> Offer(Vector3 home, int max)
    {
        Offered.Clear();
        var list = new List<(Mission.Op, int, EventOp)>();
        if (Settlements.Current is not { } towns || max <= 0) return list;
        float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();
        bool Near(int site) => site >= 0 && site < towns.Sites.Count && Flat(towns.Sites[site].Centre - home) < Reach;
        string Name(int site) => site >= 0 && site < towns.Sites.Count ? towns.Sites[site].Name : "a checkpoint";
        int Seed(int a, int b, string c) => (int)((uint)(a * 7919 + b * 104729 + c.Length * 31 + 17) % 2000000000);

        foreach (var a in Region.Acts.Where(a => a.Kind == Region.ActKind.Reprisal && a.State is Region.ActState.Pending or Region.ActState.Active && Near(a.Site)))
        {
            int hours = Math.Max(1, a.Start - Region.Now);
            var e = new EventOp
            {
                What = Reprisal, Site = a.Site, From = a.From, Act = a.Id, Where = $"{Name(a.Site)}, a village",
                Radio = $"Word from {Name(a.Site)}: soldiers are coming to punish them{(a.Detail != "" ? ", " + a.Detail : "")}. " +
                        (a.State == Region.ActState.Active ? "They're there now." : $"They'll be there in about {hours} hours.") +
                        " Get there first and drive them off, or they'll burn a house.",
            };
            list.Add((Mission.Op.Defend, Seed(a.Id, a.Site, "r"), e));
        }
        foreach (var a in Region.Acts.Where(a => a.Kind == Region.ActKind.Tax && a.State is Region.ActState.Pending or Region.ActState.Active && Near(a.Site)))
        {
            var e = new EventOp
            {
                What = Tax, Site = a.Site, From = a.From, Act = a.Id, Where = $"the road from {Name(a.Site)} to {Name(a.From)}",
                Radio = $"The army is taking {Name(a.Site)}'s rice. The tax party carries it back along the road to {Name(a.From)}. " +
                        "Ambush them on the way, and the rice goes home to the village. Their sergeant keeps the tax ledger.",
            };
            list.Add((Mission.Op.Ambush, Seed(a.Id, a.Site, "t"), e));
        }
        foreach (var p in Region.Places.Where(p => p.Prisoners.Count > 0 && Near(p.Site)))
            foreach (var who in p.Prisoners)
            {
                var e = new EventOp { What = Rescue, From = p.Site, Detail = who, Where = $"a camp behind {Name(p.Site)}" };
                string village = who.Contains(" of ") ? who.Split(" of ")[1] : "";
                e.Site = towns.Sites.FirstOrDefault(s => s.Name == village)?.Index ?? -1;
                e.Radio = $"The army took {e.PrisonerName} from {(village != "" ? village : "a village")}. They're keeping {e.PrisonerName} in a cage at a camp behind {Name(p.Site)}. " +
                          "Get them out and walk them home. The village will remember.";
                list.Add((Mission.Op.Prisoner, Seed(p.Site, e.Site, who), e));
            }
        // The garrison: one job there at a time, whichever hurts them most right now.
        if (Garrison.Site is { } gs && Region.GarrisonMen > 0 && Flat(gs.At - home) < 4500)
        {
            string target = Region.GarrisonPrisoners.Count > 0 ? "prisoners"
                : new[] { "motorpool", "papers", "mast" }.Where(t => t switch { "motorpool" => !Region.Grounded, "mast" => !Region.MastDown, _ => !Region.PlansKnown })
                    .Skip(Region.Day % 2).Concat(new[] { "papers" }).First();
            var e = new EventOp
            {
                What = GarrisonOp, Detail = target, Site = gs.Near, Where = gs.Name,
                Radio = target switch
                {
                    "prisoners" => $"The army is holding {Region.GarrisonPrisoners.Count} villager{(Region.GarrisonPrisoners.Count == 1 ? "" : "s")} in a cage at {gs.Name}. Get inside the wire and open it.",
                    "motorpool" => $"Burn the jeeps at {gs.Name}. No jeeps, no convoys, no tax runs for days.",
                    "mast" => $"Bring down {gs.Name}'s radio mast. The checkpoints won't be able to call anyone.",
                    _ => $"The officer at {gs.Name} keeps a duty roster. Copy it and we'll know where they go next.",
                },
            };
            list.Insert(Math.Min(list.Count, 1), (Mission.Op.Garrison, Seed(target.Length, gs.Near, "g" + target + Region.Day), e));
        }
        var picked = list.Take(max).ToList();
        foreach (var (k, s, e) in picked) Offered[s] = (k, e);
        return picked;
    }

    /// <summary>You did it: the region hears.</summary>
    public static void Won(EventOp e)
    {
        switch (e.What)
        {
            case Rescue: Region.Released(e.From, e.Detail, e.Site); break;
            case Tax: Region.RiceSaved(e.Act, e.Site); break;
            case Reprisal: Region.Unclaim(e.Act); Region.Foil(e.Act); break;
            case GarrisonOp: Region.GarrisonHit(e.Detail); break;
        }
    }

    /// <summary>It went wrong (or you called it off): whatever the army was doing carries on.</summary>
    public static void Lost(EventOp e) { if (e.Act != 0) Region.Unclaim(e.Act); }
}
