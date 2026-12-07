# Steam Workshop description (draft)

Paste the block below into the Workshop item's description (Steam uses BBCode). Not published yet: publish only after
the in-game and multiplayer tests in [PLAN.md](PLAN.md) pass, from `Publish/SonarExpanded` (Release build, all
platforms). A `preview.jpg` is still missing.

```text
[h1]Sonar Expanded[/h1]
Sonar Expanded changes how the submarine's sonar works. You spend most of your time listening instead of pinging, and pinging has downsides.

[h2]Listening[/h2]
[list]
[*]The navigation terminal gets a hydrophone panel. You can hear creatures and other subs from much further away than vanilla sonar shows them.
[*]A scrolling sound display (a waterfall) shows what you hear in one direction. Each creature species looks different on it.
[*]Creatures you hear show up on the sonar as a rough streak in their direction. You know roughly where they are, but not exactly how far away.
[*]Your own sub makes noise too. Engines, speed and machinery make it harder to hear, so you hear best when you slow down or stop.
[/list]

[h2]Pinging[/h2]
[list]
[*]There's a button for a single ping, either all around the sub or in a narrow cone.
[*]A ping shows the exact position of a creature you're hearing, for a few seconds.
[*]Creatures can hear your pings, and after a ping you can't hear much for a few seconds. A cone ping only affects the direction you pinged in.
[*]A faint band on the sonar shows roughly how far away creatures can hear your sub. It's more accurate with a better navigator.
[/list]

[h2]Recognising creatures[/h2]
[list]
[*]The crew learns to recognise each species over time, from being near it and from killing it.
[*]Big creatures are learned quickly, small ones take longer, and a better navigator learns faster.
[*]Once the crew knows a species, its calls show its name, first as a guess and later for certain. Creatures that sound similar can be mixed up.
[*]This carries over for the whole campaign and is shared by the crew.
[/list]

[h2]Other changes[/h2]
[list]
[*]Walls you've pinged stay on the screen longer, but slowly drift out of place as you move.
[*]A sub upgrade lets the hydrophones hear further.
[/list]

[h2]Compatibility[/h2]
[list]
[*]This is a [b]C# plugin[/b] (Barotrauma's official plugin system, no LuaCs). Servers cannot send plugins to players: [b]everyone on a server must subscribe[/b].
[*]Made to run alongside Real Sonar; also works without it.
[*]Creature AI is unchanged: creatures hear your sub exactly as in vanilla.
[*]To go back to vanilla, disable or unsubscribe the mod. Saves stay loadable.
[/list]

[h2]Source[/h2]
Open source (MIT): https://github.com/SaftlerGruppe/BLOAT/tree/main/mods/SonarExpanded
No telemetry, no network calls of its own.
```
