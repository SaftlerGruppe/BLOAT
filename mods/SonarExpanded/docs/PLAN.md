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

### 3.5 Controls (shared) — agreed 2026-12-07 (Q9)

**How vanilla's controls work today** (client `Sonar.cs` and `Steering.cs` at 1.15.34.1):
- **Mode lever**: Passive, or Active = a ping every 2 s for as long as it is on. There is no single ping. The ping
  direction and shape are read when each ping starts (`SH:208-224`).
- **Directional switch**: shows the ring and makes every ping a 30° cone. While it is off the ring is hidden, so the
  direction cannot be set in advance (the clunkiness found in testing).
- **Ring**: the direction can only be changed by grabbing the handle itself (within ±15° of the current direction,
  `MouseInDirectionalPingRing`), then dragging. Clicking elsewhere on the ring does nothing. The ring band never
  steers; inside it, left mouse steers the sub.
- **Zoom**: slider, or the mouse wheel over the display. Zoom also changes how loud a ping is to monsters (fixed in M1
  by keeping the update at zoom 1).
- **Keyboard**: WASD steers (Shift for fast steering) while at the terminal. There are no sonar keys at all.
- **Multiplayer**: the client sends mode, zoom and direction to the server after a short delay; the direction is only
  sent while directional is on.
- **Our M4 listening beam** reuses the ring, so it only exists while directional is on: listening on a bearing forces
  every ping to be directional.

**Proposal**
1. **Lever stays** as vanilla (Q1): Passive, or Active with the 2 s auto-ping. On the nav terminal its lamps are
   labelled **Manual** and **Auto** (user, 2026-12-07), which says what the lever does now; the sonar
   monitor and the handheld sonar keep vanilla's words.
2. **PING** button and a hotkey: one ping now, while passive. The button is big and round like vanilla's docking
   button, just right of vanilla's sonar panel (top right; the user's choice after the first build had it small on
   our panel). It uses the shape the directional switch
   is set to. At most one ping in flight, so the cooldown is the ping's own 2 s: a manual ping never pings faster than
   the auto-ping. The button shows when it is ready.
3. **Ring always available**: shown and draggable in both shapes (dimmer when the next ping is circular), so the
   bearing can be set before switching to directional. Clicking anywhere on the ring jumps the bearing there;
   dragging sweeps it.
4. **One bearing** for both the next directional ping and the listening beam.
5. **Hearing is always all round; the ring only picks what the waterfall shows** (decided 2026-12-07). Every heard
   contact is drawn on the sonar map whatever the bearing (as in M3). The waterfall always shows the sound from the
   ring's bearing, in both ping shapes. No "all round" waterfall mix and no listening setting on the panel.
6. **Ctrl + click on the display** points the bearing at that spot, e.g. at a smear; the click does not steer.
   (Right-click was the first idea, but it is the game's default "Deselect" and leaves the terminal.)
7. **Keys** (own per-player settings, only while the nav terminal is selected and no text box has focus; defaults
   chosen to avoid WASD, Shift and the default bindings): Ping `F`, Toggle directional `U`, Rotate bearing left/right
   with the arrow keys (hold; three times faster with Shift).
8. **Bearing readout** in the waterfall's corner text in degrees, 000 = up, clockwise, so the crew can call bearings
   out loud.
9. **Multiplayer**: a manual ping goes through the server, which checks the cooldown and tells every machine to run
   one vanilla ping cycle with the given shape and direction, so `item.Use` and Real Sonar's `OnUse` effects fire
   once per ping. The bearing stays local to the person at the terminal.
10. **Range fix and regrowth** (D29) stay in this milestone: they are what a ping gives a heard contact.
    **Built 2026-12-07.** The ping patch passes vanilla's wave front radii (world units) to
    `HearingModel.AddPingSweep`; a heard contact inside the band and sector, with no rock cells on its ray, not in a
    hull and not `HideInSonar`, gets `RangeFixTime`/`FixedRange`. Uncertainty and range estimate are then blended
    from the fix (uncertainty 0.03) back to the passive guess (`RangeFixRecovery`). Works in game (user, Windows, singleplayer, 2026-12-07).
    Same day (user): the corner text no longer shows a range, only bearing and class (D5).

Kept from the earlier captain-ping plan: creature loudness stays vanilla (zoom clamped to at least 1 during
`Sonar.Update`, `Range` untouched). Because `Range` is not changed, **Real Sonar's damage keeps its normal reach**;
the 2x directional reach only affects what we display.

### 3.6 Signatures (shared)
- Matching by **call sound files** (Q4, option C in section 8): a saved signature is the captain's typed name plus
  the set of call sound files heard while naming it. A later call suggests every name whose set contains that file
  (`Hammerhead / Golden Hammerhead?` when creatures share a call). Works for any creature mod (D10).
- Save button → server (or local in singleplayer) → stored in our campaign save element → broadcast to clients on
  change and on join.
- Suggestions appear only for a contact whose **call** was heard (D8) and only above the Helm threshold (D7).
- **Replaced the same day (D37): automatic recognition, no typing** (`Naming/Familiarity.cs`). A first version with
  manual naming (name box, Save, call-file signatures) was built and dropped before testing.
  - Counting (server in multiplayer, this machine in singleplayer), once a second from the terminals' update: every
    living creature (`EnemyAIController`, not human) within any player-sub nav terminal's `Sonar.Range` gains
    1/60 point; a creature whose `CauseOfDeath.Killer` is on team 1 or 2 gains 3 points once (turrets credit their
    operator). Points and the largest mass seen are kept per species name.
  - Need: `clamp(4 * (250 / mass)^0.4, 4, 16) * lerp(1, 0.5, Helm)`. Suggestion from half, name from all of it.
  - Corner text: only for a contact with a call heard in the last 120 s (D8). Candidates are its own species plus
    every species this terminal heard making the same call files; the known ones are listed with `?`, a single fully
    known one without. Names from `Character.<species>` texts.
  - Storage and sync: campaign save/load hooks (`bloat_sonarexpanded_familiarity` element); the server broadcasts
    the book as text at most every 5 s when it changed, after a load, and to each client that joins
    (`PluginClientJoinedRoundDelegate`).
  - Tested 2026-12-07 (user, Windows, singleplayer): works. Multiplayer not tested yet.

### 3.7 Upgrade
- `UpgradeModules` XML with an upgrade that changes no vanilla property; our code reads
  `item.GetUpgrade(id)?.Level` and multiplies hydrophone range by `1 + 0.1·level` (D12). Must not touch
  `Sonar.Range`. Whether an upgrade with no property changes is accepted needs a test.
- **Built 2026-12-07**: `Content/Upgrades/UpgradeModules.xml`, `bloat_sonarexpanded_hydrophones`, category
  `monitors`, max level 3 (tier 1 subs 1, tier 2 subs 2), price as the vanilla engine upgrade (2000, +0..200%),
  store icon borrowed from the vanilla mineral scanner. Checked in the source: the game applies upgrade values only
  to its own component types (`Barotrauma.Items.Components.<name>`) and skips unknown targets silently, so an upgrade
  without targets is valid by the code; the level is read with `item.GetUpgrade(...)` each frame and scales every
  range in `HearingModel` (`RangeMultiplier`). Not tested in game yet (store, purchase, multiplayer sync).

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
| M3 | Hearing core: event capture, synthetic far calls, propagation, rock check, self-noise, biome floor; contact smears and edge ticks; debug overlay. **Code done 2026-12-07** together with M4, builds for all platforms; works in game after a retune (Windows, singleplayer: mudraptor swarms and spinelings are heard before they attack); multiplayer and the < 1 ms budget not checked yet. See the M3/M4 notes below | Contacts match the design rules in test levels; < 1 ms/frame budget |
| M4 | Waterfall: fingerprints, renderer, beam on the ring in passive, Set gain, ping scramble, skill blur. **Code done 2026-12-07** with M3; looks good in game (Windows, singleplayer). **Re-pass started 2026-12-07** (D33): even with a trained eye, telling creatures apart on it was nearly impossible. First trial built; works in game (Windows, singleplayer, 2026-12-07); see the waterfall notes below | Waterfall looks like the mockups for real creatures |
| M5 | Controls overhaul (3.5): single PING button and hotkey next to the auto-ping lever, ring always usable, one bearing for pinging and the waterfall, Ctrl + click to point, rotate keys, bearing readout, server broadcast; range fix and regrowth (D29). Agreed 2026-12-07 (Q9). **Controls code done 2026-12-07** (points 1–9), builds for all platforms. Range fix and regrowth (point 10) built 2026-12-07. All of it works in game (Windows, singleplayer, 2026-12-07); multiplayer not tested yet. See the M5 notes below | Ping works in SP/MP; Real Sonar's effects still fire once per ping; the bearing can be set in both ping shapes |
| M6 | Signatures: ~~naming, Save, suggestions~~ automatic recognition by familiarity (D37, 2026-12-07), campaign storage and sync, English texts. **Code done 2026-12-07**, builds for all six targets; works in game (Windows, singleplayer, 2026-12-07); multiplayer not tested yet. See 3.6 | Names survive save/load in SP and MP |
| M7 | Upgrade module. **Code done 2026-12-07**, builds for all six targets; not tested in game yet. See 3.7. AI gunners pre-aiming on heard contacts were dropped 2026-12-07 (user): that belongs to a crew mod such as Expanded Crew | Upgrade scales hearing only |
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
  old spot left of the sonar was the linked status monitor's own slot. The panel then defaulted to the strip under
  the sonar display. Superseded on 2026-12-07 by the free spot on the left (see the waterfall re-pass notes).
- Helm skill comes from the character viewing the terminal (`UpdateHUDComponentSpecific`'s `character`).

### M3/M4 implementation notes (2026-12-07)

Code: `ClientProject/ClientSource/Hearing/`. All of it is client-side and local, like the display: every client works
it out from the same game state, nothing is sent over the network, creature AI is untouched. Hearing and the
waterfall only run while the terminal's panel is open. Tuning values are first guesses for the in-game test.

- **Calls** (`SoundEvents`): a prefix on `Character.PlaySound` marks the calling character, a prefix on
  `SoundPlayer.PlaySound(Sound, Vector2, …)` records the clip, position, vanilla range and volume before the game's
  distance cull. Creatures frozen far away get synthetic calls from their own sound list every `SoundInterval`
  (idle, or attack half the time while attacking).
- **Continuous noise**: swimmers in the water by their AI sound range (the game's movement noise); other subs by
  the largest AI sound range of their hulls (engines and turrets push it). Characters inside any hull make no swim
  noise; their calls are damped by 10 dB.
- **Levels** (`Acoustics`): dB above the quietest background. A sound with vanilla range R is at `DetectDb` (3 dB) at 10 R and
  20 dB louder at R (D11, spherical spreading, no high cut, D15). Rock: a ray through the level's cave cells, 12 dB for
  the first cell, 6 dB for each further one, at most 30 dB (D16); refreshed every 0.5 s, at most 8 rays per update.
  Background per coarse band (below 250 Hz, to 1 kHz, above): a biome level (0–5 dB, D17) plus our own noise
  (`SelfNoise`: flow from speed squared, mostly low; engine throttle, reactor, pumps; crew movement in the low band
  only, D21–D23). A contact is heard while the strongest line of a call, or of its swim noise, is 3 dB above the
  background in its coarse band, which matches what stands out on the waterfall.
- **First test (2026-12-07) and retune.** It looked good, but contacts were only heard at about 20 m, so swarms of
  mudraptors were first noticed when they attacked, even with the engine off while coasting. Two causes: detection
  averaged a call over the whole coarse band (10–15 dB below its strongest lines), and flow noise was about four
  times too loud. Now detection uses the strongest band, and own noise per coarse band is low `40·flow + 60·throttle
  + 10·fission + 3·crew`, mid `7·flow + 10·throttle + 3·fission + 5·pumps`, high `flow + 2·throttle + 2·pumps`
  (flow = (speed/10)² then; 20 m/s since, see below). Expected for a mudraptor idle call (vanilla 20 m) in an average biome: about 125 m stopped
  and silent, 80 m coasting at half speed with the engine off, 50 m cruising, 35 m at full speed; swim noise about
  70 % of that. Creatures that have not spawned yet cannot be heard; that is what the Creatures Expanded companion mod
  is planned for (Q8). Retested the same day: much better, even spinelings showed up before they attacked.
- **Second test: idle creatures not seen.** Creatures showed up only once a ping or gunfire woke them; idle calls
  were never seen. Vanilla idle calls are short (crawler 10 m, mudraptor 20 m, one every `SoundInterval`, about
  10 s), but within reach they should register. Found: heard contacts were drawn as tiny, dark dots (blip scale
  about 0.6 against vanilla's 3–6 for walls, 10–30 % brightness for faint ones) for only 4 s. Tried: wall-blip size
  and at least half brightness. Kept: a heard call flashes the smear brighter, and a creature heard calling stays
  marked until about its next call (1.2 × `SoundInterval`, 4–15 s), at full strength for the first half.
  The debug view now also counts the calls recorded in the last 10 s (from the game, and synthetic ones for frozen
  creatures) and marks untracked creatures in red with their AI state, to tell a capture problem from a quiet one.
- **Third test: creatures tracked but not heard.** With the debug view, creatures went from red (untracked) to grey
  (tracked, below the threshold) as the sub closed in, and only turned yellow (heard) close by. The wall-blip-size
  smears were then far too big ("crawlers on passive looked like a hammerhead on active sonar"), so the smear size and
  brightness went back to the first version. The real cause was sensitivity: `ReceivedDb` put a sound at 10 R exactly
  at the quietest background, but a contact needs `DetectDb` (3 dB) above the background to count, and the background
  is never at that minimum. So even the best case reached only about 7 R. Now a sound at 10 R sits exactly `DetectDb`
  above the quietest background, as D11 intends. Expected idle-call ranges (biome 1 dB, reactor at half unless noted):

  | Situation | Multiple of vanilla | Crawler idle | Mudraptor idle |
  |---|---|---|---|
  | Stopped | 6.0× | 60 m | 120 m |
  | Stopped, silent (no reactor) | 8.9× | 89 m | 178 m |
  | Coasting at 18 km/h, engine off | 4.7× | 47 m | 94 m |
  | Cruising at 18 km/h, engine 50 % | 3.2× | 32 m | 65 m |
  | Full speed | 2.2× | 22 m | 45 m |

  All ranges are about 1.4× those before this change.
- **Full speed raised to 20 m/s (2026-12-07).** Flow noise used vanilla's water-ambience scale, where 10 m/s is
  full speed, so it was already maxed out at ordinary cruising speeds. Now `flow = (speed/20)²`, clamped: at 15 m/s
  it is 56 % of full instead of 100 %, at 10 m/s 25 %. Ranges at the same speed grow by about 5–20 % (more for
  low-pitched sounds, which flow noise masks most); full speed now means 20 m/s and ends up about where 10 m/s was
  before. Example dot ranges (swim / calls, biome 1 dB, reactor full): mudraptor at 50 % engine and 15 m/s
  55 / 46 m (was 51 / 41 m), hammerhead 138 m (was 124 m).
- **On the sonar map** (`HearingOverlay`, inside the existing `DrawSonar` patch): a heard contact is a smear of
  vanilla blips along its bearing. The range guess comes from loudness only: a fixed per-contact bias times the
  uncertainty (D19), so loud contacts are short smears and faint ones long, bearing-only streaks. Bearing wanders a
  little with low skill. Contacts beyond the display edge are three faint rim ticks (D13). Contacts stay 4 s after
  they were last heard, fading.
- **Fingerprints**: per sound file, from the game's already decoded `OggSound.sampleBuffer`, on a worker thread:
  FFT, 160 log bands from 40 Hz to 4 kHz, 10 frames/s, at most 10 s. Streamed clips fall back to a generic shape.
- **Waterfall** (`Waterfall`): 160 bands × 100 rows (10 s), one row every 0.1 s, drawn with the sonar's blip colour
  ramp and a 34 dB scale. Each row mixes the background (with speckle), our engine's 59 Hz harmonic lines, every
  contact's swim noise (a band set by body size, pulsing with its strokes) or machinery (harmonic lines and low
  rumble), and calls replayed frame by frame from their fingerprints, all weighted by the listening beam (±15°,
  side lobes at −25 dB) and rock.
- **Listening beam**: vanilla's directional-ping ring. Vanilla only lets you drag it with "Directional ping" on, so
  that toggle also means "listen in this direction" (in passive mode it changes nothing else); our beam lines are
  drawn while listening in passive. With the toggle off the hydrophones listen all round.
- **Set gain** (D4): sets the colour scale's bottom to the median level of the last 3 s. Until pressed the scale
  starts at the biome background.
- **Ping scramble** (D28): when our sonar pings (also vanilla's continuous Active mode), the waterfall gets the
  outgoing pulse, discrete echoes that get weaker and duller, and a reverb tail; echo time and reverb grow with how
  enclosed the sub is (eight 40 m rays). A directional ping only scrambles a beam pointing into its sector.
  **Reworked 2026-12-07, see "Own ping" below.**
- **Skill blur**: every row is blurred across bands, σ from 0.6 bands (Helm 100) to 4.1 bands (Helm 0).
- **Corner text** (D5): bearing and class hint of the strongest contact in the beam. The range guess was dropped
  2026-12-07 (user): it removed the passive mode's drawback. Names and suggestions come with the signatures (M6).
- **Debug view**: console command `bloat_sonarexpanded_hearingdebug` (local, not sent to the server) marks every
  tracked source at its true position with distance, SNR and rock cells, and shows the update time and noise levels.
- Not in this milestone: range fixes from pings (M5), the upgrade (M7), biologic ambience one-shots, other subs'
  item sounds (only their hull noise level is used).


---

### M5 implementation notes (2026-12-07)

- **Single ping** (`SharedSource/Pinging/SinglePing.cs`): the request is queued on the terminal's console component.
  A prefix on `Sonar.Update` puts the sonar into Active for that one update, with the requested shape and direction,
  and a finalizer puts everything back, so vanilla starts the ping exactly like an auto-ping (`item.Use` included,
  which fires Real Sonar's `OnUse` effects once). The fields are set directly, not the `CurrentMode` property, which
  would also update the lever's GUI. The request stays queued until vanilla has started it (a new ping at state 0) or
  3 s have passed (no power, the lever's last ping still in flight), and is dropped if the lever goes to Active.
- **Cooldown:** a single ping is allowed while no ping is in flight and 2 s after the last one (vanilla's ping takes
  2 s), so it never pings faster than the auto-ping. The PING button is disabled otherwise, and while the lever is
  on Active. The button uses vanilla's `PowerButton` style (as the docking button) and is a child of vanilla's sonar
  panel, anchored to its right edge; our component re-adds it when vanilla rebuilds the panel and takes it out again
  when the plugin unloads (its click handler points into our assembly). The lever's two lamps get our texts and
  tooltips at the same moment (vanilla's labels are put back on unload), then vanilla's common label scaling is
  run again for the new words.
- **Multiplayer:** `PingRequest` (client to server) and `PingNow` (server to everyone) carry the terminal's item ID,
  the shape and the angle. The server only accepts a request from the player who has that terminal selected, while
  it is on Passive and after the cooldown (with 0.25 s slack), then queues the ping on its own copy and broadcasts
  it. Singleplayer queues directly. The mod is synced in multiplayer (PluginInfo.xml), so no version handshake is
  needed (the M0 note that moved it here is obsolete).
- **Ring** (`ClientSource/Controls/SonarControls.cs`): a postfix on the sonar's HUD update handles the mouse after
  vanilla, so it can set the steering radius to -1 (what vanilla uses while its handle is dragged) and the click never
  steers. Clicking anywhere on the ring band, or Ctrl + click anywhere on the display, starts a drag that sets
  `pingDirection` through vanilla's `SetPingDirection`. While the directional switch is off, the ring is drawn dimmed
  after the display (vanilla only draws it while on).
- **Keys** (`ClientSource/Controls/KeySettings.cs`): the plugin API has no rebindable keys, so each key is a
  per-player text setting (NoSync) holding a key name, shown in the game's settings menu. Toggle directional calls
  the vanilla switch's own click handler, which also tells the server.
- **Waterfall** follows the ring in both ping shapes; the "all round" waterfall mix is gone. The beam's ±15° lines
  show in passive whatever the switch. The corner text starts with the bearing, e.g. `045°  Biologic  ~35 m`.
- To check in game: the ring drawn over the display frame looks right; Ctrl + click never steers; a single ping in
  multiplayer shows on all screens and fires Real Sonar's effects once; the keys in the settings menu.

### Waterfall re-pass notes (2026-12-07, D33)

Why it was unreadable: the game's creature sounds are broadband growls that look alike on a spectrogram; calls
last about a second every ~10 s, so most of the time nothing species-specific is on screen; swim noise used the
same band shape for every creature (only shifted by size); and the picture was small and noisy (speckle, own-sub
noise, a blur of up to 4 bands at Helm 0, 10 s of history in about 120 px).

First trial (`Hearing/Waterfall.cs`, display only, the hearing model is unchanged):
- **Evening-out (first trial, replaced):** each column in dB above a per-column quantile tracker (25th percentile,
  1.2 dB steps). It rose about 2 dB/s, so anything that stayed on the bearing sank into the floor within seconds;
  simulating it reproduced the unreadable in-game picture. Set gain is gone.
- **History:** 30 s, a row every 0.15 s (200 rows). **Columns:** 80 (two of the 160 analysis bands each).
- **Speckle:** the background noise is averaged over four draws instead of two, a finer, calmer texture.
- **Skill:** blur of 0.35 columns at Helm 100 to 1.75 at Helm 0 (was 0.6 to 4.1 fine bands).
- **Scale:** frequency ticks at 50, 100, 200, 500 Hz, 1 kHz, 2 kHz along the bottom; a tick every 10 s on the left.
- **Panel:** by default in the one free spot on the left (`relativesize 0.204,0.23` at `0.006,0.505`): under
  the linked status monitor (its side-by-side `AlternativeLayout`: x 0.1-0.3725, y 0.2-0.5), left of the
  interactions panel (x 0.214-0.364, y 0.5-0.68), above the chat box (from y 0.74). It covers no other panel; only
  a crew list long enough to reach below the middle of the screen. About 390 x 250 px at 1080p. The waterfall fills
  all but one fixed-height row of controls (name box, Save, Enlarge). Enlarge switches to the big tall view on the
  left (`relativesize 0.3,0.62`, over the status monitor and the interactions panel, with the title in the row)
  and Shrink back, restoring a dragged position. The strip under the sonar is gone.
- Result in game: creatures still looked alike (only the moloch stood out), so the D33 fallback is now in.

Signatures (D33 fallback, 2026-12-07; `Hearing/Signatures.cs`, `Hearing/Waterfall.cs`):
- **Evening-out:** against the known background instead of a tracker: sea noise + own noise + own engine
  harmonics, computed without speckle, summed and blurred like the picture. Steady contacts stay visible; engine
  changes are evened out at once. Colour scale 1 dB below the floor to 18 dB above; speckle averaged over eight
  draws (calmer floor).
- **Chatter lines:** per species (cached by species name), from the fingerprints of all its sound clips: the
  average spectrum in waterfall columns, local peaks from 45 Hz to 3 kHz at least 5 % of the strongest, ranked by
  how far they stand out of their +-6 column neighbourhood (weighted by level^0.3), up to three at least four
  columns apart. Each line is drawn at 12x the contact's swim level, scaled by its strength (0.4..1), pulsing
  0.25..1 with the loudness of the longest idle call, looped at two thirds speed, with a small random flicker.
  Species without readable sounds get one steady line in the middle of their swim band.
- **Swim band:** drawn at its heard level, one short bright stripe per tail stroke (0.15 + 0.85 x stroke^3,
  stroke = the positive half of a sine) so the rhythm reads clearly; the stroke rate is
  60 x speed / (WaveLength x JointScale) / 2 pi from the species' current swim animation (steady for species
  without a tail wave), capped at 2.5 Hz. A softer version (0.6 of the level, a 0.7..1 ripple) made the strokes
  unreadable and was dropped.
- **Calls:** drawn bolder than heard: the square root of the clip's spectrum (lifts its quieter pitches, so a
  call is a full patch and not just a brightening of the chatter lines, which sit on its loudest pitches), 3x.
- ~~Detection is unchanged~~ **Replaced by D34 (below).** The lines made creatures visible long before the
  dot appeared (the dot used the coarse-band swim level and calls only).
- Tried and dropped on the user's call: dashed lines following the call's on/off rhythm and lines bent with the
  call's pitch contour (more distinct in the examples, but the steady lines read better to the user).
- Example sheets were simulated from the converted game sounds with the same maths (scratchpad
  `audio/signatures_sim.py`), not taken in game.

Dot when visible (D34, 2026-12-07; `Hearing/WaterfallLook.cs`, `Hearing/HearingModel.cs`):
- The look (background, swim band, chatter gain, call gain, Helm blur, machinery) moved to `WaterfallLook`, used
  by both the drawing and detection, so they cannot drift apart.
- Per contact, each refresh: its average drawn shape per column (swim band at the mean stroke loudness
  0.15 + 0.85 x 2/(3 pi), chatter lines x 12 at the pattern's mean, or machinery), blurred like the picture.
  Heard while level x shape stands 1.5 dB above the blurred known background in some column. Calls: their current
  frame as drawn (square root of the spectrum, x 3), 3 dB. Rock damping applies; the listening beam does not for
  the marks (the question is whether it would show if the ring pointed at it), but it does for the corner text since
  2026-12-12 (see "Waterfall truth notes"). `SnrDb` is now this contrast (debug view
  "contrast").
- Contacts are tracked from 20 dB below the quietest background (was 3 dB), calls from -20 dB (was -10 dB), since
  drawn lines and calls show from well below their true level.
- Helm skill now matters for range: sharper lines at high skill give more contrast.
- Expected dot ranges (simulated, swim or line / call, reactor full, average biome), before -> now:

  | Creature | Stopped | 25 % engine, 10 m/s | Full throttle, 20 m/s |
  |---|---|---|---|
  | Crawler | 65/89 -> 309/197 m | 52/71 -> 228/146 m | 36/48 -> 148/95 m |
  | Mudraptor | 82/80 -> 158/150 m | 65/57 -> 93/102 m | 45/36 -> 54/66 m |
  | Moloch | 137/298 -> 453/697 m | 97/166 -> 259/398 m | 61/95 -> 157/229 m |
  | Hammerhead | 242/242 -> 1758/425 m | 171/171 -> 1262/262 m | 108/108 -> 806/163 m |
  | Latcher | 422/969 -> 3000/1500 m | 257/686 -> 2183/1262 m | 163/434 -> 1391/822 m |

- Own pings (D28 rework) mask contacts the same way (see below).
- No cap for now (the user's call, to try it first); this goes beyond 10x vanilla (D11 lists the estimated real reach). A cap at
  the old rule's best case is the fallback if it plays too far. Tested in game 2026-12-07 (Windows,
  singleplayer, with the ping rework below): the user could skirt a group of mudraptors undetected and found it
  more dynamic; no cap needed so far.

Own ping (D28 rework and D35, 2026-12-07; `Hearing/OwnPings.cs`, `Pinging/PingSoundGlide.cs`):
- Look, chosen from simulated sheets: a flash that sweeps from 40 Hz to 4 kHz over 1.5 s (each pitch starts a little
  later), fading in over 1.5 s from just under the background to 23 dB above it (a soft leading edge; the old
  instant flash at about 43 dB jumped straight to white), held 1.4 s at full strength (was 0.3 s; the user wanted
  the sonar blinded longer and Active mode's pings almost running together), nearly flat across the width
  (0.75 + 0.35 f / (f + 800); the earlier shape left the low end 5 dB weaker and green). Then an echo trail from 14 dB above the
  background that fades out in an S-curve (smoothstep in dB) over 5 s in open water, up to 8 s in tight caves,
  losing its highs as it fades, with three fainter swept echoes in it (11, 7, 4 dB at 15, 40, 70 % of the trail).
  Levels are relative to the known background, so a ping looks the same at any engine setting. A directional ping
  only affects its sector (+-22.5 deg); outside it 2 % leaks in. Continuous Active mode (every 2 s) stacks the
  sweeps into an almost solid white band with thin green seams at the low end; the bearing clears about 8 s
  after the last ping.
- Tried and dropped: synthetic chirps layered on Real Sonar's ping (the user disliked the sound), the ping drawn as
  its own spectrum (a white block, any glide invisible), a 3.5 s sweep (too steep), linear-dB trails of 2 and 3 s.
- Masking: `HearingModel` adds the same ping excess (trail at its speckle mean, 1.5x) to the floor a contact is
  judged against, on the contact's bearing, so a contact hidden on the waterfall by our ping gets no passive dot.
  A trained eye could still pick a strong line out of the gaps of a 2 s trail; at 5 s it is mostly hidden.
- Sound (D35): pings rise from 0.9 to 1.1 of their pitch over 1.5 s (the user's pick from samples of Real Sonar's
  in-sub ping); tails play at 1.1. A Harmony prefix and postfix on `SoundPlayer.PlaySound(Sound, ...)` start any
  `sonarPing*` (Real Sonar, vanilla `SonarPing*.ogg`) at 0.9 and keep the channel; a postfix on
  `SoundPlayer.Update` moves its `FrequencyMultiplier` along the glide each frame. `sonarTail*` start at 1.1. Real
  Sonar's files, volume settings and effects are untouched. Tried in game 2026-12-07 (Windows, singleplayer):
  "this is fun"; a ping that hit creatures by accident angered them, as in vanilla. Multiplayer not tested.

Own noise band (D36, 2026-12-07; `Hearing/NoiseRing.cs`):
- Every frame while the panel is open: the largest `AiTarget.SoundRange` among our sub's items (and docked subs',
  list refreshed every 10 s), averaged with a 4 s time constant. The estimate is that times (1 + error), the error
  two slow sines (37 s and 13 s) up to 35% at Helm 0 and 5% at Helm 100. Drawn as concentric circles 3 px apart
  around the display centre, from 0.5x to (1 + 2.5 width)x the estimate: smoothstep up to 0.9x, a Gaussian fade
  past 1x with width 35% (Helm 0) to 10% (Helm 100), peak alpha 0.22 to 0.32, orange (255, 150, 40); first LimeGreen at 0.09 to 0.14, too faint.
- Dropped the same day: an exact outline (union of every own AI target's range, hulls and crew included; too
  precise), then a continuous noise bar in the waterfall's corner (the user found it useless).
- Game facts (source checked 2026-12-07): creatures hear at `dist <= SoundRange * Hearing`, or `Hearing / 2`
  without line of sight (`EnemyAIController.CanPerceive`); hull AI targets lose 1000 sound range per second; a ping
  raises the sonar's sound range with its wave (`Range * State / zoom`) and it fades over `FadeOutTime` (5 s on Real
  Sonar's terminals). The orange band works in game (user, Windows, singleplayer, 2026-12-07).

### Hidden groups notes (2026-12-11, D38)

Code: `Hearing/HiddenGroups.cs`, the made-up calls in `HearingModel.SyntheticCalls`, the command in
`Hearing/HearingCallsCommand.cs`. Built from a reading of the game source 1.15.38.1 (`MonsterEvent.cs`,
`EventManager.cs`, `Character.cs`); nothing was run in the game yet.

- **Which events:** every monster event in the event manager's `selectedEvents` (all events of the round, also those of
  sets that have not opened) and `activeEvents` (every event of an opened set, plus events started otherwise), each member once. Needs
  `SpawnPos` set, the event not finished and not `disallowed` (switched off: no spot found, or a player character saw
  into a wreck or beacon spot). Members must be `DisabledByEvent`, alive, not removed. Singleplayer only: hearing is client code, and a
  multiplayer client, the host included, has an event manager that creates no events (`EventManager.cs` 163).
- **Position:** the spot plus a fixed offset per member (its index in the event, golden-angle direction, radius
  `spread * sqrt(index / count)`, so the first member sits on the spot). `spread` is the event's own scatter distance
  (private field `scatter`, default 5 m, at most 10 m here), 2 m for the indoor kinds (wreck, ruin, beacon, which the
  game spawns on the exact spot) and 3 m if the event has none. A hidden creature sits at position zero; one farther
  than 5 m from zero is taken to have been placed on purpose and is heard where it is.
- **Surroundings:** a hidden creature has no `Submarine` or `CurrentHull`. The call carries `Hull.FindHull(position)`
  (else the hull at the spot itself); `ProcessCalls` reads that instead of the creature (own-sub skip, 10 dB in-hull
  damping). Wreck and ruin rooms are hulls, so a spot inside them is damped like a creature inside. The rock ray, the
  contact position and the ping fix (`IsSwept`, which a hidden contact never gets) use the spot.
- **Hand-over and end:** the list is rebuilt from the game's state every pass (at most every 0.1 s, inside the existing
  4 Hz refresh), so a member the game switches on, kills, removes, or whose event is switched off, finished or loses its
  spot drops out at once; its call timer is removed in the same pass. Everything shared by the terminals (spots, call
  timers, recorded calls) is cleared by the plugin's round start and round end hooks and on unload, never by one
  terminal's own reset (another terminal would silence the made-up calls for up to one interval). A round left through
  the main menu may not fire the end hook; the next round's start hook clears it.
- **Cost:** per pass one walk over the events of the set lists and of the active list (an event in both is visited twice
  and its members skipped the second time), then over each monster event's members; no allocation (the private lists are
  read through the publicized assembly). Counted from `../CreaturesExpanded/docs/research/LEVELS.md` (three rounds each):
  a busy level has about 12 events and 35 creatures per round (`cx2`/85), up to about 19 events and 45 creatures with a
  large creature mod (`cx-wreck-3`/55). That is at most about 40 event visits and 90 member visits per pass, each a few
  field reads and a dictionary lookup, run at most every 0.1 s and in practice once per 4 Hz refresh of the open
  terminal. The hull lookup runs once per member (the position does not change), not per pass. Not measured in the game.
- **Crew knowledge:** familiarity points still count only creatures in the character list, so hidden groups give none.
  A call from a hidden creature is heard like any other, so it can be recognised by a species the crew knows and it adds
  its species to the candidates that share a call file (D37). Nothing was changed there.
- **Abyss groups (owner, 2026-12-11, "Yes, hear them"):** abyss and abyss-cave events are heard from their spot like
  every other, also while no player submarine is below Y 0. The alternative, a one-condition change if the owner
  reverses it: skip those events until a submarine is below Y 0, mirroring `MonsterEvent.cs` 633-646.
- **Debug command** `bloat_sonarexpanded_hearingcalls` (client, local): calls of the last 30 s by origin; `drive` runs one
  hearing update of the main sub's nav terminal, because hearing only runs while a panel is open. Scenario:
  `tests/client/hidden_groups_heard.json`, for the game client.
  `aim <species>` and the `TRUTH` lines: see "Waterfall truth notes".

### Waterfall truth notes (2026-12-12, D39, issue 52)

Code: `Hearing/WaterfallLook.cs` (colour scale, thresholds, beam), `Hearing/HearingModel.cs` (`UpdateContacts`,
`GetOrCreate`), `Hearing/Contact.cs`, `Hearing/Waterfall.cs` (`FindBeamContact`, the test counters),
`Hearing/HearingCallsCommand.cs`. Cause and edit list: `docs/work/units/2026-12-12-waterfall-truth/diagnosis.md`.

- **The bug:** a contact made by a call (every hidden creature, every frozen one, active ones too quiet to be tracked by
  their swim noise) was judged on the frame it appeared with rock damping 0, because its ray was only cast at the next
  4 Hz refresh. One passing frame marked it for its call hold (12 s for most creatures). The abyss Endworm (about 10 dB
  at 853 m in open water, about -20 dB behind its 30 dB of rock) was marked every 30 to 40 s this way. Now a new contact
  casts its ray in `GetOrCreate`, `UpdateContacts` leaves a contact with unknown rock unjudged (and counts it), and the
  waterfall draws nothing for it.
- **Who decided what (D39):** the owner's rule is the sentence in D39. The four choices below (marks all round, the
  corner text on "shows now" with the 4 s hold, thresholds and colours unchanged, sound unchanged) were made by the
  coordinator for the absent owner and are **to confirm**. Marks all round is the one to look at: off-beam smears and
  rim ticks stay for a contact that the waterfall would show only once the ring points at it, wider than the owner's
  literal words.
- **Rock known before a contact is judged** (also the rule for the `drive` step: a driven update judges contacts like a
  panel does, so the old free pass is gone there too).
- **Two states, one computation:** "would show" (gain 1: `LastHeard`, `IsHeard`) and "shows now" (the beam's gain at the
  contact's true bearing: `LastShown`, `IsShown`, held 4 s). The contrast is linear in the gain before its dB(1 + x), so
  the second costs a multiply per contact and frame. Own pings in the floor are taken at the contact's bearing for both
  (the beam differs from it by at most the 10.6 degrees the corner text allows); a small approximation.
- **The corner text** (size label, suggested or recognised name) names a contact only while `IsShown` and the beam is
  within gain 0.5 of its true bearing (not its wandering display bearing). The smear and the rim tick keep the call hold
  (idle callers stay findable).
- **Debug view** prints rock in dB and in cells, and whether the contact would show and shows.
- **Counters** (`bloat_sonarexpanded_hearingcalls`, `TRUTH` lines): `LABEL WITHOUT TRACE` is counted in
  `Waterfall.ComputeRow`: the own contribution to the drawn row of every contact that shows under the beam (not only the
  one holding the label: one that takes the label over already has its trace; per measured contact and row one copy of
  160 bands, one blur of 80 columns and one pass over them, a few contacts at most, at 6.7 rows per second), blurred and divided by the known
  background, at least `Waterfall.TraceFloorDb` (1 dB, below both thresholds on purpose, so a 0.15 s row that misses the
  one frame of a call cannot fail the check; a contact behind rock draws hundredths of a dB). A label gets 0.6 s of grace
  at its start and at its end. `aim <species>` points the ring at the nearest living or hidden creature of that species,
  whether or not it has a contact (a creature that is never heard has one only for the length of a call). The report
  prints one `TRUTH SOURCE` line per source from `Hearing/TruthRecords.cs` (a small per-round record, at most 64 sources,
  cleared by the round hooks, no allocation per frame), so it does not depend on the instant it is printed.
- **A hidden creature the game switches on** jumps from its spot to its real place: the rock ray is cast again in the
  frame its hidden state flips (`Contact.WasHidden`).
- **Ray cost:** a contact that is never heard is removed after each call and made again at the next, so its ray is cast
  per call, not once: about one ray per call, a few per second on a busy level (cost per ray not measured).
- **Sound:** the mod plays no sound for a contact (`SoundEvents` only records; made-up calls are only recorded). What the
  player hears is the game's own creature audio, which plays within the call's vanilla range also through rock. Left as it
  is (decision 4 of the unit, to confirm by the owner).
- **Open point for the owner:** the thresholds sit in the darkest part of the colour ramp. A call of 3 dB draws at about
  84 % of the first colour (dark blue), a steady line of 1.5 dB at 53 %, the floor at 21 %; the floor's speckle is about
  +-0.4 dB (Helm 0) to +-1 dB (Helm 100). Whether that is visible by eye cannot be settled by reading. The owner looks at
  the fixed build with the debug view and then picks: A, raise both thresholds to the first full colour (3.75 dB; steady
  lines then heard at about 0.55 x today's distance, calls at about 0.85 x); B, keep them and move the ramp so the floor
  is transparent and 1.5 dB already a clear colour (D33 scale changes, the floor's speckle shows more); C, leave it. The
  two numbers are `WaterfallLook.VisibleLineDb` / `VisibleCallDb`, the scale `FloorOffsetDb` / `ScaleDb` / `Ramp`.
- **Scenarios (client runs by the coordinator, 2026-12-12):** `tests/client/waterfall_truth.json` is the negative case
  only: the submarine at its start position, nothing spawned, every hidden group behind rock, so no hidden source is
  heard and nothing is named over an empty waterfall. `tests/client/hidden_group_shows.json` holds both positive cases
  with the submarine locked at (62000, 16000), 87 m above the wreck: an awake Mudraptor_veteran of a path event pack
  (shows, marked, named) and the nearest hidden Tigerthresher of the wreck (heard in clear water, named only while its
  call shows). A creature spawned next to the hull is no usable positive case: it rams the hull, the impact throws the
  character off the helm and the panel closes. `hidden_groups_heard.json` no longer asserts that a hidden contact is
  heard: at the locked start of cx3/45 none has clear water to the submarine. Each of those runs was at time scale 16,
  Windows, client started by hand.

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
| Q8 | Vanilla spawns path monsters only 90–150 m ahead, so most of the hearing range is empty (section 7). | **Fix it in a separate companion mod**, Creatures Expanded, which populates the level so creatures are already out there to be heard (first drafted as "DistantSpawns", which only spawned path monsters farther ahead). This mod works without it and recommends it. Design: [`../../CreaturesExpanded/docs/DESIGN.md`](../../CreaturesExpanded/docs/DESIGN.md). |
| Q9 | M5 controls (3.5)? | **Agreed** (2026-12-07), with one change: hearing is always all round and the ring only picks the bearing the waterfall shows (point 5). |

Still open:

| # | Question |
|---|---|
| Q7 | Research still needed: ~~AI turret targeting hooks (M7)~~ (dropped 2026-12-07); whether an upgrade with no property changes is valid (by the source, yes: see 3.7; in-game test pending); NVorbis runtime loading (fallback only). |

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
- ~~Nothing can be heard **before** it spawns~~ (corrected 2026-12-11, D38): a group an event holds hidden for a cave,
  wreck, ruin or beacon is heard at its spot while the event has one, see "Hidden groups notes" below. A creature that
  has no spot yet (a path monster the event has not placed) still cannot be heard. That keeps the event system untouched. With hearing out to
  10x and more, path monsters are typically heard right as they appear 90–150 m ahead: early warning, bearing only.
- An endworm appears at 180 m or more and stays active out to 1 km, so it is a real, moving source the whole time. Only
  creatures beyond their own freeze distance (mostly small ones, 250 m) need synthetic calls at their frozen position.

---

## 8. Signature matching options (Q4)

| Option | How it works | Pros | Cons |
|---|---|---|---|
| A. Species | Save stores `species → name`; any later call from that species gets the suggestion | Simplest, never wrong if the name was right | Unrealistic: creatures that share sounds (many Barotraumatic species reuse vanilla calls) are still told apart |
| B. Sound similarity | Save stores the fingerprints of the calls heard; later calls are compared to them, best match above a threshold is suggested | Most realistic; noise and skill naturally affect accuracy; mistakes possible | Most work; thresholds need tuning; fingerprints must be stored in the save |
| C. Call files (recommended) | Save stores the set of call sound files heard while naming; a later call suggests every name whose set contains that file (`Hammerhead / Golden Hammerhead?` when they share a call) | Cheap, deterministic, works for any creature mod; creatures that sound the same are confused, like in reality; noise/skill can gate recognition by signal-to-noise | Two different files that sound alike are still told apart |
