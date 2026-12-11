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
