# CrewExpanded settings

The mod's settings, as the game's mod settings menu shows them: one heading per order, named exactly as the order menu
names it and in the menu's sequence (Maintenance, Operate, Movement), each laid out the same way. Since 1.9.0 Loot
Bodies, Clean Stains and Sort Storage are the options of Cleanup Items, so their headings are *Cleanup Items: Loose
items*, *Cleanup Items: Stains* and *Cleanup Items: Storage*. Its option *All* (1.12.0) has no settings of its own: it
does the three by their settings and leaves out what is switched off (with *Loose items* off, loose items are handled as
in the unmodded game, without looting).

1. **Enabled**: the order's on/off switch.
2. **Idle mode**: whether idle bots do the work by themselves, which jobs prefer it, and whether any idle bot steps in
   while none of those is free. Every order has one: on by default for Load Items, Clean Stains and Cleanup Items, off
   for Mine Nearby, Deconstruct items, Recycle and Sort Storage (see [Idle modes](#idle-modes)).
3. The order's **own settings**.
4. **Advanced** tuning: timing and distances. It is hidden until *Show advanced settings* is ticked at the top of the
   page, because the defaults are the ones the test scenarios cover.

The two vanilla orders the mod only adds to, *Operate Weapons* and *Steer* (1.11.0,
[GUNNERY_AND_HELM.md](GUNNERY_AND_HELM.md)), have no Enabled switch and no idle mode: they stay vanilla's orders. Their
first setting switches the mod's addition on or off, and takes effect at once.

Every label and every control has a tooltip. In multiplayer the server's values apply; clients need the *Manage round*
permission to change them. *Reset* puts every setting, advanced ones included, back to its default. The defaults keep
the behaviour the mod had before each setting existed.

## How the switches work

- **Orders taken over from vanilla** (Load Items, Deconstruct items, Cleanup Items): switched off, vanilla's own
  objective runs, as if the mod weren't there.
- **The mod's own orders** (Mine Nearby, Clean Stains, Recycle, Sort Storage): switched off, a bot given the order says
  it is switched off and does nothing. The order stays in the order menu, because the game reads which orders the menu
  shows once, when content loads, and has no way to change that while it runs.
- The switch is read **when the order is given**: an order already running keeps going until it is given again or
  dismissed.
- **Idle modes** check their own switch and the order's every time a bot looks for work, so they react at once.

## Idle modes

Every job gets an idle entry for each order; whether a bot acts on it is decided at runtime, so changing a setting needs
no restart and nobody's objectives are rebuilt. All idle modes follow the same rules:

- **Who:** only the players' bots, only while the order and its idle mode are both on, and only bots of the preferred
  jobs, or any bot while none of those is alive, conscious and aboard and the fallback is on.
- **Where:** never at an outpost.
- **Silent:** idle bots never say why they aren't working or that they are done; only ordered bots do.
- **Below everything else:** idle work ranks below every order, emergency and repair. Among themselves: Load Items
  (0.3), Clean Stains (0.25), Cleanup Items (0.2), Deconstruct items (0.18), Recycle (0.15), Sort Storage (0.12), Mine
  Nearby (0.1). An idle mining trip under way ranks above the other idle entries (0.35), so a bot outside isn't called in
  to restock.
- **Finished, not stranded:** a setting change stops a bot from starting new work, but what it carries is still put
  away. An idle mining trip turns back and unloads. An order given meanwhile comes first; what the idle work left in
  the bot's hands is stored once the bot is idle again. An order dismissed while the bot is outside never turns into an
  idle trip unless idle mining may run.
- **Separate from orders:** an idle entry never takes over what a dismissed order of the same kind left; the shared
  put-away stores it.

Mine Nearby, Deconstruct items, Recycle and Sort Storage were order-only until 1.8.0 ([MINE_NEARBY.md](MINE_NEARBY.md)
E1, [DECONSTRUCT.md](DECONSTRUCT.md) X4, [RECYCLE.md](RECYCLE.md) R4, [SORT_STORAGE.md](SORT_STORAGE.md) T3), so their
idle modes are off by default and more careful than the order:

- **Mine Nearby:** collects minerals and plants with the same safety checks as the order, and rests a minute after
  anything kept it in. No any-bot fallback by default: leaving the sub is risky.
- **Deconstruct items:** only the items the players marked.
- **Recycle:** everything the order's *All* option covers, but never the last of an ingredient aboard.
- **Sort Storage:** leaves the bot's own pockets alone; what an idle bot carries may belong to work it only paused.

## Identifiers

The identifiers are the keys of the saved settings (`ModData/CrewExpanded/CrewExpandedSettings.xml`) and of the test
scenarios. Settings that existed before the settings were grouped kept their identifiers (for example
`autonomousenabled` is still Load Items' idle switch), so nobody's saved values are lost. Never rename one.

## All settings

Generated from `Core/ModSettings.cs` and `Texts/English.xml`; the last column is the in-game tooltip.

### All orders

Rules every order of the mod follows.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Keep out of crew cabinets | `storagenocrewcabinets` | on |  | On: no order ever puts anything into a crew member's personal cabinet. Off: crew cabinets count as ordinary storage that orders may fill. Sort Storage never takes anything out of them either way. |

### Load Items

Bots on Load Items, or idle bots, refill oxygen tanks, battery cells and ammo, also in stored diving gear and devices.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `restockenabled` | on |  | Off: the Load Items order works as in the unmodded game, and idle bots don't restock. Applies to orders given after the change. |
| Idle bots restock on their own | `autonomousenabled` | on |  | Bots with nothing else to do restock without being ordered to. Never at outposts, and only the players' crew. |
| Preferred jobs | `autonomousjobs` | `assistant` |  | Comma-separated job identifiers (e.g. assistant, mechanic) whose idle bots restock. Empty: only the setting below decides. |
| Any idle bot if none of those is free | `autonomousfallback` | on |  | When no bot with a preferred job is alive, conscious and aboard, any idle bot restocks instead. |
| Refill below | `restockthreshold` | 25 % | 5 % to 95 % | Stored diving gear and devices get a fuller oxygen tank or battery cell when theirs drops below this level. The replacement must hold at least halfway between this level and full. |
| Stored diving gear | `restockstoreddivinggear` | on |  | Put fuller oxygen tanks into diving suits and masks that are stored, not worn. Suits in a working diving suit locker refill by themselves and are left alone. |
| Devices and tools | `restockdevices` | on |  | Swap low battery cells in stored devices and tools for charged ones. |
| Search interval *(advanced)* | `restocksearchinterval` | 10 s | 2 s to 60 s | How often a restocking bot looks for new things to restock. Shorter reacts faster but costs more performance with many bots. |

### Cleanup Items: Loose items

Bots on Cleanup Items, or idle bots, take the items off dead enemies inside the sub and store them. Never at outposts, never stolen goods.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `lootenabled` | on |  | Off: the Cleanup Items order works as in the unmodded game, without looting, and idle bots don't loot. Applies to orders given after the change. |
| Idle bots loot on their own | `lootautonomousenabled` | on |  | Bots with nothing else to do loot dead enemies without being ordered to. Never at outposts, and only the players' crew. The Cleanup Items order loots whatever this says. |
| Preferred jobs | `lootautonomousjobs` | `assistant` |  | Comma-separated job identifiers (e.g. assistant, mechanic) whose idle bots loot. Empty: only the setting below decides. |
| Any idle bot if none of those is free | `lootautonomousfallback` | on |  | When no bot with a preferred job is alive, conscious and aboard, any idle bot loots instead. |
| Loot human enemies | `loothumans` | on |  | Take the items off dead pirates, bandits and other hostile humans. |
| Loot monsters | `lootmonsters` | on |  | Take what dead monsters carry, e.g. a crawler's or mantis's parts. |
| Wear suits and bags to carry them | `lootweartocarry` | on |  | Suits and bags don't fit into pockets, so a bot puts them on to carry them to storage. Off: they stay on the body. |
| Store loose items anywhere | `lootstoreanywhere` | on |  | When the storage a loose item belongs in and all steel cabinets are full, a bot on Cleanup Items puts it into any other storage with room. It also picks up items that belong nowhere, and tries again later if it fails. Containers you restricted to other items stay off limits. Off: as in the unmodded game, such items stay on the floor. |
| Retry delay *(advanced)* | `lootretrydelay` | 60 s | 10 s to 300 s | How long an item the bot gave up on is left alone before it tries again. |

### Cleanup Items: Stains

Bots on Clean Stains, or idle bots, spray ethanol on blood, vomit and other stains in the sub.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `cleanenabled` | on |  | Off: bots given Clean Stains say it is switched off and do nothing. The order stays in the menu, because the game can't hide an order while it runs. Applies to orders given after the change. Idle bots don't clean either. |
| Idle bots clean on their own | `cleanautonomousenabled` | on |  | Bots with nothing else to do clean stains without being ordered to. Never at outposts, and only the players' crew. |
| Preferred jobs | `cleanautonomousjobs` | `assistant` |  | Comma-separated job identifiers (e.g. assistant, mechanic) whose idle bots clean. Empty: only the setting below decides. |
| Any idle bot if none of those is free | `cleanautonomousfallback` | on |  | When no bot with a preferred job is alive, conscious and aboard, any idle bot cleans instead. |
| Ethanol reserve for idle cleaning | `cleanethanolreserve` | 3 | 0 to 10 | Idle bots only take ethanol for cleaning while the sub keeps at least this many bottles in storage (part-used bottles count by how full they are). The Clean Stains order ignores the reserve. |
| Skip rooms flooded above | `cleanmaxwater` | 25 % | 0 % to 100 % | Rooms with more water than this are left alone until they are drained. |
| Spraying time limit *(advanced)* | `cleanmaxspraytime` | 20 s | 5 s to 60 s | How long a bot sprays one stain before giving up on it. |
| Retry delay *(advanced)* | `cleanretrydelay` | 60 s | 10 s to 300 s | How long a stain the bot gave up on is left alone before it tries again. Doubles with every further failure. |
| Status line interval *(advanced)* | `cleanspeechinterval` | 60 s | 10 s to 300 s | Shortest time before a bot repeats the same status line, e.g. that there is nothing to do. |

### Cleanup Items: Storage

Bots on Sort Storage, or idle bots, move stored items into the containers they belong in, unpack crates in racks and empty their own pockets.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `sortenabled` | on |  | Off: bots given Sort Storage say it is switched off and do nothing. The order stays in the menu, because the game can't hide an order while it runs. Applies to orders given after the change. Idle bots don't sort either. |
| Idle bots sort storage on their own | `sortautonomousenabled` | off |  | Off by default. Bots with nothing else to do move stored items into the containers they belong in without being ordered to, silently. They leave their own pockets alone. Never at outposts, and only the players' crew. |
| Preferred jobs | `sortautonomousjobs` | `assistant` |  | Comma-separated job identifiers (e.g. assistant, mechanic) whose idle bots sort storage. Empty: only the setting below decides. |
| Any idle bot if none of those is free | `sortautonomousfallback` | on |  | When no bot with a preferred job is alive, conscious and aboard, any idle bot sorts storage instead. |
| Empty own pockets first | `sortpockets` | on |  | The ordered bot first puts away what it carries but doesn't need. Worn gear, its ID card, headset and job items always stay. |
| Unpack crates in racks | `sortrackedcrates` | on |  | Take items out of crates standing in a crate rack. Loose crates on the floor are always left to Cleanup Items. |
| Keep a carried weapon | `sortkeepheldweapon` | on |  | A weapon in the bot's hands or slung on its back stays with it. Off: it is put away like anything else the bot doesn't need (job items still stay). |
| Check again every *(advanced)* | `sortrescaninterval` | 30 s | 5 s to 300 s | How often a bot whose storage is sorted looks again for new purchases and other orders' work. |
| Retry delay *(advanced)* | `sortretrydelay` | 30 s | 10 s to 300 s | How long an item the bot gave up on is left alone before it tries again. |
| Status line interval *(advanced)* | `sortspeechinterval` | 30 s | 10 s to 300 s | Shortest time before a bot repeats the same status line, e.g. that there is nothing to do. |


### Deconstruct items

Bots on Deconstruct items, or idle bots, carry several marked items to the deconstructor at once and put what it makes into storage.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `deconstructenabled` | on |  | Off: the Deconstruct items order works as in the unmodded game, one item at a time. Applies to orders given after the change. Idle bots don't deconstruct either. |
| Idle bots deconstruct on their own | `deconstructautonomousenabled` | off |  | Off by default. Bots with nothing else to do carry the items the players marked for deconstruction to the deconstructor and store what it makes, without being ordered to, silently. Never at outposts, and only the players' crew. |
| Preferred jobs | `deconstructautonomousjobs` | `assistant` |  | Comma-separated job identifiers (e.g. assistant, mechanic) whose idle bots deconstruct. Empty: only the setting below decides. |
| Any idle bot if none of those is free | `deconstructautonomousfallback` | on |  | When no bot with a preferred job is alive, conscious and aboard, any idle bot deconstructs instead. |
| Most items per trip | `deconstructmaxload` | 20 | 1 to 20 | How many marked items a bot brings to a deconstructor at once. The deconstructor's free slots and the bot's free hands and pockets limit it too. 1 works like the unmodded game. |
| Retry delay *(advanced)* | `deconstructretrydelay` | 30 s | 10 s to 300 s | How long an item the bot gave up on is left alone before it tries again. |
| Status line interval *(advanced)* | `deconstructspeechinterval` | 30 s | 10 s to 300 s | Shortest time before a bot repeats the same status line, e.g. that there is nothing to do. |

### Recycle

Bots on Recycle, or idle bots, refill empty ammo boxes, fuel tanks and more at a fabricator, and put tanks back into the tools they came from.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `recycleenabled` | on |  | Off: bots given Recycle say it is switched off and do nothing. The order stays in the menu, because the game can't hide an order while it runs. Applies to orders given after the change. Idle bots don't recycle either. |
| Idle bots recycle on their own | `recycleautonomousenabled` | off |  | Off by default. Bots with nothing else to do refill empty items at a fabricator without being ordered to (everything the order's All option covers), silently. They never use the last of an ingredient aboard. Never at outposts, and only the players' crew. |
| Preferred jobs | `recycleautonomousjobs` | `assistant` |  | Comma-separated job identifiers (e.g. assistant, mechanic) whose idle bots recycle. Empty: only the setting below decides. |
| Any idle bot if none of those is free | `recycleautonomousfallback` | on |  | When no bot with a preferred job is alive, conscious and aboard, any idle bot recycles instead. |
| Use the last ingredient aboard | `recyclelastingredient` | on |  | On: a bot given the order uses up the last of an ingredient (e.g. the last ethanol) and says so. Off: that refill waits until there is more aboard, and the bot says it is keeping it. Idle bots always keep the last one. |
| Retry delay *(advanced)* | `recycleretrydelay` | 30 s | 10 s to 300 s | How long an item or fabricator the bot gave up on is left alone before it tries again. |
| Status line interval *(advanced)* | `recyclespeechinterval` | 30 s | 10 s to 300 s | Shortest time before a bot repeats the same status line, e.g. that there is nothing to do. |

### Operate Weapons

A bot on Operate Weapons moves to another turret when its own can't reach what is attacking the sub.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Switch turrets | `gunneryswitchturrets` | on |  | On: when nothing is inside the range and arc of a gunner's turret, but something is inside another free turret's, the gunner takes that one, and goes back to the turret you ordered it to once things are quiet. It never takes a turret someone else is at or ordered to. Off: gunners stay at their turret, as in the unmodded game. |
| Leave a turret after *(advanced)* | `gunneryswitchdelay` | 2 s | 0.5 s to 15 s | How long a gunner's turret must have had nothing in reach before the gunner moves to another one. Longer keeps gunners from walking off when a creature only circles the sub. |
| Return to the ordered turret after *(advanced)* | `gunneryreturndelay` | 20 s | 5 s to 120 s | How long no turret must have had anything in reach before a gunner goes back to the turret it was ordered to. |

### Steer

A bot on Steer that navigates to an outpost lines the sub up with the outpost's docking port and docks.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Dock at the destination | `helmdock` | on |  | On: a bot ordered to navigate to the destination (or back) brings the sub under the outpost's docking port, rises and docks. Its order becomes "maintain position" while it does. Only for docking ports on top of the sub that the navigation terminal's Dock button controls. Off: the autopilot stops near the outpost, as in the unmodded game. |
| Dock in campaigns too | `helmdockincampaign` | off |  | In a campaign, docking with an outpost leaves the level. Off: the bot brings the sub into position, says so and waits, and you press Dock on the navigation terminal when you're ready. On: the bot docks by itself. |
| Start the approach within *(advanced)* | `helmdockrange` | 150 m | 30 m to 400 m | How close the sub must be to the outpost's docking port, with open water in between, before the bot leaves the autopilot's route and heads for the port. |
| Give up an approach after *(advanced)* | `helmdocktimeout` | 300 s | 60 s to 900 s | How long a bot tries to bring the docking ports together before it gives up, says so and holds position. |

### Mine Nearby

Bots on Mine Nearby, or idle bots, put on a diving suit, swim out and collect minerals and plants near the sub, and come back before it gets dangerous.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `mineenabled` | on |  | Off: bots given Mine Nearby say it is switched off and do nothing. The order stays in the menu, because the game can't hide an order while it runs. Applies to orders given after the change. Idle bots don't go mining either. |
| Idle bots go mining on their own | `mineautonomousenabled` | off |  | Off by default. Bots with nothing else to do put on a diving suit and collect minerals and plants near the sub without being ordered to, silently, with the same safety checks as the order. A trip under way comes before idle restocking, cleaning and looting. Never at outposts, and only the players' crew. |
| Preferred jobs | `mineautonomousjobs` | `assistant` |  | Comma-separated job identifiers (e.g. assistant, mechanic) whose idle bots go mining. Empty: only the setting below decides. |
| Any idle bot if none of those is free | `mineautonomousfallback` | off |  | When no bot with a preferred job is alive, conscious and aboard, any idle bot goes mining instead. |
| Search range | `miningrange` | 200 m | 50 m to 400 m | How far from the sub bots look for minerals and plants. |
| Turn back at oxygen | `miningreturnoxygen` | 35 % | 10 % to 90 % | Bots outside head back when their diving suit's oxygen tank drops below this level. |
| Longest trip | `miningmaxtriptime` | 150 s | 60 s to 600 s | Bots turn back after this long outside, counted from leaving the airlock. The swim home comes on top. |
| Minimum health | `mineminhealth` | 75 % | 10 % to 100 % | Bots below this health stay inside, and bots outside come back when they drop below it. |
| Minimum cutter fuel | `minemincuttertank` | 20 % | 5 % to 90 % | A plasma cutter only goes out on a trip with at least this much in its oxygen tank. Otherwise the bot first looks for a fuller tank, or leaves the minerals. |
| Leave only below sub speed | `minemaxsubspeed` | 0.5 m/s | 0.1 m/s to 5 m/s | Bots wait inside until the sub moves slower than this. |
| Enemy distance *(advanced)* | `mineenemydistance` | 15 m | 5 m to 50 m | Hostiles closer than this keep bots inside, and send bots outside back home. |
| Oxygen safety margin *(advanced)* | `mineoxygenmargin` | 10 % | 0 % to 30 % | Extra oxygen, as a share of a full tank, kept back on top of what the swim home needs. |
| Minimum spare cutter tank *(advanced)* | `mineminsparetank` | 50 % | 20 % to 100 % | A spare oxygen tank for the plasma cutter is only taken along when it holds at least this much. |
| Cutting time limit *(advanced)* | `minemaxcuttime` | 45 s | 15 s to 120 s | How long a bot keeps cutting at one mineral before it gives up on it. |
| Retry delay *(advanced)* | `mineretrydelay` | 60 s | 10 s to 300 s | How long a mineral or plant the bot gave up on is left alone before it tries again. Doubles with every further failure. |
| Status line interval *(advanced)* | `minespeechinterval` | 60 s | 10 s to 300 s | Shortest time before a bot repeats the same status line, e.g. that there is nothing to do. |

## Code

- `Core/ModSettings.cs` declares every setting, grouped by order in nested classes (`ModSettings.Mine.RangeMeters`).
  Registration order is display order.
- `Core/Settings/SettingsRegistry.cs` registers them with the game and remembers their heading; `IdleMode.cs` is the
  shared idle mode (enabled, preferred jobs, fallback) every idle order uses.
- `Core/IdleWork.cs` is the idle entry of the four orders that gained one in 1.8.0: the job entry, who may act on it,
  and the idle priority. Each of those orders' objectives runs as either the order or the idle entry
  (`IsAutonomous`); the factory in `Plugin.cs` builds the mod's objective for the idle entry even while the order is
  switched off.
- `ClientProject/ClientSource/SettingsPage.cs` lays out the page through the game's `ISettingsService.OverrideUI`. Each
  setting still draws its own controls, so saving, resetting and multiplayer sync stay the game's.
- The cheat-only console command `bloat_crewexpanded_settings` lists the settings by heading and any text a setting or
  heading lacks; `tests/settings_all_present.json` asserts that none is missing.
