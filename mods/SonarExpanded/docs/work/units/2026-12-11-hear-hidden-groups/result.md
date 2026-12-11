# Result: hear creatures that an event holds hidden at a known spot

Done: the rule, the command, the scenario, the documents and the version are in. All six targets compile in Debug and
Release with 0 warnings and 0 errors. **Nothing was run in the game, no server, no scenario.**

Branch `sonarexpanded/hear-hidden-groups`; the head commit is the one that contains this file (see the hand-back message).

## The rule as built

Game source 1.15.38.1 (`de22774ea7`), read from local copies of `MonsterEvent.cs`, `EventManager.cs`, `Character.cs` and
the client `Character.cs` fetched at that commit. "Read" = seen in that source; "inferred" = concluded, to be shown by a run.

For each event `ev` in `EventManager.selectedEvents.Values` (every event of the round, also those of sets that have not
opened) and in `EventManager.activeEvents` (events started later by a mission or script):

| Condition | Member read | |
|---|---|---|
| `ev` is a `MonsterEvent` | type | read |
| not finished | `Event.IsFinished` | read |
| not switched off | `MonsterEvent.disallowed` (private, through the publicized assembly) | read |
| has a spot | `MonsterEvent.SpawnPos` is set | read |
| the creature is one of the event's | `MonsterEvent.Monsters` | read |
| still hidden | `Character.DisabledByEvent` | read |
| alive, not removed | `IsDead`, `Removed` | read |
| would be called if frozen | `AIController is EnemyAIController`, `Params.SoundInterval > 0`, a sound of the wanted type in `character.sounds`, AI state not PlayDead / Freeze / Hiding: the same code (`SyntheticCalls.MakeCall`) as for frozen creatures | read |
| the creature has its sound list | the client constructor builds `sounds` in `InitProjSpecific`, which a hidden creature has gone through (client `Character.cs` 261-266) | read; that it holds clips for a hidden creature in a run is inferred |

Which events (task 1): all events of the event manager, `selectedEvents` plus `activeEvents`, a creature once (a
`HashSet` of the pass). Why: every monster event creates its creatures hidden in `Init` in the first update, so
`selectedEvents` holds all of them, including events of sets that have not opened (a mod may give those a spot). Events
started later (mission, script, queued) are only in `activeEvents`. Both are private lists read directly, because the
public `ActiveEvents` hands out a boxed enumerator on every call, which allocates. A multiplayer client has no monster
events, so both are empty and the rule finds nothing (accepted by the brief).

Position (task 2): the call comes from `spot + offset`. The offset belongs to the member's index `i` in the event:
direction `i * 137.5 degrees` (golden angle), distance `spread * sqrt(i / count)`, so the first member sits on the spot,
and it is the same for the whole round (nothing random). `spread` is the event's own `scatter` (private field, default
500 = 5 m) capped at 1000 (10 m); 200 (2 m) for the indoor kinds (`PositionType.IsIndoorsArea()`: wreck, ruin, beacon;
the game spawns those on the exact spot, `scatter` is not used there); 300 (3 m) if the event has no scatter.
"Real" position: a hidden creature sits at zero (`MonsterEvent.cs` 212). If its `WorldPosition` is farther than 500 world
units (5 m) from zero, it is taken to have been placed on purpose, and it is heard there, without offset. The threshold is
a judgement: a few metres, as the brief says; anything real is at least hundreds of metres from the level origin.

Hand-over (task 3): the list of spots is rebuilt from the game's state in every pass; a member that is no longer hidden,
dead, removed, or whose event is finished, switched off, or has no spot, is removed from the list and from the call
timers in the same pass. `HiddenGroups.TryGet` also checks the creature's live `DisabledByEvent`, so between two passes
a member the game has just switched on is not reported at the spot. A contact whose creature is hidden and has no spot
is dropped at once. On a level change `HearingModel.Clear` empties the spots and the call timers; the plugin's dispose
empties them too. If the terminal is closed when a round ends, they stay until the next round's first hearing update
(the level changes then); they are not read in between.

## Every place that reads the source of a call

| Place | What it read | What I did |
|---|---|---|
| `HearingModel.ProcessCalls` | `source.Submarine`, `source.CurrentHull` | for a hidden call reads `call.Hull` (hull at the call position: `Hull.FindHull(position)`, else the hull at the spot) for the own-sub skip and the 10 dB in-hull damping. A spot in a wreck or ruin room is a hull, so it is damped like a creature in it; in a cave or open water there is no hull: open water. `Mass` is the creature's own (not stale: it comes from the character data). |
| `HearingModel.UpdateContacts` | `contact.Source.WorldPosition` | `HiddenGroups.PositionOf`: the spot for a hidden creature; a hidden creature without spot makes the contact `gone`. |
| `HearingModel.RefreshSources` (rock ray) | `contact.Source.WorldPosition` | `HiddenGroups.PositionOf`. The loop over `Character.CharacterList` does not see hidden creatures (swim noise: none, correct). |
| `HearingModel.IsSwept` (ping fix) | `Source.WorldPosition`, `CurrentHull`, `HideInSonar` | a hidden creature is never swept: the game's sonar has nothing there, the echo must not measure a range. |
| `HearingModel.UpdateContacts` call hold | `character.Params.SoundInterval` | parameter data, not stale. |
| `HearingOverlay.DrawDebug` | `contact.Position` (now the spot), `CharacterList` (no hidden creatures) | text of the call count line shows the three kinds. |
| `SonarExpandedConsole.RecognisedName`, `Waterfall.ComputeRow/AddChatter`, `WaterfallLook` | species, the signature, `AnimController` | no position. A hidden contact has no continuous noise (`ContinuousDb` stays `-inf`), so the stroke and chatter code (which reads `AnimController`) is never reached for it; only calls. Not changed. |
| `SelfNoise` (own crew), `Familiarity.Update` | iterate `Character.CharacterList` | hidden creatures are not in it. Not changed. |

Outside the allowed paths nothing needed a change.

## Cost (task 4)

No allocation in the pass (reused dictionary, set and list; `foreach` over `List<T>` and `Dictionary<,>` structs; the
private lists instead of the public enumerable). One `CallEvent` per call, as before (a record struct in a list). The
pass runs inside the existing frozen-creature pass (0.25 s refresh of an open terminal) and at most once per 0.1 s.
Counts from `CreaturesExpanded` `docs/research/LEVELS.md` (3 rounds each): `cx3`/45 about 10 events with creatures and
20 creatures a round; `cx2`/85 about 12 events and 35 creatures; `cx-wreck-3`/55 with a creature mod about 19 events and
45 creatures. That is at most about 40 event visits (set lists and active list) and 90 member visits per pass, a few field
reads and one dictionary lookup each. `Hull.FindHull` runs once per member (not per pass). Not measured in the game.

## The command and the scenario (task 5)

Command `bloat_sonarexpanded_hearingcalls` (client, local, `DoNotRelayToServer`), prints four lines:

```
[SonarExpanded] Calls in the last 30 s: G from the game, F made up for frozen creatures, H made up for hidden creatures (from E events, C creatures).
[SonarExpanded] Hidden creatures with a spot right now: N.
[SonarExpanded] HIDDEN CALLS: YES            (or HIDDEN CALLS: NO)
[SonarExpanded] HIDDEN CALLS WITHOUT A SPOT: W
```

`W` counts the hidden calls recorded in the window whose event has no spot now: the rule never makes one, so it must be 0.
`SoundEvents.KeepSeconds` was raised from 12 to 30 so that the 30 s window exists (nothing else reads events by age; the
waterfall replays clips for a few seconds and `ProcessCalls` reads by sequence).

`bloat_sonarexpanded_hearingcalls drive` first runs one `HearingModel.Update` of the first nav terminal with hydrophones
on the main submarine (what an open panel does each frame). It is there because **hearing only runs while a terminal's
panel is open for the character, and BaroRemote has no tool to open it** (no select-item call; `SelectedItem` is read
only). Without it a scenario would never run `SyntheticCalls`. It changes no game state; it prints
`DRIVE: no nav terminal ...` if there is none. The panel path itself (`UpdateHUDComponentSpecific`) is thus not covered
by the scenario; with a panel open by hand the same code runs every frame.

Scenario `mods/SonarExpanded/tests/client/hidden_groups_heard.json`: sandbox round, Dugong, seed `cx3`, difficulty 45,
`lock_sub`, one captain bot, camera free (default). Steps: 3 s, then 30 times `drive` with 2 s between, then `drive` and
the report. Asserts: `HIDDEN CALLS: YES` at least once, `HIDDEN CALLS: NO` never, `from 0 events` never,
`HIDDEN CALLS WITHOUT A SPOT: 0` once, `no nav terminal` never; and, as always, no logged error.

**What the coordinator runs** in the game client (singleplayer; BaroRemote 0.8.0 and Sonar Expanded 0.2.0 enabled, the
code-mod warning approved):

`tools/barotest.sh` starts a dedicated server and cannot run this (events need the client's player point and the command is client code), so with the client running and BaroRemote reachable: `scenario_start` with the content of the file, then
`scenario_status` with `"wait": 50` until `finished`. Expected: passed, and the console shows near the end e.g.
`Calls in the last 30 s: 0 from the game, ... made up for hidden creatures (from 3 events, 8 creatures).` followed by
`HIDDEN CALLS: YES`. Time scale 16 is fine (the pass uses `Timing.TotalTime`). Without the change the command does not
exist (the step fails); with the command but without the rule the report is `HIDDEN CALLS: NO` and `from 0 events`.
If it prints `HIDDEN CALLS: NO` with the change: look at `Hidden creatures with a spot right now`. 0 there means no event
had a spot yet (then wait longer, or the events are only given a spot later) or the events could not be read; more than 0
with no calls means the members have no sounds, no `EnemyAIController`, or are in PlayDead (then raise it).

I did not check the second precondition, that on `cx3`/45 the first frame already gives cave, wreck and ruin events a
spot: this is the claim of the brief (diagnosis of the Creatures Expanded unit), taken as given.

## What changes for a player who runs Sonar Expanded without any other mod

With a nav terminal open in singleplayer (or hosting), the hydrophones now hear the calls of creatures that vanilla holds
hidden for a cave, wreck, ruin or beacon station with a spot, from where the group will appear, long before the 30 to
80 m at which the game puts them in. They appear as contacts (bearing, rough range smear, size class) and, once the crew
knows a species, can be suggested or named by its call. Vanilla sonar, drawing, lights and creature AI show and change
nothing. Familiarity points are unchanged (those count creatures in the character list), but a heard hidden call adds
its species to the call-file candidates of D37 like any call. A multiplayer client hears no hidden groups. Path monsters
without a spot yet are still silent. Calls now start from the first minute of the round, not only after the group is
switched on.

## Older problems shown

- `HearingModel.cs` `UpdateContacts` removes a contact only after `2 * MaxCallHoldSeconds` of silence; unchanged and harmless, no evidence of a fault.
- `SoundEvents` keeps up to 512 calls: a very busy level could cut the 30 s window short (debug counts only). Not a fault, noted.
- `HearingModel.cs` `RefreshSources` sorts `contacts.OrderBy(...)` on every refresh (a closure and a sorted copy: allocation at 4 Hz per open terminal), the line after the hull cache. Older; not touched.
- `SonarExpandedConsole.cs` holds `Hearing` per terminal; with several panels open each runs its own refresh, and the static `SyntheticCalls` is run by each (its timers guard against double calls). Not a fault; the hidden pass is capped at once per 0.1 s.

## Not done, and not verified

- Nothing was started or run: no game, no server, no scenario, no check on cx3. Everything above about the game is read, not run.
- That the `selectedEvents` / `activeEvents` fields exist with these names in the build the game ships: they compile against the publicized 1.15.38.1 assembly, which is what the game runs.
- That a hidden creature really holds its sound list at hidden time and that its `AIController` is an `EnemyAIController` on the client (read, not run).
- The in-game behaviour of damping for a spot in a wreck or ruin (the ruin hull's `Submarine` is probably null, so the own-sub test does not matter there).
- Whether the real call range puts any of these calls above the hydrophones' threshold (the command counts recorded calls, not heard ones).
- The panel-open path (the scenario drives the update by command).
- Multiplayer: nothing; a client has no events.
- The BaroRemote `barotest.sh` loop was not used (it starts a dedicated server; this rule needs the client).
- `UserBuildData.props` was created locally from the example (no path; ignored by Git) to compile; it is not committed.
