# Steam Workshop description (draft)

Paste the block below into the Workshop item's description (Steam uses BBCode). Not published yet: publish only after
the in-game tests in [PLAN.md](PLAN.md) section 7 pass, from `Publish/CrewExpanded` (Release build, all platforms).

```text
[h1]Crew Expanded[/h1]
Smarter bots for in-sub logistics. Crew Expanded rewrites vanilla's [b]Load Items[/b] order and lets idle crew keep the sub stocked on their own.

[h2]Load Items, rewritten[/h2]
[list]
[*][b]New option "Restock everything"[/b]: batteries, oxygen and ammo in one order. Translated for every language the game ships with.
[*][b]Refillers and chargers[/b]: bots bring used tanks and cells from storage into free slots. No more tanks pulled out of stored diving suits.
[*][b]Stored diving suits and masks[/b]: a low or missing tank gets replaced with a fuller one; the old one goes to a refiller.
[*][b]Stored devices[/b] (flashlights, scooters, sonars, ...): the same with battery cells.
[*][b]No dropped tanks or cells[/b]: bots only head for containers with a free slot they have claimed, and pick another one if it fills up.
[*][b]No double work[/b]: two bots never work on the same target or carry the same tank or cell.
[*][b]Docked at an outpost[/b]: ordered bots in the station walk over to the sub and restock it. Nothing is taken from the station or carried into it.
[*]Turret ammo works as in vanilla.
[/list]

[h2]Idle bots restock on their own[/h2]
Assistants with nothing better to do restock everything by themselves, below orders, emergencies and repairs. If you have no assistant (or yours is down), any idle bot steps in. Not at outposts. All of this can be changed in the mod settings.

[h2]Settings[/h2]
Autonomous restocking, preferred jobs, fallback to other jobs, the threshold for stored gear, and switches for diving gear and devices. In multiplayer the server's settings apply.

[h2]Compatibility[/h2]
[list]
[*]This is a [b]C# plugin[/b] (Barotrauma's official plugin system, no LuaCs). Servers cannot send plugins to players: [b]everyone on a server must subscribe[/b].
[*]Overrides vanilla's Load Items order; other mods changing that order conflict.
[*]To go back to vanilla behaviour, disable or unsubscribe the mod. Saves stay loadable; a saved "Restock everything" order runs as vanilla Load Items.
[/list]

[h2]Source[/h2]
Open source (MIT): https://github.com/SaftlerGruppe/BLOAT/tree/main/mods/CrewExpanded
No telemetry, no network calls of its own.
```
