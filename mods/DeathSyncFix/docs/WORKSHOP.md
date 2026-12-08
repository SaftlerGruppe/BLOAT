# Steam Workshop description

Paste the block below into the Workshop item's description (Steam uses BBCode).
Publish from `Publish/DeathSyncFix` (Release build, all platforms).

```text
[h1]DeathSyncFix[/h1]
Stops creatures in multiplayer from collapsing with an empty health bar and then standing back up with a sliver of health right after being shot down.

[h2]What it fixes[/h2]
In vanilla multiplayer, health updates during sustained fire back off to roughly once every two seconds, so clients guess weapon damage locally and sometimes show a false kill before the server corrects them. Out-of-order position packets can also briefly revive a just-killed target.

[h2]How it works (depending on who has it)[/h2]
[list]
[*][b]Server and player both have it (full fix)[/b]: the server sends exact health updates as hits land (batched within 50 ms) and the client stops guessing weapon damage locally — no false collapses and no health bars jumping back.
[*][b]Server only[/b]: while a character is taking weapon damage, the server attaches health to position updates up to every 0.25 s instead of every 2 s, keeping vanilla clients closely synced with no protocol changes.
[*][b]Client only[/b]: guessed weapon hits can no longer knock a standing target down to zero — the client waits a tick for the server to confirm the kill.
[*][b]Always on a client with the mod[/b]: ignores outdated position packets that would revive a character after a newer death message.
[/list]

[h2]Compatibility[/h2]
[list]
[*]This is a [b]C# plugin[/b] (Barotrauma's official plugin system, no LuaCs).
[*]The mod is [b]not synced in multiplayer[/b]: nobody is forced to subscribe, and server-only, client-only, or combined setups all work. For the full fix, server and client must run the [b]same version[/b].
[*]Singleplayer is untouched. Does not override any vanilla XML content.
[*]Safe to disable or unsubscribe at any time; has no effect on saves.
[/list]

[h2]Source[/h2]
Open source (MIT): https://github.com/SaftlerGruppe/BLOAT/tree/main/mods/DeathSyncFix
No telemetry, no network calls of its own.
```
