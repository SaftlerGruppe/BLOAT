# Creatures Expanded

**Creatures Expanded** is a planned official `.NET 8` C# plugin mod for [Barotrauma](https://barotraumagame.com/) that turns a level into a living environment. Creatures are already out there when the round starts, some of them busy with each other, and the crew has to drive through it.

> Will be built exclusively with Barotrauma's official C# Plugin API (`IBarotraumaPlugin`). **No LuaCs required.**

> **Status:** planning. There is no playable mod yet. The design is agreed ([docs/DESIGN.md](docs/DESIGN.md)), the technical checks are done ([docs/research/CHECKS.md](docs/research/CHECKS.md)) and a draft plan exists ([docs/PLAN.md](docs/PLAN.md)). Everything below describes what the mod is meant to do.

## Why

In the base game, monsters are not in the level. They are events. The game creates every creature when the round starts, keeps it hidden, and puts it into the water when its moment comes: on the route, typically 90 m or more ahead of the submarine; in a cave, wreck or ruin, when the crew gets close.

That has three effects we want to get rid of:

- **The sea is empty until something attacks.** [Sonar Expanded](../SonarExpanded/README.md) gives the crew hydrophones that hear many times farther than vanilla sonar shows. Most of that range has nothing in it, because nothing exists there yet.
- **Creatures can appear where you could have noticed.** With a long-range sonar or after listening carefully, a group that was not there a moment ago is suddenly there. That punishes exactly the careful play (listen, drive, listen) that good sonar is supposed to reward.
- **Encounters feel like waves, not like wildlife.** Creatures exist only to attack the submarine. They are never somewhere for their own reasons, and they never meet each other before they meet you.

## What it is meant to do

### The level is populated from the start

- Every group of creatures the level's events hold is given a spot at round start: cave, wreck and ruin groups at their place, route groups around the stretch of the route where their event would have happened.
- The mod **creates no creatures of its own**. It places the ones the game (and any creature mod) has already made for this level. A level holds 10 to 84 of them in the base game and 76 to 147 with Barotraumatic.
- Far from the crew, creatures stand still, as far-away creatures always do in Barotrauma. Nothing is simulated where nobody is.

### Nothing appears where you could notice it

- A group is never put into the water inside your sonar range, within earshot of your hydrophones, or in a diver's view.
- The mod also remembers what the crew has observed lately. If you just listened into an area and it was empty, a group cannot "have been there all along": it has to come from somewhere it could really have swum from in the time since.
- Other sonar mods are handled through two settings (how far their hydrophones hear, how far a directional ping reaches). The mod never checks which mods are loaded.

### Attacks arrive, they do not appear

- The game keeps deciding **when** it is time for an attack, with its own pacing. Barotraumatic's difficulty works unchanged, because the mod reads the same events.
- When an attack is due, a group that is already in the level is brought in: the mod moves it along the level's own route toward a point ahead of the submarine, and lets it go there. With Sonar Expanded the approach can be heard.
- From that point on the creatures find the submarine by themselves, as they do in the base game. **A crew that runs silent may be passed by.**
- If the crew has already noticed that group where it is, it stays, and a different group arrives from out of earshot.

### Creatures deal with each other

- Which creature attacks, avoids, ignores or eats which other one is read from the creatures' own data. With Barotraumatic that is about 139,000 pairs; four in ten attack.
- Groups are placed apart by default, so the level is not one constant brawl. Fights happen where they make a scene.
- **Two or three staged scenes per level**, built only from that level's own creatures: a group feeding on a carcass, a fight that breaks out as you arrive, a lair with the remains of its prey, an old battlefield with nothing alive.

### Same pressure, more flavour

- A trip through a level should be about as dangerous as without the mod. Only what a normal trip would meet is placed; events the base game would never have triggered stay with the game.
- Missions keep their creatures, numbers and triggers. Mission targets start away from creatures that would kill them, and a beacon station's swarm arrives from afar instead of appearing next to the crew.
- Loot stays as it is.

### Works with any creature mod

- The mod never names a species and never checks for another mod. It reads what every creature declares about itself: targets, combat strength, group, speed, size, sounds.
- [Barotraumatic](https://steamcommunity.com/sharedfiles/filedetails/?id=2518816103) is the reference for testing, because it is the largest: with it loaded the game has 376 species.

### Multiplayer

- The mod runs on the server (or in singleplayer). **Players who join a server do not need it.**
- One thing needs it on the client too: hearing far-away groups on the hydrophones. A client that also installs the mod gets their positions from the server. Nobody has to.

## What it deliberately does not do (first version)

- **It does not change how creatures behave.** Their AI is untouched. They are placed, they wake when the crew comes near, and they react with their own senses. This is what keeps it compatible with creature mods that rely on special attack patterns.
- It does not simulate roaming, hunting or fights far from the crew.
- It does not add creatures, and it does not change loot or mission rewards.

## Possible later: tactics around the submarine

Once creatures live in the level, the same mod is the natural place to also change **what they do when they reach a submarine**: how a group attacks a hull, and what creatures do once they are inside. For example a group that picks its approach instead of all hitting the nearest wall, breaks off and comes back, or behaves differently inside the submarine than outside.

This is an idea, not part of the plan. It means changing creature behaviour, which the first version avoids on purpose (see above and [docs/DESIGN.md](docs/DESIGN.md), D9 and section 4). If it is done, it would start with adjusting the numbers creatures already have, so that it keeps working with any creature mod.

## How it will be built

- A C# plugin in the official `BaseBaroPlugin` layout, server-side, with an optional client part. No XML overrides.
- Four small hooks into the game: two on monster events (to register a group and to see when its event is due), one on the beacon mission, and one on the game's pacing value that is only added if play shows it is needed. None on creature AI.
- Tested through [BaroRemote](../BaroRemote/README.md). Its `events_list` tool was added for this mod, to count what a real level holds.
- Milestones M0 to M8 are in [docs/PLAN.md](docs/PLAN.md). M0, the project skeleton and a set of small trials, has not started.

## Documentation

- [docs/DESIGN.md](docs/DESIGN.md): the design decisions (D1 to D24) and how a level is meant to play.
- [docs/PLAN.md](docs/PLAN.md): the technical plan and milestones (draft).
- [docs/research/CHECKS.md](docs/research/CHECKS.md): the technical checks, with numbers from real levels, vanilla and with Barotraumatic.
- [docs/research/](docs/research/): how creatures enter a level today, how they can be noticed, source notes, and the earlier "DistantSpawns" draft this mod replaces.

## License

Released under the [MIT License](../../LICENSE).
