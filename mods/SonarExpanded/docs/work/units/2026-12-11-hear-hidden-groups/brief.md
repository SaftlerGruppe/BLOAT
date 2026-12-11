# Sonar Expanded: hear creatures that an event holds hidden at a known spot

Type: behaviour change (client code of Sonar Expanded)
Agent: builder (Sonnet)
Area: `mods/SonarExpanded/`
Allowed paths: `mods/SonarExpanded/ClientProject/ClientSource/Hearing/`,
`mods/SonarExpanded/ClientProject/ClientSource/PluginClient.cs` (to register a debug command),
`mods/SonarExpanded/ClientProject/ClientProject.projitems` or the client project files only if the build needs it,
`mods/SonarExpanded/ContentPackageBuilder/filelist.xml` (version), `mods/SonarExpanded/README.md`,
`mods/SonarExpanded/docs/DESIGN.md` and `docs/PLAN.md` (one decision row and one notes section, see task 6),
`mods/SonarExpanded/tests/` (new),
`mods/SonarExpanded/docs/work/units/2026-12-11-hear-hidden-groups/result.md`
Start point: `main` at the commit below this brief
Branch: `sonarexpanded/hear-hidden-groups`

## Goal

Decided by the owner on 2026-12-11: the hydrophones of Sonar Expanded also hear creatures that the game already
holds for a place but has not put into the level yet. Today they hear creatures the game runs, and creatures the game
has frozen far from the players (made-up calls, `HearingModel.SyntheticCalls`). They do not hear a group that waits
hidden in its cave, wreck or ruin until somebody comes within 30 to 80 m.

The rule to build: **a living creature that a monster event holds hidden, while that event has a spot, is heard at
that spot**, with the same made-up calls as a frozen creature. The rule reads only the game's own state. It names
no mod and no species, and it works with any creature mod.

Why here: the mod Creatures Expanded of this repository plans where groups are, and will write the planned spot of
further groups into the event's own field. With this rule Sonar Expanded hears those too, and neither mod knows the
other. The owner expects the two to run together, but neither may check for or depend on the other.

## Background (read in the game source of 1.15.38.1 by two diagnosis agents; verify what you build on)

Game source: public repository `FakeFishGames/Barotrauma`, commit `de22774ea7`. `ME` = `MonsterEvent.cs`, `EM` =
`EventManager.cs`, `C` = `Character.cs` (shared source). The start prompt says where local copies are.

- All monster events of a round are created in the first `EventManager.Update`. Each creates its creatures hidden:
  `DisabledByEvent = true`, which keeps a creature out of `Character.CharacterList` (`EM` 894-903; `ME` 183-229;
  `C` 107-131). A hidden creature sits at position zero (`ME` 212): its `WorldPosition` is not where it will appear.
- An event that is due searches for its spot once (`ME` 494-512): `SpawnPos` is then set and `SpawnPending` is
  true. Cave, wreck, ruin and beacon events of sets that are open at round start have their spot from the first
  frame. An event that finds no spot is switched off (`disallowed`, private; `SpawnPos` stays null).
- The game switches the group on when a player submarine or a player character comes within the event's spawn
  distance of the spot (cave 80 m, ruin 50 m, wreck and beacon 30 m by default; `ME` 524-646). Each member is then
  enabled and positioned with scatter, one after another with a delay (`ME` 648-746). From that moment the member
  is in the character list and enabled.
- The game can switch an event off after it has a spot: a player character who sees a wreck or beacon spot from
  within the spawn distance (`ME` 563-595). Then `disallowed` is true while `SpawnPos` is still set, and the
  creatures never appear. Such a group must not be heard.
- `Monsters`, `SpawnPos` and `SpawnPending` of a monster event are public (`ME` 79-81); `EventManager.ActiveEvents`
  is public (`EM` 124). Sonar Expanded already builds against the publicized game assembly, so `disallowed` and
  other private members can be read without reflection.
- Character sounds are created in the client constructor of a character, so a hidden creature has its sound list.
  This was read, not run.
- The events exist only where the game simulates the round: in singleplayer, and on a server. A multiplayer
  client has no monster events. There this rule finds nothing, which is accepted: multiplayer is covered later by
  an optional client part of Creatures Expanded.
- Sonar Expanded today (`Hearing/HearingModel.cs`, `SyntheticCalls`): for every character in the character list
  that is not enabled, not removed, not dead, has an `EnemyAIController` and a `SoundInterval` above 0, one call per
  interval from its own sound list, placed at `character.WorldPosition`. Other code reads `Submarine`,
  `CurrentHull` and `Mass` of the source of a call.

## Task

1. **The rule.** Extend the made-up calls to hidden members of monster events: for every monster event of the
   round that has a spot (`SpawnPos` set) and is not switched off, every member that is still hidden
   (`DisabledByEvent`), not dead and not removed, and that would get made-up calls if it were frozen (same
   conditions on controller, `SoundInterval` and sound list), calls with the same rhythm and choice as a frozen
   creature. Decide from the code which events to look at (all events of the event manager, not only the active
   ones: a mod may set a spot on an event whose set has not opened) and say in the result what you chose and why.
2. **The position.** The call comes from the event's spot, never from the hidden creature's own position, unless
   that position is plainly a real one (a mod may move a hidden creature: treat a position farther than a few
   metres from zero as real; say in the result how you decided it). So that a group does not sound like one point,
   spread the members around the spot by a small fixed offset per member (the same for the whole round, within
   the event's own scatter distance or a few metres if it has none). Everything in Sonar Expanded that reads the
   position or surroundings of a call's source must use the call's position for these calls and must not read
   stale members of the hidden creature (`Submarine`, `CurrentHull`): find those places and handle them. A spot
   inside a wreck or ruin should be damped like a creature inside it, if the existing code can tell that from a
   position; if not, say so in the result and treat the spot as open water.
3. **The hand-over.** When the game switches a member on, its made-up calls stop at once and the creature is heard
   by the existing code. When a member dies, is removed, or its event is switched off or loses its spot, its calls
   stop. Nothing is left in a dictionary after a round ends.
4. **Cost.** No per-frame allocation, and the list of events and members is not walked more often than the
   existing frozen-creature pass runs. Say what the pass costs with the creatures of a busy level (count them).
5. **A way to see it, and a scenario.** Sonar Expanded has no test folder yet. Add a debug console command (in the
   style of the command `PluginClient.cs` already registers) that prints, for the last 30 seconds: the number of
   calls recorded from the game, made-up calls for frozen creatures, and made-up calls for hidden creatures, and
   for the hidden ones the number of events and creatures they came from. Then write a scenario for the
   **singleplayer game client** in `mods/SonarExpanded/tests/client/` (format:
   `mods/BaroRemote/docs/SCENARIOS.md`; examples of client scenarios: `mods/CreaturesExpanded/tests/client/` on the
   branch `creaturesexpanded/m0-skeleton`, which the start prompt points to): a sandbox round on level seed `cx3`
   at difficulty 45 with the submarine locked, which has cave, wreck and ruin groups hidden with a spot from the
   first frame; after 60 seconds the command reports hidden-creature calls above 0, and 0 calls from creatures of
   events without a spot. It must fail without the change. Hearing is client code and you cannot start the game
   client: **the coordinator runs this scenario**. Make it as sure to work as you can by reading BaroRemote's
   documentation, and say exactly what the coordinator has to run and what output to expect. If a sound source
   has to be near a hydrophone or a sonar has to be in passive mode for calls to be recorded at all, say so and
   set it up in the scenario.
6. **Documents and version.** `docs/DESIGN.md`: one new decision row after the last one, in the style of the table
   (owner, 2026-12-11: hidden groups with a spot are heard at the spot; reads only the game's events; works alone
   and with any mod). `docs/PLAN.md`: a short notes section for this unit under the milestones, and a correction
   where section 7 says what cannot be heard. `README.md`: one sentence where it describes what the hydrophones
   hear. Raise `modversion` by a minor step.

Not in scope: any change outside the allowed paths; multiplayer clients; familiarity or recognition rules (if the
new calls change what the crew learns, say how, and change nothing); how the calls sound.

## Rules of the role

- Stay inside the allowed paths. A change elsewhere is a new unit: write one line in the report.
- No species name, no mod name and no check for another mod anywhere in the code.
- Only the official plugin API and the publicized assembly. No reflection, no new Harmony patch unless a stop rule
  has been answered.
- AGENTS.md at the repository root binds you (sections 1, 2, 3 and 5 fully; section 6 as far as a client mod
  allows).
- **You start no game, no server and no test run.** Another agent is using the game folder. You compile, and the
  coordinator runs the game. Do not deploy into the game's `LocalMods`.
- Commit small and often on your branch. Do not push. Do not open a pull request. End each commit message with the
  attribution line that the start prompt gives.
- An older problem that you find: do not repair it. Write one line: what, where, the evidence.
- No machine path, user name or other personal detail in any committed file: the repository is public.

## Runs

- Compile all six targets in Debug and in Release with the deploy folder pointed at the scratch folder the start
  prompt names: 0 warnings, 0 errors.
- Nothing else. Say plainly in the result that nothing was run in the game.

## Stop rules

Stop and report, with the options and your recommendation first, when:

- The monster events or their members cannot be read on the client build in singleplayer without reflection.
- A hidden creature has no sound list, or the existing call code cannot work with a source that is not in the
  character list, without changes outside the allowed paths.
- The rule would need a Harmony patch.
- A design question with more than one sound answer comes up that this brief does not decide.

## Report

Write `docs/work/units/2026-12-11-hear-hidden-groups/result.md` and give the same in your last message:

- "Done: <outcome>" or "Not ready: <why>". The branch head commit.
- The rule as built, each condition with the game member it reads, marked read or inferred.
- Every place in Sonar Expanded that reads the source of a call, and what you did there.
- The command's texts, and the scenario: what the coordinator runs, what output pins the change.
- What changes for a player who runs Sonar Expanded without any other mod.
- Older problems shown, one line each.
- Not done, and not verified (everything in the game is not verified).
