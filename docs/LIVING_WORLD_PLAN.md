# The Living World: factions, relations, moods

*Design draft, 29 Nov 2026. Sage, from Tom's brief. For Tom (and Noor) to mark up: nothing here is locked.*
*Builds on [LIVING_JUNGLE.md](LIVING_JUNGLE.md) (the places and the people) and [MISSIONS_PLAN.md](MISSIONS_PLAN.md)
(the operations). This is the layer that makes them talk to each other.*

> Tom: "Missions that adapt: same idea, different places, different details. A simulated world, like Boiling
> Point: Road to Hell. Factions, relationships, interactions, moods. A living world."

> **Status, 30 Nov 2026: step 1 (the region core) is in.** `game/World/Region.cs`: five sides with standing and
> relations, every site's owner, men, stores and mood, an hourly tick (`RegionClock`), saved per world in
> `user://region.json` (village support moved in; villages.json is imported once). Checkpoint garrisons live there:
> a cleared checkpoint stays empty, nearby checkpoints go on alert (+1 man), villages nearby celebrate, the army
> re-mans it with two men after 48 game hours (never while you're within 700 m) and tops it up a man a day. Villagers
> shot or killed, gunfire, and operations won or lost feed moods and standing. You see it on **radio page 5,
> VALLEY**, in radio rumours, in the headman's news, and as "while you slept" notes. Test: `--regiontest=<dir>`.
> Instead of a debug page on F8, the Valley page is the window.
>
> **Step 2 (the army's acts) is in too.** The Garrison thinks once an hour: a **rice tax** when it's hungry (about
> every 30 game hours, by day; announced an hour ahead as a rumour), an **arrest** now and then (more when a
> checkpoint is on alert; the prisoner is kept at the checkpoint, ready for step 3's rescues), a **reprisal** 6-18 h
> after you clear a checkpoint (60%) or foil a tax (50%) or an arrest (40%): a house burnt (a smoking ruin the first
> day), stores and support down. Empty or short checkpoints are re-manned by **convoys** (a jeep on the road you can
> hit). Off-screen it all resolves by itself; within 380 m it's real: soldiers in the village (villagers hide during
> arrests and reprisals), the jeep on the road. Kill the party and it's foiled: the village celebrates and likes you
> more, the Garrison likes you less, and may come back angrier. The Valley page shows what's happening **now**, and
> checkpoints show their prisoners. Test: `--acttest=<dir>`.
>
> **Step 3 (operations from events), first cut, is in.** `game/Mission/EventOps.cs`: up to two radio cards
> ("FROM THE VALLEY") come from live events within 1.7 km of home: a reprisal on its way → **Hold the village** at
> that village; a rice tax → **Ambush** on the road out of that village toward the tax party's checkpoint (take the
> sergeant's tax ledger); an arrested villager → **Rescue** from a camp in the jungle behind the checkpoint that holds
> them (a villager, not a soldier; they go home, not to your camp). The card and briefing say why. Taking one
> **claims** the act: it waits while you're on the way. Win and the region hears (the act foiled, the rice home, the
> prisoner released, the village celebrating); fail and the act carries on. Saved operations remember their event.
> Test: `--eventtest=<dir>`. **Settings, first set (1 Dec 2026):** `Mission.Setting`, picked from the seed and
> shown on the radio card: Intel "courier" (a courier and two men on a road; take his dispatch case), Prisoner "hut"
> (a guarded pen at the edge of a wary village), Ambush "rest" (a patrol resting at a landmark), Officer "convoy" (an
> officer's car and an escort jeep). Chains and valley events keep their usual places; tests too (`--setting=` to
> force one; `--settingtest`). Earlier note: (rescue from a village hut or a moving
> jeep, intel from a courier), and details read from the world state (alert army: more men).

> **Points of interest (30 Nov 2026), from Tom's play-test ("the jungle feels a bit empty").** `game/World/Landmarks.cs`:
> about 17 places per world, placed where they make sense (shrines on hilltops, old firebases on flat rises, crashed
> planes deep in the jungle, burnt trucks beside roads, smugglers' landings by rivers, hunters' camps), named after
> the nearest village, built when you come near. Each has a cache to search once, a name card when you find it, a
> map marker after, rumours on the radio pointing at the ones you haven't found, and sometimes 2-3 soldiers resting
> there (firebases, wrecks, shrines). Found and searched places live in region.json. Test: `--poitest=<dir>`.
>
> **Done:** two long guns plus a sidearm (Kit.Slots, 1/2/3 and the wheel; `--slottest`). **Done:** the garrison (Garrison.cs, `--garrisontest`). Operations there (`Op.Garrison`, one card on the radio at a time): burn the motor pool (no taxes or convoys for 72 h), bring down the mast (no reprisals, no alerts spreading for 72 h), copy the duty roster (the army's next moves on your map for 48 h), open the cage (half of all arrests now go to the garrison). `--gopstest --op=Garrison --garrisonjob=...`. **Next, agreed with Tom:** later a real
> city with districts (protect the neighbourhood, free the district, free the factory), Vitao growing into it first.

## The idea in one paragraph

The valley has **several sides**, not just "them and you". They want things (rice, money, roads, revenge), they like
and hate each other, and they act on it **whether or not you're watching**: the army taxes a village, the boatmen
smuggle past a checkpoint, the hill bands raid a convoy, a village hides a deserter. Each side has a **standing** with
you that you earn and lose, and each place has a **mood** that changes by the hour. Operations stop being a random
menu: they **come out of what's happening** (a real convoy, a real arrest, a real grudge), so the same kind of job is
somewhere else, for a different reason, with different details, every time. And what you do feeds back in.

**What we take from Boiling Point:** reputation with several factions at once, helping one costs you with another,
factions fighting each other without you, jobs offered by the factions themselves. **What we don't:** its factions,
its setting, its scale of systems. Ours stays small, readable and ours.

## Pillars

1. **Everyone wants something.** A side without a want is scenery. Wants make events; events make stories.
2. **Cause and effect you can see.** If a village turns on you, you should be able to find out why (a rumour, the talk
   log, the headman). Hidden dice are not a living world, they're weather.
3. **Small numbers, strong links.** Four or five sides, a handful of numbers each. Depth comes from how they connect,
   not from how many there are.
4. **Cheap far away, real up close.** The pattern `Patrols.cs` already uses: off-screen, a side is a few numbers and
   some dots on roads; near you, real people with the AI we have.
5. **Still a mission game.** The radio still offers three operations. They're just about something now.

## What already exists (and becomes part of this)

| Piece | Where | What it does today | In the living world |
|---|---|---|---|
| Village support | `People/Support.cs` | -100..100 per settlement, 4 levels, spreads a little, saved | becomes *standing with the villages*, per village |
| Village life | `People/VillageLife.cs`, `Villager.cs` | routines, headman, news, help, a bed when Loyal | headman's news and jobs read the world state |
| Jobs | `People/Jobs.cs` | local jobs from headmen | jobs generated by events (a raid, a tax, a missing son) |
| Roaming patrols, garrisons | `AI/Patrols.cs` | dots on roads, real near you, garrisons remember losses, replacements | the army's moving parts in the simulation |
| Rumours | `Base/Chatter.cs` | radio chatter drawn from the real world | the main window on the simulation |
| Talk log | `UI/TalkLog.cs` | what people say within earshot | overheard gossip about events, moods, grudges |
| Operations | `Mission/*.cs` | 16 kinds, placed on the real map, twists, bonuses, chains | generated from events; consequences written back |
| Chains | `Mission/Chains.cs` | 3 hand-written stories | stay as hand-written arcs; events add unwritten ones |
| Vehicles | `Vehicles/` | jeeps, patrols, convoys | convoys carry supplies/tax/prisoners for real |

So this is **not a rewrite**. It's a new small core (`World/Region.cs`, say) that the existing pieces read from and
report to.

## The sides

Five, all fictional. Names are placeholders for Tom and Noor.

| Side | Who | Wants | Has | Typical acts |
|---|---|---|---|---|
| **The Garrison** | the occupying army; "them" in today's game | control the roads, collect rice, stay alive, please the Colonel | camps, checkpoints, patrols, jeeps, radios | taxes, patrols, arrests, reprisals, convoys, reinforcements |
| **The villages** | each settlement on its own, loosely one people | keep the rice, keep the sons, be left alone | food, eyes, hiding places, guides | hide people, inform (either way), feed you, refuse, flee |
| **The Boatmen** | river traders and smugglers | profit; free rivers; no checkpoints | boats, goods, guns for sale, gossip | trade runs, bribes, smuggling, selling you (or selling you out) |
| **The Hill Bands** | local fighters in the high jungle | the Garrison gone; respect; supplies | ambushes, knowledge of trails, few guns | raids on convoys and checkpoints, "taxing" villages too, recruiting |
| **HQ (your side)** | you, your squad, the radio voice | the valley turned; intel; you alive | you, pay, the occasional supply drop | operations; no troops in the valley except you (at first) |

A few deliberate frictions, so choices cost something:

- The **Hill Bands** hate the Garrison like you do, but they bully villages for food. Helping them makes some villages
  nervous. Protecting villages from them annoys the Bands.
- The **Boatmen** like whoever is good for business. Blowing up checkpoints on the river road delights them; a
  firefight at the dock does not. They'll sell intel to both sides.
- **Villages** talk to each other. Word spreads (already: `Support.Spread`), but more strongly between neighbours and
  along the river.

## Numbers: standing, relations, mood

Three kinds, kept separate because they move at different speeds.

| Number | Between | Range | Moves | Example |
|---|---|---|---|---|
| **Standing** | a side and **you** | -100..100, levels like today's support | days | the Boatmen think you're good for business (+40) |
| **Relation** | a side and **another side** | -100..100 | days to weeks | Garrison vs Hill Bands: -80; Boatmen vs Garrison: -10 (bribes) |
| **Mood** | a **place or group** right now | a word + strength | hours | Phu Lam: *frightened* (the army took the headman's son this morning) |

Moods (short list, each changes what people do and say):

| Mood | Caused by | Shows as |
|---|---|---|
| calm | nothing for a while | normal routines |
| nervous | patrols about, shots heard, strangers | indoors early, short answers, more lookouts |
| frightened | an arrest, a reprisal, a raid | people hide, the headman won't meet you outside, someone asks for help |
| angry | a death, a tax, a betrayal | hostile talk, rocks thrown at a jeep, informers more likely |
| hungry | rice taken, a burnt field | begging, trading for food, a job to bring rice |
| celebrating | a festival, a checkpoint gone, a son home | music, food offered, rumours flow freely |
| alert (army) | an attack nearby, a missing patrol | more guards, torches, dogs, jeeps, twitchy |
| confident (army) | quiet for days, reinforcements arrived | lazy sentries, fewer patrols, men at the river |

Moods decay toward calm/normal. Standing and relations drift slowly toward where the facts push them (a village that
the army keeps taxing keeps sliding against the army).

## The simulation: one tick per game hour

Every game hour (2 real minutes; also caught up in steps after you sleep or load) the region does one cheap pass:

1. **Needs**: each side's wants get more urgent (the army needs rice every few days; the Bands need food; the Boatmen
   need a run).
2. **Pick acts**: each side picks at most one or two acts from a small table, weighted by need, relations and mood
   (see below). An act is an **event** with a place, a few actors (dots), a duration and an outcome.
3. **Resolve off-screen**: events far from you resolve by simple strength numbers and a die roll (a raid of 6 on a
   checkpoint of 4, alert, at night: likely wins). Near you (within ~600 m, like patrols today), the event becomes
   **real** and resolves by actual play: you can watch, join, stop it, or stay hidden.
4. **Consequences**: outcomes change strength, supplies, ownership, relations, standing and moods, and leave **marks**
   (a burnt hut, a wrecked jeep, a new grave, a freed prisoner at home).
5. **Word gets out**: each event writes rumours (radio chatter, villagers' talk, the talk log) with a delay and some
   distortion ("thirty raiders" when it was six).

Event table (first version, ~15 acts):

| Side | Act | Becomes on screen | Can become an operation |
|---|---|---|---|
| Garrison | rice tax | a jeep or file of men to a village, sacks carried back | spoil the tax, ambush the tax convoy |
| Garrison | arrest | men take a villager to a camp | rescue the prisoner (exists) |
| Garrison | reprisal | after an attack: a village punished | defend the village (exists) |
| Garrison | resupply convoy | jeeps on the road with crates | ambush (exists), steal the truck (vehicles phase 3) |
| Garrison | reinforce / build | a checkpoint gets men, a tower, a gun nest | blow it up before it's finished |
| Garrison | officer visit | a staff car on the road | the Colonel pattern, any officer |
| Villages | hide someone | a deserter, a wounded fighter in a hut | get him out before the search |
| Villages | inform | someone walks to a camp | intercept the informer (and decide what to do) |
| Villages | market day | traffic, traders, soldiers off duty | eavesdrop, meet a contact, pick a pocket for papers |
| Boatmen | trade run | a boat on the river | escort it, raid it, hitch a ride |
| Boatmen | bribe | money changes hands at a checkpoint | photograph it (blackmail), or let it be |
| Hill Bands | raid | an attack on a checkpoint/convoy | help, take the leftovers, warn the army (!) |
| Hill Bands | food levy | men take rice from a hamlet | stop them (Bands angry, village grateful) |
| Hill Bands | recruit | young men leave a village | bring a mother's son home (village grateful, Bands not) |
| any | festival, funeral, sickness | a crowd, music, a doctor needed | medicine run (planned), a meeting at the funeral |

## Missions that adapt (Tom's point, directly)

Operations already vary a lot: the place comes from the real map, the time, weather, garrison size and twists change,
bonuses differ, and chains carry state. What's missing is **why** and **where else**. Three steps:

1. **From events, not a menu.** The radio offers what's happening: three cards picked from live and upcoming events
   (plus, sometimes, HQ's own idea). The card says why: *"The army is taking Phu Lam's rice tomorrow at dawn. The
   jeep comes back loaded along the river road."* Same Ambush template; the place, the cargo, the escort, the time,
   who's grateful and who's angry all come from the event.
2. **Same job, different ground.** Each operation kind gets 2-3 **settings**: a rescue in a camp's cage, in a
   village hut under guard, or on the back of a moving jeep; an intel grab from a camp desk, from a courier on a
   trail, or from an officer at the market. A setting is a layout and a twist on the same steps (`Steps.cs` already
   makes this cheap).
3. **What you did changes the details.** Already true for the Colonel (spotted → twice the escort). Generalised: the
   world state is the input. Alert army: more men, dogs, torches. Friendly village nearby: a guide offers to walk you
   in. Boatmen like you: a boat ride to the start. Bands angry: they might hit the same convoy first and you arrive
   to a mess.

And consequences go back out: the tax spoiled → the village celebrates (+standing), the army gets angrier at that
village (a reprisal becomes likely: an operation to defend it, if you care to).

## You in the world

- **Standing per side**, shown on the radio (a new page: *the valley*) and the map: each settlement's mood and how it
  sees you; each side's standing in one line with the last thing that moved it ("Boatmen +8: you cleared the river
  checkpoint").
- **Faction contacts give jobs**: the headman (exists), a boat captain at the dock, a Band lieutenant who finds *you*
  in the jungle. HQ stays the main voice; contacts add side jobs.
- **Being seen matters**: the Garrison knows what it has *seen* or been *told*. If nobody saw who blew up the
  checkpoint, the army blames the Hill Bands (relations shift, a reprisal hits *their* villages, the Bands are furious
  with... you, if they find out). Witnesses become a thing.
- **Choices with no right answer**: warn the army about a Band raid? Let the informer go? Sell the rice back, or give
  it away?

## Near and far (how it stays cheap)

| Distance | What exists |
|---|---|
| far (> ~600 m) | numbers and dots: site strength, supplies, owner, mood; groups on routes; events resolve by dice |
| near | real people and vehicles; events play out with the AI; you decide the outcome |
| at home / asleep | the clock runs on; you get a summary on the radio when you wake ("while you slept...") |

The one big **AI change** this needs: today guards fight **you** (`Guard.Target` is the player). For the Bands and
the Garrison to fight each other in front of you, the AI must pick targets by side. That's real work (perception,
targeting, cover all assume one enemy), so it comes late in the build order, and early versions resolve inter-side
fights off-screen or as "you arrive after".

## Persistence

A new `user://region.json` (per world, like villages.json): sides (standing, relations), sites (owner, strength,
supplies, mood), groups on the move, events in progress, recent history (for rumours and "why"). Village support moves
in here, with a one-time import of the old file. Small: a few kilobytes.

Time while away: on load, run up to 48 catch-up ticks (2 game days) quietly, then summarise. The world shouldn't
freeze while you sleep, but it shouldn't fall apart while you're on holiday either.

## Build order

Each step is playable on its own and worth having even if we stop there.

1. **The region core** (no new content, just memory). `Region.cs`: sides, relations, standing (village support moves
   in), sites with owner/strength/supplies/mood, the hourly tick, region.json. Garrisons and patrol losses from
   `Patrols.cs` become site strength, remembered between sessions. Debug page on F8 showing it all. *Test: kill a
   checkpoint, sleep a day, it's still weak; a tick log you can read.*
2. **Army acts and moods.** The Garrison's acts (tax, arrest, resupply convoy, reinforce, reprisal) as off-screen
   events with marks; village moods driven by them; rumours from them; real near you (jeeps and men already exist).
3. **Operations from events.** Radio cards generated from live events, with the *why*; details from the world state;
   consequences written back. Operation **settings** (2-3 per kind), starting with rescue, intel and ambush.
4. **The Boatmen.** A dock in each market town, a captain, trade runs on the rivers (boats: simple to start), bribes,
   gear for sale, river jobs. No combat AI needed; lots of flavour.
5. **Side-aware AI.** Guards pick targets by side; the Hill Bands as a fighting side (their look via BadCharacters),
   raids you can stumble into, the "who did it" blame system.
6. **The region turns.** Sites change hands for good, friendly camps appear, the Garrison sends a bigger push when
   it's losing, an end state (the valley's yours, or the long war goes on).

Rough size: steps 1-3 are one solid stretch (comparable to the missions plan); 4 is small; 5 is the big one; 6 is
mostly tuning and content.

## Making it readable

The risk with simulations is that nobody notices them. Every step must answer **"how does the player find out?"**:

- the radio's rumours and the new *valley* page,
- what villagers say (talk log keeps it),
- marks in the world (burnt fields, new sandbags, a grave, a wreck),
- the headman's news and the map,
- a "while you slept" summary,
- and HQ connecting the dots in briefings ("the tax jeep you stopped last week: they're back, with twice the men").

## Open questions for Tom and Noor

- **Names and look**: the sides, their people (BadCharacters with the new attachment points: Band fighters, boatmen,
  officers), their languages (gibberish like the guards?).
- **How many sides** to start: is five too many? Garrison + villages + one more (Boatmen *or* Bands) would be a
  leaner first version.
- **Can you side with the Bands** outright (fight alongside them, take their jobs), or are they always awkward allies?
- **How harsh**: can a village be burnt and gone for good? Can you lose the valley?
- **Witnesses and blame**: fun or frustrating? (It makes stealth matter even more.)
- **Time while away**: two game days of catch-up, more, or none?
- **Co-op later**: one shared region per server; standing per player or per team? (Per team is simpler.)
