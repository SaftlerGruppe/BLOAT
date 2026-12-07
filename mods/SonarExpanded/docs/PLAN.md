# Sonar Expanded — Technical Plan

Status: **Draft, 2026-12-07.** Nothing built yet. The behaviour this plan implements is fixed in [`DESIGN.md`](DESIGN.md)
(decisions D1–D32). Mod name **Sonar Expanded**, folder `SonarExpanded`, identifier prefix `bloat_sonarexpanded_`.
Target game version **1.15.34.1**.

Sources: game source `FakeFishGames/Barotrauma` master at `d0f6921` (matches 1.15.34.1), the installed game's `Content/`
XML, official docs `Regalis11/BaroModDoc` `docs/Plugins/`, and the existing BLOAT plugins. The full research notes,
with file:line citations, are in [`research/`](research/):
[`plugin_api.md`](research/plugin_api.md), [`sonar_code.md`](research/sonar_code.md),
[`audio_hearing.md`](research/audio_hearing.md). Line numbers below are at `d0f6921`.

---

## 1. Architecture in one picture

```text
 XML content (shipped in the plugin package)
   ItemExtensions  -> adds our component to every item tagged "navterminal" (no override, Real Sonar safe)
   UpgradeModules  -> hydrophone range upgrade (+10 %/level), read by our code
   Texts           -> English.xml (+ translations later)

 Plugin (official IBarotraumaPlugin, .NET 8, BaseBaroPlugin layout)
   SharedProject
     SonarExpandedConsole : ItemComponent   one per nav terminal; owns all mod state for that terminal
     Ping control       server-authoritative single ping, cooldown, broadcast
     Signature library  campaign save hook (server / singleplayer), synced to clients
     Net protocol       version handshake + messages (pattern from DeathSyncFix)
     Settings           hotkey (per player), server tuning values
   ClientProject
     Hearing            sound events -> propagation -> contacts (bearing, level, smear)
     Fingerprints       per-sound spectral profile from the game's decoded PCM (worker thread)
     Waterfall          renders the beam's spectrum, Set gain, ping scramble
     Sonar overlay      wall memory, contact smears, edge ticks, extended zoom, 2x directional reach
     Listening panel    GUI next to the sonar frame
     Harmony patches    Sonar internals only (zoom, ping reach, blip drawing)
   ServerProject
     Ping gate          keeps creature loudness vanilla; validates PING requests
     Gunner contacts    coarse bearing-only contacts for AI gunners
```

Principles:
- **Never override** `navterminal`, `shuttlenavterminal` or `sonarmonitor` XML, and **never change `Sonar.Range`**.
  Read the runtime `Range` for every rule (D25).
- **Creature AI stays vanilla** (D32). Everything that changes what a creature hears (ping loudness, sector) keeps
  vanilla values. Extended reach and zoom are **client-side display** only.
- **Harmony only for Sonar internals.** Everything else uses official services (`IItemComponentRegistrar`,
  `IGameNetwork`, settings, campaign save hooks).
- Every patch **early-outs** unless the Sonar belongs to an item that has our component (the handheld sonar,
  sonar monitor and beacon sonars run the same code).
- Singleplayer and multiplayer from the start; all players and the server need the mod (component index order).

---

## 2. Facts that shape the plan

**Plugin platform** (research/plugin_api.md)
- Harmony is an official service (`IHarmonyProvider`). We compile against NuGet HarmonyX 2.16.0 and use the game's
  copy at runtime; patches are undone automatically on unload. Same as BotSwitcher and DeathSyncFix.
- `Sonar`, `SonarBlip`, `SonarTransducer` are `internal`; `ActivePing` is a private nested class. We need
  `UsePublicizedAssemblies=true` (or `AccessTools` by name). Decision: **publicized assemblies** (much less reflection
  noise; the template supports it). The publicized references only help at compile time: plugins load in a normal
  `AssemblyLoadContext`, so the runtime still checks access. The plugin therefore declares
  `[assembly: IgnoresAccessChecksTo("Barotrauma")]` (`"DedicatedServer"` on the server, plus `"BarotraumaCore"`),
  which .NET honours for this assembly only (`SharedSource/Core/IgnoresAccessChecksToAttribute.cs`, added in M1).
- Lifecycle: our Text files load before `Init()`; settings load **after** `OnContentLoaded()`; no settings change event.
- Campaign data: official `PluginCampaignSaveDelegate` / `PluginCampaignLoadDelegate` hooks give us our own XML element
  in the save. In multiplayer only the server saves.
- Network: plugin messages are reliable; `Send` does nothing in singleplayer, so the same code path works.
- No official rebindable keys: store the key in our own per-player setting and read `PlayerInput.KeyHit`, skipping
  while a text box has focus (as vanilla does).
- The template references Barotrauma packages with `Version="*"`, which currently resolves to 1.15.36.1.
  **Pin the version** for this mod.

**Attaching to the terminal** (research/sonar_code.md §ItemExtensions)
- 1.15.34.1 has an `ItemExtensions` content type: extra components added to existing items by identifier or tag,
  without overriding them (`ItemPrefab.cs:664-690`). Real Sonar keeps the `navterminal` tag, so `tags="navterminal"`
  catches the nav terminal and the shuttle terminal, with or without Real Sonar.

**Vanilla sonar behaviour we must work with** (research/sonar_code.md)
- Active mode pings automatically every 2 s (`PingFrequency` 0.5) on **every machine separately**; pings are not synced,
  only mode, zoom, directional flag and direction are. `item.Use` at the start of a ping fires the `OnUse` effects
  (Real Sonar's damage).
- Wall blips are cut at 1x Range at any zoom and live at most ~8 s. `Level.GetCells(source, 7)` covers only ~14–16k
  units, too short for 2x 12000. Item/character echo reach is `Range·State/zoom²`, so zoom 0.5 would quadruple it
  unless capped.
- `zoom` is written with an unclamped ranged float; zoom < 1 must never reach the net writers, and the server echo
  would overwrite a local zoom < 1.
- The shared 500-blip throttle means long wall memory must live in our own list.
- `SonarBlip.Position` is in world coordinates, so vanilla tracks the sub perfectly; drift is an offset we add.
- The directional ring can already be dragged in passive mode when `useDirectionalPing` is on.
- Sonar reads no skill; Steering uses `GetSkillLevel(Tags.HelmSkill)`.

**Sound and hearing** (research/audio_hearing.md)
- Non-streamed sounds are fully decoded in memory (`OggSound.sampleBuffer`, 600 Hz `muffleBuffer`). All 449 vanilla
  creature sound files (~39 MB) are non-streamed. Fingerprints are cheap (< 1 ms per clip).
- A prefix on `SoundPlayer.PlaySound(Sound, Vector2, …)` sees **every** creature sound attempt before the listener
  distance cull, including hidden-on-sonar creatures. Pair it with a `Character.PlaySound` prefix/postfix to know
  which character made it.
- **Hard limit:** characters beyond `DisableDistance` (25000 units ≈ 250 m) are disabled and make no sound; on MP
  clients the same happens after 3.5 s without position updates. Far contacts need **synthetic calls** from the
  creature's own `Params.Sounds` and `SoundInterval`.
- Rock check: the level is one static body of cave-cell fixtures (`CollisionLevel`). `Submarine.PickBody` /
  `GameMain.World.RayCast` work; main thread only; cache per contact at 2–4 Hz.
- Own noise: `Submarine.Velocity`, `Engine.Force`/`CurrentVolume`, `Reactor.FissionRate`, `Pump.CurrFlow`, per-character
  `AiTarget.SoundRange`, `Repairable.CurrentFixer`.
- Biome: `Level.Loaded.LevelData.Biome.Identifier`; each biome has its own water ambience loop we can fingerprint for
  the noise floor.

---

## 3. Components

### 3.1 SonarExpandedConsole (shared ItemComponent)
- Registered with `IItemComponentRegistrar`, attached by `ItemExtensions` with `tags="navterminal"`.
- Own `<GuiFrame>` with `linkuitocomponent="Sonar"` and `allowuioverlap="true"`, positioned at runtime against
  `sonar.GuiFrame.Rect` (Real Sonar shifts the frame). Rebuilt on resolution change.
- Holds per-terminal state: listening bearing, last ping time (cooldown), contacts, wall memory.
- Implements client/server serialization for the listening bearing and ping requests (`item.CreateClientEvent`).
- The operating character comes from `UpdateHUDComponentSpecific(character)` on the client and
  `SelectedItem == item || item.linkedTo.Contains(SelectedItem)` on the server.

### 3.2 Hearing pipeline (client)
1. **Events.** Harmony prefixes record `(character, sound, position, range, volume, time)` for creature calls.
   Dedupe looping status-effect sounds. Synthesise calls for creatures that are disabled (beyond 250 m or stale on
   MP clients), using their `Params.Sounds` + `SoundInterval` and the synced AI state.
2. **Continuous sources.** Each frame (throttled): character swim noise `sqrt(Mass/10)·speed·2·Noise`, enemy subs'
   engines/turrets via their AITargets, the biome ambient floor.
3. **Propagation.** Audible if `distance ≤ 10 × vanilla range × upgrade × biome factor`. Level by distance only
   (D15). Rock damping from a cached raycast (cells crossed), refreshed 2–4 Hz, staggered (D16).
4. **Self-noise.** Flow noise from speed (low band), engine comb from `Engine.Force`, machinery masks fully, crew and
   repair noise muffled to the low band (D21–D23).
5. **Contacts.** Grouped by source entity internally, shown only as: bearing, a range smear whose length comes from
   loudness, and a class hint (size, creature vs machine). Far or faint contacts are bearing-only (D19).
6. **Range fix.** When our ping's wavefront passes a contact's true position (inside reach and sector, not behind
   rock), the contact gets a measured range. Afterwards the range uncertainty grows back at a rate set by Helm
   skill (3 s → 20 s) and the contact's swim noise (D29). Silent contacts fade.

### 3.3 Fingerprints and waterfall (client)
- Lazily per `Sound.Filename` on a worker thread: STFT of the decoded PCM into ~160 log bands (40 Hz–4 kHz), stored
  as a small byte array. Read PCM through the publicized `OggSound.sampleBuffer`; NVorbis is a fallback.
- The waterfall for the beam bearing sums the fingerprints of audible events and continuous sources, scaled by
  propagation, plus self-noise and the biome floor; 10 rows/s into a `Texture2D` ring buffer.
- **Set gain**: one-shot rescale to the current level percentiles (D4).
- **Ping scramble**: our own ping's fingerprint plus synthetic wall echoes and a reverb tail, longer in tight caves
  (estimated from the distance to nearby cave cells), only for the pinged sector (D28).
- Skill sharpness: low Helm skill blurs the image (the mockups' low-skill filter).

### 3.4 Sonar overlay (client, Harmony)
- **Extended zoom 0.5–4**: replace the slider's `OnMoved` delegate in a `Sonar.CreateGUI` postfix (also covers the
  mouse wheel); clamp zoom ≥ 1 around net writes and around `Sonar.Update`; restore the local value after the server
  echo.
- **2x directional reach and circular cap**: own wall sampler (replacing prefix on the private `CreateBlipsForLine`
  for active pings on our terminals) plus deeper `GetCells`; cap item/character echoes of the circular ping at 1x Range
  when zoomed out.
- **Wall memory**: wall points from each ping go into our own list (world position + sub position at ping time).
  Displayed position = world position + accumulated drift (10 % → 2 % of distance travelled, by skill, random bias per
  ping). Lifetime = vanilla fade at Helm 0 → 60 s at Helm 100 (D30–D31). Reference sub: Steering's `ControlledSub`.
- **Drawing**: temporarily insert copies of memory/contact blips into the blip list inside `Sonar.DrawSonar`
  (prefix + postfix), so they render in vanilla's additive pass under the screen overlay. Edge ticks and beam lines
  via `sonarView.OnDraw`.
- **No labels on the map** (D5).

### 3.5 Captain ping (shared)
- PING button and hotkey send a request; the server checks the cooldown and broadcasts "ping now, circular or
  directional, direction d". Every machine runs one vanilla ping cycle through the normal path, so `item.Use` still
  fires and Real Sonar's `OnUse` effects work.
- Creature loudness stays vanilla: zoom clamped ≥ 1 during `Sonar.Update`, `Range` untouched. Because `Range` is not
  changed, **Real Sonar's damage keeps its normal reach**; the 2x directional reach only affects what we display.
- See Q1 for whether vanilla's continuous Active mode stays.

### 3.6 Signatures (shared)
- Matching by **call sound files** (Q4, option C in section 8): a saved signature is the captain's typed name plus
  the set of call sound files heard while naming it. A later call suggests every name whose set contains that file
  (`Hammerhead / Golden Hammerhead?` when creatures share a call). Works for any creature mod (D10).
- Save button → server (or local in singleplayer) → stored in our campaign save element → broadcast to clients on
  change and on join.
- Suggestions appear only for a contact whose **call** was heard (D8) and only above the Helm threshold (D7).

### 3.7 AI gunners (server)
- Coarse hearing on the server (event capture + propagation, no fingerprints) gives bearing-only contacts for AI
  turret operators to pre-aim. **Needs its own research** (how `AIObjectiveOperateItem` / turret AI pick targets).

### 3.8 Upgrade
- `UpgradeModules` XML with an upgrade that changes no vanilla property; our code reads
  `item.GetUpgrade(id)?.Level` and multiplies hydrophone range by `1 + 0.1·level` (D12). Must not touch
  `Sonar.Range`. Whether an upgrade with no property changes is accepted needs a test.

---

## 4. Harmony patches (client unless noted)

| # | Target | Kind | Purpose | Risk |
|---|---|---|---|---|
| H1 | `Sonar.CreateGUI` | postfix | Zoom slider 0.5–4 (replace `OnMoved`), add `sonarView.OnDraw` for ticks/beam | Low |
| H2 | `Sonar.OnItemLoaded` | postfix | Re-sync the slider with extended zoom | Low |
| H3 | `Sonar.ClientEventWrite` / `ServerEventWrite` | prefix + postfix | Clamp zoom ≥ 1 while writing | Low |
| H4 | `Sonar.ClientEventRead` | postfix | Keep local zoom < 1 after the server echo | Low |
| H5 | `Sonar.Update` (shared, also server) | prefix + postfix + finalizer | Zoom ≥ 1 during the call (vanilla creature loudness); gate pings for the captain ping | Low–medium |
| H6 | `Sonar.UpdateHUDComponentSpecific` | prefix + postfix | Ring usable while listening; echo processor for 2x reach, range fixes, circular cap | Medium |
| H7 | `Sonar.CreateBlipsForLine` (private) | replacing prefix on our terminals | Own wall sampler: 2x cone reach, correct fade, feeds wall memory | Medium (copied logic can drift) |
| H8 | `Sonar.Ping` (private) | prefix, or transpiler on the literal 7 | Deeper `GetCells`; cap circular echoes when zoomed out | Medium–high |
| H9 | `Sonar.DrawSonar` (private) | prefix + postfix | Insert memory/contact blip copies for drawing | Medium |
| H10 | `SoundPlayer.PlaySound(Sound, Vector2, …)` | prefix | Record creature sound events | Low |
| H11 | `Character.PlaySound` | prefix + postfix | Tag which character is playing (thread-static) | Low |

Not patchable (inlined or constants): `SetPingDirection`, the `Zoom`/`Range`/`DisplayScale`/`UseDirectionalPing`/
`CurrentMode` accessors, lambdas, `MinZoom`/`MaxZoom`, `PingFrequency`, `DirectionalPingSector`, the 500 throttle.

---

## 5. Milestones

Each milestone ends with a test in singleplayer and on a dedicated server with two clients, **with and without
Real Sonar**, and with LuaCs disabled.

| M | Content | Done when |
|---|---|---|
| M0 | Skeleton: project from the BLOAT template (pinned game version, publicized assemblies), `ItemExtensions` attaching the console component to nav terminals, empty panel placed next to the sonar frame. The version handshake moves to M5, with the first network messages. **Code done 2026-12-07** (component `SonarExpandedConsole`; builds for all platforms); in game (Windows, 2026-12-07) the panel shows on the nav terminal and can be dragged like the interactions panel, also with Real Sonar enabled, and adding the mod to an existing save works. Pending: shuttle terminal, clean unload, and a save made with the mod loading without it | Panel shows on nav + shuttle terminals, also with Real Sonar; clean unload; a save made with the mod loads without it |
| M1 | Display: extended zoom 0.5, circular cap, 2x directional reach (display only). **Code done 2026-12-07**, builds for all platforms; works in game (Windows, singleplayer, with and without Real Sonar); multiplayer test pending. See the M1/M2 notes below | Zoom 0.5 works in MP without desync; creatures still react as in vanilla |
| M2 | Wall memory with dead reckoning and drift by skill. **Code done 2026-12-07** together with M1. In game (Windows, singleplayer, with and without Real Sonar) M1 and the active-ping memory work; walls lit by passive noise were added to the memory afterwards and work too (tested 2026-12-07, also the new panel position under the sonar) | Outlines persist/drift as in the mockups; a ping corrects them |
| M3 | Hearing core: event capture, synthetic far calls, propagation, rock check, self-noise, biome floor; contact smears and edge ticks; debug overlay | Contacts match the design rules in test levels; < 1 ms/frame budget |
| M4 | Waterfall: fingerprints, renderer, beam on the ring in passive, Set gain, ping scramble, skill blur | Waterfall looks like the mockups for real creatures |
| M5 | Captain ping: button, hotkey setting, cooldown, server broadcast, range fix and regrowth | Ping works in SP/MP; Real Sonar's effects still fire once per ping |
| M6 | Signatures: naming, Save, suggestions, campaign storage and sync, English texts | Names survive save/load in SP and MP |
| M7 | Upgrade module and AI gunner bearing contacts (after their research) | Upgrade scales hearing only; AI gunners pre-aim |
| M8 | Balance pass, README, Workshop page, Release builds for Windows/Linux/macOS | Ready to publish |

### M1/M2 implementation notes (2026-12-07)

Code: `ClientProject/ClientSource/Display/` (`ExtendedZoom`, `SonarPingPatches`, `WallMemory`, `SonarDisplay`) and
`SharedProject/SharedSource/Patches/SonarUpdatePatch.cs`. Every Sonar patch acts only on nav terminals that carry
`SonarExpandedConsole`; the zoom slider is taken over by prefab tag `navterminal`, because `Sonar.CreateGUI` runs
before our component exists.

- **Zoom 0.5–4.** The slider's `OnMoved` delegate is replaced (mouse wheel included) and the vanilla one is put back
  on unload. Zoom < 1 never leaves the client: `ClientEventWrite` sends 1, `ClientEventRead` keeps the local value
  after the server's echo, and `Sonar.Update` (creature loudness, also singleplayer) runs at zoom 1.
- **Circular ping capped.** While zoomed out, `UpdateHUDComponentSpecific` runs at zoom 1 with the zoom-1 display
  scale, so pings, flow and disruption blips, nearby level objects, long-range blips and the docking auto-zoom
  behave exactly as vanilla at zoom 1. Zoom changes made during the call (wheel, docking) are kept.
- **Directional 2x.** A `Ping` prefix runs vanilla's logic at zoom 1 with a display scale for 2x the range, so the
  wave, walls, creatures and items reach 2x Range in the same 2 seconds. A postfix adds the level cells beyond
  vanilla's 7-cell search (only edges in the swept band and the sector). `Range`, creature loudness and Real Sonar
  are untouched.
- **Ping circle.** `DrawSonar` scales the current ping's `State` while drawing so the circle matches the real reach:
  the circular ping stops halfway out at zoom 0.5 (its circle is still half bright when the ping ends), and a
  directional ping fades out as it leaves the display at zoom ≥ 1.
- **Wall memory.** Wall echoes of our active pings are moved out of vanilla's blip list (a sentinel blip marks where
  each `CreateBlipsForLine` call started) into `WallMemory`, and drawn back in by inserting them into the list for the
  duration of `DrawSonar`. Vanilla's 500-blip throttle is mimicked by counting outlines still inside their vanilla
  lifetime. Lifetime: vanilla at Helm 0, 60 s at Helm 100 (same brightness curve, stretched). Dead reckoning: a
  single error vector grows with distance travelled (10% → 2% by Helm skill) in a direction that wanders a little
  each ping; each outline is shown off by the error gathered since it was captured. When a ping's wave passes a
  place, older outlines there are dropped. Cleared on level change or a jump over 5000 units; capped at 12000.
- **Passive echoes in the memory** (D18, added after the first test). Vanilla's passive pings (a noise source such as
  our own sub lighting up the walls around it, about once a second while in range) are captured the same way. Each
  new passive blip only replaces dimmer remembered blips within vanilla's own dedupe distance (200 units at zoom 1,
  found through a 200-unit grid), so repeats do not stack but older outlines around them stay. A first version
  cleared everything inside the echo's reach, which made known outlines blink out on every update. Passive echoes
  do not change the drift direction.
- **Default panel position.** All vanilla terminal UIs allow overlap, so the game does not move them apart, and the
  old spot left of the sonar was the linked status monitor's own slot. The panel now defaults to the strip under the
  sonar display (free with and without a status monitor and with Real Sonar), so it is wide and low: waterfall on
  the left, title, name box and buttons on the right.
- Helm skill comes from the character viewing the terminal (`UpdateHUDComponentSpecific`'s `character`).


---

## 6. Questions

Answered 2026-12-07:

| # | Question | Answer |
|---|---|---|
| Q1 | Does vanilla's continuous Active mode stay alongside the single captain PING? | **Yes**, as an option. The lever keeps vanilla's 2 s auto-ping; PING/hotkey sends one ping (with cooldown) while passive. |
| Q2 | Upgrade category? | **Vanilla "monitors"** category. That it also lists the sonar and status monitors is accepted. |
| Q3 | Real Sonar's damage does not extend with the 2x directional ping, because `Range` stays untouched. | **Accepted** (the user would have liked it extended, but simpler and safer wins). |
| Q5 | Final mod name and prefix | **Sonar Expanded**, prefix `bloat_sonarexpanded_` (2026-12-07). |
| Q6 | Hydrophones on the shuttle terminal? | **Yes.** `tags="navterminal"` covers both. |
| Q4 | Signature matching? | **C, call sound files** (section 8). |
| Q8 | Vanilla spawns path monsters only 90–150 m ahead, so most of the 10x hearing range is empty (section 7). | **Fix it in a separate companion mod** that spawns path monsters farther ahead. This mod works without it and recommends it. Plan: [`../../DistantSpawns/docs/PLAN.md`](../../DistantSpawns/docs/PLAN.md). |

Still open:

| # | Question |
|---|---|
| Q7 | Research still needed: AI turret targeting hooks (M7); whether an upgrade with no property changes is valid; NVorbis runtime loading (fallback only). |

---

## 7. Creature spawning and what it means for hearing

Checked in `Shared/Events/MonsterEvent.cs`, `EventManager.cs`, `EventSet.cs` at `d0f6921` and the installed
`Content/randomevents_campaign.xml`.

- Monsters come from random **event sets** run by the server (or singleplayer). A set becomes eligible once the sub has
  travelled far enough or enough mission time has passed (`EventManager.cs:873-874`), the level's intensity is in the
  set's window (`:879`) and the event cooldown is over (`:972`).
- **Path monsters** (`spawntype="mainpath,sidepath"`, 502 of ~1050 vanilla campaign monster events): spawn at the
  nearest point of interest that is at least `0.9 × Sonar.DefaultSonarRange` = **90 m** from every player sub,
  preferring points **ahead** of the sub (`MonsterEvent.cs:299-379`, `GetMinDistanceToSub` `:456-469`). If the closest
  valid point is over 150 m away it waits until the sub comes closer (`:365-379`). So they usually appear **90–150 m
  ahead**, just outside vanilla sonar range. Note: this uses the fixed default 10000, so with Real Sonar's 120 m nav
  range they can appear inside the display.
- **Cave / ruin / wreck / beacon monsters** (63 / 152 / 223 / 92 events): wait until a player sub is within **80 / 50 /
  30 / 30 m** of the spot, and not while there's a direct line of sight from a player character (`:537-605`).
- **Abyss monsters** (18 events, e.g. the **endworm**): only while a player sub is below the abyss line, and at least
  **2 × 90 = 180 m** away (`:464-467`, `:633-646`).
- After spawning, a creature farther than its own `DisableDistance` from every player is frozen (`Character.cs:3700-3744`).
  The default is **250 m**, but it is per creature: endworm, charybdis, latcher and cyborg worm use **1000 m**,
  moloch and golden hammerhead 300 m, swarmfeeders 100 m. The big abyss monsters also have `DistantSonarRange` 300 m:
  vanilla already shows them as long-distance sonar blips out to 300 m.

Consequences:
- Nothing can be heard **before** it spawns; that is fine and keeps the event system untouched. With 10x hearing,
  path monsters are typically heard right as they appear 90–150 m ahead: early warning, bearing only.
- An endworm appears at 180 m or more and stays active out to 1 km, so it is a real, moving source the whole time. Only
  creatures beyond their own freeze distance (mostly small ones, 250 m) need synthetic calls at their frozen position.

---

## 8. Signature matching options (Q4)

| Option | How it works | Pros | Cons |
|---|---|---|---|
| A. Species | Save stores `species → name`; any later call from that species gets the suggestion | Simplest, never wrong if the name was right | Unrealistic: creatures that share sounds (many Barotraumatic species reuse vanilla calls) are still told apart |
| B. Sound similarity | Save stores the fingerprints of the calls heard; later calls are compared to them, best match above a threshold is suggested | Most realistic; noise and skill naturally affect accuracy; mistakes possible | Most work; thresholds need tuning; fingerprints must be stored in the save |
| C. Call files (recommended) | Save stores the set of call sound files heard while naming; a later call suggests every name whose set contains that file (`Hammerhead / Golden Hammerhead?` when they share a call) | Cheap, deterministic, works for any creature mod; creatures that sound the same are confused, like in reality; noise/skill can gate recognition by signal-to-noise | Two different files that sound alike are still told apart |
