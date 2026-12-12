# Sonar Expanded — Look-and-Feel Design

Status: **Look-and-feel design settled 2026-12-07.** No code yet. Next: the technical design (how it hooks into vanilla's
`Sonar` as a C# plugin). Target game version **1.15.34.1**.

The goal is more depth for the captain at the nav terminal, built on vanilla's sonar instead of replacing it
(explicitly unlike the Tactical Sonar mod). Passive listening becomes a real tool with real costs. Active sonar stays
roughly vanilla. The mod must run alongside **Real Sonar** (Workshop 2936760984).

Mockups are in [`mockups/`](mockups/). They use the game's own UI sprites. Where an older sheet and the in-game scenes
differ, the in-game scenes (`ingame_*.png`, `fix_sequence.png`) are current.

---

## 1. Decisions

### 1.1 Role and controls

| # | Decision |
|---|---|
| D1 | Helm and sonar are the same person at the nav terminal. No separate sonar operator. |
| D2 | The ping is a captain action: button and hotkey, with a cooldown. Vanilla's continuous Active mode (auto-ping every 2 s) stays available as an option (2026-12-07). |
| D3 | The listening screen lives **inside the nav terminal** (main and shuttle terminals), not on a separate monitor item. It shows a waterfall (spectrogram) for the bearing chosen with vanilla's movable directional-ping ring. The ring works in both ping shapes and only picks what the waterfall shows; hearing is always all round (2026-12-07). By default the panel sits in the **free spot on the left**, under the status monitor and beside the interactions panel, covering neither; an Enlarge button switches to a big tall view on the left over both, for a closer look (2026-12-07). |
| D4 | ~~One "Set gain" button sets the waterfall level once.~~ **Replaced 2026-12-07:** each frequency column is evened out automatically against the background the hearing model already knows (the biome's sea noise plus our own sub's noise, engine harmonics included), so it is an even dark floor at any engine setting and everything else stands out for as long as it lasts. The first version tracked each column's background over time instead, which let any sound staying on the bearing sink into the floor within seconds (D33). No gain button. |
| D5 | **No labels on the sonar map** (objective markers already crowd it). The suspected ID and a range guess appear only in a small text box in the corner of the waterfall, for the contact under the listening beam. Examples: `Crawler?  ~35 m`, `Crawler?  33 m` right after a ping, `Hammerhead?  >100 m` for a contact beyond the display. **Changed 2026-12-07 (user): no range number in the corner text**, only the bearing and the class hint (later the suspected ID). A number took away the passive mode's drawback; the range is read from the smear on the display, and a ping makes it sharp (D29). |

### 1.2 Identification

| # | Decision |
|---|---|
| D6 | Contacts are identified by their noise signature. The captain names a contact by typing; there is no automatic contact tracking. **Replaced 2026-12-07 by D37** (automatic recognition, no typing). |
| D7 | From a Helm skill threshold, saved signatures auto-suggest an ID (shown with a `?`). **Threshold set to Helm 30** (2026-12-07, adjustable after testing). **Replaced 2026-12-07 by D37** (Helm skill lowers the familiarity needed instead of a threshold). |
| D8 | A firm ID or suggestion needs an actual **call** (idle or attack sound). Swim noise alone only tells size and creature vs machine. |
| D9 | Saved signatures are stored for the **whole campaign**, not per sub. |
| D9a | Signatures match by **call sound files** (2026-12-07): a saved name remembers which call files were heard; a later call with one of those files suggests that name. Creatures that share a call are suggested together (e.g. `Hammerhead / Golden Hammerhead?`). **Replaced 2026-12-07 by D37.** |
| D10 | Signatures come from each creature's own sound files and movement data, not a hand-made vanilla table, so creature mods (e.g. Barotraumatic, Workshop 2518816103) work too. |
| D33 | **Waterfall readability** (2026-12-07; the first version was nearly unreadable even with a trained eye). The display-only trial (30 s history, coarser columns, scales, tracked evening-out) did not separate creatures in game; only the moloch stood out. Now in use, the fallback: a **distinct signature per species**, derived from its own sounds and swimming (D10), not invented per species, and explained in game as the creatures' constant low **"chatter"** between calls. Up to three steady narrow lines at the clearest peaks of the average spectrum of all the species' call clips, pulsing gently with its longest idle call's loudness (the user preferred steady lines to dashed or pitch-bent ones), drawn 11 dB above its swim noise; the swim band keeps its size-based position and shows one clear stripe per tail stroke, at the rhythm of the species' tail-wave animation (speed / WaveLength); calls are drawn as full bright patches (display only). Evening-out against the known background (D4) keeps the lines visible; colour scale 1 dB below the floor to 18 dB above. |
| D34 | **A dot when it would be visible on the waterfall** (user, 2026-12-07). A contact gets its sonar dot when its swim band or chatter lines (1.5 dB) or a call (3 dB) would stand out on the waterfall if the ring pointed at it, judged with the same drawing maths. Before, the dot used the true coarse-band level and lagged far behind what the waterfall showed. Uncapped for a first test, so big creatures are heard beyond 10x vanilla (D11). |
| D35 | **Pings rise slightly in pitch** (user, 2026-12-07): every sonar ping sound (Real Sonar's or vanilla's) glides from 0.9 to 1.1 of its pitch over 1.5 s, its tail at 1.1, so the sweep on the waterfall is believable. Only the playing sound's pitch is changed; no sound files are replaced. |
| D36 | **Own noise band on the sonar** (user, 2026-12-07): a soft orange band around the display centre shows the crew's estimate of how far creatures can hear our sub. Built only from what the crew would know (the AI sound ranges of our and docked subs' items: engines, reactor, pumps, turrets, pings, doors), the loudest one, ignoring direction (a directional ping counts like a full one; the captain has to know the cone). Averaged over about 4 s. The band rises from half the range (no line of sight) and fades out past it; low Helm makes it wider and fainter and off by up to 35% (drifting slowly), Helm 100 by 5%. Tried first the same day and dropped: an exact outline of every AI target's range (too precise), then a noise bar in the waterfall's corner (not useful). |
| D37 | **Automatic recognition** (user, 2026-12-07; replaces manual naming, D6/D7/D9a): the crew learns each creature species by meeting it, for the whole campaign. Familiarity points: about 1 per minute the species spends within sonar range of a player sub, 3 per kill by the crew. Needed for a name: 4 points for big creatures (250 kg and up, one or two kills) up to 16 for small ones (five or six kills), lowered by Helm skill down to half at Helm 100. From half the points the corner text suggests the species (`Hammerhead?`), from all of them it names it. It still needs a heard call (D8); species heard making the same call are suggested together (`Hammerhead / Golden Hammerhead?`). Names are the game's own creature names, so creature mods work. |
| D38 | **Hidden groups with a spot are heard at the spot** (owner, 2026-12-11): a creature that a monster event holds hidden (the game keeps it out of the level until a player comes within the event's spawn distance) is heard while its event has a spot for it, from that spot, with the same made-up calls as a frozen creature (one call per `SoundInterval`, from its own sound list). Members are spread a few metres around the spot by a fixed offset each. A spot inside a wreck or ruin is damped like a creature inside it. The moment the game switches a member on it is heard as any active creature. The rule reads only the game's own events and names no mod and no species, so it works alone and with any creature mod; it needs a round the client itself simulates, which is singleplayer only: hearing is client code, and a multiplayer client, the host included, has an event manager that creates no events, so it hears nothing from this rule. Vanilla sonar still shows nothing: only the hydrophones hear them. **Abyss and abyss-cave groups are included** (owner, 2026-12-11: "Yes, hear them"): they are heard from their spot while they wait hidden, also while no player submarine is below Y 0, although that gives away what waits in the abyss before anyone dives and the contact never moves. |
| D39 | **The waterfall is the source of truth** (owner, 2026-12-11: "i only want annotations if the waterfall shows something. Similarly, i should only hear things when the waterfall shows something."; issue 52). Built on that rule with four choices **made by the coordinator for the absent owner, to confirm**: (1) **marks all round, as D34** (flagged open: off-beam smears and rim ticks stay for a contact the waterfall would show only once the ring points at it, which is wider than the owner's literal words "only if the waterfall shows something"); (2) **the corner text, size label and name follow "shows now"**, held at most 4 s after the contact last showed and only while the beam is within about 10.6 degrees of its true bearing; (3) **thresholds (1.5 dB lines, 3 dB calls) and colours unchanged**, now in one place, `WaterfallLook`; whether they are clearly visible by eye is still for the owner to judge (see PLAN, "Waterfall truth notes"); (4) **sound unchanged**: the mod plays no sound for a contact, and the game's own creature audio is left alone. The mechanism: two judgements, both made with the waterfall's own maths and only once the rock between the hydrophones and the contact has been measured (a new contact casts its ray at once; a contact is never judged, nor drawn, with rock unknown). **Would show** (the ring pointing at it, gain 1; D34) feeds the smear, the rim tick, the range guess, the ping fix and the learning of call files. **Shows now** (the beam's real gain at its true bearing) feeds the corner text and the name (D5, D37). A group held hidden behind rock is no longer marked (it never showed). |

### 1.3 Passive hearing

| # | Decision |
|---|---|
| D11 | The level scale is set so that a sound at **10× its vanilla audible range** sits just above the quietest background (3 dB, `HearingFactor`). That is the scale's anchor, not a cap: since D34 a call shows once it stands 3 dB above the background on the waterfall, where calls are drawn 3× stronger than their true level. Estimated from the formulas (2026-12-07, not measured in game), a call's real reach is **about 15–25×** in the best case (stopped, everything off, quiet biome, open water): about 9–18× for low calls, 11–22× for mid and 13–26× for high ones. Stopped with the reactor running it is about 5–8× for low calls, 9–15× for mid and 16–26× for high ones, and the full upgrade (M7) adds 30 %. Moving costs most of it; normal cruising was tuned to about 2–4× (D21, not re-checked). |
| D12 | Our own upgrade in the vanilla "monitors" category adds **+10% range per level**. It does not narrow the listening beam. It also appears on the sonar and status monitors (that category lists them); accepted. |
| D13 | Contacts heard beyond the display edge show as **very faint edge ticks** on the rim, clearly different from active returns. |
| D14 | Creatures hidden on vanilla sonar (`hideinsonar`, e.g. black moloch, shadow whale) still show on the hydrophones. |
| D15 | Distance only changes **loudness**; high frequencies are not cut (realistic at game ranges). |
| D16 | Hearing is a **straight line**. Rock between the source and the sub damps sound heavily, with some bending around corners. No sound following tunnels: levels are generated every run, so nothing may depend on knowing the map. |
| D17 | Each biome has its own ambient noise level. |
| D18 | Vanilla passive (noisy things lighting nearby walls and showing a blip) stays exactly as it is. "Bearing only" applies only to what the hydrophones add. The walls it lights go into the wall memory (D30) like ping echoes (added 2026-12-07 after the first M2 test). |
| D19 | Far or faint contacts give a **bearing only**. Range comes from the bearing changing while you move, or from a ping. (AI gunners pre-aiming on these contacts was dropped 2026-12-07, see 1.8.) |
| D20 | Yardstick: passive never tells you more than a vanilla active ping would. |

### 1.4 Own noise

| # | Decision |
|---|---|
| D21 | Moving makes hearing much harder, up to almost impossible, especially for pirate subs (their engines sound like ours). Listening well means slowing down or stopping. |
| D22 | Flow noise grows smoothly with speed (with its square, full at 20 m/s) and mostly masks the low band. |
| D23 | Own-sub noise reuses vanilla's own noise ranges (what monsters hear). Machinery masks fully; crew and repair noise is muffled like behind a wall (low band only). |

### 1.5 Active sonar

| # | Decision |
|---|---|
| D24 | Active sonar stays roughly vanilla. The mod mainly makes passive more useful. |
| D25 | All ranges use each terminal's **actual runtime sonar Range**, not a fixed 10000. Real Sonar sets nav 12000, shuttle 10000, sonar monitor 8000. |
| D26 | Circular ping = the terminal's Range (exactly vanilla). Directional ping reaches **2×** the Range (realistic for the same energy in a 30° cone). The 2x reach is display-only and `Range` is never changed, so Real Sonar's damage keeps its normal reach (accepted 2026-12-07 as simpler and safer). |
| D27 | The zoom slider goes further out, down to 0.5 (shows 2× Range), no further. The circular ping stays capped at its normal reach when zoomed out. |
| D28 | A ping **scrambles the hydrophone** in the pinged direction until its echoes stop, then it clears over a few seconds. Longer and wider in tight caves. Directional pings scramble only their sector. This affects listening only, so it does not weaken active sonar. Higher skill gives sharper lines. **Look reworked 2026-12-07 (user):** a soft-edged flash sweeping from low to high over 1.5 s that stays fully white for about 1.4 s (continuous Active mode almost runs together), then an echo trail fading in an S-curve over 5 s (longer in tight caves). While it rings it also hides contacts from the passive dots (D34). |
| D29 | **Range fix:** a ping echo landing inside a heard contact's smear collapses it to a sharp blip with a measured range. After that, the bearing keeps following what is heard, but the range smears out again: back to a full passive smear in about **3 s at Helm 0 up to about 20 s at Helm 100**, faster for loud or fast swimmers. Always shorter than the wall memory. If the contact goes silent, its mark fades. **Built 2026-12-07:** the fix happens when our ping's wave front (vanilla's own radii, 30° cone for a directional ping) passes the contact's true position while it is heard, with no rock on the line and not inside a hull or hidden on sonar (vanilla shows neither on a ping). The smear shrinks to about 3% of the range at the measured distance; the echo also counts as hearing it once more. It then grows back linearly to the passive smear over 3 s (Helm 0) to 20 s (Helm 100), divided by 1 + speed / 4 m/s + (contrast − 10 dB) / 20 dB. |

### 1.6 Wall memory (dead reckoning)

| # | Decision |
|---|---|
| D30 | Wall outlines from pings stay longer and move with the sub by estimated motion. Helm 0 = exactly the vanilla fade, Helm 100 = 60 s. A new ping corrects them. |
| D31 | Drift: about 10% of the distance travelled at low skill down to about 2% at high skill (accepted for now). |

### 1.7 Not used as balance levers

| # | Decision |
|---|---|
| D32 | Making the sub louder to creatures, or creatures more aggressive. Creature AI stays vanilla (this also avoids clashing with creature mods and with Real Sonar). |

### 1.8 Out of scope

- Sharing contacts with human gunners (humans can talk to each other).
- AI gunners pre-aiming on heard contacts (user, 2026-12-07): crew AI belongs to a crew mod such as Expanded Crew.
- A separate sonar operator role.
- Other captain topics (autopilot, docking, orders, map clutter). These could become a different mod.

---

## 2. Vanilla facts the design relies on

From the game source (`FakeFishGames/Barotrauma`) and the installed `Content/` XML, checked during design. Recheck
against the current source before implementing.

**Sonar (`Items/Components/Machines/Sonar.cs`, client)**
- Passive: every `AITarget` with a sound range emits a passive ping once per second. It lights walls within its range ×
  `SoundRangeOnSonarMultiplier`, and shows a blip at the source if it is within the sector. Characters hidden on sonar
  are skipped.
- `MinZoom` = 1, `MaxZoom` = 4. Ping reach = `Range * state / zoom`.
- A directional ping sets the sonar's `AITarget` sector to 30°; creatures outside the sector ignore it.
- Blips are stored in world positions; `FadeTimer` drops by 0.5/s.
- No sonar markers for wrecks, outposts, ruins, beacon stations or mission subs; the enemy team is hidden in PvP.
- Only beacon stations switch to active by themselves. AI pirates do not ping.
- Black Moloch (sonar disruption 2) and Jove (1) disrupt sonar.

**Noise ranges (game units; 100 = 1 m)**
- Engine: `SoundRange` = lerp(min, max, |force|), with the AI target at 5000/6000/7000. `Engine.ogg` is a 59 Hz comb
  (118, 177, 236, 296, 355, 473 Hz).
- Reactor AI target 4000 × load. Turrets set the max sound range when firing (8000; railgun and depth charge 10000).
- The hull's AI target takes the max of engine and reactor and decays at 1000/s. Pumps only have sound ranges (800).

**Creature hearing (`EnemyAIController`)**
- A creature perceives a target if distance ≤ `SoundRange` × `Hearing` (or by sight). Target value = priority / √distance.
- Notable: endworm and latcher hearing 10, charybdis 7; moloch nearly blind, sonar priority 50; spinelings, crawlers,
  broodmother and tiger thresher avoid engines; watcher is deaf; matriarch only targets nasonov.

**Sound playback (`SoundPlayer`)**
- Muffle filter at 600 Hz when the listener is in water or the sound is in another hull.

---

## 3. Compatibility with Real Sonar (Workshop 2936760984, v2.1.1)

Surveyed read-only on 2026-12-07. Nothing malicious found (no binaries, no network code).

- It **overrides** `navterminal`, `shuttlenavterminal` and `sonarmonitor` (`command.xml`), sets their ranges
  (12000/10000/8000), removes the vanilla ping sounds, and adds `OnUse` effects: a damage-free `Explosion` the size of
  the sonar range that applies "carrier" afflictions. These hurt characters in the water by distance band.
- It needs **LuaCs** for its full behaviour (17 Lua files). Without Lua it falls back to an XML-only path with a fixed
  explosion range. With Lua it cancels the explosion and computes damage from `sonar.Range`, and in singleplayer rescales
  `sonar.Range` from its config.
- Its "enemy sub pings back" behaviour only applies to the opposing sub in PvP, not to pirates.

What this mod must do to coexist:
- **Never override** those three terminals (whichever mod loads last would wipe the other's effects). Hook vanilla
  `Sonar` from a C# plugin instead.
- Read the terminal's runtime `Range` for every range rule (D25).
- Do not reuse its unprefixed IDs (`activesonar*`, `sonar*`, `acoustictrauma`, `vibrationdamage`, `brainhemorrhage`,
  `rupturedlung`, `creaturedamage`, `serversidelua`, `anechoicdivingsuit`, `manna`, …). Use `bloat_sonarexpanded_*`.
- Do not depend on its `sonarprotection` status tag or `anechoic` item tag.
- Test with and without LuaCs, because Real Sonar behaves differently.

---

## 4. Mockups

| File | Shows |
|---|---|
| `ingame_1_listening.png` | Stopped and listening: wall memory, a heard crawler streak, edge ticks, the beam on a hammerhead beyond the display |
| `ingame_2_directional_ping.png` | Zoomed out to 0.5, a 2× directional ping, the waterfall scrambled by the real ping sound |
| `ingame_3_naming.png` | Unknown machine noise far out; the captain types a name |
| `fix_sequence.png` | Heard → ping fixes the range → 8 s later the range smears again |
| `nav_wall_memory.png` | Wall outlines kept and moved by dead reckoning, by skill |
| `nav_edge_ticks.png` | Faint rim ticks for contacts beyond the display |
| `nav_self_noise.png` | The same hammerhead heard while stopped, at half and at full speed |
| `pirate_approach_waterfall.png`, `pirate_idle_waterfall.png` | A pirate sub approaching, and idling with everything off |
| `thalamus_waterfall.png` | A thalamus wreck at several distances |
| `creatures_overview.png`, `creatures_bt_overview.png` | Approach waterfalls for vanilla and Barotraumatic creatures |

The waterfalls are rendered from the game's real sound files with the distance and noise rules above.
