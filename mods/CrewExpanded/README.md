# Crew Expanded

**Crew Expanded** is an official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that extends AI crewmate capabilities through a modular core library and individual crew order modules.

> Built exclusively with Barotrauma's native XML content system and official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## What It Does

> **Status:** version 1.12.1 (*Deconstruct items* is back under Maintenance, as in the unmodded game, and a bot on Cleanup Items no longer walks on the spot forever after falling through a platform; 1.12.0: Cleanup Items gained the option *All*, and loose items no longer stay on the floor when the steel cabinets are full, tested on a dedicated server; 1.11.1: built for Barotrauma 1.15.38.1: the 1.11.0 build crashed a 1.15.38.1 server, because that update changed `HumanAIController.IsFriendly`; 1.11.0: gunners change turrets by themselves and the bot at the helm docks at the destination: docking is tested on a dedicated server and in singleplayer, turret switching in singleplayer, because a server without players has no active creatures; 1.10.1: a dismissed or changed order no longer leaves an item in the bot's pockets, tested on a dedicated server; 1.10.0: Mine Nearby reaches minerals in caves and cuts through ice that seals a cave off, checked in the real game; 1.9.1 added the full Brazilian Portuguese translation; since 1.9.0 the order menu is grouped: Clean Stains and Sort Storage are options of Cleanup Items, and Recycle and Mine Nearby moved to fitting categories, see [Where the orders are](#where-the-orders-are); every order and option the mod adds has its own icon). The menu and icons were checked in the real game for 1.9.0, the settings page for 1.7.0; the idle modes (1.8.0) are tested on a dedicated server only. The Load Items takeover and autonomous restocking are tested in singleplayer and on a dedicated server. Mine Nearby is tested in singleplayer and on a dedicated server ([docs/MINE_NEARBY.md](docs/MINE_NEARBY.md)). Clean Stains, Deconstruct, Recycle, Loot Bodies and Sort Storage are tested on a dedicated server; checks in the real game are still open ([docs/CLEAN_STAINS.md](docs/CLEAN_STAINS.md), [docs/DECONSTRUCT.md](docs/DECONSTRUCT.md), [docs/RECYCLE.md](docs/RECYCLE.md), [docs/LOOT_BODIES.md](docs/LOOT_BODIES.md), [docs/SORT_STORAGE.md](docs/SORT_STORAGE.md)).

### Where the orders are

Since 1.9.0 the mod's orders sit under the menu category they belong to, and the tidying orders share one entry, so the
order menu stays short:

- **Maintenance:** *Load Items*, and *Cleanup Items* with the options *Loose items* (vanilla's cleanup, plus Loot
  Bodies), *Stains* (Clean Stains), *Storage* (Sort Storage) and *All* (the three, one after another); and
  *Deconstruct items*, where the unmodded game has it (under Operate from 1.9.0 to 1.12.0).
- **Operate:** *Recycle*.
- **Movement:** *Mine Nearby*.

Clean Stains and Sort Storage keep their own (now hidden) orders, so campaigns saved with one still load and run them.
Cleanup Items given without an option, as from an item's context menu, cleans up loose items as before.

A bot can hold only one option of Cleanup Items at a time: the game replaces an order with the same order in another
option. To have one bot do all three, give it *All*. It picks up loose items first, then sorts the storage, then cleans
stains, and says so once when everything is done. Several bots on *All* share the work.

**Loose items always find a place.** The unmodded game puts an item into the storage meant for it, else into a steel
cabinet. With those full it leaves the item on the floor and never tries again. With the mod, ordered bots then use any
other storage with room (medical and supply cabinets, shelves, crates in a crate rack), also pick up items that belong
nowhere in particular, and come back later to what they couldn't store. Storage you restricted to other items, crew
cabinets and mission crates stay off limits. Sort Storage moves such an item to its proper place once that has room.

### Load Items, rewritten

Crew Expanded **replaces the behaviour of vanilla's *Load Items* order**. There is no separate button: the vanilla order, its options and its context menu entries run the mod's logic.

- **New option "Restock everything"** next to vanilla's *Battery cells*, *Oxygen tanks* and *Turret ammo*. It covers all three in one order. Its name is translated for every language the game ships with.
- **Refillers and chargers:** bots carry used tanks and cells lying around or in storage into free slots of oxygen refillers and battery chargers. They never take tanks out of stored diving suits or swap full tanks out of full shelves.
- **Turret and depth charge ammo:** unchanged from vanilla.
- **Docked at an outpost:** ordered bots standing in the station walk over to the sub and restock it there. Nothing is ever taken from the station or carried into it. (Vanilla's bots answer "Negative" there.)
- **Stored diving suits and masks:** when the tank is missing or below the threshold setting, a bot puts in a fuller one and takes the old one to a refiller (or storage, if every refiller is full).
- **Stored devices** (flashlights, scooters, handheld sonars, …): the same with battery cells and chargers.
- **No dropped tanks or cells:** every tank or cell a bot picks up goes to a container with a free slot that the bot has claimed. If that slot is gone on arrival, the bot picks another container; vanilla's own put-away is only the last resort.
- **No collisions:** two bots never work on the same target, or carry the same tank or cell. (Ammo uses vanilla's handling, see above.)

### Mine Nearby

A new order in the crew order menu, under Movement: **Mine Nearby**, with the options *Minerals*, *Plants* and *Minerals and plants*. Ordered bots swim out, collect what's attached to the level walls near the sub, bring it back and put it into storage, trip after trip until dismissed.

- **Plants** are picked by hand. **Minerals** are cut free with a plasma cutter, which the bot fetches from storage along with an oxygen tank for it. Bots only ever load oxygen tanks into a cutter, never welding fuel (it explodes), and swap out whatever else is in it. Without a cutter, a bot ordered *Minerals and plants* collects plants only and says so.
- **Caves:** a bot reaches resources in a cave too. If an ice chunk seals the cave off, it cuts through the ice with its plasma cutter first; without a cutter, it leaves that cave alone.
- **Only while the sub is stopped** (or docked), and only within the *Search range* setting, measured from the sub. Piezo crystals are never touched.
- **Suit and oxygen:** bots put on a diving suit before heading out and swap in a fuller tank when the trip needs one. A bot only goes for a resource its tank covers there and back, and turns back as soon as the swim home needs what's left (never later than the *Turn back at oxygen* setting). Resources deeper than the suit can take are skipped.
- **Turning back:** when hurt (below the *Minimum health* setting, 75 %), when something hostile comes within 15 m (advanced setting), when the sub starts moving, when the pockets are full, and after the *Longest trip* setting. Bots don't head out while something hostile is near the sub.
- **Several bots:** no two bots work on the same resource, they spread over different clusters, and they leave a few seconds apart so they don't crowd the airlock.
- **Dismissed mid-trip:** the bot swims home and puts what it collected, and the cutter it fetched, back into storage. Nothing is dropped outside.
- Bots say why they're waiting (nothing in range, sub moving, low oxygen, …), at most once a minute. These lines and the order's name are in English only.

### Clean Stains

In the crew order menu as the *Stains* option of **Cleanup Items** (Maintenance): **Clean Stains**. Ordered bots take a sprayer, load it with ethanol and clean blood, vomit, burn marks and every other stain off the walls of their own sub, one after another. Spraying a spot also removes wall grime there, as it does for players. Its *Loose items* option (loose items off the floor) is vanilla's cleanup, as before.

- **Sprayer and ethanol:** the bot fetches a sprayer from storage and loads the emptiest ethanol bottle that has something left. Paint in the sprayer is taken out first; bots never paint.
- **Own sub only** (and subs docked to it), never outposts, wrecks or beacons. Rooms on fire, flooded or with enemies in them are left until they're safe.
- **Several bots:** no two bots clean the same stain.
- **Done or dismissed:** the sprayer goes back into storage.
- Without a sprayer or ethanol aboard, an ordered bot says so, at most once a minute. These lines and the order's name are in English only.

Idle bots clean on their own too, at a lower priority than idle restocking (see below), with their own settings. They stay silent, and they leave a reserve of ethanol in the sub for medicine and fuel (*Ethanol reserve for idle cleaning*). The order ignores the reserve.

### Deconstruct items, overhauled

Vanilla's **Deconstruct** order (the same button), taken over like Load Items. Ordered bots still put the items marked for deconstruction into a deconstructor, and now they also **carry the output into storage** in the sub, so nothing piles up in the output slots and nothing spills onto the floor.

- **Several items per trip:** a bot gathers as many marked items as the deconstructor's input takes (and its output can hold the results of), carries them over in one go, feeds them all and starts it. When the deconstructor is done, the bot takes the whole output at once. It uses free pockets, then free hands, and leaves what it already holds where it is; only a bot with no free pocket or hand at all falls back to vanilla's one item at a time.
- **Output first:** the output goes to storage before more is fed, and a running deconstructor is emptied early only when it would otherwise spill. Each item goes to the best storage for it, as with Load Items.
- **Linked to a fabricator:** the output stays in the deconstructor, where the fabricator can use it. Bots only store enough of it to make room when the next deconstruction would otherwise spill, the biggest stack first.
- **Linked to a cabinet:** vanilla already moves the output there; bots only store what's left over.
- **Several bots:** no two bots feed the same item or collect the same output.
- **Dismissed:** what the bot carries goes into storage, marked items too (they stay marked).
- On order; idle bots only deconstruct the marked items when its idle mode is switched on (off by default). Without a deconstructor, the bot says so as in vanilla; when the work is done, it says so once.

### Recycle

A new **Recycle** order (Operate): bots refill empty ammo boxes, fuel tanks and the like at the fabricator with its recycle recipes, as a player would, and put the results into storage, where Load Items finds them.

- **Options:** *Ammo* (turret ammo boxes, railgun shells, defense bot ammo and handheld magazines), *Tool fuel* (welding and incendium fuel tanks), *All* (also oxygenite tanks and fuel rods, which use valuable ingredients).
- **Same kind back:** an empty coilgun box becomes a coilgun box again; ammo box recipes would take any empty box.
- **Where empties come from:** storage, the floor, and tools lying in storage (a welding tool's empty fuel tank). Never someone's hands or a turret's loader (that's Load Items' job). A tank taken out of a tool goes back into that tool once refilled.
- **The fabricator is vanilla's:** the bot puts the empty item and the ingredients into the input and starts it with the same game call as the player's button, so time, skill, quality, skill gain, power and multiplayer sync are vanilla's. A low-skill bot is slower, as a player would be. The fabricator needs power.
- **Ingredients** come from storage and the floor; when the bot uses the last of something aboard (e.g. the last ethanol), it says so. It never takes anything from someone's hands.
- **Never in the way:** a fabricator someone has open is skipped; a bot that finds someone at the screen mid-job waits for them before it loads or starts anything. No two bots use the same item or fabricator.
- **Nothing to do:** the bot says why (nothing to refill, what's missing, no fabricator, no power), at most every half minute, and waits.
- **Dismissed:** what the bot carries goes into storage; what's already in the fabricator's input stays there.
- **Interrupted** (a fire, a leak, another order): the bot puts away what it held and starts over later; a refilled item left in a fabricator meanwhile is collected and stored.
- On order; it uses up materials, so idle bots only recycle when its idle mode is switched on (off by default), and never use the last of an ingredient.

### Sort Storage

In the crew order menu as the *Storage* option of **Cleanup Items** (Maintenance): **Sort Storage**. Ordered bots move stored items into the containers they belong in, one at a time, until every item is in the best container that has room for it: a bandage from a supply cabinet into the medical cabinet, a welding fuel tank from the medical cabinet into the engineering cabinet, bought items out of the crates in the crate rack.

- **Strict upgrades only:** an item moves only to a container that suits it strictly better (a container a player restricted to it, then its primary container, its secondary one, plain storage). Nothing moves back and forth, and the order always finishes. If the primary container is full, the item goes to a secondary one or stays where it is.
- **Pockets first:** the bot first puts away what it carries but doesn't need. It keeps its worn gear, ID card and headset, its job's items, any weapon in its hands, and anything with no better place to go. It never touches another character's inventory.
- **Crates:** crates standing in a crate rack are unpacked; the empty crates stay. Loose crates and items on the floor are left to vanilla's *Cleanup Items*.
- **Left alone:** personal lockers (containers tagged *crewcab*), items inside other items (tanks in suits, cells in tools: that's Load Items' job), machines, secure and sealed crates, and wired or stolen items.
- **Several bots:** no two bots move the same item or head for the same free slot.
- When nothing is left to move, the bot says so once and waits, checking again every 30 seconds. **Dismissed:** what it carries goes into storage.
- Every order of this mod stores things the same way, so Sort Storage never moves what Load Items, Mine Nearby or Deconstruct put away. They never use personal lockers either.

### Operate Weapons: gunners change turrets

Vanilla's **Operate Weapons** names one turret, and the bot stays there even while something chews on the other side of the hull. With the mod the gunner looks after the whole boat:

- When nothing is in reach of its turret but something is in reach of another free one, the gunner goes there and says so. The crew list shows the turret it is at.
- It never takes a turret a player or another gunner is at or ordered to, stays at least a few seconds where it went, and prefers creatures to ice spires.
- Once things are quiet it goes back to the turret you ordered it to.

The order stays vanilla's: loading, charging and aiming work as before. Rules and limits: [docs/GUNNERY_AND_HELM.md](docs/GUNNERY_AND_HELM.md).

### Steer: the bot docks at the destination

Vanilla's autopilot drives to the level's end and then circles below the outpost until a player docks by hand. With the mod, a bot ordered to **Steer** with *navigate to destination* (or *navigate back*) finishes the trip:

- Near the outpost, with open water to its docking port, the bot's order becomes *maintain position*: it brings the sub under the port, rises and docks.
- **In a campaign** docking leaves the level, so by default the bot only brings the sub into position, tells you, and waits for you to press *Dock*. There is a setting to let it dock by itself.
- Only for a docking hatch on top of the sub that the navigation terminal's *Dock* button controls, which is how vanilla's subs are built. Side ports are skipped.
- The route to the outpost is still vanilla's autopilot, with its weaknesses.

### Idle bots work on their own

Bots with nothing better to do restock everything by themselves, at a low priority: below orders, emergencies and repairs, above idling. By default only assistants do this; any other idle bot steps in while no assistant is available. Not at outposts: there only ordered bots restock. Idle cleaning and idle looting work the same way.

Every other order has an idle mode too, off by default: idle bots can go mining, deconstruct what the players marked, recycle (never the last of an ingredient) and sort storage on their own. Switch them on and pick the jobs in the mod settings ([docs/SETTINGS.md](docs/SETTINGS.md#idle-modes)).

### Settings

Under the game's mod settings, grouped by order in the order menu's sequence: each order of the mod has the same layout, with its **Enabled** switch first, then
its idle mode (on/off, preferred jobs, any bot as fallback), then its own settings. The two vanilla orders the mod only adds to (Operate Weapons, Steer) have a switch for what it adds. Timing and distance
tuning is hidden until *Show advanced settings* is ticked. Every setting has a tooltip. In multiplayer the server's
values apply; clients need the *Manage round* permission to change them.

| Heading | What you can set |
| --- | --- |
| All orders | Keep bots out of crew cabinets |
| Load Items | Enabled (off: vanilla's Load Items); idle mode; refill threshold; stored diving gear; devices and tools |
| Cleanup Items: Loose items | Enabled (off: vanilla's Cleanup Items); idle mode; loot human enemies; loot monsters; wear suits and bags to carry them; store loose items anywhere |
| Cleanup Items: Stains | Enabled; idle mode; ethanol reserve for idle cleaning; skip rooms flooded above |
| Cleanup Items: Storage | Enabled; idle mode (off by default); empty own pockets first; unpack crates in racks; keep a carried weapon |
| Deconstruct items | Enabled (off: vanilla's one item at a time); idle mode (off by default); most items per trip |
| Recycle | Enabled; idle mode (off by default); use the last ingredient aboard |
| Operate Weapons | Switch turrets |
| Steer | Dock at the destination; dock in campaigns too (off by default) |
| Mine Nearby | Enabled; idle mode (off by default); search range; turn back at oxygen; longest trip; minimum health; minimum cutter fuel; leave only below sub speed |

Every setting with its default, range and tooltip, and how the switches behave: [docs/SETTINGS.md](docs/SETTINGS.md).

### Languages

English and Brazilian Portuguese (community translation). In every other language the game ships with, only the *Restock everything* option name is translated; the rest shows in English.

### Compatibility

- Overrides vanilla's `loaditems` order. Other mods that change Load Items will conflict; whichever loads last wins the order definition, and this mod's behaviour always runs.
- Overrides the definition of vanilla's `cleanupitems` order (adds the *Loose items*, *Stains*, *Storage* and *All* options). Another mod overriding the same order conflicts: whichever loads last wins the definition. If it wins Cleanup Items, its options are lost and Clean Stains and Sort Storage can't be ordered from the menu; their settings and idle modes still work.
- Adds the Sort Storage order (`bloat_crewexpanded_sortstorage`). Container mods work if their containers carry the usual tags (`container`, `crate`, `cargocontainer`, `mobilecontainer`); containers meant to hold equipment on purpose should be restricted by the player or tagged `crewcab` to keep bots out.
- Runs its own objective for vanilla's `deconstructitems` order (through the game's official objective factory). Other mods that replace that objective will conflict.
- Adds an autonomous objective to every job, including jobs from other mods.
- Patches two game methods with Harmony, through the game's official plugin service: `AIObjectiveFindSafety.GetPriority`, so bots on a Mine Nearby trip may stay outside, and `Hull.AddDecal` (a postfix that only records each new stain, for Clean Stains). The game removes the patches when the mod unloads.
- A bot's sprayer cleans nothing in vanilla (only the player's own does), so Clean Stains does the cleaning with the same public game call the sprayer uses (`Hull.CleanSection`); the server syncs the result to clients as usual.
- *Recycle* starts the fabricator through one private game method, `Fabricator.StartFabricating`, looked up once with Harmony's `AccessTools` (the game has no public way for a bot to start a fabricator). If a game update changes it, the order says it can't work the fabricator and does nothing; the rest of the mod is unaffected.
- Uses the game's official per-frame plugin hook (no patch) to notice when a Mine Nearby order is dismissed, so the bot puts away what it collected.
- *Operate Weapons* and *Steer* stay vanilla's orders with vanilla's objectives, no override and no patch: from the same per-frame hook the mod gives the bot its order again on another turret, or as *maintain position* with a position to hold, and sends the docking signal the navigation terminal's *Dock* button sends. A mod that replaces those orders' objectives keeps working; whether gunners still fire from the turret they are sent to is then up to that mod.
- **To go back to vanilla behaviour, disable or unsubscribe the mod.** Load Items orders are removed from bots when the plugin unloads. A campaign saved with a "Restock everything" order still loads: vanilla then runs it as its own Load Items over all three container types, with no option name shown. Give the order again to pick a vanilla option. Mine Nearby orders are removed too; a bot outside at that moment swims back in by itself and keeps what it collected in its pockets. A campaign saved with a Mine Nearby order loads without the mod, with one error in the console for the order the game doesn't know; the bot simply has no order. The same goes for Clean Stains orders; a bot holding a sprayer keeps it in its pockets. A Cleanup Items order with the *Stains* or *Storage* option runs as vanilla's Cleanup Items. Deconstruct orders are removed from bots as well; give the order again and vanilla's own Deconstruct runs it. A campaign saved with a Deconstruct order loads fine without the mod, since the order is vanilla's. Recycle orders are removed like Mine Nearby's; a running fabricator finishes on its own. Sort Storage orders are removed the same way; a bot keeps what it was carrying in its pockets.

### Test commands

Cheat commands (enable cheats first) for repeatable tests:

- `bloat_crewexpanded_drain [all|oxygen|batteries|ammo] [percent]`: sets spare tanks and cells, and ammo in loaders, to the given percentage.
- `bloat_crewexpanded_draingear [all|oxygen|batteries] [percent]`: the same for tanks and cells inside stored diving gear and devices.
- `bloat_crewexpanded_targets`: lists what each restocking bot is working on.
- `bloat_crewexpanded_resources [all|minerals|plants]`: lists the minerals and plants within the mining range of your sub, nearest first.
- `bloat_crewexpanded_spawnresources [minerals|plants] [count]`: attaches test minerals or plants to the level wall nearest to your sub (singleplayer, or a server without players).
- `bloat_crewexpanded_minetrace [on|off]`: prints what Mine Nearby bots decide (trip states, approach phases, picks, why they give up or turn back) to the console.
- `bloat_crewexpanded_stains`: lists the stains in your sub with kind, room, alpha and how many wall sections each covers.
- `bloat_crewexpanded_spawnstains [kind] [count] [item]`: adds test stains (default 3 blood) in the room you're in, or next to the newest item of that identifier.
- `bloat_crewexpanded_cleantrace [on|off]`: prints what cleaning bots decide (getting ready, stains picked, spraying, why they give up) to the console.
- `bloat_crewexpanded_deconstructors`: lists the deconstructors bots may use, with their input, output and fabricator link.
- `bloat_crewexpanded_markdeconstruct [item id or identifier] [count]`: marks items for deconstruction (newest first, at most 20).
- `bloat_crewexpanded_linkdeconstructor [item id or identifier]`: links that container or fabricator to the nearest deconstructor in the same sub.
- `bloat_crewexpanded_spawnfixture [item identifier] [marker item]`: spawns an item such as a deconstructor or a cabinet where the marker item is, as part of the marker's submarine (e.g. a docked outpost).
- `bloat_crewexpanded_deconstructtrace [on|off]`: prints what Deconstruct bots decide (feeding, collecting, storing) to the console.
- `bloat_crewexpanded_refills [character id]`: lists the refill recipes with the option that covers each, the fabricators a bot may use, and every empty item aboard with what's missing to refill it.
- `bloat_crewexpanded_recycletrace [on|off]`: prints what Recycle bots decide (jobs, skipped fabricators, what they say) to the console.
- `bloat_crewexpanded_fabricatoraccess [on|off]`: `off` makes the mod behave as if the game's private fabricator call were missing, for testing that case.
- `bloat_crewexpanded_fabricate [fabricator id] [item identifier] [character id]`: starts a recipe on a fabricator with what's in its input, the way bots do.
- `bloat_crewexpanded_puppet [character id] select [item id] | deselect | skill [identifier] [level] | dismiss [order identifier]`: makes a character open or close an item's screen as a player would (its AI is off meanwhile), sets one of its skills, or dismisses one of its orders and keeps the others.
- `bloat_crewexpanded_storage [item id or identifier] [character id]`: prints where a bot would put an item away, and that container's storage rank.
- `bloat_crewexpanded_misplaced [character id]`: lists what a Sort Storage bot would move now (its own pockets first), with each item's current and best container and their ranks.
- `bloat_crewexpanded_sorttrace [on|off]`: prints what Sort Storage bots decide (which item goes where, what they give up on) to the console.
- `bloat_crewexpanded_hold [item id] [character id]`: puts an item into a character's hands, for scenarios that need a held item (such as the held-weapon rule).
- `bloat_crewexpanded_gunners`: lists the bots on Operate Weapons the mod watches, with the turret each is at and the one it was ordered to.
- `bloat_crewexpanded_gunnerswitch [character id] [turret item id]`: makes a bot on Operate Weapons change to that turret as if it had something in reach, for testing what follows a change on a server without players (no active creatures there).
- `bloat_crewexpanded_docking`: lists the docking approaches under way (bot, phase, distance between the ports), how the last one ended, and why a navigating bot hasn't started one yet.

Automated scenarios for [BaroRemote](../BaroRemote/README.md) are in [tests/](tests/README.md).

## Source Layout

- **`SharedProject/SharedSource/Core/`**: reusable parts: order takeover (`IOrderObjectiveFactory`), settings, the delivery step machine (`AIObjectiveDeliver`), destination search and storage ranking, reservations, autonomous objectives, the dismissal watcher with its put-away (`OrderWatcher`, `AIObjectivePutAway`) and cleanup on round end and unload, and the fabrication core (`Core/Fabrication/`: starting a fabricator, recipes, ingredients, one fabrication job), shared by Recycle and a later Fabricate order.
- **`SharedProject/SharedSource/Orders/`**: the order modules built on the core: Restock (Load Items), Mine Nearby, Clean Stains, Deconstruct, Recycle and Sort Storage; and the two additions to vanilla orders, `Gunnery/` (Operate Weapons) and `Helm/` (Steer), which use no objective of their own.
- **`art/`**: the order icons as SVG sources (`art/icons/`) and `render_icons.py`, which renders them onto the game's disc style into `Content/UI/OrderIcons.png` (needs only Python and the system's librsvg and cairo). Edit an SVG, run `python3 art/render_icons.py`, commit both.

## Planned Orders

1. **Load Items / Restock** *(In-Sub Logistics)*: done, version 1.0.0.
2. **Mine Nearby** *(EVA)*: done, version 1.1.0 ([docs/MINE_NEARBY.md](docs/MINE_NEARBY.md)).
3. **Clean Stains** *(Maintenance, Cleanup Items › Stains)*: bots clean blood, vomit and other stains off the walls with a sprayer and ethanol, on order and on their own when idle. Done, version 1.2.0 ([docs/CLEAN_STAINS.md](docs/CLEAN_STAINS.md)).
4. **Deconstruct, overhauled** *(Maintenance)*: vanilla's *Deconstruct* order, taken over; bots also carry the output into storage in the sub, from its own deconstructor and from an outpost's. In progress: the sub's own deconstructors are done and tested on a dedicated server, outposts are still open ([docs/DECONSTRUCT.md](docs/DECONSTRUCT.md)).
5. **Recycle** *(Operate)*: bots refill empty ammo boxes, fuel tanks and the like with the fabricator's recycle recipes and store the results. Tested on a dedicated server; checks in the real game are still open ([docs/RECYCLE.md](docs/RECYCLE.md)).
6. **Sort Storage** *(Maintenance, Cleanup Items › Storage)*: bots move stored items into the containers they belong in and unpack cargo crates; floor items stay for Cleanup Items. Planned in [docs/SORT_STORAGE.md](docs/SORT_STORAGE.md).
7. **Gunnery and helm** *(additions to vanilla's Operate Weapons and Steer)*: gunners change turrets by themselves, and the bot at the helm docks at the destination. Done, version 1.11.0 ([docs/GUNNERY_AND_HELM.md](docs/GUNNERY_AND_HELM.md)).

See [docs/PLAN.md](docs/PLAN.md) for the development plan.

## Building from Source

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Local Setup

1. Copy `UserBuildData.props.example` to `UserBuildData.props` (ignored by Git).
2. Set `<ModDeployDir>` inside `UserBuildData.props` to your Barotrauma `LocalMods` directory. The default builds into `LocalMods/` inside this mod folder (ignored by Git).
3. Build and deploy for local testing on your platform (example for Linux):
   ```bash
   dotnet build ClientProject/LinuxClient.csproj -c Release
   dotnet build ServerProject/LinuxServer.csproj -c Release
   ```
   This copies the mod into `<ModDeployDir>/CrewExpanded`. Use `WindowsClient`/`WindowsServer` or `MacClient`/`MacServer` on other platforms. Building `LinuxSolution.sln` / `WindowsSolution.sln` / `MacSolution.sln` also works, but it builds the other platforms' projects in Debug.

### Release Build (Steam Workshop)

Workshop releases must contain **Release** builds for Windows, Linux, and macOS (Client and Server). Build all six with `PluginToolbox`:

```bash
dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build
```

`BuildProjectReferences=false` stops `dotnet run` from first building the six projects into `<ModDeployDir>` as part of building `PluginToolbox` itself.

The release package goes to `Publish/CrewExpanded` inside this mod folder (ignored by Git), which is emptied at the start of every release build. It is kept apart from `<ModDeployDir>`, so local Debug builds can never end up in a release. Publish from that folder.

## License

Released under the [MIT License](../../LICENSE).
