# SonarExpanded scenarios

Automated in-game tests, run with [BaroRemote](../../BaroRemote/README.md). The file format is described in
[BaroRemote's SCENARIOS.md](../../BaroRemote/docs/SCENARIOS.md).

Hearing is client code, so the scenarios here run only in the **singleplayer game client**, not on a dedicated server
(`tools/barotest.sh` starts a server and cannot run them). With the client running, BaroRemote and Sonar Expanded
enabled and the code-mod warning approved: call `scenario_start` with the content of the file, then `scenario_status`
with `"wait": 50` until `state` is `finished`. Time scale 16 is fine.

| Scenario | Checks |
| --- | --- |
| `client/hidden_groups_heard.json` | Creatures a monster event holds hidden at a known spot are heard at the spot (level `cx3` at 45, submarine locked). After 60 s, driving the nav terminal's hearing update by command every 2 s, the report shows made-up calls for hidden creatures from at least one event, none far from their event's spot, none from a switched-off or finished event, and at least one hidden creature heard by the terminal. Hearing only runs while a terminal's panel is open, so the scenario uses `bloat_sonarexpanded_hearingcalls drive` instead of a panel |
| `client/waterfall_truth.json` | The negative case of issue 52: the submarine at its start position on `cx3` at 45, nothing spawned, the player's character at the helm with the nav terminal open. Every hidden group lies behind rock (Endworm about 750 m, 23 cells), so none is heard, and nothing is named over an empty waterfall (`TRUTH LABEL WITHOUT TRACE: 0.`, counted from what the waterfall drew; `TRUTH JUDGED WITH UNKNOWN ROCK: 0.`) |
| `client/hidden_group_shows.json` | Both positive cases of issue 52, with the submarine locked at (62000, 16000), 87 m above the wreck: an awake Mudraptor_veteran of a path event pack, and the nearest hidden Tigerthresher of the wreck (clear water, heard and named only while its call shows; D38's positive case). Each must show on the waterfall, be marked on the display and be named in the corner, with no label without a trace. The assertions on the `TRUTH SOURCE` lines cannot name the species: check the report |
