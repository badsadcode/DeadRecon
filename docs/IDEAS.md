# Ideas parked for later

Things Tom (or Noor, or Sage) suggested that aren't on a plan yet. Move them into a plan when their time comes.

## Talk log / chat box (Tom, 29 Nov 2026)

The guards' and villagers' lines are good but easy to miss (speech bubbles over heads, a voice you might not catch).
A chat box in a corner: every line said within earshot appears there ("Guard: Twelve hours. In the rain. Again."),
fading out after a few seconds so it doesn't clutter the screen. A key (Enter or T) opens it to scroll back through
what you heard, and closes it again. Radio chatter from home could go in too.

In co-op it becomes the real chat: players type in the same box, and ambient talk keeps showing between messages.
The ambient half is useful in single player already; it can be built any time and the co-op chat added later.

**Ambient half built (29 Nov):** `game/UI/TalkLog.cs` + `Hud.DrawTalk`. Guards, squad and villagers log every
line said within earshot (45/60/40 m); recent lines fade bottom-left after 7 s; **Y** opens the history (Esc
closes). `TalkLog.Who.Radio` is there for radio chatter; co-op chat can add its own kind. Test: `--talktest=<dir>`.

## Better vehicle models (Tom, 29 Nov 2026)

The jeep is built from boxes in code. A proper model (from Tom, or a vehicle generator one day) can replace
`Jeep.BuildBody()` without touching the physics: the wheels, seats and collision box are separate.
