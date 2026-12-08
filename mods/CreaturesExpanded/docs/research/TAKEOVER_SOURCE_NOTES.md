# Creatures Expanded: source notes on taking over events

Detailed notes behind [`CHECKS.md`](CHECKS.md) (T2, T3, T7, T8): events, freezing, missions, which side runs what.
Read from the game's source by a research helper. Key claims were spot-checked; nothing here was run in the game
unless `CHECKS.md` says so.

Read-only research, 2026-12-07. Game source `FakeFishGames/Barotrauma` at `d0f6921309e3e172ca9e6113bea8335d5bd35324`
(= 1.15.34.1). Content checks against the installed vanilla `Content/randomevents_campaign.xml`, `Content/Characters`
and Barotraumatic `Events/randomcampaignevents.xml`. Nothing in any repository was changed.

Abbreviations (all line numbers at the commit above):

| Abbr. | File |
|---|---|
| `EM` | `BarotraumaShared/SharedSource/Events/EventManager.cs` |
| `ME` | `BarotraumaShared/SharedSource/Events/MonsterEvent.cs` |
| `EV` | `BarotraumaShared/SharedSource/Events/Event.cs` |
| `ES` | `BarotraumaShared/SharedSource/Events/EventSet.cs` |
| `CH` | `BarotraumaShared/SharedSource/Characters/Character.cs` |
| `AIC` | `BarotraumaShared/SharedSource/Characters/AICharacter.cs` |
| `EAI` | `BarotraumaShared/SharedSource/Characters/AI/EnemyAIController.cs` |
| `CP` | `BarotraumaShared/SharedSource/Characters/Params/CharacterParams.cs` |
| `LV` | `BarotraumaShared/SharedSource/Map/Levels/Level.cs` |
| `GS` | `BarotraumaShared/SharedSource/GameSession/GameSession.cs` |
| `MI` | `BarotraumaShared/SharedSource/Events/Missions/Mission.cs` |
| `BM` / `MM` / `NM` | `.../Events/Missions/BeaconMission.cs` / `MonsterMission.cs` / `NestMission.cs` (shared) |
| `SP` | `BarotraumaShared/SharedSource/Networking/EntitySpawner.cs` |
| `SRV` | `BarotraumaServer/ServerSource/Networking/GameServer.cs` |
| `SCN` / `CCN` | `BarotraumaServer/.../Characters/CharacterNetworking.cs` / `BarotraumaClient/.../Characters/CharacterNetworking.cs` |

"Unverified" = not read in source or not testable without running the game. Performance numbers are estimates, nothing was measured.

---

## Things that threaten the design (read first)

1. **Unmodified creature AI cannot be "called in" from far away.** A monster only gets a target it can perceive
 (`target.SightRange × Sight` or `target.SoundRange × Hearing`, `EAI:3816-3823`, `EAI:4664-4730`); targets are fully
 re-selected about once per second (`EAI:126`, `EAI:4028-4036`), which overwrites a target set from outside. Outdoors,
 monsters steer with plain seek + obstacle avoidance, not waypoint pathfinding (`EAI:442`, `EAI:509-511`, `EAI:817-857`).
 Without a target they wander (`EAI:1232-1328`). So "keep the group awake and it heads for the sub" does not happen
 by itself. See section "Call-in levers" under D.
2. **Intensity counts every awake monster at any distance** (`EM:1079-1089`, `EM:1127`). Placed wildlife that wakes up
 225-250 m away raises intensity; vanilla path sets have `maxintensity="0.3"` and the event threshold starts at 0.2
 (`EventManagerSettings.cs:33`), so awake wildlife blocks or delays path events. See B.
3. **Raising `DisableDistance` on the server also widens the radius in which clients receive that monster's position**
 (`SRV:2146`, `SRV:2153`). A travelling group kept awake with a large value becomes known (species + position) to
 every client inside that radius. See D/F.
4. **Hundreds of extra entries in `Character.CharacterList` cost the server per frame** (quadratic distance loop
 `CH:3705` + `CH:4173-4203`; one closure allocation per listed character per server tick `SRV:427-431`). A cheaper,
 observationally equivalent variant is to keep groups hidden (`DisabledByEvent`) and wake them by distance. See A/B.
5. **Abyss sets:** vanilla only spawns them when a player sub is below Y = 0 (`ME:633-646`); charybdis, endworm and
 latcher have `disabledistance="100000"` (1 km), so a placed abyss creature is awake most of the round and shows
 long-range sonar blips. The set-reset code re-creates the whole set each time one of its events finishes
 (`EM:989-1000`); placing re-created events eagerly would add creatures vanilla never spawns. See A.6 / G.
6. **Beacon swarm:** monsters ignore every AI target that belongs to a beacon station or wreck (`EAI:3401-3410`), so
 nothing attracts a far-away swarm to the beacon. A swarm spawned beyond `0.9 × DisableDistance` of every player
 stays frozen (`CH:1873`, `CH:3702-3717`). See E.

---

## A. Event lifecycle and takeover

### A.1 Lifecycle (server and singleplayer only)

| Step | Where | What |
|---|---|---|
| Missions start | `GS:874-885` → `MI:634-673` | `MonsterMission.StartMissionSpecific` creates the mission monsters (E) |
| Events constructed | `GS:890` → `EM:159-354`; `AddSet` `EM:246-251` → `CreateEvents` `EM:576-704` | `eventPrefab.CreateInstance(RandomSeed)` (`EM:641`, `EM:685`) for **the whole selected set tree** (recursion `EM:654-701`). Stored in `selectedEvents[eventSet]` (`EM:99`, `EM:645-649`, `EM:688-692`). Per-cave/wreck/ruin sets are applied once per cave/wreck/ruin and each event gets `SpawnPosFilter` (`EM:585-611`, `EM:643`, `EM:687`). The `MonsterEvent` constructor creates no monsters (`ME:104-161`). Clients return at `EM:163`. |
| Events initialised | first `EM.Update`: `EM:894-904` | `ev.Init(eventSet)` (`EV:57-62`, sets `ParentSet`) → `MonsterEvent.InitEventSpecific` (`ME:183-229`) creates all monsters at (0,0) with `DisabledByEvent = true` (`ME:214`, `ME:226`). **All** events in `selectedEvents`, including path sets that are not due yet. Not reached while `EventManager.Enabled == false` or `Campaign.DisableEvents` (`EM:891-892`). |
| Set becomes active | same `Update`, `EM:964-1011` | For each pending set: cooldown (`EM:972`), `currentIntensity > eventThreshold` (`EM:973`), `CanStartEventSet` (`EM:852-885`). Then its events are appended to `activeEvents` (`EM:983`), threshold reset (`EM:984`), cooldown started (`EM:985-988`), and **all** child sets are added to pending (`EM:1005-1009`). |
| Event updated | `EM:1013-1018` | `ev.Update` only for events in `activeEvents` that are not finished. |
| Frame order | shared `GameScreen.cs:168` then `:206/:209` | `GameSession.Update` (events, missions) runs before `Character.UpdateAll` in the same frame. |

`CanStartEventSet` (`EM:852-885`): not within 50 m of the start/end exit line unless `AllowAtStart` (`EM:854-863`);
crew-away delay (`EM:865-871`); **`(MainSub == null || distanceTraveled < MinDistanceTraveled) && roundDuration < MinMissionTime` → blocked**
(`EM:873-877`), i.e. the set may start when the distance **or** the time is reached; `MinIntensity ≤ CurrentIntensity ≤ MaxIntensity` (`EM:879-882`).

Answers:

- (1) Site sets (per-cave/wreck/ruin, beacon, abyss): constructed at `StartRound`, initialised and (in vanilla
content) activated in the first `Update`, because the root set and these child sets have `allowatstart="true"`
(checked for vanilla root "Ridge", XML line 527 and its children). This depends on the XML: a root set without
`allowatstart` only starts once the reference entity is 50 m from the start line. Their first `MonsterEvent.Update`
runs in that same first frame.
- (2) Path sets: constructed and initialised at the same time as everything else. **Yes, their monsters already
exist (hidden) after the first `EventManager.Update`**, so they can be placed early. They are not updated until
their set leaves `pendingEventSets`.
- The gates sit on an ancestor set, not on the set that holds the events. Vanilla example: `first`
(`mindistancetraveled=0.15 minmissiontime=120 maxintensity=0.3 allowatstart=false chooserandom=true`) → child
`mudraptors` (no gates) → the `MonsterEvent`s. `ev.ParentSet` is the innermost set; walk `EventSet.ParentSet`
(`ES:106`) upwards and combine.
- Events that never go through this path: mission-triggered events (`MI:810-828`: `TriggeringMission` is set, then
`ActivateEvent` → `Init()` with `ParentSet == null`, `EM:375-379`); queued events (`EM:1029-1032`: added to
`activeEvents` **without** `Init`). Leave both unmanaged.

### A.2 What `MonsterEvent` relies on after spawning

`MonsterEvent.Update` (`ME:471-779`), in order:

1. `disallowed` → return (`ME:473`). A disallowed event never finishes.
2. `resetTimer > 0` → count down; at 0: if `ParentSet.ResetTime > 0` → `Finish()` (set gets re-created, A.6), else
 `spawnReady = false; spawnPos = null` (`ME:475-492`). In the second case the `monsters` list is **not** re-created,
 so the re-run moves corpses or stalls on removed monsters (`ME:664`, `ME:739`); effectively only set-level resets refill.
3. `spawnPos == null` → `MaxAmountPerLevel` check: `Character.CharacterList.Count(c => c.SpeciesName == SpeciesName) >= MaxAmountPerLevel`
 → `disallowed = true` if `resetTime == 0`, else wait (`ME:496-507`). Counts only listed characters (hidden ones are
 not listed), including corpses. Then `FindSpawnPosition(true)` and `spawnPending = true` (`ME:509-512`).
4. `spawnPending` → distance/line-of-sight/abyss gates (`ME:515-646`), then `spawnPending = false` (`ME:648`) and one
 coroutine per monster at `delayBetweenSpawns × i` (`ME:656-758`): scatter (`ME:668-711`), `Enabled = true;
 DisabledByEvent = false; SetPosition` (`ME:713-715`), `CumulativeMonsterStrength*` and `AddTimeStamp`
 (`ME:717-737`), and for the last monster `spawnReady = true` + `SwarmBehavior.CreateSwarm` (`ME:739-746`).
5. `spawnReady` → `Finish()` if `monsters.None()` or all dead (with `resetTime > 0`: `resetTimer = resetTime`) (`ME:761-778`).

- `CumulativeMonsterStrengthMain/Ruins/Wrecks/Caves` and the time stamps are read only by the client debug overlay
(`BarotraumaClient/ClientSource/Events/EventManager.cs:64-66`, `:159`; repo-wide code search). They gate nothing.
- `SwarmBehavior.CreateSwarm` (public static, `SwarmBehavior.cs:36-51`) only fills `Members` on AIs that have a swarm behaviour.
- `resetTime` is copied from the parent set at init if the event has none (`ME:197-201`).

### A.3 What to set so a later `Update` neither teleports nor double-counts

At placement, per event (all on the server / in singleplayer):

- per monster, in vanilla's order (`ME:713-715`): `monster.Enabled = true; monster.DisabledByEvent = false;
monster.AnimController.SetPosition(ConvertUnits.ToSimUnits(pos));`. `Character.UpdateAll` runs later in the same
frame and disables everything beyond `DisableDistance` before any AI update (`CH:3689-3745`, then `CH:3784`).
- `SwarmBehavior.CreateSwarm(monsters.Cast<AICharacter>())`.
- **`spawnPos = pos` (non-null), `spawnPending = false`, `spawnReady = true`** (private fields `ME:55`, `ME:69`).

Effect on the next `Update`: step 3 is skipped (no `MaxAmountPerLevel` re-check, no `FindSpawnPosition`), step 4 is
skipped (no teleport, no coroutine, no `Cumulative*`), step 5 runs: the event finishes or starts its reset timer when
all its monsters are dead. A path group that was killed before its set came due therefore finishes on its first
`Update`. Nothing is counted twice because the only counting code is inside the skipped coroutine.

Things the mod must then do itself:

- `MaxAmountPerLevel` (vanilla 14 events, Barotraumatic 378): replicate the count at placement; if the limit is
reached, do not place and leave the event to vanilla.
- Scatter: copy `ME:650-711` (scatter 0 for `SpawnPosType.IsIndoorsArea()`, `LV:5628-5635`).
- Optional: add to `CumulativeMonsterStrength*` / `AddTimeStamp` for the debug overlay.

### A.4 Recommended hooks (least invasive)

| Hook | Kind | Purpose |
|---|---|---|
| `MonsterEvent.InitEventSpecific(EventSet)` (`ME:183`, protected override) | Postfix | Register the event if `Monsters.Count > 0`, not `disallowed`, `ParentSet != null`, `TriggeringMission == null`. Catches round start and every later re-creation. Do not patch `Event.Init` (3 statements, inlinable). |
| `MonsterEvent.Update(float)` (`ME:471`, override) | Prefix, returns `true` | (a) If the event is registered and not placed yet: place it now, before vanilla code runs (safety net; needed because site events get their first `Update` in the same frame as `Init`). (b) First `Update` of a path event = "the event became due by the game's own rules" → call-in decision. Then let the original run; with the three fields set it only does the finish/reset bookkeeping. |

No patch on `EventManager` is needed for takeover. Where the game should pick the spot (cave, wreck, ruin, beacon
station, abyss), call the private `FindSpawnPosition(affectSubImmediately: true)` (`ME:287-454`): it applies
`SpawnPosFilter`, skips wrecks with a living thalamus (`ME:251-256`), picks a random position of the cave/ruin/wreck
(`ME:383-402`), resolves enemy spawn points and `spawnpointtag` inside submarines/ruins (`ME:406-421`), removes abyss
positions within 200 m of the main subs (`ME:387-392`), and sets `spawnPos` or `disallowed`. Check `disallowed` and
`SpawnPos` afterwards, then overwrite `spawnPending`/`spawnReady` as in A.3. For beacon-station events it runs the
"nearest to the sub" branch (`ME:299`), which resolves to the beacon's spawn point.

Private members used (need the publicized assembly or `AccessTools`): `MonsterEvent.spawnPos`, `spawnPending`,
`spawnReady`, `disallowed`, `scatter`, `resetTime`, `FindSpawnPosition`, `GetAvailableSpawnPositions`. Public already:
`Monsters`, `SpawnPos`, `SpawnPending`, `SpawnPosType`, `SpeciesName`, `MaxAmountPerLevel`, `SpawnDistance`,
`ParentSet`, `Prefab`, `SpawnPosFilter`, `Initialized`, `IsFinished`, `TriggeringMission`.

### A.5 Cheaper variant: keep groups hidden and wake them by distance ("virtual placement")

A frozen listed monster does nothing observable: no AI (`AIC:41`), no physics (`CH:81-86` disables the bodies), not
drawn (`BarotraumaClient/.../Characters/Character.cs:913`, `:931`), not on sonar (shared `Sonar.cs:306`), not counted
for intensity or music (`EM:1081`, `SoundPlayer.cs:940`), no position updates to clients (`SRV:2135`). So instead of
un-hiding every monster at round start, the mod can store a planned position per group, leave the monsters
`DisabledByEvent`, and run vanilla's three spawn lines when a player point comes within `0.9 × DisableDistance` of
the planned position (same test as `CH:3702-3744`, checked a few times per second per group). After that vanilla's
`UpdateAll` owns the monster. The three fields from A.3 are still set at round start so the event never spawns by
itself. Advantages: none of the per-frame costs in B, no intensity effect before waking, clients keep the monster in
vanilla's hidden state until position updates arrive, no change to `MaxAmountPerLevel` counting. Only known
difference: a hidden monster has no entry in `AITarget.List` (`CH:118`), so awake monsters cannot target it.
Not tested in game.

### A.6 Refills

`eventSet.ResetTime > 0` attaches to **each** event of the set at activation: `ev.Finished += { pendingEventSets.Add(eventSet);
CreateEvents(eventSet); init the new events }` (`EM:989-1000`). Consequences:

- Every finishing event re-creates the whole set (new instances, new hidden monsters) and adds the set to
`pendingEventSets` again; with several events per set, earlier re-created events that were not active yet are
dropped from `selectedEvents` (`EM:578`) and their monsters stay hidden forever. In vanilla that is harmless.
**If the mod placed re-created events eagerly, those dropped events would leave real creatures in the level.**
- `selectedEvents[eventSet]` at `EM:995` throws if `CreateEvents` selected nothing (vanilla risk, unrelated to the mod).
- In vanilla campaign content only the seven `abyss` sets have `resettime` (180-1200 s); in Barotraumatic seven
`abyssal_void` sets (540/600 s). No path, cave, wreck or ruin set resets.

Recommendation: manage only events initialised in the round-start batch. Events initialised later (refills) stay
vanilla; they keep vanilla's "sub must be in the abyss, ≥ 180 m away" rule (`ME:524-536`, `ME:633-646`).

---

## B. Intensity, music, per-frame cost

### B.1 `CalculateCurrentIntensity` (`EM:1046-1216`, every 5 s, `EM:49`)

- Crew health: listed characters that are not dead, not `FriendlyNPC`, and are bots or remote players (`EM:1056-1072`).
- Enemies (`EM:1079-1117`): skips `IsIncapacitated`, `IsHandcuffed`, **`!Enabled`**, pets, `ForceDisableTargetingTimer > 0`
(`EM:1081`). For every remaining `EnemyAIController` that is not `StayInAbyss`: `monsterStrength += CombatStrength`
(`EM:1085-1089`) — **no distance check**. Extra: `CombatStrength / 500` if inside the main sub or a sub docked to it
(`EM:1091-1097`), else `CombatStrength / 5000` if its selected target is in any submarine (`EM:1098-1103`).
Then `enemyDanger += monsterStrength / 5000` (`EM:1127`), clamped to 0..1.
- `targetIntensity = ((1 - crewHealth) + (1 - hullIntegrity) + flooding) / 3 + fire × 0.5 + enemyDanger` (`EM:1196-1200`).
`currentIntensity` rises 0.04/s and falls 0.0025/s; `musicIntensity` moves 0.05/s both ways (`EM:1202-1215`).
- Clients run the same calculation on their own character list (`EM:906-918`).

Answers:

- Frozen (`Enabled == false`) or hidden monsters: **no effect** on intensity; no effect on music (`SoundPlayer.cs:940`).
- Awake wildlife 200 m away: **raises intensity** by `CombatStrength / 5000` each (source comments `EM:1101`, `EM:1120-1141`:
crawler 0.02, mudraptor 0.042, hammerhead 0.1, moloch 0.25), regardless of distance or behaviour. It does not start
monster-specific music, which needs the monster within 50 m × `MusicRangeMultiplier` (or 2× the sub's size) of the
sub / controlled character (`SoundPlayer.cs:931-965`), but `MusicIntensity` selects the intensity tier of the
normal tracks (`SoundPlayer.cs:592-595`).
- Pacing effect: pending sets are skipped while `currentIntensity > eventThreshold` unless `IgnoreIntensity`
(`EM:973`; threshold 0.2 after each event, +0.0005/s, `EventManagerSettings.cs:30-33`), and while
`CurrentIntensity > MaxIntensity` (`EM:879`; vanilla path sets: 0.1-0.8, the Ridge stages 0.3). Vanilla has the same
rule for monsters it spawned, but those exist only after a trigger at 30-90 m; placed wildlife counts from 225 m
on and for groups the players only pass by. A placed path group that wakes ahead of the sub can keep its own set
from becoming due.
- Mitigation without touching AI (if wanted): Prefix/Postfix pair on the private `EventManager.CalculateCurrentIntensity`
that, only when the method will actually recalculate (`intensityUpdateTimer - deltaTime <= 0`), sets
`ForceDisableTargetingTimer` to a small positive value on idle placed monsters and restores it in the postfix. The
timer is a plain public auto-property (`CH:1287-1291`) read at `EM:1081`, `EAI:603`, `EAI:3314` and
`HumanAIController.cs:2756`; nothing else runs between prefix and postfix. Not tested. On MP clients the mod is
absent, so their music still follows the unmodified value.

### B.2 Cost of extra characters

Vanilla already creates every event monster at round start (hidden). Ragdolls, physics bodies, entity IDs and the
spawn messages to clients therefore exist with or without the mod; `Ragdoll.UpdateAll` already visits them and
returns at once (`Ragdoll.cs:1171-1177`, `:1397`). **The new cost comes only from being in `Character.CharacterList`
(and `AITarget.List`).**

| Loop | Where | Cost per listed, disabled character |
|---|---|---|
| Enable/disable pass, MP server | `CH:3702-3717` → `GetDistanceToClosestPlayer` `CH:4173-4203` | **O(N) each → O(N²) per frame** (inner loop over the whole list plus all clients). 600 listed → ~360 000 cheap iterations per frame; estimate 0.5-1 ms. |
| Enable/disable pass, singleplayer | `CH:3719-3744` | O(1): two distance checks |
| `Character.Update` | `CH:3755-3784` | `UpdateProjSpecific` (client: two small list operations, `Character.cs` client `:784-803`), three timers, `UpdateDespawn` early exit (`CH:4222-4227`), return at `CH:3784`; `AICharacter.Update` returns at `AIC:41` |
| `UpdateAnimAll` ×2 | `CH:3664-3683` | one flag check |
| Server tick ownership loop | `SRV:427-434` | one closure + delegate allocation and a scan of the clients **per listed character per tick** (600 → roughly 50-60 KB garbage per tick; estimate) |
| Server position-update selection | `SRV:2133-2135` | one flag check per client per tick |
| Server health timers | `SRV:749-764` | a few float operations per update interval |
| Client draw | client `GameScreen.cs:154-158` | `UpdateDrawPosition` on **every limb** each frame, even when disabled; `DoVisibilityCheck` returns early (`Character.cs` client `:910-913`) |
| Intensity | `EM:1056`, `EM:1079` | two passes every 5 s |
| Target scan of each **awake** monster | `EAI:3356` over `AITarget.List`, ~1/s (`EAI:126`) | one more entry per listed monster; `ShouldBeIgnored` does not check `Enabled` (`AITarget.cs:197-207`), so frozen monsters remain possible targets (already so in vanilla for monsters beyond 250 m) |
| Outpost levels only | `EAI:3334-3354` | each awake monster walks the whole character list per target scan |
| Sonar | shared `Sonar.cs:304-309`, client sonar | skip disabled early |
| Bots, turrets, motion sensors | `HumanAIController.cs` (25 loops), `Turret.cs:1251`, `:1636`, `MotionSensor.cs:307` | linear, cheap rejects (submarine/hull/team/validity checks first) |
| Nest mission | `NM:253`, `NM:266` | linear per frame while the mission is in state 0 |
| Corpse despawn | `CH:4248` | only for dead characters inside a submarine |

One-off at placement: `DisabledByEvent = false` does `CharacterList.Contains` and `AITarget.List.Contains`
(`CH:122-123`), linear each.

Saved by the takeover: each pending site event walks the whole character list every frame while it waits for a
player (`ME:579-604`); with `spawnPending = false` that loop is gone.

---

## C. Route position for a path event

### C.1 How `distanceTraveled` is computed

- `StartRound`: `pathFinder = new PathFinder(WayPoint.WayPointList, false)` (`EM:173`; `false` = not a character: only
waypoints outside submarines or outside static submarines, `PathFinder.cs:119-127`);
`totalPathLength = pathFinder.FindPath(sim(level.StartPosition), sim(level.EndPosition)).TotalLength` (`EM:175-179`).
- Every 5 s (`EM:51`, `EM:957-962`) `CalculateDistanceTraveled` (`EM:1218-1234`):
`1 - pathFinder.FindPath(sim(refEntity.WorldPosition), sim(level.EndPosition)).TotalLength / totalPathLength`,
clamped to 0..1; if unreachable or the total is infinite, the fallback is the X fraction between start and end.
- `GetRefEntity` (`EM:1240-1295`): singleplayer = main sub, or the controlled character when it is outside a player
sub; server = main sub, or a client character's player sub with a larger X.
- `SteeringPath.TotalLength` = sum of distances between consecutive `Nodes[i].WorldPosition`
(`SteeringPath.cs:22-33`, `:56-66`; `Nodes` is `List<WayPoint>`, `:128`).

### C.2 Fraction → world position

Use the game's own route so the result inverts the game's own measure and is correct in mirrored levels
(`LV:1083-1101`):

1. `SteeringPath route = eventManager.pathFinder.FindPath(ConvertUnits.ToSimUnits(level.StartPosition), ConvertUnits.ToSimUnits(level.EndPosition));`
 (private fields `EventManager.pathFinder`, `totalPathLength`; or build an own `PathFinder` the same way). Skip if
 `route.Unreachable`.
2. Walk `route.Nodes`, summing `Vector2.Distance(Nodes[i].WorldPosition, Nodes[i+1].WorldPosition)` until the sum
 reaches `f × route.TotalLength`; interpolate between the two waypoints. That point `R(f)` is where the reference
 sub is when the game reads `distanceTraveled == f`.
3. Choose the group's spot from the event's own candidates: `monsterEvent.GetAvailableSpawnPositions()` (`ME:240-284`,
 private) returns the `Level.InterestingPosition`s matching `SpawnPosType` that are not in a wall, not below the
 sea floor and not inside a hull. Take the one nearest to `R(f + lead)`. Vanilla itself spawns at the nearest such
 position at least `max(sub size, 0.9 × 10000)` from every player/AI sub, preferring larger X (`ME:309-367`,
 `ME:456-469`), then applies `offset` along waypoints of the same tunnel type (`ME:422-451`).

Effective gate of an event: walk `ev.ParentSet` → `EventSet.ParentSet` to the root; `f = max(MinDistanceTraveled)`
(`ES:186`), `t = max(MinMissionTime)` (`ES:191`), because a child set only becomes pending after its parent started
(`EM:1005-1009`). Sets with `f = 0` are due as soon as cooldown and intensity allow, in vanilla 90 m from the sub at
the start; they need a minimum lead so they are not awake at the start (design choice).

Data structures:

- `Level.Loaded.PositionsOfInterest`: `List<Level.InterestingPosition>` (`LV:350`); struct with `Point Position`,
`PositionType PositionType`, `Submarine`, `Ruin`, `Cave`, `IsValid` (`LV:83-134`). `[Flags] enum PositionType`:
MainPath 1, SidePath 2, Cave 4, Ruin 8, Wreck 0x10, BeaconStation 0x20, Abyss 0x40, AbyssCave 0x80, Outpost 0x100
(`LV:68-81`). Main/side-path entries are every third distinct cell of each main/side tunnel, except the short
start, end and end-hole tunnels (`LV:842-858`).
- `Level.Loaded.Tunnels`: `List<Level.Tunnel>` (`LV:346`); `Tunnel.Type` (`TunnelType.MainPath/SidePath/Cave`),
`Nodes` (`List<Point>`), `Cells`, `WayPoints` (`List<WayPoint>`), `ParentTunnel` (`LV:136-176`). `WayPoint.Tunnel`
is used at `ME:430`.
- `Level.StartPosition`, `EndPosition`, `StartExitPosition`, `EndExitPosition` (`Vector2`, `LV:263-288`); `Level.Size`.
- `Level.TryGetInterestingPosition(...)` (`LV:3762-3810`) and `TryGetInterestingPositionAwayFromPoint` (`LV:3755`).

### C.3 Sets gated by time

- In both checked event files every gated set carries **both** attributes (vanilla: 39 sets, pairs from 0.10/120 s to
0.85/100000 s; Barotraumatic: 108 sets). No set has only one of them. Because the rule is "distance **or** time",
a set with only `minmissiontime` and the default `mindistancetraveled = 0` would not be gated at all while a main
sub exists (`EM:873`).
- "Time only" in practice means `mindistancetraveled ≥ 1`: Barotraumatic has 14 sets with `1` (400-5400 s) and 2 with
`1.1`. Vanilla has the opposite, "distance only" (`minmissiontime="100000"`, 8 sets).
- Suggested mapping (heuristic, not from code): if `f < 1`, use `f`. If `f ≥ 1`, convert the time with a reference
level time: `f' = clamp(t / T_ref, 0.1, 0.9)`. Vanilla's own pairs imply `T_ref = t / f` between 600 s and 3600 s
(median 1200 s). Alternative: treat such groups as roaming, put them on a side-path position away from the route,
and call them in when the timer fires.

---

## D. Freezing rules

### D.1 Exact conditions (`CH:3685-3753`)

Runs only when not a client (`CH:3687`), for each listed character that is an `AICharacter` and not `IsRemotePlayer`
(`CH:3692-3697`):

- Local player or living bot: always enabled (`CH:3698-3701`).
- **MP server** (`CH:3702-3718`): `d = GetDistanceToClosestPlayer()`. `d > Params.DisableDistance` → `Enabled = false`
(dead enemy AI characters are queued for removal); `d < 0.9 × DisableDistance` → `Enabled = true`; in between
unchanged. `GetDistanceSqrToClosestPlayer` (`CH:4173-4203`): minimum over all listed characters with
`IsRemotePlayer` (dead ones included) of the distance to the character **and to its `ViewTarget`**, plus every
connected client's `SpectatePos`. Bots and the submarine do not count.
- **Singleplayer** (`CH:3719-3744`, only if `Submarine.MainSub != null`): minimum of the distance to
`Submarine.MainSub.WorldPosition` and to the controlled character (or the camera position if there is none); same
thresholds.
- New characters start disabled in multiplayer and enabled in singleplayer (`CH:1873`).
- Simple physics (collider only) is a separate distance rule for enabled characters (`AIC:62-112`).

### D.2 `DisableDistance`

- `Character.Params` is `new CharacterParams(...)` per character (`CH:565`, `CH:1678`); `DisableDistance` is a public
auto-property with a public setter, default 25000 (`CP:141-142`; the `Editable` range 10000-100000 is not enforced
by the setter). **It is per instance and writable**, and can be lowered as well as raised.
- Readers: the enable/disable pass (`CH:3706`, `3714`, `3732`, `3740`), corpse despawn (`CH:4258-4263`), the server's
position-update culling (`SRV:2146`, `2153`), and the client end cinematic (`GameClient.cs:1983`). Nothing else
(repo-wide code search).
- There is no other switch that exempts a monster from the disable pass; changing `DisableDistance` is the only
lever short of patching `Character.UpdateAll`.
- Vanilla precedent for characters awake far from players: charybdis, endworm, latcher, cyborgworm
`disabledistance="100000"`; ancient, jove `1000000`; moloch, watcher, golden hammerhead `30000`; swarmfeeder,
terminal cell `10000` (installed `Content/Characters`). So an enabled monster 1 km from every player is a state
vanilla already runs.

### D.3 MP clients and far-away enabled characters

- The server sends a position update for a character only if it is `Enabled` **and** within **that character's**
`DisableDistance` of the client's character, its view target, or its spectate position (`SRV:2133-2154`); interval
0-1 s by distance (`SCN:52-84`, `NetConfig.cs:22-25`).
- A client that gets no updates freezes the character after 2 s and disables it after 3.5 s (`CCN:28-37`,
`NetConfig.cs:29-30`). A character still hidden on the client stays hidden.
- So an enabled monster outside a client's radius simply does not exist for that client. With a raised
`DisableDistance` the radius grows with it: clients inside the raised radius get updates (about one per second
beyond 100 m) and the monster becomes enabled in their character list.

### D.4 Problems with characters enabled far from all players

- None found in the code paths read: AI and physics do not depend on a nearby player; far characters drop to the
collider-only simulation (`AIC:86-89`, server measures to the closest player). Limits that still apply:
`Level.MaxEntityDepth` kill (`CH:3786-3794`), the allowed-zone rule (`EAI:4768-4793`).
- Cost: full `EnemyAIController.Update` per awake monster.
- Behaviour: without a perceivable target the monster wanders (`EAI:1232-1328`, `EAI:1321`), so a placed group drifts
from its spot once awake.

### D.5 Call-in levers that do not change creature AI code (facts; choice is a design decision)

- **Relocate while frozen.** A frozen or hidden group is invisible to every player and client; it can be moved
(`SetPosition`, or just a new planned position for a hidden group) to a staging point along the route and woken
there, as vanilla's own spawn does at ≥ 90 m. Lowering `DisableDistance` per instance keeps a group frozen until it
is closer than the default 225 m.
- **Manual target.** `Character.ForceDisableTargetingTimer` (public, `CH:1283-1291`: "useful if you want to manually
control what the character should target") makes `UpdateTargets` return immediately (`EAI:3314`), so a target set
with the public `EnemyAIController.SelectTarget(AITarget, float)` (`EAI:684-690`) is not overwritten; `State` has a
public setter (`EAI:98`). While the timer runs the monster is also excluded from intensity (`EM:1081`) and from
being targeted by other monsters and bots (`EAI:603`, `HumanAIController.cs:2756`). Whether the attack state steers
sensibly over several hundred metres of tunnels is **unverified** (direct seek + avoidance only).
- **Louder target.** Perception uses the target's `AITarget.SoundRange`/`SightRange`; raising a sub item's range makes
every awake monster in range notice it. Global effect; **unverified**.

---

## E. Missions

### E.1 `MonsterMission`

- Stored: `allMonsters` (`private readonly List<Character>`, `MM:40`), per wave `MonsterWave.Monsters` (`MM:24`),
positions `spawnPositions` (`private readonly List<Vector2>`, `MM:46`). `MonsterMission` is an internal class.
- Created and placed in `StartMissionSpecific` (`MM:183-237`), which runs **before** `EventManager.StartRound`
(`GS:877` vs `GS:890`): `Character.Create(species, spawnPositions.Last(), ..., createNetworkEvent: false)` (`MM:229`).
- Position: `GetSpawnPosition` (`MM:239-251`) → `Level.TryGetInterestingPosition(useSyncedRand: true, spawnPosType,
minDistFromSubs ?? Level.Size.X × 0.3, ...)`, at least 100 m from other monster missions; one position for all
monsters unless `separateSpawnPositionForEachMonster`. Default type MainPath | SidePath (`MM:120-125`).
- `InitializeMonsters` (`MM:253-290`): `Enabled = false`, swarm, **`WasSpawnedByMission = true`** (public field,
`CH:135`), and `DisabledByEvent = true` only when `startDelay > 0` (`MM:280-283`; un-hidden per wave at `MM:303-315`).
- Mission monsters never target each other (`EAI:3368`); event monsters do not carry the flag, so hostile wildlife
and mission monsters can fight, and the mission completes when its monsters are dead regardless of the killer
(`MM:399-406`).
- For placement: when the mod places groups (first `EventManager.Update`), the mission monsters already exist. Read
`GameMain.GameSession.Missions` → `MonsterMission.spawnPositions` / `allMonsters` (publicized), or without private
access every listed character with `WasSpawnedByMission` (misses delayed waves, which are hidden). Reject route
positions within the chosen radius of those points. No patch on `MonsterMission` is needed.

### E.2 `BeaconMission` swarm (`BM:94-162`)

On the first update where `!swarmSpawned && level.CheckBeaconActive()` (`BM:97`; `LV:5302-5314`):

1. Reactor, power and sonar items of the station are made invulnerable (`BM:99-111`); `State = 1` (`BM:113`).
2. `spawnPos` = above the station (`BM:115-116`), then replaced by the **MainPath/SidePath position of interest
 closest to the station** after removing positions inside extra walls or inside any submarine (`BM:118-141`).
3. One weighted-random monster set (`BM:145`); per monster a coroutine after `Rand.Range(0, amount)` seconds calling
 `Entity.Spawner.AddCharacterToSpawnQueue(species, spawnPos)` (`BM:146-158`). `spawnPos` is captured by the closure.
4. `swarmSpawned = true` (`BM:161`).

- Nothing depends on the position: completion is `level.CheckBeaconActive()` at round end (`BM:174-177`), the swarm
characters are not stored anywhere, and no other code reads `spawnPos`.
- The swarm characters are **created at that moment**, so species and position go to every client immediately
(`SP:166-172`, server `EntitySpawner.cs:49-77`). In multiplayer they start disabled (`CH:1873`) and are enabled only
within `0.9 × DisableDistance` of a player.

Least invasive way to move the spawn:

- **Prefix + Finalizer on `BeaconMission.UpdateMissionSpecific(float)`** (protected override). In the prefix, only
when `!swarmSpawned && level.CheckBeaconActive()` and not a client: temporarily replace the contents of
`Level.Loaded.PositionsOfInterest` (a public `List<>`, `LV:350`) by the single far position chosen by the mod. The
vanilla code then picks it as "closest to the beacon" and does everything else itself. The finalizer restores the
list (also on an exception). No transpiler, no copy of the mission code. The chosen position must not be inside an
extra wall or a submarine, otherwise vanilla falls back to the point above the station.
- To get the spawned characters (needed to wake or steer them): Prefix on
`EntitySpawner.AddCharacterToSpawnQueue(Identifier, Vector2, Action<Character>)` (`SP:337-348`) that wraps `onSpawn`
when `worldPosition` equals the substituted point; or the `PluginOnCharacterCreated` hook with the same position test.
- Fallback with more control but a copy of ~50 lines: Prefix that performs `BM:99-161` itself and returns `false`.
- "Then head for the beacon" is **not** something vanilla provides: beacon-station items, walls and hulls are ignored
as targets (`EAI:3401-3410`). In vanilla the swarm appears next to the station and attacks whatever it perceives
(players, the docked player sub). A far swarm needs the same call-in lever as path groups (D.5) aimed at the
players or their sub, and must be within the enable distance of a player or have its `DisableDistance` raised.

### E.3 `NestMission`

Nothing needs to change. Nest position and items are set at mission start (`NM:97-228`); the nest monsters are
created by the mission itself when a player character comes within `monsterSpawnRadius` (`NM:264-298`, default
4 × `itemspawnradius`); completion depends only on the items (`NM:302-305`, `NM:315-`). It uses neither
`MonsterEvent` nor the beacon code, so none of the proposed patches touch it. Per-cave event monsters are placed in
the nest cave as in every other cave, which vanilla also does (there on approach).

---

## F. Which side runs it

- All of it is server / singleplayer logic: `EventManager.StartRound` returns on clients (`EM:163`), `Update` only
calculates intensity there (`EM:906-918`), `MonsterEvent` asserts it is never run by a client (`ME:666`), the
enable/disable pass is skipped on clients (`CH:3687`), the beacon swarm and monster-mission creation are guarded
(`BM:96`, `MM:215`), `AddCharacterToSpawnQueue` returns on clients (`SP:339`).
- **Clients need nothing.** Vanilla has no explicit "monster became enabled" message. A client learns it from the
first position update: `ClientReadPosition` sets `Enabled = true` and clears `DisabledByEvent` (`CCN:177-189`).
Spawn data carries `WorldPosition`, `Enabled` and `DisabledByEvent` as they are **when the message is written**
(`SCN:758-763`, server `EntitySpawner.cs:49-77`); the client applies them at `CCN:817-824`.
- Singleplayer runs the client build, so the logic must be shared code compiled into both DLLs and must return early
when `GameMain.NetworkMember is { IsClient: true }` (patches included). A server-only package with
`notsyncedinmultiplayer="true"` fits; a client that also has the mod stays inert.
- Enabling monsters at round start far from every player: on the server they are disabled again in the same frame
unless within their `DisableDistance` (D.1). For clients it works either way: no position updates are sent, so the
monster stays as the spawn data left it, and it appears correctly once updates start.
- One difference from vanilla to be aware of: if the server un-hides a monster before its spawn message is written
(placement in the same frame as creation, or any client joining later), that client receives the real position and
`DisabledByEvent = false`, i.e. a disabled monster **in its character list** at the true position instead of a
hidden one at (0,0). Functionally fine (vanilla does the same for every far-away spawned monster on mid-round
join), but client-side code that reads the character list (e.g. Sonar Expanded's synthetic calls) sees it, and it
costs the client draw loop in B.2. The hidden variant (A.5) avoids this until a group is woken.

---

## G. Risks

**Inlining** (Harmony cannot patch call sites that were inlined):
- Avoid: `Event.Init` (`EV:57-62`), `EventManager.ActivateEvent` (`EM:375-379`), `EventManager.AddTimeStamp` (`EM:145`),
`Character.GetDistanceToClosestPlayer` (`CH:4165-4168`).
- Fine (virtual and/or large): `MonsterEvent.InitEventSpecific`, `MonsterEvent.Update`, `Event.Finish` (virtual),
`BeaconMission.UpdateMissionSpecific`, `EventManager.Update`, `EventManager.CalculateCurrentIntensity`,
`Character.UpdateAll`.
- Borderline: `EntitySpawner.AddCharacterToSpawnQueue` (short, non-virtual; called from a compiler-generated closure).
**Unverified** whether the shipped build inlines it.

**Private / internal members needed:** `MonsterEvent` fields and methods in A.4; `EventManager.pathFinder`,
`totalPathLength`, `selectedEvents`, `intensityUpdateTimer`, `CalculateCurrentIntensity`; `BeaconMission` (internal
class) `swarmSpawned`, `Mission.level` (protected); `MonsterMission` (internal class) `allMonsters`,
`spawnPositions`; `EventManagerSettings` (internal class). With non-publicized references the internal classes need
`AccessTools.TypeByName`.

**Resets:** see A.6. The mod's registry must drop events when they finish or the round ends; re-created events arrive
through the `InitEventSpecific` postfix mid-round and should be left to vanilla.

**Events that never trigger in vanilla:** sets that never become due (distance not reached, intensity, cooldown,
round ends) keep their monsters hidden for the whole round. Placing every initialised event puts all of them into
the level, so the level holds more creatures than a vanilla round shows. A path group fought early still starts the
event cooldown when its set comes due later (`EM:985-988`).

**`MaxAmountPerLevel`:** vanilla counts at trigger time and only listed characters (`ME:496-507`); with placement
the mod must count at placement, and the order of placement decides which event wins.

**`delaybetweenspawns`:** vanilla staggers group members (default 0.1 s; Barotraumatic up to 1200 s on some events,
`ME:656-758`). Placing a group at once removes that staggering.

**PvP:** with `PvPSpawnMonsters` off, `InitEventSpecific` sets `disallowed` and creates no monsters (`ME:186-195`);
the postfix must ignore such events. With it on, vanilla picks one of two main subs at random (`ME:311-315`) and the
"distance travelled" measure follows the main sub and larger X (`EM:1240-1295`), so a route position is ambiguous.
Recommendation: do not take over in `PvPMode`.

**Outpost levels:** different root sets (`leveltype`), events activated directly at round start (`EM:253-304`),
vanilla drops the sonar-range term (`ME:459-463`), monster missions use `startDelay`/waves with `DisabledByEvent`
(`MM:280-283`), the level has no meaningful route, and each awake monster walks the whole character list per target
scan (`EAI:3334-3354`). Recommendation: do not take over when `Level.IsLoadedOutpost` (`LV:468`).

**Other:** `level == null` (sub editor test) creates no events (`EM:579`). `Campaign.DisableEvents` delays `Init`
(`EM:892`); the `InitEventSpecific` postfix still fires when it happens. Mirrored levels are handled by using the
pathfinder route (C.2); vanilla's "prefer larger X" (`ME:349-365`) is not mirrored.

---

## Not verified

- Anything about runtime behaviour: no game was run. In particular `AnimController.SetPosition` on a monster that
is still disabled (vanilla always enables first, `ME:713-715`; `Ragdoll.cs:2070-2123` shows no enabled check).
- All timing/cost figures in B.2.
- Whether `ForceDisableTargetingTimer` + `SelectTarget` steers a group well over long distances; whether raising a
target's sound range is practical.
- Whether `EntitySpawner.AddCharacterToSpawnQueue` is inlined in the shipped build.
- `T_ref` in C.3 is derived from the XML pairs, not from code.
- The `QueuedEvents` path for a `MonsterEvent` (added without `Init`, `EM:1029-1032`) was read but not followed further.
- Sonar Expanded's client code was not re-read for how it treats disabled listed characters.
