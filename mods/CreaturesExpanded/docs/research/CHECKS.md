# Creatures Expanded: technical checks

The checks T1 to T9 from [`../DESIGN.md`](../DESIGN.md), section 2: can the design be built, and what does it cost?
Game version 1.15.34.1. Barotraumatic 1.0.282.

Each check says how it was answered:

- **Run**: measured in the running game, on a dedicated server driven by BaroRemote (`events_list`, see
  [SaftlerGruppe/BLOAT#12](https://github.com/SaftlerGruppe/BLOAT/pull/12)).
- **Source**: read in the game's source code (file and line given).
- **Script**: computed from the game's and the mod's XML files.

## Limits of the real runs

- BaroRemote cannot start a campaign. The runs are mission rounds on a dedicated server. Campaign levels are covered by
  the script only.
- No player was connected. On a server the game freezes every creature that is farther than its freeze distance from
  all players, so on an empty server every creature is frozen all the time. Counts are not affected; anything about
  creature movement cannot be tested this way.

## Result

| Check | Result |
| --- | --- |
| T1 Creature count | Fine. 10 to 84 creatures per level in vanilla, 76 to 147 with Barotraumatic, and the game already creates all of them at round start. |
| T2 Placing groups early | Works with two small hooks; the event keeps doing its bookkeeping. Two effects on pacing to decide on. |
| T3 Route position | Works: the game's own route gives the point for "20 % of the way". |
| T4 Calling a group in | Not by the creatures themselves: they cannot find their way outside. The mod has to move the group. Decided: D20. |
| T5 Carcasses | Far carcasses are deleted at once. Scenes have to be laid out when the submarine comes near. Decided: D22. |
| T6 Who fights whom | Works from data alone: about 139,000 pairs with Barotraumatic, almost all decided by combat strength. |
| T7 Missions | Works; the beacon swarm needs the same answer as T4. |
| T8 Server or clients | Server only. Clients need nothing. |
| T9 Hidden-spawn rules | Still needed in four places. |

## T1. How many creatures does a level hold?

**Run.** 15 levels without mods and the same 15 with Barotraumatic (difficulty 5 to 85, three seeds each; one level
had no events in either set and is left out). Numbers are creatures the level's events had created when the round
started.

| Difficulty | Vanilla: creatures per level | With Barotraumatic |
| --- | --- | --- |
| 5 | 10, 18, 17 | 79, 81, 76 |
| 25 | 24, 39, 31 | 78, 139, 96 |
| 45 | 62, 51, 48 | 111, 79, 83 |
| 65 | 81, 84, 75 | 121, 100, 147 |
| 85 | 76, 67 | 92, 94 |

| Over all 14 levels | Vanilla | With Barotraumatic |
| --- | --- | --- |
| Creatures per level, range | 10 to 84 | 76 to 147 |
| Monster events per level, range | 8 to 36 | 27 to 76 |
| Share on the route (main and side path) | 40 % | 33 % |
| Share bound to a place (cave, wreck, ruin, beacon, abyss) | 60 % | 67 % |
| Different species per level | 4 to 18 | 18 to 61 |
| Time to load the round | 2 to 6 s | 2 to 8 s |

What the runs show:

- **The game already creates every creature when the round starts.** In all 28 levels the events had created all
  their monsters at second 0 and none was placed: they sit outside the character list, switched off, until their event
  places them. Creatures Expanded does not add creatures; it places the ones that are already there.
- Barotraumatic is busiest in relative terms on easy levels (about five times vanilla at difficulty 5) and about 1.3 to
  1.5 times vanilla on hard ones. It never went above 150 creatures.
- Barotraumatic's stand-in creatures (which later spawn the real creature) were a small part: about 50 of 1,376.
- Barotraumatic logged three errors of its own while levels were built (`EventPrefab.CreateInstance`, a null
  reference) and one creature that failed to spawn (`Charybdisdol`). They happen without any other mod.

**Script** (`eventsim.py`: emulates the game's event selection from the XML files, 200 rounds per row). Expected
creatures per level:

| Biome, difficulty | Mission, vanilla | Mission, Barotraumatic | Campaign, vanilla | Campaign, Barotraumatic |
| --- | --- | --- | --- | --- |
| Cold Caverns, 5 | 12 | 72 | 8 | 65 |
| Europan Ridge, 20 | 33 | 78 | 36 | 75 |
| Aphotic Plateau, 40 | 52 | 86 | 58 | 77 |
| Great Sea, 60 | 63 | 135 | 79 | 95 |
| Hydrothermal Wastes, 75 | 77 | 91 | 88 | 80 |
| Hydrothermal Wastes, 90 | 91 | 91 | 87 | 87 |

- The mission columns match the real runs, so the campaign columns can be trusted to the same degree: a campaign
  level holds about as many creatures as a mission level.
- Largest single level in 200 simulated rounds: 212 creatures (Barotraumatic, mission, Great Sea).
- Barotraumatic's campaign sets cover difficulty 0 to 80; above that the vanilla sets are used (last row).
- Creatures per place: 1 to 6 per cave, 4 to 9 per wreck, 9 to 27 per ruin (vanilla); 2 to 13, 10 to 15, 14 to 26
  (Barotraumatic).
- Route groups are released in four stages, at 20, 40, 60 and 80 % of the way. In vanilla the first three also open
  after 3, 10 and 30 minutes; Barotraumatic's main waves open by distance only, its ambient sets by time (7 to 42
  minutes).
- Some creatures are created but can never appear. Events for caves are also made for caves in the abyss, where a
  cave event finds no spot (15 to 22 % of vanilla creatures from difficulty 20 on, by the script; not checked in the
  game). Three families of Barotraumatic sets open only after 90 minutes.

**What it means.** The number is not a problem. Up to about 150 creatures exist in memory today; placed in the level
they are frozen unless within their freeze distance (250 m for most) of a player, exactly like creatures the game has
placed. What a placed, frozen creature costs per frame was not measured; from the source it is one distance check per
creature per frame.

## T2. Placing an event's group early without breaking the event

**Source; the timing confirmed by the runs.** Details with line numbers: [`TAKEOVER_SOURCE_NOTES.md`](TAKEOVER_SOURCE_NOTES.md).

- Every event of the level, route events included, has its creatures (hidden) after the first update of the round.
  The runs confirm it.
- An event that has "placed" its group only watches whether the group is dead, then finishes. The mod can do the
  placing itself and mark the event as placed; the event then never moves or re-creates its group and still finishes,
  starts its cooldown and counts for the game's pacing as before. Nothing is counted twice.
- Two small hooks are enough: one when an event creates its creatures (to register it), one at the start of an
  event's update (to place the group if needed; for a route event its first update is also the signal "this event is
  now due by the game's own rules"). No change to the event manager.
- The game can pick the spot for place-bound events itself (cave, wreck, ruin, beacon, abyss): the mod calls the
  event's own position search.
- The mod has to copy three small vanilla rules: the per-species limit per level, the scatter of group members, and
  the stagger between members (Barotraumatic uses up to 20 minutes on some events).
- Refills (only abyss sets have them) stay vanilla.

**Two ways to hold a placed group**

| | Listed and frozen | Hidden with a planned position |
| --- | --- | --- |
| What it is | The creature is in the level, switched off by distance like any far creature | The creature stays in the game's hidden state; the mod wakes it when a player comes within its freeze distance of the planned spot |
| Seen by players | No | No |
| Heard through Sonar Expanded's calls for frozen creatures | Yes | No |
| Cost per frame on a server | Grows with the square of the number of listed creatures (estimate 0.5 to 1 ms at 600; not measured) | None |
| Can be attacked by awake creatures | Yes | No |

Both look the same to the crew except on the hydrophones. D17 ("hydrophones as busy as the level") needs the first
for groups within hearing reach; groups beyond it can stay hidden.

**Things that change the game's pacing**

- **Awake creatures raise the game's intensity at any distance.** The game adds every awake creature's strength to its
  intensity value, without a distance check (`EventManager.cs:1081-1089`). Route events are held back while intensity
  is high. Vanilla creatures only count from where they spawn (90 m); placed creatures wake at 225 m and also count
  when the crew merely passes them. Effect: wildlife awake near the submarine delays the next route group. That fits
  D10 (same pressure), but it has to be watched in play; the game offers a clean switch to leave a creature out of the
  count if needed.
- **A level holds events that never happen in a vanilla round**: stages the crew never reaches in time, sets held back
  by intensity, Barotraumatic's 90-minute sets, cave events for abyss caves. If the mod places everything, the level
  shows more creatures than a vanilla round would. The mod has to decide per event whether to place it (see
  "Decisions taken").

## T3. Where on the route does a route event become due?

**Source.**

- The game measures progress as the remaining route length to the level's end, along its own waypoint route
  (`EventManager.cs:1218-1232`). The mod can walk the same route and turn "20 % of the way" into a point in the level,
  also in mirrored levels.
- The condition sits on an ancestor of the event's set, so the mod has to walk up the chain of sets.
- A set opens when the distance **or** the time is reached (`EventManager.cs:873-877`). So the place is exact for a
  crew that keeps moving; a slow crew gets the group earlier than the place suggests. That is what "the due event
  calls its group" in D14 is for.
- 16 Barotraumatic sets open by time only. They have no place on the route; the mod can put them off the route and
  call them when their time comes.

**What it means.** D14 holds as written.

## T4. Calling a group in from afar

**Source.** Not tested in the game (see "Limits of the real runs").

- **Creatures do not find their way outside.** Monsters use path finding only inside submarines
  (`EnemyAIController.cs:844-860`). Outside they swim straight at their target and dodge rock with a short look-ahead,
  which the game's own comment calls "not very reliable" (`SteeringManager.cs:59-62`). Without a target they wander at
  random. There is no patrol and no travelling.
- **They notice the submarine late.** A creature notices a target within its sight or hearing range, checked about
  once per second, with no rock in the way counted. Best case for a loud, fast, pinging submarine: half of all species
  notice it within 80 m (vanilla) or 160 m (with Barotraumatic), one in ten beyond 320 m or 480 m. A silent, drifting
  submarine is noticed at about 10 m.
- **Vanilla gets away with this** because it places route monsters 90 m or more ahead of the submarine, which then
  drives into them.
- **A target cannot be forced.** A target set from outside is replaced by the creature's own choice within about a
  second (`EnemyAIController.cs:4028-4031`). Lure items work only inside the same submarine for most species.
- **What keeps far creatures asleep** is only the freeze distance, a number each creature carries and the mod can
  change per creature. Awake creatures count towards the event manager's intensity.
- 48 of 372 usable species never go for a submarine at all (29 only for humans or lure items, 19 for nothing
  relevant). They are wildlife only; calling them makes no sense.

**What it means for D11.** "The group travels in from farther off" cannot be left to the creatures: a group 300 to
800 m away has no target and would wander or get stuck on rock. Two ways that work for every creature:

1. **Move it while nobody can notice.** The mod moves the frozen group to a point ahead of the submarine, out of
   earshot and out of sonar, in one step or along the level's waypoints, and lets it go there. From the crew's side a
   group arrives from out of earshot. This is only allowed when the crew has not noticed the group where it was (the
   observation memory in [`SPAWN_HIDING.md`](SPAWN_HIDING.md) answers that).
2. **Leave it and send another.** If the crew has noticed the group, it stays where it is, and the due event forms its
   group out of earshot, as D11 already allows.

## T5. Carcasses

**Source and run.** Two rules of the game decide how long a dead creature stays:

1. A dead creature that is farther than its freeze distance from all players is **removed at once**
   (`Character.cs:3708-3711` on a server, `3735-3738` in singleplayer). Tested: two monsters killed far from any
   player were gone within three seconds.
2. A dead creature near players disappears after half the corpse despawn time (`Character.cs:4235-4268`; the setting
   defaults to 10 minutes, creatures count double, so about 5 minutes). This timer can be switched off per creature
   (`EnableDespawn`, `Character.cs:1435`). Rule 1 cannot.

**What it means for the staged scenes (D19).**

- A carcass cannot be put into the level at round start: beyond 250 m it is deleted in the same second. "Lair with
  remains" and "old battlefield" have to be laid out when the submarine first comes within the freeze distance of the
  spot, which is far outside a diver's view and outside vanilla active sonar. With a long-range sonar mod the hidden
  spawn rules ([`SPAWN_HIDING.md`](SPAWN_HIDING.md)) decide the moment.
- Once laid out, the mod switches the despawn timer off for these carcasses, so the scene is still there when the crew
  arrives, and removes them itself when the submarine has left.
- A carcass is made by creating the creature and killing it. Killing runs the creature's death effects: the hammerhead
  matriarch and 11 Barotraumatic species spawn live creatures when they die. These can be told from data and are left
  out as carcasses. A carcass made this way has no wounds, and its loot is the creature's normal loot (D16).
- Active sonar shows a dead creature like a live one; passive sonar and the hydrophones do not. Scavengers find
  carcasses by sight, at short range.
- Creatures killed by other creatures far from the crew leave nothing behind. A fight the crew did not witness leaves
  no trace unless the mod keeps the carcasses the same way.

## T6. Who fights whom, from data

**Script** (`relations.py`, reads every loaded creature file, handles overrides and variants).

| | Vanilla | With Barotraumatic |
| --- | --- | --- |
| Species | 73 | 376 |
| Ordered pairs (A looks at B) | 5,041 | 139,128 |
| A attacks B | 44.9 % | 41.6 % |
| A avoids B | 16.4 % | 19.8 % |
| A ignores B | 38.7 % | 38.5 % |
| Species that eat carcasses | 21 | 114 |

- The game's rule (`EnemyAIController.cs:577-649`): one answer per pair, in this order: dead, pet, affliction tag,
  species, group or tag match, then husk, then stronger, weaker or equal by combat strength. Same species or group:
  ignored.
- With Barotraumatic, 76,693 of the pairs that are not "ignore" are decided by combat strength and only 285 by a
  species name. So the relationships really are general and can be read without knowing any creature.
- 48,558 of the "ignore" pairs turn into a fight once one side has been hurt.
- Barotraumatic's stand-ins: 8 "random" species can be traced from data to the creatures they turn into; 4 scripted
  ones cannot. The mod treats untraceable stand-ins as unknown and leaves them where their event puts them.
- What the data cannot say: whether a fight really starts also depends on whether the two notice each other, on other
  targets nearby and on who hits first.

**What it means.** D2 and D13 hold. About four in ten pairs attack, so two random groups next to each other will
often fight. To keep infighting "part of the world, not all the time" (D13) the mod has to place groups apart by
default and put hostile pairs together on purpose, not the other way round.

## T7. Missions

**Source.**

- **Monster missions:** the mission's creatures exist, at known positions, before the mod places anything. The mod
  only has to keep hostile groups away from those spots. No change to the mission. Wildlife can kill mission creatures;
  the mission then counts as done, as in vanilla when anything else kills them.
- **Beacon missions:** the swarm appears at the route point nearest to the beacon. The mod can make the game pick a
  far point instead with one small hook. But creatures ignore everything that belongs to a beacon station
  (`EnemyAIController.cs:3401-3410`), so nothing draws a far swarm to the beacon: it needs the same "bring it in" as a
  route group (T4), aimed at the crew.
- **Nest missions:** nothing to change.

**What it means.** D18 holds. The beacon swarm depends on the answer to T4.

## T8. Server only, or also clients?

**Source.**

- All of it runs on the server, or in singleplayer. Clients need nothing: a client learns that a creature exists and
  where it is from the server's normal position updates.
- Singleplayer runs the client build, so the code goes into both builds and does nothing on a multiplayer client.
- Raising a creature's freeze distance (to keep a far group awake) also widens the radius in which the server tells
  clients where that creature is.
- The mod should stay out of PvP rounds and outpost levels.

**What it means.** The mod can be server-side only, like DeathSyncFix. Players who join a server do not need it.

Found while planning (2026-12-07): one thing a client without the mod does not get. A client does not know where a
hidden or frozen creature is, so Sonar Expanded on that client cannot hear a placed group before it is awake, or a
called group on its way (Sonar Expanded only hears frozen creatures that are in the client's character list,
`HearingModel.cs:557-593`). In singleplayer there is no such gap. `PLAN.md` 3.9 proposes an optional client part.

## T9. What is left for the hidden-spawn rules?

With groups placed from the start, the rules in [`SPAWN_HIDING.md`](SPAWN_HIDING.md) are needed in four places only:

1. Moving or re-forming a route group when its event becomes due (T4): the point must be out of earshot and out of
   sonar, and the group must not have been noticed where it was.
2. Refills and events created later in the round (abyss), which stay vanilla events.
3. Laying out carcass scenes when the submarine comes near (T5), with a long-range sonar mod.
4. The beacon swarm (T7).

Everything else no longer spawns in the sense of the old DistantSpawns draft.

## Decisions taken (2026-12-07)

1. **How a far group reaches the crew** (T4): moved along the level's route while frozen (DESIGN.md, D20).
2. **Events that would never happen in a vanilla round** (T2): not placed; only what a normal trip meets (D21).
3. **Carcass scenes** (T5): laid out when the submarine comes near (D22).
