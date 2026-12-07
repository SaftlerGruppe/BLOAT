# Creatures Expanded — Research notes: spawning, detection, loudness

Checked 2026-12-07 against game source `FakeFishGames/Barotrauma` master at `d0f6921` (matches 1.15.34.1), the installed
vanilla content and the Home & Harbor DLC (1.15.34.1), Barotraumatic (Workshop 2518816103, 1.0.282), Real Sonar
(Workshop 2936760984, 2.1.1) and this repository's Sonar Expanded. Units: 100 game units = 1 m.

Abbreviations: `S/` = `Barotrauma/BarotraumaShared/SharedSource/`, `C/` = `Barotrauma/BarotraumaClient/ClientSource/`,
`ME` = `S/Events/MonsterEvent.cs`, `CH` = `S/Characters/Character.cs`, `SNc` = `C/Items/Components/Machines/Sonar.cs`.

Claims marked **(spot-checked)** were re-read in the source by hand; the rest come from research passes with file and
line references and have not been re-read line by line.

---

## 1. How monsters enter a level

### 1.1 Facts that apply everywhere

- **A `MonsterEvent` creates all its monsters at round start**, at (0,0), with `DisabledByEvent = true`, which removes
  them from `Character.CharacterList` and `AITarget.List` (`CH:103-125`, **spot-checked**; `ME:207-228`). They "spawn"
  when the event sets `Enabled = true; DisabledByEvent = false` and moves them (`ME:713-715`, **spot-checked**). So the
  moment to control is that switch, not `Character.Create`.
- Because they were sent to clients at round start in that hidden state, far-away clients learn nothing when they
  spawn, until position updates reach them. Creating a creature at spawn time instead would broadcast species and exact
  position to every client.
- **Every group member reads `spawnPos` when its own turn comes** (`CoroutineManager.Invoke(..., delayBetweenSpawns * i)`,
  `ME:656-758`, **spot-checked**). Moving `spawnPos` moves the members that have not appeared yet.
- **Scatter is applied per monster after all distance checks** and only checks walls, hulls, ruins, caves and line of
  sight to `spawnPos`, never distance to subs (`ME:650-711`). Default 500 (5 m); vanilla moloch 3000; Barotraumatic 3000
  on 8551 events and 5000 on 294.
- **Sonar never shows creatures inside a hull** and skips disabled ones (`SNc:1635-1640`, **spot-checked**). Sonar has no
  rock occlusion for creatures (`CheckBlipVisibility` `SNc:1808-1830`).
- Creatures farther than their own `DisableDistance` (default 250 m) from every player are frozen (`CH:3700-3745`).

### 1.2 Sources

| Source | When | Where | Pops in visibly today? | Count |
|---|---|---|---|---|
| `MonsterEvent` main/side path | after a distance/time/intensity gate | nearest point ≥ 90 m from the **ref sub's centre**, preferring ahead; divers ignored | **Yes**, at the sonar edge; scatter brings it closer (moloch to ~60 m). With Real Sonar's 120 m, inside the display | vanilla 502, Barotraumatic ~7600 |
| `MonsterEvent` cave | waits until a sub **or player** is within 80 m; **no line-of-sight check** | open cave water | **Yes, inside sonar range** | 63 / 608 |
| `MonsterEvent` ruin | player within 50 m (15 m for some); **no line-of-sight check** (ruin positions have no `Submarine`) | ruin enemy waypoint, inside a hull | Not on sonar; **a diver inside can see it appear** | 152 / 373 |
| `MonsterEvent` wreck / beacon | within 30 m (15 m for some); line of sight checked | inside hulls | No | 223+92 / 1102+528 |
| `MonsterEvent` abyss | sub below the abyss line, ≥ 180 m away; the set **respawns 60–1200 s after all are dead** | abyss | Outside vanilla sonar range | 18 / 1949 (+141 abyss cave) |
| `MonsterEvent` in outpost levels (DLC) | as path | the 90 m sonar term is **dropped** (`ME:459-463`) | **Yes** | 59 DLC |
| `NestMission` | any player (also inside the sub) within **40 m** of the nest | ±1 m from the nest, in a cave | **Yes** | 6 vanilla |
| `BeaconMission` | when the beacon is switched on | path point closest to the beacon | **Yes, right next to the players** | common mission type |
| `MonsterMission` | round start, ≥ 30 % of the level width away | path / abyss | No (DLC `startDelay`/waves: yes) | 28 vanilla, 104 BT |
| `SpawnAction NearMainSub` (traitor event `faultyrobes`, MP only) | event step | waypoint closest to the sub, no minimum distance | **Yes** | 5 actions |
| Barotraumatic "random" stand-ins (`Molochrandom`, `Husk_Random*`, `Trichordate_random`, `Turretcarrier_random`) | ~0–2 s after the stand-in spawns | the stand-in's position, through an item's `SpawnCharacter` effect | Follows the stand-in; the real creature is **created** then (broadcast to all clients) | 927 + 174 events |
| `StatusEffect` `SpawnCharacter` (eggs, matriarch death burst, carriers, broodmothers) | effect | at the source | Reads as hatching/bursting | 189 BT, a few vanilla |
| Thalamus reinforcements, ruin vents (swarmfeeders), end-level spawners | proximity | inside wrecks/ruins, in front of the diver at vents | Mostly no; vents read as "came out of the vent" | — |
| Wreck corpses / husks, outpost NPCs, mission NPCs | round start | inside hulls | No | — |

Event manager (`S/Events/EventManager.cs`): all per-cave, per-wreck, per-ruin, beacon and abyss sets start on the first
update, so **dozens of `MonsterEvent`s can be pending at once**; there is no cap. Path sets are gated by distance
travelled or mission time, intensity and the cooldown (vanilla 60 s). The cooldown starts when a set triggers, not
when its monsters appear.

---

## 2. How a creature can be noticed

| Channel | Reach | Blocked by rock? | Server knows it? |
|---|---|---|---|
| Active sonar echoes | the sonar item's runtime `Range` (vanilla 100 m; Real Sonar nav 120, shuttle 100, monitor 80; handheld 60); zoom only shrinks it; directional = 30° cone | No | mode, `Range`, position, who has it open; zoom/direction only as last sent while Active |
| Long-range blips (`DistantSonarRange`) | the species' value (vanilla 300 m: charybdis, endworm, cyborgworm); **also in Passive mode** (`SNc:792-825`, **spot-checked**) | No | Yes |
| Passive sonar | a creature within 1.41 × its own sound range; **plus any creature within the sound range of another loud thing**: own engines 50–70 m, turret fire 80–100 m, a deployed sonar beacon (up to `Range` around it), other creatures | No | Yes |
| Bot sonar callouts (bot on Steer, sonar Active) | `Range`, 360°, after the next ping; every new creature gets a callout | No | Yes (server) |
| Turret bots | 35 m (`AIRange`) | No | Yes |
| Bots outside seeing | 8 m, 70° cone | Yes | Yes |
| Vision: own character | ~19 m horizontal / ~21 m diagonal at 16:9; ~1.34× wider at 21:9 | **No** (only sub walls cast shadows) | positions yes; zoom/resolution no |
| Vision: turret, periscope, camera views | ~36 m horizontal / ~40 m diagonal | No | `ViewTarget` yes |
| Vision: spectators (dead players) | up to ~96 × 54 m half-size | No | `SpectatePos` yes |
| Thermal goggles / mindsense | 30 m / 15 m, through rock | No | Yes |
| Direct creature calls | each sound's `range` (idle 10–200 m), from the player's character or view target | No (hull only muffles) | range yes; timing random per client |
| Sonar Expanded hydrophones | ~10 × range × upgrade (up to 1.3) in the best case | damped 12–30 dB | inputs yes; timing no |
| Motion sensor | ≤ 10 m (≤ 20 m with offset); **ignores characters for 1 s after they spawn** | No | Yes |
| Music intensity | **any distance**: every enabled monster adds its combat strength, so a spawn can start a music layer | n/a | Yes |

Notes:
- A **freshly spawned creature is silent** at first: its swim-noise sound range starts at 0 and approaches the target
  value over ~1–3 s as it starts swimming (`CH:4397-4445`); its first call comes 0–`SoundInterval` (default 10 s) after
  spawning. Vanilla passive sonar therefore can't see it at the moment of spawning, except through another loud
  source nearby.
- **Real Sonar** changes only game state the server can read (`Range`, and `hideInSonar` for anechoic suits). Its
  default config also damages creatures within `Range` on every active ping, through rock.
- **Sonar Expanded** keeps 10× hearing, 2× directional reach and the upgrade step as constants in client code. Its
  synthetic calls cover only creatures in a client's character list, so hidden pre-spawn monsters are not heard.
- **Tactical Sonar** (Workshop 3755729681) needs LuaCs with C#; not installed, code not checked.

---

## 3. How loud creatures are

- Swim noise is computed, not read from XML: target `min(sqrt(Mass/10) × |velocity| × 2 × Noise, 20000)`
  (`CH:4409-4437`). Calls use each `<sound range>` × `volume`. `Noise` defaults to 100.
- Reach with the 10× hydrophones, best case: open water **R/10 m**, one rock cell **R/40 m**, max rock (30 dB) **R/316 m**.
- Mass and swim speeds below are estimates from ragdoll and animation data, not measured in game.

| Creature | Idle reach, open | Max reach, open | Max, 1 rock cell | Max, 30 dB rock |
|---|---:|---:|---:|---:|
| Minoga (Barotraumatic's most used) | 2 m | 3 m | ~0 | ~0 |
| Husk | 100 m | 163 m | 41 m | 5 m |
| Crawler | 121 m | 243 m | 61 m | 8 m |
| Mudraptor | 200 m | 407 m | 102 m | 13 m |
| Spineling | 300 m | 300 m | 75 m | 9 m |
| Hammerhead | 534 m | 1067 m | 268 m | 34 m |
| Tigerthresher (Barotraumatic, Noise 500; vanilla 300/400 m) | 829 m | 1105 m | 277 m | 35 m |
| Moloch | 1000 m | 2000 m | 502 m | 63 m |
| Bonethresher (Barotraumatic, Noise 1000) | 1941 m | 2000 m | 502 m | 63 m |
| Charybdis, endworm, cyborgworm | 2000 m | 3000 m | 754 m | 95 m |
| Barotraumatic carrier / latchers (calls at volume 2) | 2000 m | 4000 / 6000 m | 1005 / 1507 m | 126 / 190 m |

108 of 376 species (vanilla + Barotraumatic) reach over 1 km in open water. Levels are 0.6–3 km wide. **In practice,
rock is what hides a spawn from the hydrophones**, not distance.

Top swim speeds (`movementspeed` of the SwimFast animation, m/s): crawler 8, mudraptor 6.5, hammerhead 12,
tigerthresher 9, moloch 6.5, charybdis 17, endworm 17.

---

## 4. Barotraumatic

- XML only: no `.lua`, `.dll` or `.cs` files.
- ~11.7× vanilla's monster events (12 299 campaign); its event sets (commonness 1 000 000) replace vanilla's at
  difficulty 0–80, and most take every child event.
- Event cooldown overridden from 60 s to **30/25/20/15/10/5 s** by difficulty; 331 sets ignore the cooldown.
- `delaybetweenspawns` on 9 774 events (mostly 1 or 5 s, up to 1200 s); `scatter` 3000–5000 on most.
- Overrides 37 vanilla creatures (`DisableDistance` and `HideInSonar` unchanged); notably louder bonethresher,
  tigerthresher, carrier and latchers.
- Does not override sonar terminals, sonar items or level generation.
- A 15 s hold doesn't block its event manager, but at difficulty ≥ 50, 1–3 more events can trigger during one hold,
  so held groups tend to arrive together.

---

## 5. Not verified

- Mass and swim-speed estimates (section 3).
- Whether wreck enemy spawn points and Thalamus spawn organs are always inside hulls.
- How dark an unlit creature looks in game (the plan treats the whole camera view as visible).
- What happens to a `MonsterEvent` started through `TriggerEventAction` (no vanilla case).
- The `mazehusk` spawn type in Barotraumatic (5 events).
