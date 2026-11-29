using System.Collections.Generic;
using System.Linq;
using DeadRecon.Base;
using Godot;

namespace DeadRecon.Missions;

/// <summary>
/// Missions that lead to missions (docs/MISSIONS_PLAN.md, section 2): a story told over several operations, one part
/// at a time, offered on the radio. Between parts you go home, rest, re-arm. What you did can change what comes next
/// (the Colonel's escort doubles if you were spotted stealing the intel that names him). Progress lives in base.json.
/// </summary>
public static class Chains
{
    public sealed record Part(Mission.Op Kind, string Radio, string Briefing, string Done);
    public sealed record Chain(string Id, string Name, int FinalPay, string Ending, Part[] Parts);

    public static readonly Chain[] All =
    {
        new("colonel", "The Colonel", 10,
            "HQ, to all stations: the Colonel's convoy will not be arriving. Ever. Drinks are on HQ. Peaches, specifically.",
            new[]
            {
                new Part(Mission.Op.Intel,
                    "Rumour says a colonel is coming to run this valley. Steal the camp's papers and find out who he is.",
                    "Someone important is coming to run this valley. Their camp's papers will have his name. Get them, and try not to be seen: if they know we know, he'll bring more men.",
                    "The papers name him: Colonel Vang. He's coming down one of the roads. We need to know which."),
                new Part(Mission.Op.Eavesdrop,
                    "Colonel Vang's route goes out over the radio sometime today. Sit near their radio and listen.",
                    "Colonel Vang's route will go out over their radio. Sit within earshot and listen for it. Quietly. Their radio operator talks a lot.",
                    "\"...the Colonel takes the river road, with his escort...\" Got it. Now we wait for him."),
                new Part(Mission.Op.Ambush,
                    "Colonel Vang is on the road with his escort. Be there first.",
                    "Colonel Vang drives this road today: his staff car (the dark one with red pennants) behind an escort jeep. Get there first and stop the convoy. He doesn't reach the end of the road.",
                    "Colonel Vang will not be running this valley."),
            }),
        new("ricetax", "The Rice Tax", 10,
            "The checkpoint's gone quiet, the punishment squad went home limping, and the village kept its rice. They're cooking for you tonight. All of you.",
            new[]
            {
                new Part(Mission.Op.Recon,
                    "The camp that's been taking the villages' rice: count them. Photograph what they've got.",
                    "Soldiers from this camp have been taking half of every village's rice. Before we do anything about it, we need to know what they've got. Photograph it. Don't be seen.",
                    "Six men, one radio, a lot of rice sacks. The radio's the problem: they'll call for help."),
                new Part(Mission.Op.Mast,
                    "Their radio mast: bring it down, and they can't call anyone when the villages stop paying.",
                    "The rice-tax camp calls for help over that mast. Bring it down, and the villages can stop paying without a regiment turning up.",
                    "The mast's down. The villages stopped paying this morning. Expect company."),
                new Part(Mission.Op.Defend,
                    "They've noticed. A punishment squad is on its way to a village that stopped paying. Get there first.",
                    "They've noticed the rice isn't coming. A squad is on its way to make an example of a village. Be there when they arrive.",
                    "They broke and ran. Nobody's collecting rice round here any more."),
            }),
        new("pilot", "The Pilot", 12,
            "Lieutenant Hale is home. He brought you a bottle of something terrible from the hospital. He says it's from the heart.",
            new[]
            {
                new Part(Mission.Op.Pilot,
                    "A spotter plane went down. Find the crash, and the pilot, Lieutenant Hale. He's not answering his radio.",
                    "One of our spotter planes went down. Lieutenant Hale isn't answering. Find the wreck and see what happened to him.",
                    "The wreck's empty. Drag marks, boot prints. They took him. HQ is listening for where."),
                new Part(Mission.Op.Prisoner,
                    "Lieutenant Hale's in a cage at one of their camps. Go and get him.",
                    "They're keeping Lieutenant Hale in a cage at their camp. He's hurt and he's cross. Bring him home.",
                    "Hale's out."),
            }),
    };

    /// <summary>Offers made this time round, by their seed: which chain and part (the radio shows them; starting one
    /// tells the mission).</summary>
    private static readonly Dictionary<int, (string Id, int Part)> Offered = new();

    public static Chain? Get(string? id) => All.FirstOrDefault(c => c.Id == id);

    /// <summary>The chain in progress, if any (and which part is next).</summary>
    public static (Chain Chain, int Part)? Active
        => HomeBase.Saved is { ChainId: { Length: > 0 } id } s && Get(id) is { } c && s.ChainPart < c.Parts.Length ? (c, s.ChainPart) : null;

    /// <summary>The chain card on the radio: the active chain's next part, or (now and then, after two operations)
    /// the start of one you haven't done.</summary>
    public static (Mission.Op Kind, int Seed, Chain Chain, int Part)? Offer(int done, RandomNumberGenerator rng)
    {
        Offered.Clear();
        (Chain, int)? pick = Active;
        if (pick == null && done >= 2 && rng.Randf() < .5f && HomeBase.Saved is { } s)
        {
            var next = All.Where(c => !s.ChainsDone.Contains(c.Id)).ToList();
            if (next.Count > 0) pick = (next[rng.RandiRange(0, next.Count - 1)], 0);
        }
        if (pick is not { } p) return null;
        int seed = (int)(rng.Randi() % 2000000000);
        Offered[seed] = (p.Item1.Id, p.Item2);
        return (p.Item1.Parts[p.Item2].Kind, seed, p.Item1, p.Item2);
    }

    public static (string Id, int Part)? OfferFor(int seed) => Offered.TryGetValue(seed, out var o) ? o : null;

    public static bool Flag(string id, string flag) => HomeBase.Saved?.ChainFlags.Contains($"{id}:{flag}") == true;

    /// <summary>A part's done: on to the next (or the end, and its pay).</summary>
    public static void PartDone(Mission m)
    {
        if (Get(m.ChainId) is not { } c || HomeBase.Saved is not { } s) return;
        var part = c.Parts[m.ChainPart];
        s.ChainId = c.Id;
        if (c.Id == "colonel" && m.ChainPart == 0 && m.CampSpotted) s.ChainFlags.Add("colonel:spotted");
        s.ChainPart = m.ChainPart + 1;
        DeadRecon.Base.Chatter.Add("HQ", part.Done);
        if (s.ChainPart >= c.Parts.Length)
        {
            s.ChainsDone.Add(c.Id);
            s.ChainId = ""; s.ChainPart = 0;
            s.ChainFlags.RemoveAll(f => f.StartsWith(c.Id + ":"));
            DeadRecon.Base.Chatter.Add("HQ", c.Ending);
            if (DeadRecon.Gear.Kit.Current is { } kit) for (int k = 0; k < c.FinalPay; k++) kit.Add(DeadRecon.Gear.ItemDef.Supplies, 1, quiet: true);
            DeadRecon.UI.Hud.Announce(c.Name.ToUpper(), $"complete  ·  +{c.FinalPay} building supplies");
            GD.Print($"[chain] {c.Name} complete");
        }
        else
        {
            DeadRecon.UI.Hud.Toast($"{c.Name}: part {m.ChainPart + 1} of {c.Parts.Length} done. The next part is on the radio.");
            GD.Print($"[chain] {c.Name}: part {m.ChainPart + 1} done");
        }
        HomeBase.SaveNow();
    }
}
