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
| `client/waterfall_truth.json` | What the sonar marks and names is what the waterfall shows (issue 52). The player's character opens the nav terminal for real, so the panel drives the hearing and the waterfall. The abyss creature behind rock is never judged heard and nothing is named over an empty waterfall (`TRUTH LABEL WITHOUT TRACE: 0.`, counted from what the waterfall drew); a Hammerhead spawned in open water above the submarine is drawn, marked and named (`TRUTH SHOWN, MARKED AND LABELLED: YES`). The teleport position (the helm) and the spawn position are values to confirm in a client round: move the creature if it is not in clear water |
| `client/hidden_group_shows.json` | A hidden wreck group in clear water shows, is marked and is named only while its call shows (issue 52, D38's positive case; pins the corner-text half of the fix). The submarine is moved with `sub_position` and the character put at its helm: both are placeholders the coordinator finds in a client round (see the description) |
