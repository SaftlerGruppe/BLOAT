# DeathSyncFix

**DeathSyncFix** is a `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that stops creatures in multiplayer from "coming back" with a sliver of health right after they were killed.

> Built exclusively with Barotrauma's official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

## The Problem

In multiplayer, a creature that was just shot down sometimes collapses with an empty health bar, then stands back up with a tiny bit of health. It happens most with turrets. The server never revives anything: what players see is their own client being corrected.

1. **Health is sent too rarely during a fight** (the main one). The server sends a character's health at once only for a death, a stun, or the first wound of a kind on a limb. More damage on existing wounds, which is most of a sustained burst, waits for a timer that backs off to once every two seconds. In between, every client works out the damage of the hits it sees by itself, and its hits do not always match the server's: the target was somewhere slightly different, the shot hit another limb, armor absorbed more.
2. **Clients show a kill on a guess.** Clients may not kill, so when a client's own tally reaches zero the target collapses and looks dead without being dead. The next health update from the server replaces the tally, and if the server has the target alive, it gets back up.
3. **Out-of-order status messages** (the rare one). The server reports "dead or alive" both in reliable events and in its position updates. Both travel as unreliable packets with no ordering between them, and the client applies whichever it reads last. A position update sent just before a death can arrive just after the death message, and the game then actually revives the character with the health it had a moment earlier.

## The Fix

What the mod does depends on who runs it.

### Server and player both have it

- **The server reports every hit.** Whenever a living character is damaged, the server sends its exact health to the players who have the mod, in a message of its own that does not wait for a position update. Hits on one character within 50 ms go out as one message.
- **The client stops guessing.** It no longer works out weapon damage by itself and shows only what the server reports. Weapons fire on the server first and the client replays the shot, so the result arrives at about the moment the client's own projectile lands.

There is nothing left to disagree about: no false collapse and no health bar jumping back.

### Only the server has it

- **Health several times per second under fire.** While a character is taking weapon damage, the server attaches its health to the position updates of each player without the mod at most every 0.25 seconds, instead of about every two seconds. Their client's tally is corrected before it can drift far. The game's message format is unchanged.

### Only the player has it

- **No knock-down on a guess.** Hits still lower health instantly, as in vanilla, except for a guessed hit that would take a standing character to zero: that one is taken back, and the client waits for the server, which announces a death on its next tick.

### Always, on a client with the mod

- **No revive from an outdated message.** The mod remembers the send time of the message that killed each character and ignores a revive coming from an older one. Real revives (console command, a reconnecting player's character) are sent later and work as before.

Singleplayer is not touched.

## Bandwidth

A health push is the character's affliction list in the game's own format plus **14 bytes** (measured with the game's serializer), and about 5 more bytes of transport header. The affliction list takes 2 bytes plus roughly 6.5 bytes per active affliction.

| Wounds on the character | Push size | At 5 pushes/s | At 20 pushes/s (the cap) |
| :--- | :--- | :--- | :--- |
| 5 | about 55 bytes | 0.3 kB/s | 1.1 kB/s |
| 12 | about 100 bytes | 0.5 kB/s | 2.0 kB/s |
| 30 | about 215 bytes | 1.1 kB/s | 4.3 kB/s |

These are per damaged character and per player with the mod, and only while the character is actually being hit. A push that travels in a network packet of its own costs 28 bytes more. Example: 6 players, 2 creatures under fire with 12 wounds each, 10 hits per second on each: about 2 kB/s per player and 12 kB/s of upload on the server.

Pushes are only sent to players who can see the character (the same distance rule the game uses for position updates), and those players no longer get the 0.25-second health updates. To halve the cap, raise `FlushInterval` in `ServerProject/ServerSource/HealthPushServer.cs` to `0.1`.

## Installation

The package is **not synced in multiplayer**: nobody is forced to have it, and every combination works.

- **On the server** (the host's mod list, or a dedicated server's): everyone gets health more often; players with the mod get the exact result of every hit.
- **On a client**: the client fixes for that player, on any server.

For the full effect, the host and the players enable it. They need the **same version** of the mod: the game identifies a plugin's messages by its package, so a different version is treated like not having the mod.

A client with the mod asks the server once per round whether it has the mod too. A server without it writes one "plugin ... is not loaded" line to its console for that question and otherwise ignores it.

### Checking that it works

Open the debug console (F3) after a round has started, or after joining one in progress.

| Console line on the client | Meaning |
| :--- | :--- |
| `Round started: asking the server whether it has the mod.` followed by `The server has the mod: showing the server's result of every hit.` | Full effect: the server reports every hit to this player. |
| Only `Round started: asking the server ...` | The server does not have the mod, or has a different version of it. The client-only fixes are active. |
| Neither line | The mod is not enabled on this client. |

The server writes `<player> has the mod: sending them the result of every hit.` to its own console for each player it accepted.

## Compatibility

- Built against Barotrauma **1.15.38.1**.
- Patches these game methods with Harmony (through the game's `IHarmonyProvider`). Server: `Character.ServerWritePosition` and `CharacterHealth.ApplyDamage`. Client: `CharacterHealth.ApplyDamage`, `CharacterHealth.ClientRead`, `Character.Kill`, `Character.Revive`, `Character.ClientReadPosition` and `Character.ClientEventRead`. A game update that changes these may require a mod update.
- Mods that rely on a client changing a character's health by itself, ahead of the server, will see that change when the server reports it instead.

## Architecture

- **`SharedProject/SharedSource/`**: Plugin lifecycle (`Plugin.cs`), plugin service handles (`Core/Services.cs`) and the three network messages (`Core/NetProtocol.cs`).
- **`ServerProject/ServerSource/`**: Health push to players with the mod (`HealthPushServer.cs`) and faster health updates for players without it (`FastHealthUpdates.cs`).
- **`ClientProject/ClientSource/`**: Handshake and pushed health (`HealthPushClient.cs`), the damage guess (`PredictedDamagePatch.cs`) and the revive guard (`StaleStatusGuard.cs`).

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
   Use `LinuxClient`/`LinuxServer` or `MacClient`/`MacServer` on other platforms.

### Release Build (Steam Workshop)

Workshop releases must contain **Release** builds for Windows, Linux, and macOS (Client and Server). Build all six targets with `PluginToolbox`:

```bash
dotnet run --project PluginToolbox -c Release --property:BuildProjectReferences=false -- --build
```

The release package is written to `Publish/DeathSyncFix` inside this mod folder (ignored by Git).

## License

Released under the [MIT License](../../LICENSE).
