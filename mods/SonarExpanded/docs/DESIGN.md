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
| D3 | The listening screen lives **inside the nav terminal** (main and shuttle terminals), not on a separate monitor item. It shows a waterfall (spectrogram) for the bearing chosen with vanilla's movable directional-ping ring. |
| D4 | One **"Set gain"** button sets the waterfall level once when pressed. It is not continuous automatic gain and not a manual knob. Loud creatures (charybdis, endworm, latcher) would otherwise saturate it. |
| D5 | **No labels on the sonar map** (objective markers already crowd it). The suspected ID and a range guess appear only in a small text box in the corner of the waterfall, for the contact under the listening beam. Examples: `Crawler?  ~35 m`, `Crawler?  33 m` right after a ping, `Hammerhead?  >100 m` for a contact beyond the display. |

### 1.2 Identification

| # | Decision |
|---|---|
| D6 | Contacts are identified by their noise signature. The captain names a contact by typing; there is no automatic contact tracking. |
| D7 | From a Helm skill threshold, saved signatures auto-suggest an ID (shown with a `?`). |
| D8 | A firm ID or suggestion needs an actual **call** (idle or attack sound). Swim noise alone only tells size and creature vs machine. |
| D9 | Saved signatures are stored for the **whole campaign**, not per sub. |
| D9a | Signatures match by **call sound files** (2026-12-07): a saved name remembers which call files were heard; a later call with one of those files suggests that name. Creatures that share a call are suggested together (e.g. `Hammerhead / Golden Hammerhead?`). |
| D10 | Signatures come from each creature's own sound files and movement data, not a hand-made vanilla table, so creature mods (e.g. Barotraumatic, Workshop 2518816103) work too. |

### 1.3 Passive hearing

| # | Decision |
|---|---|
| D11 | Base hydrophone range is **10× the vanilla audible range** of a sound. That is the best case: quiet, open water, nothing in the way. Normal cruising in tunnels ends up around 2–4×. |
| D12 | Our own upgrade in the vanilla "monitors" category adds **+10% range per level**. It does not narrow the listening beam. It also appears on the sonar and status monitors (that category lists them); accepted. |
| D13 | Contacts heard beyond the display edge show as **very faint edge ticks** on the rim, clearly different from active returns. |
| D14 | Creatures hidden on vanilla sonar (`hideinsonar`, e.g. black moloch, shadow whale) still show on the hydrophones. |
| D15 | Distance only changes **loudness**; high frequencies are not cut (realistic at game ranges). |
| D16 | Hearing is a **straight line**. Rock between the source and the sub damps sound heavily, with some bending around corners. No sound following tunnels: levels are generated every run, so nothing may depend on knowing the map. |
| D17 | Each biome has its own ambient noise level. |
| D18 | Vanilla passive (noisy things lighting nearby walls and showing a blip) stays exactly as it is. "Bearing only" applies only to what the hydrophones add. The walls it lights go into the wall memory (D30) like ping echoes (added 2026-12-07 after the first M2 test). |
| D19 | Far or faint contacts give a **bearing only**. Range comes from the bearing changing while you move, or from a ping. AI gunners get the shared contacts and pre-aim on the bearing. |
| D20 | Yardstick: passive never tells you more than a vanilla active ping would. |

### 1.4 Own noise

| # | Decision |
|---|---|
| D21 | Moving makes hearing much harder, up to almost impossible, especially for pirate subs (their engines sound like ours). Listening well means slowing down or stopping. |
| D22 | Flow noise grows smoothly with speed and mostly masks the low band. |
| D23 | Own-sub noise reuses vanilla's own noise ranges (what monsters hear). Machinery masks fully; crew and repair noise is muffled like behind a wall (low band only). |

### 1.5 Active sonar

| # | Decision |
|---|---|
| D24 | Active sonar stays roughly vanilla. The mod mainly makes passive more useful. |
| D25 | All ranges use each terminal's **actual runtime sonar Range**, not a fixed 10000. Real Sonar sets nav 12000, shuttle 10000, sonar monitor 8000. |
| D26 | Circular ping = the terminal's Range (exactly vanilla). Directional ping reaches **2×** the Range (realistic for the same energy in a 30° cone). The 2x reach is display-only and `Range` is never changed, so Real Sonar's damage keeps its normal reach (accepted 2026-12-07 as simpler and safer). |
| D27 | The zoom slider goes further out, down to 0.5 (shows 2× Range), no further. The circular ping stays capped at its normal reach when zoomed out. |
| D28 | A ping **scrambles the hydrophone** in the pinged direction until its echoes stop, then it clears over a few seconds. Longer and wider in tight caves. Directional pings scramble only their sector. This affects listening only, so it does not weaken active sonar. Higher skill gives sharper lines. |
| D29 | **Range fix:** a ping echo landing inside a heard contact's smear collapses it to a sharp blip with a measured range. After that, the bearing keeps following what is heard, but the range smears out again: back to a full passive smear in about **3 s at Helm 0 up to about 20 s at Helm 100**, faster for loud or fast swimmers. Always shorter than the wall memory. If the contact goes silent, its mark fades. |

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
