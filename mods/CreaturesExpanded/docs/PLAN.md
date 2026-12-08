# Creatures Expanded — Technical Plan

Status: **Draft, 2026-12-07.** Nothing built yet. The behaviour this plan implements is fixed in [`DESIGN.md`](DESIGN.md)
(decisions D1–D24). Mod name **Creatures Expanded**, folder `CreaturesExpanded`, identifier prefix
`bloat_creaturesexpanded_`. Target game version **1.15.34.1**.

Sources: game source `FakeFishGames/Barotrauma` at `d0f6921` (matches 1.15.34.1), the installed game's and
Barotraumatic's XML, real level runs through BaroRemote, and the existing BLOAT plugins. What was checked and how:
[`research/CHECKS.md`](research/CHECKS.md). Source notes with line numbers:
[`research/TAKEOVER_SOURCE_NOTES.md`](research/TAKEOVER_SOURCE_NOTES.md). The hidden-spawn rules this plan reuses:
[`research/SPAWN_HIDING.md`](research/SPAWN_HIDING.md).

Words used below: a **group** is the set of creatures one monster event holds. **Hidden** is the game's own state for
event creatures that are not in the level yet (not in the character list). **Frozen** is a creature in the level that
the game has switched off because no player is near. **Awake** is a creature the game runs.

---

## 1. Architecture in one picture

```text
 Plugin (official IBarotraumaPlugin, .NET 8, BaseBaroPlugin layout). No XML content except texts and settings.

   SharedProject   (runs on the server, and in singleplayer; does nothing on a multiplayer client)
     Census          registers every monster event of the round and its group         (hook 1)
     CreatureFacts   per species, from data: who it attacks/avoids/eats, strength, speed, size, senses
     Planner         at round start: decides for each group whether and where it is placed  (D14, D21)
                     picks staged scenes (D19) and keeps mission targets apart (D18)
     GroupKeeper     owns each placed group until the game runs it: wakes it when a player is near,
                     and hands it over to the game for good
     Caller          when a route event becomes due (hook 2): moves its group along the route (D20),
                     or lets the event form a new group out of earshot (D11)
     Observation     what the crew can currently notice, and what it noticed lately (SPAWN_HIDING.md)
     Scenes          lays out carcasses on approach, removes them after the crew has left (D22)
     Missions        beacon swarm arrives from afar (D18)
     Net             sends group positions to clients that also run the mod (optional, section 3.9)

   ClientProject   singleplayer: everything above (the game runs the client build)
                   multiplayer client (optional): shows far groups to the local hydrophones

   ServerProject   dedicated server: everything in SharedProject
```

Packaged like DeathSyncFix: `notsyncedinmultiplayer="true"`, so a server can run it without its players having it.

## 2. Facts that shape the plan

Each line is from `CHECKS.md` (T-number) or the source notes (letter).

1. **All creatures already exist at second 0.** Every monster event creates its group, hidden, in the first update of
   the round (T1, T2). The mod never creates living creatures.
2. **An event that has placed its group only waits for the group to die.** If the mod places the group and marks the
   event as placed, the event does not move or re-create it, and still finishes and starts its cooldown (T2, A.3).
3. **A route event's first update is the game saying "now".** Route events are only updated once their set is
   released by distance, time, intensity and cooldown. That moment is D11's "pacing decides it is time" (A.1).
4. **Creatures cannot travel.** Outside a submarine they have no path finding and notice a submarine only at short
   range (T4). The level has a waypoint route along every tunnel, and the game's path finder works on it.
5. **A frozen or hidden creature is invisible to everything**: not drawn, not on sonar, no sound, not counted for
   the game's intensity, no position sent to clients (A.5).
6. **Awake creatures count for intensity at any distance** (T2, B.1).
7. **A dead creature far from all players is deleted at once** (T5).
8. **Who fights whom is in the data** (T6).
9. **The freeze distance is a number on each creature** that the mod can change per creature (D.2).
10. **Sonar Expanded hears frozen creatures** that are in the client's character list, through its made-up calls
    (`SonarExpanded/.../Hearing/HearingModel.cs:557-593`). It does not hear hidden ones.

## 3. Components

### 3.1 Census

Hook 1 (postfix on `MonsterEvent.InitEventSpecific`) registers each event with its group, spawn type, the chain of
event sets above it and their conditions. Ignored: events without creatures, events started by missions or scripts,
events created later in the round (refills). Nothing is taken over in PvP rounds and outpost levels.

### 3.2 CreatureFacts

Read once per round from the loaded creature definitions, per species:

- what it does to each other species in the level: attack, avoid, ignore, eat (the game's own rule, T6)
- combat strength, swim speed, body size (for passages), sight and hearing factors
- whether it goes for submarines at all (48 of 372 species with Barotraumatic do not; they are never called)
- whether its death spawns other creatures (not used as a carcass, D22)
- for Barotraumatic-style stand-ins: the creatures it can turn into, where the data shows it; otherwise "unknown"

No species names and no mod checks anywhere (D2).

### 3.3 Planner (round start)

For every registered group, in this order:

1. **Place-bound groups** (cave, wreck, ruin, beacon station, abyss): the spot comes from the event's own position
   search. If that finds nothing, the group stays with the game (this drops cave events for abyss caves, D21).
2. **Route groups:** the effective condition is the strictest one in the chain of sets above the event.
   - Distance share `f` below 1: the spot is the event's own candidate position nearest to the point where the
     submarine has done `f` of the game's route (T3), plus a lead so the group is ahead of that point.
   - Time-only sets (16 in Barotraumatic): placed off the main route if their time is within a normal trip
     (setting, default 20 minutes); later ones stay with the game (D21).
3. **Spacing (D13, D18):** a group is not put within noticing distance of a group it attacks or that attacks it, and
   not near a monster mission's creatures, unless a scene (step 4) wants exactly that. If no free spot exists the
   group stays with the game.
4. **Scenes (D19):** two or three per level, chosen from the level's own groups and CreatureFacts: feeding, fight on
   arrival, lair with remains, old battlefield. A scene is a spot plus the groups and carcass species it uses.
5. **Per-species limit per level:** counted at placement the way the game counts it at spawn time.

The result is a planned spot per group. Groups the planner skips are untouched: the game spawns them as it does
today, and for those the hidden-spawn rules of section 3.6 apply at the moment the game spawns them.

### 3.4 GroupKeeper

A placed group is kept **hidden with its planned spot** (the cheap variant of T2). Its event is marked as placed at
once, so the game never spawns it by itself.

- A few times per second the keeper checks each group against every player point (the same points the game uses for
  freezing). When one comes within 0.9 × the group's freeze distance, the group is switched on at its spot with the
  game's own three lines, including scatter and the stagger between members. From then on the game owns it.
- In singleplayer the keeper un-hides groups as **frozen** right away (they cost nothing there, fact 5 and B.2), so
  Sonar Expanded can hear them. On a multiplayer client this is done by the optional client part (3.9).
- Abyss creatures have a freeze distance of 1 km. They keep the game's rule "only once a submarine is in the abyss".

### 3.5 Caller (D11, D14, D20)

Hook 2 (prefix on `MonsterEvent.Update`) sees the first update of a route event: the event is due.

1. The group is dead, or already awake (the crew met it): nothing to do, the event finishes or runs as usual (D14).
2. The crew has not noticed the group where it is (Observation, 3.6): the group is **called**.
   - Target: a point on the route ahead of the submarine, just outside what the crew can notice right now. This is
     the same kind of point the game spawns at today; the group reaches it by travelling.
   - The keeper moves the still-frozen group along the level's waypoint route at the group's swim speed (slowest
     member), re-reading the route every few seconds because the submarine moves. Large creatures use main-path
     waypoints only.
   - At the target the group is switched on. It then meets the submarine the way a vanilla group does: the submarine
     drives into it, or the group notices the submarine by itself.
   - No route, or the group cannot get there before a time limit (setting): the group is placed at the target
     directly, which is allowed because nobody can notice it (D6).
3. The crew has noticed the group, or the group never goes for submarines: it stays. The event is handed back to the
   game with a fresh group if the game can make one (D11, "a new group appears out of earshot"); otherwise the event
   is left finished.

A called group that runs into other awake creatures on its way is not simulated; it is frozen while it moves.

### 3.6 Observation (reused from the DistantSpawns draft)

Answers two questions for a point in the level: can the crew notice something there now, and has it listened or
looked there recently enough that a creature could not have got there since? Inputs are only the game's own state
(each sonar's actual range and mode, the submarine's noise, divers' positions, time) and two settings for what other
sonar mods add (hearing factor, directional reach; D8). Used by the Caller, by Scenes, by the beacon swarm, and for
groups the planner left with the game. Sonar Expanded's real reach is larger than its 10× anchor (its D11: about
15–25× in the best case); the default of the hearing-factor setting has to be set from that.

### 3.7 Scenes (D19, D22)

- When a player point first comes within the freeze distance of a scene's spot, the carcasses are created there:
  create the creature, kill it, with the death sound suppressed if the game allows it (to be tried).
- Their despawn timer is switched off. The mod removes them when no player has been within the freeze distance for a
  while (setting), or lets the game's far-away rule do it.
- With a long-range sonar mod the Observation test decides the moment; if the spot is already observed, the scene is
  dropped for this round.
- Living groups of a scene are ordinary placed groups (3.4).

### 3.8 Missions (D18)

- **Monster missions:** their creatures exist before the planner runs; the planner keeps hostile groups away (3.3).
- **Beacon missions:** hook 3 makes the game pick a far route point for the swarm. The swarm is then handled like a
  called group (3.5), aimed at the crew at the beacon.
- **Nest missions:** untouched.

### 3.9 Hearing far groups in multiplayer (D23)

A multiplayer client does not know where a hidden or frozen creature is: the server only sends positions of awake
creatures near that client. So on a client, Sonar Expanded cannot hear a placed group until it is awake, and cannot
hear a called group coming (D17, D20). In singleplayer there is no such gap.

Agreed 2026-12-08 (D23): an **optional client part**. If a client also runs Creatures Expanded, the server sends it the positions of
placed groups within a hearing radius (a few messages per second for the whole level), and the client puts those
creatures into its level as frozen at that position. Sonar Expanded then hears them without knowing about this mod.
Clients without the mod play as before, with the hydrophones hearing only what is awake.

### 3.10 Settings

Server settings (singleplayer: the player's): hearing factor and directional reach of the sonar mod in use; normal
trip time for time-only sets; scenes per level (0 to 3); lead distance for route groups; time limit for a called
group's journey; switch for the whole mod.

## 4. Harmony patches

| # | Target | Kind | Purpose |
|---|---|---|---|
| 1 | `MonsterEvent.InitEventSpecific` | Postfix | Register the event and its group (3.1). |
| 2 | `MonsterEvent.Update` | Prefix | Place a registered group before the game does; first update of a route event = "due" (3.5). |
| 3 | `BeaconMission.UpdateMissionSpecific` | Prefix + finalizer | Make the game pick a far route point for the swarm (3.8). |
| 4 | `EventManager.CalculateCurrentIntensity` | Prefix + postfix | **Only if play shows it is needed:** leave idle placed wildlife out of the intensity count (fact 6). |

Private members are reached through the publicized game assembly, as in Sonar Expanded and BaroRemote. No patch on
creature AI (D9).

## 5. Milestones

Each milestone ends with something that can be checked in the running game.

| # | Content | Check |
|---|---|---|
| M0 | Project skeleton; trials for the unverified points in section 6; BaroRemote able to run a level with a player point (see section 6, last line). | The trials give yes or no. |
| M1 | Census + CreatureFacts, read-only, with a debug listing. | The listing matches `events_list` for the same level, with and without Barotraumatic. |
| M2 | Planner + GroupKeeper for place-bound groups only. | Cave, wreck and ruin groups are where the plan put them when the submarine arrives; events finish; no group appears twice. |
| M3 | Route groups: planned spots, waking, and events that find their group already met. | A trip through a level meets the same groups as the unmodded level, in the same order of stretches. |
| M4 | Observation + Caller, including the move along the route. | A called group is never switched on where the crew can notice it; with Sonar Expanded it is heard coming. |
| M5 | Spacing and scenes, carcasses on approach. | Two or three scenes per level; no fight before the crew arrives except where a scene wants one. |
| M6 | Missions. | Mission creatures alive on arrival; beacon swarm arrives from out of earshot. |
| M7 | Multiplayer: dedicated server alone, then with the optional client part. | A client without the mod plays normally; a client with it hears far groups. |
| M8 | Tuning with Barotraumatic, settings, README, Workshop build (all 6 targets). | Pressure over a trip close to an unmodded round (D10). |

## 6. Not verified yet (M0 trials)

- Moving a creature that is hidden or frozen (`SetPosition` before switching it on; the game always switches on first).
- Whether the event's own position search can be called for a group early without side effects.
- Creating a carcass without the death sound reaching players, and without death effects for ordinary species.
- What a placed, frozen creature costs per frame on a server with players (only estimated).
- Sonar Expanded hearing a frozen group that is being moved, in singleplayer.
- The optional client part: putting a hidden creature into the client's level as frozen without the client's own
  networking code undoing it.
- Whether creatures large enough to matter really get stuck on side paths.
- Test tooling: on a dedicated server without players every creature is frozen, so waking and calling cannot be
  tested there. BaroRemote needs a way to run a level with a player point (singleplayer with events, or a stand-in
  player on the server).

## 7. Questions

| # | Question | Proposal |
|---|---|---|
| P1 | Hearing far groups in multiplayer needs the mod on the listening client too (3.9). | **Agreed 2026-12-08 (D23):** server-side mod plus an optional client part. |
| P2 | A called group is brought to a point ahead of the submarine and switched on there; it is not steered onto the submarine. A crew that runs silent may be passed by. | **Agreed 2026-12-08 (D24):** left to find the submarine by itself. |
| P3 | "A normal trip" for time-only sets (D21). | **Agreed 2026-12-08 (D21):** 20 minutes as the default, as a setting. |
