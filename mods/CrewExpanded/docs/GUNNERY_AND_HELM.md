# CrewExpanded — Gunnery and Helm

Status: **implemented and tested 2026-12-09** (version 1.11.0). Two small additions to vanilla orders, not new orders:
bots on *Operate Weapons* change turrets by themselves, and a bot on *Steer* docks at the outpost it navigated to.
Target game version **1.15.34.1**.

Both came out of watching bot-only trips with [BaroRemote](../../BaroRemote/README.md): a gunner sat at the turret it
was ordered to while creatures tore at the other side of the hull, and a trip that reached its destination ended with
the sub circling below the outpost until someone docked it by hand.

Sources: the game source (`FakeFishGames/Barotrauma`, `master`, matching 1.15.34.1). Paths are relative to
`Barotrauma/BarotraumaShared/SharedSource/` unless stated otherwise.

## What vanilla does

- **Operate Weapons** names one turret. `Items/Components/Turret.cs` `CrewAIOperate` looks for targets inside that
  turret's range and arc only, and returns without doing anything when there are none. Nothing ever moves the bot to
  another turret; the player gives the order again. (NPC ships have their own logic for this,
  `ShipIssueWorkerOperateWeapons`, which the players' crew doesn't use.)
- **Steer** with *navigate to destination* follows the autopilot's path to the level's end.
  `Items/Components/Machines/Steering.cs` `CrewAIOperate` can **undock** (it sends `toggle_docking` whenever a port is
  docked), but never docks. Finding a port pair and the *Dock* button are client interface code
  (`BarotraumaClient/.../Steering.cs`), so a bot has no use of them.

## How the additions work

Neither takes an order over. Vanilla's objective keeps doing the work (walking to the periscope, loading, charging,
aiming; holding the helm); the mod only changes **what the order says**, the way a player would:

- the gunner gets the same Operate Weapons order on another turret,
- the pilot's *navigate* becomes *maintain position*, at a position the mod names.

So the crew list always shows what the bot is doing, a new order from a player simply replaces ours, and there is no
objective of the mod's to clean up. Both run from the plugin's post-update hook (`TurretSwitching.Update`,
`DockingPilot.Update`), on the server or in singleplayer only, and only for the players' bots.

## Gunnery

- **G1 Who.** A living, conscious bot of the players' team whose **top** order is Operate Weapons on a turret.
- **G2 When to leave.** The bot's turret has had nothing alive in reach for *Leave a turret after* (2 s), **and**
  another usable turret has more to shoot at: a creature beats an ice spire, a spire beats nothing. "In reach" follows vanilla's own choice of targets, so a turret the bot is sent
  to is one vanilla's objective then fires: a living, active creature with a turret priority above zero, outside every
  hull, not on the bot's side, not handcuffed, inside the turret's range and arc; or an ice spire inside range and arc
  that is close (10 m) or where the sub is heading. Slow turrets (tag `slowturret`) use their own priorities.
- **G3 Which turret.** The usable turret with the most to shoot at (creatures by priority and distance, as vanilla
  picks its target; a spire only when no usable turret has a creature in reach). **Usable** means: on the bot's sub or one docked to it, working, not self-operating, with a
  periscope the order can use, and with nobody else at that periscope or ordered to that turret. A gunner never takes a
  turret from a player or from another gunner.
- **G4 Staying.** After a change the bot stays at least 8 s, so a creature circling the sub doesn't keep it walking.
- **G5 Going back.** The turret the order was given on is the bot's **post**. Once no usable turret has had anything in
  reach for *Return to the ordered turret after* (20 s), the bot goes back to it. If the post is gone or taken, the
  turret the bot is at becomes its post. An Operate Weapons order from anyone else (a player, a tool) makes the turret
  it names the post, also when that is the turret the bot had changed to by itself (the mod tells such an order from
  its own by the objective the game builds for every order given).
- **G6 Telling the players.** When it changes turrets the bot says vanilla's own line for taking an order by itself.
  On a server the order is sent to the clients with the bot as its speaker, so their crew lists show the new turret
  (the game sends an order only when it has a speaker). Going back to the post is silent.
- **Off** (*Switch turrets*): gunners stay at their turret, as in the unmodded game. Switched off while a gunner is
  away from its post, the gunner goes back to it at once (if the post is still usable).

Not covered: enemies **inside** another submarine (vanilla decides those with rules about outposts and enemy subs that
are not repeated here), and targets that are items. The gunner then stays where it is, as in vanilla.

## Helm

- **H1 Who.** A bot of the players' team at the navigation terminal whose top order is Steer with *navigate to
  destination* (the outpost at the level's end) or *navigate back* (the one at its start), with the autopilot under
  way.
- **H2 When.** The sub is within *Start the approach within* (150 m) of the point below the outpost's port, the sub's
  port is below the outpost's, and all four corners of the sub have open water to that point (vanilla's
  `Steering.CanSeePosition`). Until then vanilla's route is left alone: "maintain position" steers in a straight line
  and knows no walls.
- **H3 Which ports.** A free hatch of the sub that the terminal's *Dock* button controls (wired to `toggle_docking`)
  and faces up, and the nearest free hatch of the outpost that faces down. Side ports are skipped.
- **H4 The approach.** The bot's order becomes **Steer: maintain position**. It has to: a bot on a *navigate* order
  undocks whatever is docked, every frame. The position to hold is first 6 m below where the sub has to be for the
  ports to meet (vanilla's `DockingPort.GetSubPositionForDockingFromBelow`); once the sub is straight under the port
  (within half the port's own tolerance) it is that position itself. Pushed aside by more than twice the tolerance, the
  sub goes down and lines up again.
- **H5 Docking.** When the ports are within the port's own tolerance, the bot sends what the terminal's *Dock* button
  sends, with itself as the sender. Without a sender the game treats the signal as wiring and asks the players before
  it docks with an outpost.
- **H6 Giving up.** A new order, the autopilot changed at the terminal, the pilot dead or away from the terminal for
  30 s, or *Give up an approach after* (300 s) without docking end the approach. On the time limit the bot says so and
  holds position; the order stays *maintain position*.
- **H7 Off** (*Dock at the destination*): nothing changes, the autopilot circles at the level's end as in vanilla.
  Switched off during an approach, the approach ends: the bot gets its *navigate* order back and the autopilot is set
  to its route again. A sub that has already docked stays docked.
- **H8 Campaigns.** In a campaign, docking with an outpost leaves the level (`CampaignMode.ShouldLoadNextLocation`);
  a player at the terminal is asked first. That stays the players' decision: with *Dock in campaigns too* off (the
  default) the bot brings the sub into position, says "We're in position below …" and holds there, where the
  terminal's *Dock* button works. Switched on, the bot docks by itself.

One thing to know: for about a second after an order changes, the bot's old objective still runs (the AI picks its
objective on its own clock) and sets the autopilot back to the level's end. The approach re-asserts its position for
the first 3 s; after that a changed autopilot means a player at the terminal, and the approach ends.

## Settings

Under the headings *Operate Weapons* and *Steer* ([SETTINGS.md](SETTINGS.md)): `gunneryswitchturrets`,
`gunneryswitchdelay`, `gunneryreturndelay`; `helmdock`, `helmdockincampaign`, `helmdockrange`, `helmdocktimeout`.

## Tests

- Helm, on a dedicated server and in the game client: `tests/helm_docks_at_destination.json`,
  `tests/helm_approach_starts_in_range.json`, `tests/helm_dock_switched_off.json`,
  `tests/helm_dock_switched_off_midway.json`.
- Gunnery, in the game client only: `tests/client/gunnery_switches_turret.json`,
  `tests/client/gunnery_switch_off.json`. A server without players switches every creature off
  (`Character.UpdateAll`), and neither vanilla's turret code nor G2 counts those, so there is nothing to shoot at on
  the headless test server.
- Gunnery, on a dedicated server: `tests/gunnery_setting_off_returns.json` and
  `tests/gunnery_reorder_at_away_turret.json` check what follows a change of turrets. The change itself is made by the
  test command `bloat_crewexpanded_gunnerswitch`, in place of the creature a server without players can't have.
- Hand runs (2026-12-09, bots only, watched from the free camera): two whole trips on the level `bloatmodded1`, at
  difficulty 0 and 30, ended docked by the captain; see the pull request.

Test commands: `bloat_crewexpanded_gunners` (each watched gunner with its turret and its post),
`bloat_crewexpanded_gunnerswitch [character id] [turret item id]` (makes a gunner change to that turret as if it had
something in reach) and
`bloat_crewexpanded_docking` (approaches under way with phase and port distance, how the last one ended, and for a
pilot that is navigating why no approach has started yet).

## Not done

- **Driving around obstacles.** The route itself is still vanilla's autopilot. On the test level `baroremote` it gets
  stuck circling 1.7 km before the outpost; the docking pilot can't help there, it only takes over at the end.
- **Side ports and docking from above.**
- **A second helm bot** when the pilot dies: the order is the player's to give.
