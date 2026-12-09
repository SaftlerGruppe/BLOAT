# Steam Workshop description

Paste the block below into the Workshop item's description (Steam uses BBCode).
Publish from `Publish/CrewExpanded` (Release build, all platforms).

```text
[h1]Crew Expanded[/h1]
Smarter AI crewmates for submarine logistics, EVA mining and hull maintenance. Crew Expanded rewrites vanilla's [b]Load Items[/b] order, adds [b]Mine Nearby[/b] and [b]Clean Stains[/b] orders, and lets idle crew restock and clean on their own.

[h2]Load Items, rewritten[/h2]
[list]
[*][b]New option "Restock everything"[/b]: batteries, oxygen and ammo in one order. Translated for every language the game ships with.
[*][b]Refillers, chargers & stored gear[/b]: bots carry used tanks and cells into free slots, replace low/missing tanks in stored diving suits and masks, and swap batteries in stored devices (flashlights, scooters, handheld sonars, ...). No more tanks pulled out of stored suits.
[*][b]No dropped items or double work[/b]: bots claim free slots before carrying items and never work on the same target.
[*][b]Docked at an outpost[/b]: ordered bots in the station walk over to the sub and restock it without taking anything from the station.
[*]Turret ammo works as in vanilla.
[/list]

[h2]Mine Nearby[/h2]
[list]
[*][b]New EVA order[/b] with options for [i]Minerals[/i], [i]Plants[/i], or [i]Minerals and plants[/i]. While the sub is stopped or docked, ordered bots suit up, swim out to level walls within range, cut minerals with a plasma cutter (loaded only with oxygen, never welding fuel) or pick plants, and store the haul aboard.
[*][b]Safety first[/b]: bots check suit depth and oxygen for the round trip, skip piezo crystals, and turn back if hurt, threatened by hostiles, low on oxygen, or if the sub starts moving.
[*][b]Clean teamwork[/b]: multiple bots spread across clusters, stagger airlock exits, and bring their haul and cutter back into storage when dismissed.
[/list]

[h2]Clean Stains[/h2]
[list]
[*][b]New Maintenance order[/b]: bots fetch a sprayer, load it with ethanol (never paint), and clean blood, vomit, burn marks and wall grime inside your own sub. Rooms on fire, flooded or with enemies are skipped until safe.
[*][b]Idle cleaning[/b]: idle bots can clean on their own while leaving a configurable ethanol reserve for medicine and fuel.
[/list]

[h2]Gunners and the helm[/h2]
[list]
[*][b]Gunners change turrets[/b]: a bot on [i]Operate Weapons[/i] whose turret can't reach the attacker moves to a free one that can, and goes back to the turret you ordered it to once things are quiet.
[*][b]The bot at the helm docks[/b]: a bot ordered to [i]navigate to destination[/i] brings the sub under the outpost's docking port and docks. In a campaign it lines the sub up and waits for you to press Dock (there is a setting to let it dock by itself).
[/list]

[h2]Idle crew automation & Settings[/h2]
Idle assistants (or any idle bot if no preferred job is available) automatically restock the sub and clean stains below orders, emergencies and repairs. All behaviour — autonomous toggles, preferred jobs, restock thresholds, mining range/oxygen/time limits, and the cleaning ethanol reserve — is configurable in the in-game Mod Settings menu. In multiplayer the server's settings apply.

[h2]Compatibility[/h2]
[list]
[*]This is a [b]C# plugin[/b] (Barotrauma's official plugin system, no LuaCs). Servers cannot send plugins to players: [b]everyone on a server must subscribe[/b].
[*]Overrides vanilla's Load Items order; other mods changing that order conflict.
[*]To go back to vanilla behaviour, disable or unsubscribe the mod. Saves stay loadable; custom orders are cleanly removed on unload.
[/list]

[h2]Source[/h2]
Open source (MIT): https://github.com/SaftlerGruppe/BLOAT/tree/main/mods/CrewExpanded
No telemetry, no network calls of its own.
```
