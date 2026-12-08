# CrewExpanded settings

The mod's settings, as the game's mod settings menu shows them: one heading per order, named exactly as the order menu
names it, each laid out the same way.

1. **Enabled**: the order's on/off switch.
2. **Idle mode**, for the orders that have one: whether idle bots do the work by themselves, which jobs prefer it, and
   whether any idle bot steps in while none of those is free.
3. The order's **own settings**.
4. **Advanced** tuning: timing and distances. It is hidden until *Show advanced settings* is ticked at the top of the
   page, because the defaults are the ones the test scenarios cover.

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

### Mine Nearby

Bots put on a diving suit, swim out and collect minerals and plants near the sub, and come back before it gets dangerous.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `mineenabled` | on |  | Off: bots given Mine Nearby say it is switched off and do nothing. The order stays in the menu, because the game can't hide an order while it runs. Applies to orders given after the change. |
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

### Clean Stains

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

### Deconstruct items

Bots carry several marked items to the deconstructor at once and put what it makes into storage.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `deconstructenabled` | on |  | Off: the Deconstruct items order works as in the unmodded game, one item at a time. Applies to orders given after the change. |
| Most items per trip | `deconstructmaxload` | 20 | 1 to 20 | How many marked items a bot brings to a deconstructor at once. The deconstructor's free slots and the bot's free hands and pockets limit it too. 1 works like the unmodded game. |
| Retry delay *(advanced)* | `deconstructretrydelay` | 30 s | 10 s to 300 s | How long an item the bot gave up on is left alone before it tries again. |
| Status line interval *(advanced)* | `deconstructspeechinterval` | 30 s | 10 s to 300 s | Shortest time before a bot repeats the same status line, e.g. that there is nothing to do. |

### Recycle

Bots refill empty ammo boxes, fuel tanks and more at a fabricator, and put tanks back into the tools they came from.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `recycleenabled` | on |  | Off: bots given Recycle say it is switched off and do nothing. The order stays in the menu, because the game can't hide an order while it runs. Applies to orders given after the change. |
| Use the last ingredient aboard | `recyclelastingredient` | on |  | On: a bot uses up the last of an ingredient (e.g. the last ethanol) and says so. Off: that refill waits until there is more aboard, and the bot says it is keeping it. |
| Retry delay *(advanced)* | `recycleretrydelay` | 30 s | 10 s to 300 s | How long an item or fabricator the bot gave up on is left alone before it tries again. |
| Status line interval *(advanced)* | `recyclespeechinterval` | 30 s | 10 s to 300 s | Shortest time before a bot repeats the same status line, e.g. that there is nothing to do. |

### Cleanup Items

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
| Retry delay *(advanced)* | `lootretrydelay` | 60 s | 10 s to 300 s | How long an item the bot gave up on is left alone before it tries again. |

### Sort Storage

Bots move stored items into the containers they belong in, unpack crates in racks and empty their own pockets.

| Setting | Identifier | Default | Range | What it does |
| --- | --- | --- | --- | --- |
| Enabled | `sortenabled` | on |  | Off: bots given Sort Storage say it is switched off and do nothing. The order stays in the menu, because the game can't hide an order while it runs. Applies to orders given after the change. |
| Empty own pockets first | `sortpockets` | on |  | The ordered bot first puts away what it carries but doesn't need. Worn gear, its ID card, headset and job items always stay. |
| Unpack crates in racks | `sortrackedcrates` | on |  | Take items out of crates standing in a crate rack. Loose crates on the floor are always left to Cleanup Items. |
| Keep a carried weapon | `sortkeepheldweapon` | on |  | A weapon in the bot's hands or slung on its back stays with it. Off: it is put away like anything else the bot doesn't need (job items still stay). |
| Check again every *(advanced)* | `sortrescaninterval` | 30 s | 5 s to 300 s | How often a bot whose storage is sorted looks again for new purchases and other orders' work. |
| Retry delay *(advanced)* | `sortretrydelay` | 30 s | 10 s to 300 s | How long an item the bot gave up on is left alone before it tries again. |
| Status line interval *(advanced)* | `sortspeechinterval` | 30 s | 10 s to 300 s | Shortest time before a bot repeats the same status line, e.g. that there is nothing to do. |


## Code

- `Core/ModSettings.cs` declares every setting, grouped by order in nested classes (`ModSettings.Mine.RangeMeters`).
  Registration order is display order.
- `Core/Settings/SettingsRegistry.cs` registers them with the game and remembers their heading; `IdleMode.cs` is the
  shared idle mode (enabled, preferred jobs, fallback) every idle order uses.
- `ClientProject/ClientSource/SettingsPage.cs` lays out the page through the game's `ISettingsService.OverrideUI`. Each
  setting still draws its own controls, so saving, resetting and multiplayer sync stay the game's.
- The cheat-only console command `bloat_crewexpanded_settings` lists the settings by heading and any text a setting or
  heading lacks; `tests/settings_all_present.json` asserts that none is missing.
