# Spawn hiding — notes from the DistantSpawns draft

Status: **superseded, kept as input.** This was the plan for a small stand-alone mod, "DistantSpawns" (2026-12-07). On
the same day the user chose to build **one** mod instead, Creatures Expanded, which takes this over
(see [`../DESIGN.md`](../DESIGN.md)). The rules below for "could anyone notice a creature appearing here?" stay valid
for whatever Creatures Expanded still has to spawn mid-round (respawns, late arrivals). The implementation and
milestone sections describe the old stand-alone mod and will be replaced by Creatures Expanded's own plan.

Sources: game source `FakeFishGames/Barotrauma` master at `d0f6921` (matches 1.15.34.1), the installed content, and
[`RESEARCH.md`](RESEARCH.md).

---

## 1. Vanilla behaviour (`Shared/Events/MonsterEvent.cs` at `d0f6921`)

- Monster events are run by the server (or singleplayer) `EventManager`. When an event has no spawn position yet,
  `Update` (`:471`) calls `FindSpawnPosition(affectSubImmediately: true)` (`:287-454`) and sets `spawnPending`.
- **Path and side-path monsters** (502 of ~1050 vanilla campaign monster events): `FindSpawnPosition` picks the
  **nearest** point of interest that is at least `GetMinDistanceToSub` from every player sub, preferring points
  **ahead** (greater X) of the reference sub. `GetMinDistanceToSub` (`:456-469`) = max(sub size,
  `0.9 × Sonar.DefaultSonarRange` = 90 m). If the closest valid point is over 150 m away, it falls back to the closest
  point overall. They spawn as soon as no player sub is within that distance (`:524-535`), so usually **90–150 m ahead**.
- `Sonar.DefaultSonarRange` is a constant (10000), not the terminal's actual Range. With Real Sonar's 120 m nav range,
  path monsters can appear **inside** the display.
- **Cave / ruin / wreck / beacon monsters** (63 / 152 / 223 / 92 events): the position is chosen at once, then they
  wait until a player sub is within `spawndistance` (default **80 / 50 / 30 / 30 m**, `:537-550`), and not while a player
  character outside has a direct line of sight (`:553-605`). So they pop in **well inside sonar range**: the worst case.
- **Abyss monsters** (18 events, e.g. the endworm): only while a player sub is below the abyss line, and at least
  2 × 90 = **180 m** away (`:464-467`, `:633-646`).
- After spawning, a creature farther than its own `DisableDistance` (default 250 m, big abyss monsters 1000 m) from
  every player is frozen. Sonar Expanded gives frozen creatures synthetic calls, so a frozen creature can still be heard.

## 2. Decisions

| # | Decision |
|---|---|
| D1 | **All monster events** are covered: main and side path, abyss, cave, ruin, wreck and beacon station. Outpost and in-sub spawns stay vanilla (they are inside hulls the crew is in or about to enter). |
| D0 | **Mod-agnostic** (user, 2026-12-07). The mod never checks which other mods are loaded and has no dependency on any of them, not even Sonar Expanded. It reads only what the game reports at runtime: each sonar item's actual `Range` and mode (so Real Sonar's longer ranges, including its singleplayer rescaling, count on their own), creature prefabs and their sound ranges (so Barotraumatic's and other mods' creatures count on their own), and monster events of any content package. Behaviour that only another mod adds and that the game state can't reveal (hydrophone hearing, a longer directional ping) is covered by **settings with conservative defaults**: assume the best listener, so a spawn is never noticed. |
| D2 | A spot is **hidden** when, for every player sub and every player character outside a hull, all of the following hold at that moment: (a) **active sonar**: if a sonar item on that sub is in Active mode, the spot is beyond its actual runtime `Range`, or beyond *directional reach factor* × `Range` inside the directional cone when directional ping is on (setting, default 2, which covers Sonar Expanded; vanilla is 1); (b) **hearing**: a hydrophone-style listener would not hear the creature there (D3); (c) **sight**: vanilla's line-of-sight test to player characters outside. All three get a small safety margin (setting). |
| D3 | **"Not heard"** (user, 2026-12-07): received level = `20·log10(H · R · upgrade / distance) + 3 dB`, minus rock damping (12 dB for the first cave cell, +6 per further one, max 30 dB), compared with the biome background + 3 dB. `H` is the *hearing factor* setting, default **10**, which matches Sonar Expanded's hydrophones without referencing them; set it to 1 for vanilla passive sonar only. `R` is the loudest range among the species' calls and its swim noise, read from the loaded prefab. `upgrade` is read from any upgrade in the sonar's category that raises range, generically. The threshold includes the listener's **own noise at that moment**, from what the game already knows: the own sub's noise as monsters hear it (the `SoundRange` of its hull and item AI targets) and its speed (flow noise). So a loud, fast sub hears less *now*, but see D3a. |
| D3a | **Observation memory: a creature must have had time to get there** (user, 2026-12-07). Going from stopped and listening (huge reach) to full engine, full reactor and active sonar (hydrophones masked) must **not** let a monster appear just outside active range, or a listen-drive-listen-drive style would be punished. The server keeps, per player sub, a short history of what it could notice (a snapshot every ~0.5 s: position, active sonar reach and cone, hearing threshold). A spot is only hidden for a species if, for **every** snapshot, a creature of that species starting from just outside what was observed then could have swum to the spot since: `depth inside the observed area at time t ≤ top speed × (now − t)`. The top speed is read from the species' own fast-swim animation (`movementspeed`), so creatures from any mod work, times a safety factor (setting, default 1.2, for speed buffs). Straight-line distance is used, ignoring walls, which errs on the side of allowing a spawn. History length is capped (setting, default 120 s); older observations no longer constrain anything. The same rule covers switching active sonar off: the area a ping just showed empty stays "observed" until a creature could have crossed it. |
| D4 | **Path, side-path and abyss monsters:** keep vanilla's "nearest point, preferring ahead of the sub", but only among **hidden** points. Loud creatures (endworm, charybdis) can be heard very far in open water, so rock between the spot and the sub will usually be what hides them. |
| D5 | **Cave, ruin, wreck and beacon monsters spawn the moment the sub could first pick them up** (user, 2026-12-07; an earlier "pre-spawn radius" would have spawned them far too early). While the event is pending, the server tracks how close the spot is to being noticed (the **slack**: distance left to the active sonar edge, dB left to the hearing threshold). The monsters spawn on the last tick the spot is still hidden, when the smallest slack drops below a thin band (setting, proposed 5 % of the distance or 2 dB). They then come into view or earshot right after, as if they had been there all along. Vanilla's spot choice and spawn point tags stay unchanged. Vanilla's own trigger (sub within `spawndistance`) stays as the latest moment. |
| D5a | **Missed moment.** If the spot goes from hidden straight to noticeable without passing the band (the sub rounds a corner so the rock is no longer in the way, or active sonar is switched on nearby), the event does not spawn then: it is handled by D6, waiting until the spot is hidden again. |
| D6 | **No hidden spot: wait briefly, then vanilla** (user, 2026-12-07). The event holds until a spot becomes hidden (the sub moves on, sonar goes passive, rock comes between). After a short time limit (setting, default **15 s**, the user wants 10–20 s) it spawns the vanilla way, so no encounter is lost or delayed much. This matters with **Barotraumatic** (Workshop 2518816103), which the mod must support: its event pacing must not be thrown off by long holds. |
| D7 | Event selection, timing, amounts, intensity and creature AI stay vanilla. Only *where* and *when exactly* a pending spawn happens changes. |
| D8 | **Server-side only**: `notsyncedinmultiplayer="true"` like DeathSyncFix, so clients don't need it. In singleplayer it runs locally. Sonar mode, `Range`, directional-ping state and upgrade levels are all known to the server. |

## 3. Implementation

- Official C# plugin (BaseBaroPlugin layout, pinned game version, publicized assemblies), server and shared code only.
  No dependency on any other mod (D0): no references to other assemblies, no content package checks, no mod-specific
  identifiers. D3's maths is written out here; it follows the same model as Sonar Expanded's `Hearing/Acoustics.cs`,
  but the two are tied only by the hearing factor setting.
- **`Visibility` (shared helper):** `IsHidden(Vector2 spot, Identifier species)` runs D2 for every player sub and
  outside player character. Per-species `R` is cached from the character prefab. Rock damping uses the same
  level-cell raycast as Sonar Expanded. Results are cached per event for about 0.5 s, since the test runs every tick
  while an event is pending.
- **`ObservationHistory` (D3a):** a ring buffer per player sub, one snapshot every 0.5 s for the last 120 s (240
  entries, a few numbers each). The test walks the snapshots and stops early: a snapshot can only rule a spot out if
  the spot was within that snapshot's best-case reach, so most need no raycast. Rock damping for an old snapshot uses
  the snapshot's position and is cached per spot. Per-species top speed is cached from the prefab's animation params.
- **Path / side path / abyss — postfix on `MonsterEvent.FindSpawnPosition`** (private, large, not inlined): if the
  chosen point is not hidden, choose again among `GetAvailableSpawnPositions()` with vanilla's ordering plus the hidden
  test, then set `chosenPosition` and `spawnPos` and re-apply vanilla's path `offset` (copied, small). If none is
  hidden, keep vanilla's point and let the hold in the next step decide.
- **All types — prefix on `MonsterEvent.Update`** while `spawnPending`:
  - If the spot is not hidden: for path types, try to choose again (as above), at most every 2 s; otherwise **skip
    vanilla's update (hold)** until the D6 time limit has passed, then let vanilla run.
  - **Spawn at first pickup** (cave/ruin/wreck/beacon, D5): vanilla only spawns these when a sub is within
    `spawndistance`. A small transpiler swaps the read of the `SpawnDistance` field in `Update` for a call to our
    method. It returns a radius that lets vanilla spawn **now** when the spot is hidden and its slack is inside the
    band, and vanilla's value otherwise. Everything after that (the actual spawning, scatter, spawn point tags, the
    character line-of-sight check) stays vanilla.
  - The slack is checked every tick for these events, so a fast sub can't skip the band. The expensive part (the rock
    raycast) is refreshed only when the sub has moved a few metres since the last check.
- Why not patch `GetMinDistanceToSub`: it is small enough to be inlined into its callers, which would silently bypass
  the patch, and it also feeds vanilla's "wait until the sub is away" check.
- Settings (server authority, editable by players with Manage Round, like BotSwitcher): safety margin, pickup band,
  hold time limit (default 15 s, allowed 5–60 s), and an on/off switch per spawn type.
- Debug console command: lists pending monster events, their spot, whether it is hidden and by which rule it fails.
- No networking needed.

## 4. Milestones

| M | Content | Done when |
|---|---|---|
| M0 | Skeleton from the BLOAT template; server-only package flag; the debug command (read-only) | Loads and unloads cleanly in SP and on a dedicated server; clients without the mod can join |
| M1 | `Visibility` helper (active range, hearing, sight) with the debug command showing each rule | Debug output matches what the sonar display and the hydrophones show in test levels, with and without Sonar Expanded and Real Sonar |
| M2 | Path, side-path and abyss: re-choice + hold | Path monsters no longer appear on the display or the hydrophones at spawn; no event lost (falls back after the time limit) |
| M3 | Cave, ruin, wreck, beacon: spawn at first pickup | These monsters appear on the display or the hydrophones at the edge of what the sub can pick up, not earlier and not popping in closer |
| M4 | Playtest pacing with vanilla and with **Barotraumatic** (encounter rate, difficulty, how often the hold limit is hit), README, Workshop page, Release builds | Ready to publish |

## 5. Open questions

| # | Question |
|---|---|
| Q1 | Defaults: safety margin (proposed 10 %), pickup band (5 % / 2 dB). Hold limit decided: 15 s (user: 10–20 s). |
| Q2 | Cave monsters now spawn at the edge of pickup, which with 10x hearing can be well before vanilla's 30–80 m. Beyond their `DisableDistance` (usually 250 m) they stay frozen (no AI, no movement), so they only wake at 250 m, but from there to vanilla's 30–80 m they are active and may swim out sooner than in vanilla. Freezing does not hide them: Sonar Expanded's synthetic calls are still heard, which is why spawning at first pickup is still needed. Check while playtesting M3. |
| Q7 | **Resolved 2026-12-07: settings only** (user: "the simpler the better"). Sonar Expanded keeps its constants in code and is not changed; no declarations or opt-in data. Notes from the check: Real Sonar works only through vanilla state (terminal `Range`, `hideInSonar`), so it is covered automatically; Sonar Expanded and Tactical Sonar (Workshop 3755729681, LuaCs + C#, not installed) add client-side behaviour that the server cannot see, which the D2/D3 settings cover. |
| Q6 | Barotraumatic adds its own monster events and creatures. They use the vanilla `MonsterEvent` class, so they are covered, but check in M1 that their spawn types and sound ranges read correctly. |
| Q3 | Other mid-round spawns outside `MonsterEvent` (scripted event `SpawnAction`s, mission monsters that spawn later in the round). Not covered for now; list them during M1. |
| Q4 | Verify that a server-only plugin can patch `MonsterEvent` in singleplayer and on dedicated servers, and that clients without the mod see nothing wrong. |
| Q5 | Final mod name. |
