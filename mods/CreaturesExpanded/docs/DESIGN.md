# Creatures Expanded — Design

Status: **Design phase, started 2026-12-07.** Nothing built yet. Target game version **1.15.34.1**.

The third "Expanded" mod, next to [Sonar Expanded](../../SonarExpanded/README.md) and
[Crew Expanded](../../CrewExpanded/README.md). It replaces the earlier idea of a small "DistantSpawns" mod: the user
chose one proper mod over two (2026-12-07).

**The idea:** a more natural environment. Creatures are simply out there, around the submarine, fighting among
themselves, and the crew happens to have to drive through it. Nothing pops into existence where the crew could notice.

This document settles how it should look and feel first. Technical planning (`PLAN.md`) follows once the design is
agreed, as with Sonar Expanded.

Research so far: [`research/RESEARCH.md`](research/RESEARCH.md) (how creatures enter a level today, how they can be
noticed, how loud they are, what Barotraumatic changes) and [`research/SPAWN_HIDING.md`](research/SPAWN_HIDING.md)
(the rules worked out for the DistantSpawns draft).

---

## 1. Decisions

| # | Decision |
|---|---|
| D1 | **One mod.** Creatures Expanded takes over everything the DistantSpawns draft was for (user, 2026-12-07). |
| D2 | **Works with any creature and any creature mod** (user, 2026-12-07). The mod never names a species and never checks which mods are loaded. It reads what every creature already declares: its own target list (whom it attacks, avoids, eats), its combat strength and group, its sounds, speed and size; and the loaded monster events (which species, how many, where, in which biome and at which difficulty). Barotraumatic (Workshop 2518816103) is the reference mod to test against. |
| D3 | **Difficulty follows the level's difficulty** (user, 2026-12-07). Barotraumatic has no difficulty option of its own; it picks event sets and cooldowns from each level's difficulty number, which comes from the campaign's difficulty setting and map progress. Creatures Expanded takes population and pressure from the same number and from the same event sets, so a mod's own difficulty curve carries over. |
| D4 | **Placed but still** (user, 2026-12-07). Creatures exist at their spots from the start of the round. They only move and fight where the game actually runs them (within their freeze distance of a player, usually 250 m). There is no off-screen simulation of roaming or fights. One exception: a group that has been called is moved along the route while still frozen (D20). |
| D5 | **Wildlife + pacing** (user, 2026-12-07). Creatures react when they notice the sub (noise, pings, sight). The game's intensity pacing still works on top: after a calm stretch it draws a nearby group toward the sub; after a big fight it holds them back. Vanilla's and Barotraumatic's pacing settings stay in charge of *when*. |
| D6 | **Nothing appears where it could be noticed.** Whatever still has to appear mid-round (respawns, late arrivals) follows the hidden-spawn rules in [`research/SPAWN_HIDING.md`](research/SPAWN_HIDING.md): outside active sonar and long-range blips, out of earshot, with a memory so a creature must have had time to swim there. |
| D7 | Carried over from the user's notes on the DistantSpawns draft: cave creatures are **not** treated as visible on active sonar (in play the sonar shows the outer walls, not creatures deep in the rock); divers' own view is short, so cave and ruin creatures don't count as visibly popping in; eggs hatching, bursts and vents read as part of the world and stay as they are. |
| D8 | Other mods' sonar behaviour is covered by **settings only** (hearing factor, directional reach), not by declarations or mod checks (user, 2026-12-07). |
| D9 | **Creature AI stays untouched** (user, 2026-12-07; "level 1" in section 4). Creatures are placed and idle, and react when their own senses pick up the sub, exactly as their data says, vanilla or modded. Barotraumatic's creatures already carry plenty of natural behaviour in their data; placing them in the world lets it show. Tuning a creature's own numbers by context ("level 2") is kept as a possible later step, only where play shows something missing. New AI behaviours ("level 3") are out. Consequence: no homes or leashes; an awake creature roams as its own AI makes it. |
| D10 | **Same pressure, more flavour** (user, 2026-12-07: "it should feel the same while going through the level, just with a bit more flavour"). The threat the crew faces over a level stays what the level's events give today, for vanilla and for Barotraumatic. The mod does not add threats. What it adds is flavour: creatures that are already there to be heard and found, and what they do to each other. |
| D11 | **Pacing brings a group in from afar** (user, 2026-12-07). When the game's pacing decides it is time for an attack, a placed group some distance along the route is set moving toward the sub and can be heard coming. If no suitable group exists, a new group appears out of earshot (D6) and swims in. Groups never simply appear next to the sub. |
| D12 | **Refill follows the events' own rules** (user, 2026-12-07). A cleared area stays cleared unless the events themselves bring creatures back (vanilla's abyss sets, some Barotraumatic sets). Those arrive from out of earshot. |
| D13 | **Creatures fighting each other is part of the world, but not constant** (user, 2026-12-07: between "occasional" and "that's the point"). Fights, carcasses and feeding should be something the crew hears and comes across regularly, without every stretch of the level being a brawl. |
| D14 | **Each group is placed where its event would have happened anyway** (user agreed to the walkthrough in section 3, 2026-12-07). Location-bound groups go to the spots the game already picks; path groups go along the route around the stretch where their event would have become due. An event that becomes due calls its group in; a group the crew already fought is not called again; a group killed by other creatures is not replaced. Accepted limit: pacing cannot hold back wildlife that has already noticed the sub, so a loud crew can face more at once than vanilla allows, a quiet one less. |
| D15 | **Flavour includes staged scenes** (user, 2026-12-07). Besides what follows naturally from creatures being there (calls in the distance, fights, carcasses), some scenes are set up at round start: a carcass with scavengers feeding, a fight already under way, a lair with remains around it. Built only from the level's own creatures and their own data (who eats what, who fights whom), so they work with any creature mod. |
| D16 | **Carcass loot stays as it is** (user, 2026-12-07). A carcass the crew didn't make is a small reward for exploring and listening. |
| D17 | **The hydrophones get as busy as the level is** (user, 2026-12-07). Creatures Expanded does not thin out or space groups for Sonar Expanded's sake; a busy biome sounds busy. |
| D18 | **Missions: same creatures, same numbers, same trigger; only the arrival changes** (user, 2026-12-07). Monster missions already place their targets at round start, far away, so they stay as they are. Nest missions stay as they are (in a cave; hatching has an animation; D7). Beacon missions keep their swarm, but it arrives from out of earshot when the beacon comes on, as if the signal drew it, instead of appearing next to the players. Mission targets start apart from groups that would attack them, so wildlife does not finish a kill mission before the crew gets there. Mission difficulty is preserved. |
| D19 | **Four staged scenes, two or three per level** (user, 2026-12-07). (1) *Feeding*: a carcass with one of the level's groups feeding on it; the eaters are a group whose data says it eats the dead, the carcass is a weaker species from the same level. (2) *Fight on arrival*: two of the level's groups that attack each other, placed close together; the fight breaks out as the sub comes into range. (3) *Lair with remains*: a cave, wreck or ruin group with carcasses of its prey around the entrance. (4) *Old battlefield*: several carcasses of two hostile species and nothing alive. Every scene uses only the level's own creatures and what their data says about each other, and is skipped when no creatures fit. Living creatures in a scene are groups the level's events would have brought anyway (D10); only carcasses are extra. |
| D20 | **A called group is moved along the level's route by the mod** (user, 2026-12-07, after check T4). Creatures cannot find their way outside a submarine; left alone, a far group would wander or get stuck. So when the game's pacing calls a placed group (D11), the mod moves the still-frozen group along the level's own route toward the submarine, at the group's swim speed. No creature AI runs and none is changed (D9). Once the group is close enough to notice the submarine by itself, the mod lets go and the creatures act on their own. With Sonar Expanded the approach can be heard, because it lets frozen creatures be heard (to be confirmed in planning); without it the group is first heard when it wakes. Creatures too large for a passage keep to the main route; where that does not work they are placed ahead of the submarine out of earshot (D6). The beacon swarm (D18) arrives the same way. |
| D21 | **Only what a trip would meet is placed** (user, 2026-12-07, after check T2). A level holds events that never happen in a vanilla round: route stages that open too late to be reached, sets that open only after a very long time (some Barotraumatic sets: 90 minutes), cave events for caves where the event finds no spot. Their groups are not placed; they stay with the game, which handles them as it does today. Placed are the place-bound groups (caves, wrecks, ruins, beacon, abyss) and the route groups a normal trip reaches. This keeps the pressure close to the unmodded round (D10). Sets that open by time only count as part of a normal trip up to 20 minutes (a setting; user, 2026-12-08). The rest of the rule is in `PLAN.md`, 3.3. |
| D22 | **Carcass scenes are laid out on approach** (user, 2026-12-07, after check T5). The game deletes a dead creature that is far from all players at once, so the carcasses of a staged scene (D19) cannot exist from round start. The mod picks the scenes and their spots at round start and creates the carcasses when the submarine first comes within the freeze distance of the spot (about 250 m): out of a diver's view and out of vanilla sonar; with a long-range sonar mod the hidden-spawn rules (D6) pick the moment. The carcasses then stay until the crew has left. Creatures whose death spawns other creatures are not used as carcasses. |
| D23 | **Server-side mod with an optional client part** (user, 2026-12-08). The mod works when only the server has it; players who join do not need it. In multiplayer a client does not know where a creature is that the game has not switched on near that client, so its hydrophones (Sonar Expanded) hear a placed group only once it is awake. A client that also installs Creatures Expanded gets the positions of far groups from the server and hears them, including a called group on its way (D17, D20). Nobody has to install it. Singleplayer has the full picture without anything extra. |
| D24 | **A called group is not steered onto the submarine** (user, 2026-12-08). The mod brings the group to a point ahead of the submarine, outside what the crew can notice, and switches it on there (D20). From then on the creatures find the submarine by themselves, as a vanilla group does after it spawns. A crew that runs silent may be passed by; that is the reward for running silent. No creature gets a target from the mod (D9). |

## 2. Open questions

None at the moment. The technical checks T1 to T9 are done (2026-12-07): [`research/CHECKS.md`](research/CHECKS.md).
The design can be built, server-side only. The three points the checks raised are decided (D20, D21, D22), and so are the questions from planning (D23, D24).

To watch in play, no decision yet: awake wildlife near the submarine counts for the game's pacing and delays the next
route group (T2).

Technical plan: [`PLAN.md`](PLAN.md) (draft, 2026-12-07; its questions P1 to P3 are answered, 2026-12-08).

## 3. How a level plays (agreed 2026-12-07)

The feel of the level stays the same (D10) because each group is put **where its event would have happened anyway**
(D14).

1. **Round start.** The level's events are read, as the game already does. Every group gets a place:
   - cave, wreck, ruin, beacon and abyss groups at the spots the game already picks for them, just from the start
     instead of when the sub is 30–80 m away;
   - path groups along the route, around the stretch where their event would have become due. Events already carry
     that: a share of the route travelled (or a time) before they may trigger.
   - Groups that would attack each other on sight start some distance apart (D13), so fights begin when something
     moves, not in the first second.
2. **Far away, nothing runs** (D4). Creatures wait frozen until a player is within their freeze distance. With Sonar
   Expanded their calls are still heard, so the crew hears that something lives ahead.
3. **Coming closer.** Creatures wake and act by their own AI (D9). A loud sub is noticed early and draws them; a quiet
   one may slip past. Some creatures ignore the sub, some defend, some hunt; what they are to each other shows too.
4. **Pacing** (D5, D11). When an event becomes due by the game's own rules (far enough along, calm enough, cooldown
   over), its group is called: it starts toward the sub from where it is and can be heard coming. During or right after
   a big fight the game doesn't call anyone, as today.
   - A group the crew already fought is not called again: that attack has happened.
   - A group that other creatures killed is not replaced: the crew is spared that one, and finds the carcasses.
   - If a due event has no group to call (a mod's event the mod could not place), a group appears out of earshot and
     swims in (D6).
5. **Afterwards** (D12). Cleared stays cleared, except where the events themselves bring creatures back.

Known limit: pacing can call a group in, but it cannot hold back wildlife that has already noticed the sub. A loud
crew can therefore have more on its hands at once than vanilla's pacing would allow; a quiet one, less.

## 4. Behaviour levels (background for D9)

Checked in the game source (`S/Characters/AI/EnemyAIController.cs`, `S/Characters/Params/CharacterParams.cs` at
`d0f6921`):

- Each creature has its **own copy** of its parameters (`Character.cs:1678`), so changing one creature's numbers does
  not affect others of its species.
- A creature's behaviour is a list of targets with a state and a priority (`TargetParams`, `CharacterParams.cs:934-945`),
  e.g. mudraptor: `room → Attack 10`, `human → Attack 90`, `stronger → Avoid 100`, `dead → Eat 10`. Both are writable at
  runtime, and vanilla itself does that (`ChangeTargetState`, `EnemyAIController.cs:973, 2722-2758`).
- Every creature also has generic dials: `Sight`, `Hearing`, `AggressionHurt`, `AggressionGreed`, `FleeHealthThreshold`,
  `AttackWhenProvoked`, `AvoidGunfire`, `AggressiveBoarding` (`CharacterParams.cs:717-750`).

So there are three levels, with very different risk:

| Level | What changes | Risk with creature mods |
|---|---|---|
| **1. Attention only** | Nothing in the AI. Creatures are placed and idle; they react when their own senses pick up the sub. A quiet sub is noticed less, which the game already models. | None. |
| **2. Tuning the creature's own numbers** | The mod scales priorities the creature already has, by context: less interest in the sub right after feeding or far from home, more when it is hungry, cornered or the level is hard. No new behaviours, no new states. | Low to moderate. It cannot crash and needs no per-creature knowledge. The risk is feel: a boss or a scripted creature that is meant to always attack may become tamer than its author intended. A simple guard (leave creatures alone whose data marks them as always-aggressive or that have no sub-related targets) covers most of it. |
| **3. New behaviours** | Hunger, hunting, territory as new AI states added to or replacing the game's creature AI. | High. This is where mods break: special attack patterns, scripted afflictions, creatures that latch or play dead all assume the vanilla state machine. Every game update can break it too. |

**Where Barotraumatic sits** (checked 2026-12-07, its `Characters/` folder, counts of entries in creature files): it is
XML only, so it cannot do level 3. It shapes behaviour with the same levers as level 2, but hand-written and fixed per
species: 3842 target entries (Idle 1207, Avoid 374, Aggressive 342, Protect 209, Eat 166, Escape/Flee 114, Observe 68,
Follow 57), `attackwhenprovoked` on 226, `aggressiveboarding` on 189, `avoidgunfire` on 89, play-dead on 219, swarm
behaviour on 113, and 51 `AITrigger`s (mostly "escape for a few seconds after heavy damage"). Scripted creatures (the
stalker, the "random" stand-ins) run on afflictions and status effects. So its creatures already carry a lot of
"natural" behaviour; it is rarely seen because creatures are spawned next to the sub in attack waves. Level 1 alone
would already show much of it, and level 2 would be scaling numbers its authors chose, never replacing them.

## 5. Ideas for later (not decided)

| Idea | Note |
|---|---|
| **Tactics around the submarine** (user, 2026-12-08) | The mod could later also change how creatures act when they attack a submarine, and what they do once they are inside one. Not part of the first version: it means changing creature behaviour, which D9 rules out for now. If taken up, it starts at level 2 of section 4 (adjusting the numbers creatures already have), so that it keeps working with any creature mod. |
