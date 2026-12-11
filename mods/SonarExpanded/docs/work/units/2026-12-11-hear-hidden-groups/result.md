# Result: hear creatures that an event holds hidden at a known spot

Done: the rule, the command, the scenario, the documents and the version are in. All six targets compile in Debug and
Release with 0 warnings and 0 errors. **Nothing was run in the game, no server, no scenario.**

Branch `sonarexpanded/hear-hidden-groups`; the head commit is the one that contains this file (see the hand-back message).

## The rule as built

Game source 1.15.38.1 (`de22774ea7`), read from local copies of `MonsterEvent.cs`, `EventManager.cs`, `Character.cs` and
the client `Character.cs` fetched at that commit. "Read" = seen in that source; "inferred" = concluded, to be shown by a run.

For each event `ev` in `EventManager.selectedEvents.Values` (every event of the round, also those of sets that have not
opened) and in `EventManager.activeEvents` (every event of an opened set, plus events started otherwise; see "Repairs after the review"):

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

With a nav terminal open in singleplayer, the hydrophones now hear the calls of creatures that vanilla holds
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

- Nothing was started or run by the builder: no game, no server, no scenario, no check on cx3. Everything above about the game is read, not run. The coordinator's client run (below) has since run the scenario and the panel path.
- That the `selectedEvents` / `activeEvents` fields exist with these names in the build the game ships: they compile against the publicized 1.15.38.1 assembly, which is what the game runs. (verified in the coordinator's client run, see below): the scenario ran with 0 logged errors.
- That a hidden creature really holds its sound list at hidden time and that its `AIController` is an `EnemyAIController` on the client (read, not run). (verified in the coordinator's client run, see below): 59 made-up calls from hidden creatures were recorded.
- The in-game behaviour of damping for a spot in a wreck or ruin (the ruin hull's `Submarine` is probably null, so the own-sub test does not matter there).
- Whether the real call range puts any of these calls above the hydrophones' threshold (the command counts recorded calls, not heard ones). Partly verified in the coordinator's client run, see below: hidden contacts were heard (2 at some drive, 4 held); what a player sees and hears on the waterfall was not checked.
- The panel-open path (the scenario drives the update by command). (verified in the coordinator's client run, see below): a second round by hand opened the panel.
- Multiplayer: nothing; a client has no events.
- The BaroRemote `barotest.sh` loop was not used (it starts a dedicated server; this rule needs the client).
- `UserBuildData.props` was created locally from the example (no path; ignored by Git) to compile; it is not committed.

## Repairs after the review

Compiled again in all six targets, Debug and Release: 0 warnings, 0 errors. Still nothing run in the game. Version stays 0.2.0.

### S1: the report judges from the game's state

The command's report (replaces the four lines above; the tautological `HIDDEN CALLS WITHOUT A SPOT` is gone) now
derives each check when the report is made, from the recorded call and the game's state:

```
[SonarExpanded] Calls in the last 30 s: G from the game, F made up for frozen creatures, H made up for hidden creatures (from E events, C creatures).
[SonarExpanded] Hidden creatures with a spot right now: N.
[SonarExpanded] HIDDEN CALLS: YES|NO
[SonarExpanded] HIDDEN CALLS FAR FROM THEIR SPOT: n.
[SonarExpanded] HIDDEN CALLS WHOSE EVENT HAS NO SPOT NOW: n.
[SonarExpanded] HIDDEN CALLS FROM SWITCHED-OFF OR FINISHED EVENTS: n.
[SonarExpanded] HIDDEN CONTACTS ON THE DRIVEN TERMINAL: a heard now, b held, c heard at some drive this round.
[SonarExpanded] HIDDEN CONTACTS HEARD: YES|NO
[SonarExpanded] HIDDEN EVENT: <spawn type> <species>, spot X, Y m, D m from the main submarine, K calls in the window, M members hidden now.   (one per event)
```

- Far: a hidden call whose recorded position is farther from its event's `SpawnPos` now than `HiddenGroups.SpreadOf(event)`
  (the largest spread the rule uses) plus 1 m. Calls whose event has no spot now go on their own line, not here. A call
  at zero, or at a creature's own position, shows up here.
- Switched off or finished: `disallowed` or `IsFinished` now. Known false positive: a call made legitimately a few
  seconds before the game switches the event off (a player character sees into a wreck or beacon spot) is counted too,
  for 30 s. Rare; if the scenario fails on this line, look at the per-event line first.
- Contacts: the model of the terminal that `drive` updates; hidden = the contact's source is a creature with
  `DisabledByEvent`. "Heard" is the model's `IsHeard`, "held" is every hidden contact in its list. A call is heard only for
  a moment (hold 4 to 15 s), so `HIDDEN CONTACTS HEARD` uses the third number: a hidden creature the terminal heard at
  some drive this round (the set is emptied by the round hooks), which keeps the scenario from depending on the instant
  of the report.
- Texts end in a full stop, so `: 0.` is only ever 0. The scenario asserts: `HIDDEN CALLS: YES` (min 1), `HIDDEN CALLS: NO`
  (max 0), `HIDDEN CALLS FAR FROM THEIR SPOT: 0.` (min 1), `HIDDEN CALLS FROM SWITCHED-OFF OR FINISHED EVENTS: 0.` (min 1),
  `HIDDEN CONTACTS HEARD: YES` (min 1) and `: NO` (max 0), `from 0 events` (max 0), `no nav terminal` (max 0). The
  no-spot line is not asserted (it can be nonzero legitimately when an event loses its spot while the window still holds
  its calls).
- **If `HIDDEN CONTACTS HEARD: NO` fails for no fault:** no group may be within hearing range of the locked submarine
  on `cx3`/45. Look at the `HIDDEN EVENT` lines: they give each event's distance from the main submarine. Calls are
  tracked down to 20 dB below the quietest background and a call needs about 3 dB of contrast; a vanilla creature
  call range of a few tens of metres, times the hearing factor, gives a few hundred metres at most, less behind rock. If
  every distance is above that, the assertion needs a nearer level or a `sub_position`; I did not weaken it.
- Not in the command: the report cannot say whether a call was made while the event "should" have been silent beyond
  these state checks.

### Hand-over (a member the game switches on stops getting made-up calls)

BaroRemote 0.8.0 has `round_start` `sub_position` (with `lock_sub`, no level data needed), `character_order` `teleport`
(to a world position) and `interact` (a character selects an item), and `events_list` (an event's spawn data). All of
them need a world position that only a run can tell (the spot of an event on `cx3`/45), and a scenario file has no way to
carry a value from one step to a later argument except entity ids. A scenario for the hand-over would need new machinery,
which the repair forbids. The hand check for the coordinator:

1. Start the round as in the scenario (`round_start`, sandbox, `cx3`, difficulty 45, Dugong, `lock_sub`, one captain)
   and call `events_list`; pick a cave event with a spot and note it (x, y, world units).
2. `round_end`, then `round_start` again with the same seed and difficulty and `"sub_position": {"x": X, "y": Y + 6000}`
   (60 m above the spot; the cave distance is 80 m), `lock_sub`. The spot is then inside the event's spawn distance.
3. Call `console_exec bloat_sonarexpanded_hearingcalls drive` every few seconds and then `bloat_sonarexpanded_hearingcalls`.
   Expect: the `HIDDEN EVENT` line of that event shows `members hidden now` falling to 0 as the game switches them on
   (about the stagger delay), `Hidden creatures with a spot right now` drops by their number, and the event's `calls in
   the window` stops growing. After 30 s the event is gone from the lines (no more hidden calls in the window), while
   `HIDDEN CALLS FAR FROM THEIR SPOT` and `FROM SWITCHED-OFF OR FINISHED EVENTS` stay 0.
   Also, on a level with an abyss event: see whether its `HIDDEN EVENT` line shows calls and the abyss contact shows, and how far it is heard (owner decision, S6). The enabled creatures show up in
   the game's own calls (`from the game`) and as ordinary contacts. Whether the game wakes the group when the sub is that
   close depends on line of sight rules for wreck and beacon spots; a cave spot has none.

If the coordinator prefers, `character_order` `interact` on the nav terminal with `control: "first"` might open the panel
so `drive` is not needed; I did not try it and the scenario does not rely on it.

### S2: singleplayer only

README, DESIGN D38, PLAN and the comments now say: the rule works in singleplayer only. Hearing is client code; a dedicated
server never runs it; the host of a hosted game is a multiplayer client whose event manager creates no events
(`EventManager.cs` 163), like every other client. Corrected above where this file said servers or hosting.

### S3 and S4: round state

`HearingModel.ClearRound()` (new, static) clears `HiddenGroups`, `SyntheticCalls.nextCall`, `SoundEvents` (which holds
events and hulls) and the command's driven terminal and heard set. `PluginClient.cs` registers it on
`PluginRoundStartedDelegate` and `PluginRoundEndedDelegate` through `Services.Hooks` (the delegates are in namespace
`Barotrauma`, `HookDelegates.cs` at the commit; the same registration is used by CrewExpanded and BaroRemote) and
deregisters both in `DisposeProjectSpecific`, which also calls it. A terminal's own `HearingModel.Clear` (level change)
now clears only that terminal's contacts, sweeps and noise, no longer the shared state, so a second terminal's first
update cannot silence made-up calls. BaroRemote notes that leaving a round through the main menu does not fire the end hook;
then the start hook of the next round and the terminal's level check do the clearing, and nothing reads the old state in
between (the spot list is rebuilt from live events every pass and `Level.Loaded` null empties it).

### S5

`SoundEvents.CountRecent` reuses its two sets (no allocation per frame in the overlay). `HiddenGroups.Spots` is now a
read-only struct view with `Count` and a struct enumerator (no mutable dictionary, no boxing). The PLAN and this file say
`activeEvents` holds every event of an opened set, not only events started by a mission or script.

Added to "not verified": whether, on `cx3`/45 with the submarine locked, the sets that hold cave, wreck or ruin events open
in the first frames of a singleplayer client round (the reviewer saw it on a dedicated server only; `selectedEvents`
holds the events whatever the set state, so the rule does not depend on it, but the claim that they have a spot from the
first frame does); and the real hearing distance of deep groups (rock, depth, the call's range). The first is verified in the coordinator's client run, see below; the second only partly (a contact at 853 m through rock).

### S6: abyss groups, decided by the owner

**Decided 2026-12-11 (owner: "Yes, hear them"): abyss and abyss-cave groups are heard from their spot while hidden, also while no player submarine is below Y 0; the behaviour as built stays (D38 in `DESIGN.md`).** The question was this:

Abyss and abyss-cave events have a spot from the start, but their creatures only appear once a submarine is below Y 0
(`MonsterEvent.cs` 633-646), so by this rule they call from the deep for the whole round. I changed nothing. The owner has to
decide whether they should be heard. The reviewer's option: skip those events (`SpawnPosType` abyss or abyss cave) while no
player submarine is below Y 0, mirroring the game's own condition.

### What the coordinator runs in the client, and what to expect

Same as before: singleplayer game client, BaroRemote 0.8.0 and Sonar Expanded 0.2.0 enabled, code-mod warning approved;
`scenario_start` with `mods/SonarExpanded/tests/client/hidden_groups_heard.json`, then `scenario_status` with `"wait": 50`
until `finished`; time scale 16 is fine. Expected: passed, and in the log near the end the lines above with
`HIDDEN CALLS: YES`, `FAR FROM THEIR SPOT: 0.`, `FROM SWITCHED-OFF OR FINISHED EVENTS: 0.`, `HIDDEN CONTACTS HEARD: YES`, and one
`HIDDEN EVENT` line per event that called. Then the hand check above. Read the `HIDDEN EVENT` distances if the heard
assertion fails.

## Coordinator's check (2026-12-11)

- **Paths and rules.** Every changed file is inside the unit's allowed paths; no machine path or personal detail in the
  diff.
- **Independent review** (Opus, read only, of `f51ee9c`): "Merge: yes, after the listed repairs"; the repairs S1 to S6 are
  in `3eb5669`, the owner's abyss decision in `a69cc76`.
- **Compile.** I built `3eb5669` on all six targets in Debug and Release: 0 warnings, 0 errors.
- **Client run** of `a69cc76`: singleplayer game client 1.15.38.1 on Windows, Debug build deployed by me, mods BaroRemote
  0.8.0 and Sonar Expanded 0.2.0 only, `logs_tail` with `min_level=error` empty after loading, after the scenario and at
  the end.
  - `tests/client/hidden_groups_heard.json` at time scale 16: **passed**, all 8 assertions, 0 logged errors. Report at the
    end: 59 made-up calls for hidden creatures from 14 events and 20 creatures in 30 s, 34 hidden creatures with a spot,
    0 far from their spot, 0 from switched-off or finished events, hidden contacts on the driven terminal 4 held and 2
    heard at some drive. The events were cave, wreck, ruin, beacon station and one abyss event (an Endworm, 1020 m from
    the submarine). So the precondition holds in the client: on `cx3`/45 with the submarine locked the place-bound sets
    are open and have their spots from the first seconds.
  - **The real panel path** (not covered by the scenario): a second round by hand with `control: "first"`;
    `character_order` `interact` on the nav terminal opens its panel for the player character, so the panel drives the
    hearing. With `bloat_sonarexpanded_hearingdebug` on, the display showed 4 to 9 contacts, hidden groups at their spots
    (cave Tigerthresher 163 m, beacon Husk 338 m, cave Crawlerhusk 388 m, wreck Mudraptor 533 m, abyss Endworm 853 m,
    ruin Fractalguardian 1019 m), none at the level's corner, update cost 0.05 to 0.09 ms.
  - **Hand-over:** the player character (god mode) was teleported onto the cave Tigerthresher spot. Two seconds later the
    event had 0 members hidden, the count of hidden creatures with a spot fell from 37 to 33, the event's calls in the
    window stopped growing and its line was gone after about 10 s; calls from the game rose from 0 to 17 in 30 s. Far
    from spot and switched-off stayed 0. Back at the panel the woken creatures showed as ordinary contacts with their own
    calls (two Tigerthreshers at 140 and 165 m, a Mantis), with no second contact at the spot.
  - **An event the game switches off:** the character was teleported onto the beacon station spot (line of sight). The
    three beacon events' members left the hidden count (33 to 30), no new call was made for them, their old calls aged out
    of the window after about 12 s, and the switched-off line read 3 during that time and 0 afterwards (the known late
    count of calls made before the switch-off). At the panel the beacon contact was gone.
  - **Abyss:** the abyss Endworm calls from its spot from the start of the round and shows as a contact at 853 m (second
    round) with the submarine locked at the start, with rock in between (the debug line read "rock 24").
- **Not checked:** what a player hears and sees on the waterfall. Most hidden contacts read "contrast 0.0 dB" at these
  distances and I saw no clear trace on the waterfall; whether the calls are loud enough to notice is the existing
  model's tuning and needs the owner's ears. The damping inside a wreck or ruin was not looked at separately.
  Multiplayer was not run (the rule finds nothing there by design). The round-end hook in a round left through the main
  menu was not checked; rounds ended through BaroRemote left no error.
- **A possible follow-up:** since `character_order` `interact` opens the panel with `control: "first"`, the scenario could
  cover the real panel path instead of the `drive` argument.
- The game was closed afterwards, the owner's mod list restored and the earlier local Sonar Expanded build put back.
  Nothing pushed.
