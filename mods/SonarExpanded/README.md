# Sonar Expanded

**Sonar Expanded** is an official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that changes how the submarine's sonar works. You spend most of your time listening instead of pinging, and pinging has downsides.

> Built exclusively with Barotrauma's native XML content system and official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## What It Does

> **Status:** version 0.2.1, in development. Everything except the upgrade is tested in singleplayer. The upgrade is not tested in game yet. Nothing is tested in multiplayer yet. See [docs/PLAN.md](docs/PLAN.md) for the milestones.

### Listening

The nav terminal gets a **hydrophone panel** next to the sonar.

- You hear creatures and other subs by their own sounds (calls, swimming, machinery), much further away than vanilla sonar shows them. Rock in the way muffles them.
- A scrolling sound display (a **waterfall**) shows what you hear in one direction. Each creature species looks different on it.
- Creatures you hear show up on the sonar as a rough **streak** in their direction. You know roughly where they are, but not exactly how far away. Ones beyond the edge of the display show as small ticks on the rim.
- Creatures that the game is holding back for a cave, wreck or ruin, and has not put into the level yet, are heard at their place too (singleplayer only: in multiplayer, the host included, the client has no such events).
- Your own sub makes noise too. Engines, speed, pumps and the reactor make it harder to hear, so you hear best when you slow down or stop.
- The corner of the waterfall shows the bearing you're listening on and what is there (a size class, or the creature's name once the crew knows it).

### Pinging

- A **PING** button sends a single ping, all around the sub or in a narrow cone. The sonar's lever is renamed *Manual* / *Auto*; *Auto* pings every 2 seconds as in vanilla.
- The listening bearing and the cone direction are the same. Turn it with the ring on the sonar, Ctrl + click, or keys.
- A ping shows the exact position of a creature you're hearing for a few seconds. After that its streak grows back, slower with a better navigator.
- Creatures can hear your pings, as in vanilla. After a ping you can't hear much for a few seconds; a cone ping only affects the direction you pinged in.
- Pings rise slightly in pitch while they play (Real Sonar's ping sounds are only pitched, not replaced).
- A faint orange band on the sonar shows roughly how far away creatures can hear your sub. It's based on what the crew would know (engine, reactor, pumps, turrets, pings) and is more accurate with a better navigator.

### Recognising creatures

- The crew learns each species over the campaign: about 1 point per minute it spends within sonar range, and 3 points per kill.
- Big creatures need about 4 points (one or two kills), small ones up to 16. A better navigator needs up to half as many.
- From half the points the waterfall corner suggests the species (`Hammerhead?`), from all of them it names it. It needs to have called recently; swim noise alone only gives the size class.
- Creatures that share a call are suggested together (`Hammerhead / Golden Hammerhead?`). Names are the game's own, so creature mods work too.
- Saved with the campaign and shared by the whole crew.

### Display

- The zoom goes further out, to twice the sonar's range. A cone ping reaches twice as far on the display (only on the display; the sonar's real range, and with it Real Sonar's damage, stays unchanged).
- Walls you've pinged stay on the screen longer (up to 60 seconds with a good navigator) and slowly drift out of place as you move. A new ping corrects them.

### Upgrade

**Hydrophone Sensitivity** in the submarine upgrade store (monitors category): +10 % hearing range per level, up to 3 levels (tier 1 subs 1, tier 2 subs 2). It doesn't change the sonar's range or how far creatures hear you.

### Keys

Set in the game's mod settings, only active while the nav terminal is open and you're not typing:

| Key | Default |
| --- | --- |
| Ping | `F` |
| Directional on/off | `U` |
| Turn bearing left / right | Left / Right arrow (Shift: faster) |

### Compatibility

- Made to run alongside **Real Sonar** (Workshop 2936760984); also works without it.
- Adds a component to every item tagged `navterminal` (nav and shuttle terminals) with `ItemExtensions`; no vanilla item XML is overridden. The mod is synced in multiplayer: **everyone on a server must have the same version**, because servers cannot send plugins to players.
- Patches game methods with Harmony, through the game's official plugin service: the sonar's update, ping, blip and drawing code, its GUI and network events (for the lever and the PING button), and `SoundPlayer.PlaySound` / `Update` (ping pitch). The game removes the patches when the mod unloads.
- Creature AI is not touched: creatures hear the sub exactly as in vanilla.
- Uses the game's official campaign save, load and client-join hooks to keep what the crew knows about each species.
- **To go back to vanilla, disable or unsubscribe the mod.** A campaign saved with it still loads without it; the bought upgrade stays in the save and does nothing.

### Test commands

- `bloat_sonarexpanded_hearingdebug`: shows every sound source the hydrophones track at its true position, with distance, contrast and rock in the way (local only).
- `bloat_sonarexpanded_hearingcalls`: counts the calls of the last 30 seconds by origin (the game, frozen creatures, hidden groups); `drive` first runs one hearing update, for scripted tests (local only).

## Source Layout

- **`ClientProject/ClientSource/Hearing/`**: the hearing model (sound events, propagation, own noise, contacts), the waterfall, own pings, the noise band and the overlay on the sonar.
- **`ClientProject/ClientSource/Display/`**: extended zoom, wall memory and the ping patches.
- **`ClientProject/ClientSource/Controls/`**, **`Pinging/`**: the PING button, ring, keys and the ping pitch glide.
- **`SharedProject/SharedSource/`**: the terminal component, network messages, single pings run on server and clients, and creature familiarity (`Naming/`).

## Documentation

- [docs/DESIGN.md](docs/DESIGN.md): the design decisions (D1 to D38).
- [docs/PLAN.md](docs/PLAN.md): the technical plan and milestones, with notes from each test.
- [docs/WORKSHOP.md](docs/WORKSHOP.md): Steam Workshop description (draft).
- [docs/mockups/](docs/mockups/) and [docs/research/](docs/research/): mockups and the research behind the design.

## Building from Source

### Prerequisites

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Local Setup

1. Copy `UserBuildData.props.example` to `UserBuildData.props` (ignored by Git).
2. Set `<ModDeployDir>` inside `UserBuildData.props` to your Barotrauma `LocalMods` directory. The default builds into `LocalMods/` inside this mod folder (ignored by Git).
3. Build and deploy for local testing on your platform (example for Windows):
   ```bash
   dotnet build ClientProject/WindowsClient.csproj -c Release
   dotnet build ServerProject/WindowsServer.csproj -c Release
   ```
   This copies the mod into `<ModDeployDir>/SonarExpanded`. Use `LinuxClient`/`LinuxServer` or `MacClient`/`MacServer` on other platforms. Builds use the publicized Barotrauma reference assemblies.

### Release Build (Steam Workshop)

Workshop releases must contain **Release** builds for Windows, Linux, and macOS (Client and Server). Build all six with `PluginToolbox`:

```bash
dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build
```

`BuildProjectReferences=false` stops `dotnet run` from first building the six projects into `<ModDeployDir>` as part of building `PluginToolbox` itself.

The release package goes to `Publish/SonarExpanded` inside this mod folder (ignored by Git), which is emptied at the start of every release build. It is kept apart from `<ModDeployDir>`, so local Debug builds can never end up in a release. Publish from that folder.

## License

Released under the [MIT License](../../LICENSE).
