# Diagnosis: annotation and sound must follow the waterfall (issue 52)

Read only. Nothing was built, run or tested. Mod code read at `722d758` (Sonar Expanded 0.2.0). Game source 1.15.38.1
(`FakeFishGames/Barotrauma` at `de22774ea7`): client `Sonar.cs`, `Character.cs` (shared and client), `CharacterParams.cs`,
`SoundPlayer.cs`, client `ToolBox.cs`. Creature data read from the game's installed `Content/Characters/*.xml`.
"Read" = seen in that source; "inferred" = concluded from it, not seen in a run. Line numbers are those of `722d758`.
Nothing in the code read falls under AGENTS.md section 2 (no network, no process, no reflection beyond the publicized
assembly, no binaries).

## Owner questions (options and a recommendation)

The bug fix and the corner-text fix below need no design change. Three further points would change what a design row
decides, so by the brief's stop rule they go to the owner first:

1. **Marks on the sonar for a contact outside the beam (D34, D3).** D34 gives a contact its smear or rim tick when it
   *would* show on the waterfall *if the ring pointed at it*. The owner's rule can be read as that (all round, honest),
   or as "only what the waterfall shows now" (beam only).
   - A. Keep D34 all round, made honest by the fix (pointing the ring at a marked contact then shows its trace, within
     the hold of question 2). **Recommended:** the waterfall shows one 30 degree bearing; all-round marks are what
     passive listening is for (D3 "hearing is always all round"), and the owner's complaint (turned the disc, saw
     nothing) is exactly the case the fix removes.
   - B. Marks only for contacts under the beam: the passive display shows one sector at a time. Changes D3 and D34.
   - C. All round, but contacts not under the beam drawn dimmer. Changes D34's look only.
2. **How long a mark stays after the trace (PLAN "Second test", not a design row; affects D34's promise).** Today a
   contact heard calling stays marked `1.2 x SoundInterval`, 4 to 15 s (`HearingModel.cs` 448-454), 12 s for most
   vanilla creatures. In that time the ring can be turned onto it and show nothing until its next call.
   - A. Keep the hold for the smear and rim tick, but the corner text only while the trace is on the beam's rows (see
     the predicate). **Recommended:** idle callers stay findable (the reason the hold was added) and the only text the
     player reads follows the waterfall exactly.
   - B. 4 s after the last visible moment for everything: strict, idle callers blink once per call.
   - C. Keep everything as it is.
3. **What contrast the eye really sees (D33 colour scale, D34 numbers 1.5 / 3 dB).** The colour ramp runs from
   transparent black at -1 dB to the first full colour (dark blue) at +3.75 dB (`Waterfall.cs` 39-40, 48-51, 282-283;
   `ToolBox.GradientLerp` client 492-512, read). The floor draws at 21 % of that dark blue, a 1.5 dB line at 53 %, a
   3 dB call at 84 %; the floor's speckle is about +-0.4 dB (Helm 0) to +-1 dB (Helm 100) per pixel. So the D34
   thresholds sit in the darkest, barely distinct part of the ramp. Whether that is "visible" cannot be settled by reading.
   - A. Raise both thresholds to the first full ramp stop (3.75 dB, derived from the ramp constants): steady lines are
     then heard at about 0.55 x today's distance, calls at about 0.85 x (D34 table and D11 estimates change).
   - B. Keep the thresholds, move the ramp so the floor is transparent and 1.5 dB is already a clear colour (D33 scale
     changes; the floor speckle becomes more visible too).
   - C. **Recommended:** do the bug fix first (it alone explains the Endworm), then let the owner look with the debug
     view showing each contact's on-beam contrast next to the trace, and pick A or B with a number from that look.
4. **Sound (no design row covers it).** The mod plays no sound for any contact (question 5). What the player hears is
   the game's own creature audio, which vanilla plays within the call's range of the listener, also through rock.
   - A. **Recommended:** leave the game's audio alone; the rule then means "nothing the mod adds", which already holds.
   - B. Mute the game's creature sounds that the waterfall does not show: touches vanilla audio for every creature,
     outside what D18/D32 keep vanilla, and hard to keep in step with other mods.

## The cause in three sentences

A contact that is created by a call (every hidden creature of D38, every frozen creature, and any active creature too
quiet to be tracked by its swim noise) is judged on the frame it appears with rock damping 0, because its rock ray is only
cast at the next refresh: `Contact.RockDb` defaults to 0 (`Contact.cs` 49) and `HearingModel.UpdateContacts` reads it
(`HearingModel.cs` 417) before `RefreshSources` has cast a ray for it (346-353). That free pass makes the abyss Endworm
(about 10 dB at 853 m in open water, about -20 dB behind its 30 dB of rock) count as heard for one moment, and the
call hold then keeps it marked for 12 s, re-created and re-heard about every 30 to 40 s (`HearingModel.cs` 401-409).
The corner text then names any held contact the ring points at, from the hold and the would-be-visible test, not from
what the waterfall draws on the beam (`Waterfall.cs` 127), so the owner read "Large biologic" over an empty waterfall.

## 1. Inventory

Everything is drawn from `HearingModel.Contacts`. "Heard" is `Contact.IsHeard(now)` = `now - LastHeard < Hold`
(`Contact.cs` 102). `LastHeard` is set when the would-be-visible test passes (`HearingModel.cs` 439-447): swim band or
chatter lines at least `VisibleLineDb` 1.5 dB (46), or a call frame at least `VisibleCallDb` 3 dB (49), judged with rock
and our own pings on the contact's bearing but **without the beam** (416-421, 243-257).

| What | Where | Condition | Reads | Stays after the condition ends |
|---|---|---|---|---|
| Smear of blips on the display | `HearingOverlay.cs` 24-81, added to vanilla's blip list in `SonarPingPatches.cs` 383-389 | `Visibility(now) > 0` and `RangeEstimate < display radius` (37) | `Visibility` (`Contact.cs` 105-114: hold, `SmoothSnrDb`, `LastCallHeard`), `RangeEstimate`, `Uncertainty`, `DisplayBearing`, `Mass` | `Hold`: 4 s, or 4-15 s (`1.2 x SoundInterval`) after a heard call (`HearingModel.cs` 448-454); full strength for half of it, then fades. `SmoothSnrDb` falls slowly (lerp 0.02 per frame, 465-468) |
| Rim ticks (D13) | `HearingOverlay.cs` 94-106 | `Visibility > 0` and `RangeEstimate >= display radius` | same | same |
| Size label "Small biologic" / "Biologic" / "Large biologic" / "Machinery" (D5) | `SonarExpandedConsole.cs` 81-107, text block made at 233 (waterfall corner) | `Waterfall.BeamContact != null`: a heard contact with `BeamGain(DisplayBearing) >= 0.5` (about +-10.6 degrees), the one with the highest `SmoothSnrDb` (`Waterfall.cs` 121-135) | `IsMachine`, `Mass` (< 30 / < 250 kg) | the same hold, as long as the ring stays within about 10.6 degrees of the wandering bearing |
| Suggested or recognised name (D37) | `SonarExpandedConsole.cs` 99-102, 115-131 | as the label, plus a call file heard in the last 120 s and familiarity | `HeardCallFiles` (written at `HearingModel.cs` 429-434 when a call frame passes 3 dB, without the beam), `Familiarity.Progress` | 120 s for the call files; label hold as above |
| Range guess | `HearingModel.cs` 470-478 | only while heard (455) | `SmoothSnrDb`, `RangeBias`, ping fix | shown only through the smear (no number, D5) |
| Range fix by a ping (D29) | `HearingModel.cs` 456-462, 525-548 | heard, and the wave front passes the true position | `RockCells`, hull, `HideInSonar`, hidden | 3-20 s smear-out |
| Beam lines | `HearingOverlay.cs` 108-116 | passive mode | ring direction | not per contact |
| Own noise band (D36) | `NoiseRing.cs` via `HearingOverlay.cs` 92 | always | own sub only | not per contact |
| Debug view | `HearingOverlay.cs` 121-174 | console command on | every contact; yellow if heard, grey if not | not a player feature |
| Sounds | none | the mod plays no sound for a contact | - | - |

No highlight exists beyond the smear brightening for 1.5 s after a heard call (`Contact.cs` 110).

## 2. The waterfall

- **Bearing and beam** (read, `Waterfall.cs`): the beam is the ring's direction, `pingDirection`, in both ping shapes
  and both modes (98). Gain `max(exp(-1.4 (off/15 deg)^2), 0.003)` (114-119): 1 on the bearing, 0.5 (-3 dB) at 10.6
  degrees, 0.25 at 15, side lobe -25 dB beyond about 29. Each row uses the contact's true `Bearing` (152).
- **Levels** (read): `Acoustics.ReceivedDb` = `20 log10(10 R / d) + 3` dB above the quietest background, plus volume
  (`Acoustics.cs` 26-31); rock 12 dB for the first cave cell, 6 per further cell, at most 30 dB (68). A creature's swim
  band and chatter lines (12 x the swim level) from `WaterfallLook`; calls as `sqrt(fingerprint band) x level x 3`,
  frame by frame at 10 frames/s, the fingerprint normalised so the clip's loudest band is 1 (`Fingerprints.cs` 15, 140-146;
  `Waterfall.cs` 172-192). Hidden contacts have no swim noise (not in the character list, `Character.cs` 117, read), only calls.
- **Evening-out** (D4, D33, read): each row is `dB(drawn power) - dB(known background)` per column, both blurred the same
  (`Waterfall.cs` 206-217). The background is the biome level shaped across frequency plus own noise and our engine's
  comb (`WaterfallLook.cs` 35-47). Speckle: the mean of eight exponential draws per band (223-230).
- **Bands and blur:** 160 bands, 80 columns of two bands; Gaussian blur of 0.35 (Helm 100) to 1.75 columns (Helm 0)
  (`WaterfallLook.cs` 28). Rows every 0.15 s, 200 rows = 30 s; at the default panel size about 4.9 px per column and
  1.1 px per row at 1080p (PLAN M4 notes).
- **Colour** (read): `value = (row dB + 1) / 19`, clamped, through five colours: transparent black, dark blue,
  teal, green, white, one quarter each (`Waterfall.cs` 39-40, 48-51, 282-283; `GradientLerp` client `ToolBox.cs`
  509-511 lerps all four channels). So: 0 dB (the floor) 21 % of dark blue; 1.5 dB 53 %; 3 dB 84 %; 3.75 dB full dark
  blue; 8.5 dB teal; 13.25 dB green; 18 dB white. Whether the panel's sprite batch blends alpha straight or
  premultiplied was not checked; either way these are dark.
- **Noise floor by eye** (inferred, computed): column speckle has a relative spread of 0.25 before blur; after blur
  about 0.10 (Helm 0, +-0.4 dB) to 0.24 (Helm 100, +-1 dB). A 1.5 dB steady line is about 1.5 to 3.5 times that per
  pixel, drawn at 53 % against the floor's 21 % of the darkest blue. The smallest contrast an eye picks out cannot be
  determined by reading (owner question 3).
- **The model judges with the same maths** (`HearingModel.cs` 174-265): `ContrastDb = dB(1 + signal/floor)` in the best
  column equals the row's mean value in that column. The thresholds therefore mean "1.5 dB (lines, on average over the
  stroke and chatter pulse) or 3 dB (a call frame) above the floor on the row", only with the beam at full gain.
- **The Endworm** (inferred from read numbers): idle calls at range 20000, volume 1, `SoundInterval` 10 s by default
  (`Endworm.xml` 14-16 has none; default `CharacterParams.cs` 156-157). At 853 m: `20 log10(200000 / 85300) + 3` =
  10.4 dB. The debug line's "rock 24" is the number of **cells** (`HearingOverlay.cs` 171 prints `RockCells`), not dB:
  24 cells give the 30 dB cap, so the call arrives at -19.6 dB, linear 0.011. Drawn: about 6 x 0.011 = 0.066 per column at
  the call's loudest frame against a floor of about 3.5 to 5 per column (biome 2 dB in the screenshot): 0.08 dB, which the
  debug view printed as `contrast 0.0 dB`. That is 22 % of the darkest blue against the floor's 21 %: nothing can be seen,
  on the beam or off it. Without rock (the free pass) the same frame stands about 13 dB above the floor, a teal-to-green patch.

## 3. The mismatch

Three, in the order they matter:

1. **Rock unknown at the first judgement (the bug; first wrong line `HearingModel.cs` 417).** Order inside
   `HearingModel.Update` (137-166): the 4 Hz refresh makes synthetic calls (161), then `RefreshSources` casts rock rays
   for existing contacts only (162, 346-353); `ProcessCalls` (165) creates a contact for a new caller (378) with
   `RockDb = 0` and `RockCheckedAt = -inf` (`Contact.cs` 49-51); `UpdateContacts` (166) judges its call at once with
   rock 0 (417, 425) and on every frame until the next refresh 0.25 s later. One passing frame sets `LastHeard`,
   `LastCallHeard`, `Hold = 12 s`, `HeardCallFiles` and `SmoothSnrDb` about 13 dB (441-454, 429-434, 465-468). The
   waterfall reads the same unset value (`Waterfall.cs` 152), so for those 0.25 s it also draws the call unblocked if the
   beam points there. A hidden contact has no other noise, so once its rock is known it is never heard again; it is removed
   30 s after `LastHeard` between two calls (403-404) and the next call re-creates it with rock 0 again: heard about 12 s
   in every 30 to 40 s (inferred).
   - **Who gets the free pass:** every contact created in `ProcessCalls`: hidden creatures (D38), frozen creatures (they
     are skipped by `RefreshSources`, 297), and active creatures whose swim noise is more than 20 dB below the quietest
     floor (305) when their call arrives. Contacts created by `RefreshSources` get their ray in the same pass (no free pass).
   - The `drive` step of the hidden-groups command runs one update with a 0.25 s step (`HearingCallsCommand.cs` 28, 60),
     so every hidden contact's first call is judged with rock 0 there too: this is why the command counted hidden contacts
     "heard at some drive" while the debug view showed `contrast 0.0 dB` (inferred, fits the coordinator's run).
2. **The corner text uses the hold and the would-be test, not the drawn beam** (`Waterfall.cs` 127). A contact heard at any
   bearing in the last 4-15 s gets the label as soon as the ring is within about 10.6 degrees of its `DisplayBearing`
   (a wandering bearing, `HearingModel.cs` 477-478), although the rows drawn since then show nothing of it there, and
   although at 10.6 degrees the drawn contrast is only half (a 3 dB call draws as 1.8 dB). This holds for real contacts too.
3. **Threshold vs. colour** (owner question 3): even an honest 1.5 dB or 3 dB judgement is drawn in the darkest part of
   the ramp.

Not a cause: the beam itself is applied the same way in drawing and in the label test (apart from `Bearing` vs
`DisplayBearing`); the model's average stroke and chatter pulse is lower than the drawn peaks, so the waterfall can show
*more* than the marks (stroke peaks up to +3.8 dB above the mean), which the owner's rule allows.

## 4. Where "Large biologic" can be drawn

Only in the waterfall's corner text: `SonarExpandedConsole.UpdateBeamText` (`SonarExpandedConsole.cs` 104-106) into the
text block over the waterfall (233-237). Nothing else uses `bloat_sonarexpanded_contact_*` (searched the whole mod). The
sonar map carries no text except the debug view (`HearingOverlay.cs` 121-174). D5 is not contradicted. What the owner saw
"on the sonar" was the rim tick (`HearingOverlay.cs` 94-106): at 853 m the range guess is beyond any display radius, so
the contact draws as three faint light-cyan ticks on the rim (inferred). Vanilla's long-range blips (`Sonar.cs` client
792-825, read) skip disabled characters and characters not in the character list, so vanilla showed nothing for the hidden
Endworm.

## 5. Sound

- The mod plays no sound for any contact. `SoundEvents` (`SoundEvents.cs` 116-137) only records, from prefixes on
  `Character.PlaySound` and `SoundPlayer.PlaySound`; it changes nothing that is played. Made-up calls (frozen, hidden) are
  only added to that record (`HearingModel.cs` 625-626); nothing plays them. `PingSoundGlide.cs` only changes the pitch of
  our own sonar ping sounds (D35). `SonarControls.cs` 127 plays a UI switch click.
- What the player hears from a creature is the game's own call: `SoundPlayer.PlaySound` plays it only within the call's
  range of the listener (`SoundPlayer.cs` 515-520, read) and muffles it through hulls or water (521); rock is not
  considered (read: no rock test there). A hidden creature runs no update and makes no sound (inferred; it is out of the
  character list, `Character.cs` 117).
- Compared with the waterfall: a game call the player hears is within its range R, where the model puts it at about
  23 dB, well visible, unless rock (up to 30 dB) or our own loud noise sits in between. The only "heard but not shown"
  case for game audio is a creature behind rock within its vanilla range (owner question 4).

## 6. One predicate

**"The waterfall shows contact C for gain g"**: its drawn contrast, computed with the waterfall's own maths
(`WaterfallLook` look, `ContrastDb`, the blurred known floor plus our pings on that bearing), with its **rock known**,
times g, reaches the line threshold (continuous noise, on average) or the call threshold (current call frame). Two uses:

- g = 1 (the ring would point at it): **would show** (D34). Feeds the smear, the rim ticks, the range guess, the ping fix
  and the learning of heard call files. Held as today or per owner question 2.
- g = beam gain at the contact's true bearing (`BeamGain(Bearing)`): **shows now** on the rows being drawn. Feeds the
  corner text and the recognised name (D5: "for the contact under the listening beam"), held for at most the short hold
  (4 s) after it last showed, and only while the beam is still on the contact.

Where: `HearingModel.UpdateContacts`, which already computes the g = 1 contrast; the beam bearing comes from
`sonar.pingDirection` as in `Waterfall.cs` 98, and `BeamGain` moves from `Waterfall` into `WaterfallLook` so drawing and
judging share it. The thresholds move next to the ramp (`WaterfallLook`), so the colour scale and the test cannot drift
apart. Cost: one more multiply per contact and frame (the contrast is linear in g before the `dB(1 + x)`).

The beam question for the marks is owner question 1; the design rows D3 and D34 decide "all round, if the ring pointed at
it", so the recommendation keeps that.

## 7. The smallest change (edit list for the builder)

Without any owner decision (no design row changes):

1. `HearingModel.cs`, `GetOrCreate` / `ProcessCalls` (270-285, 378): when a contact is created, cast its rock ray at once:
   `contact.RockDb = Acoustics.RockDampingDb(Origin, HiddenGroups.PositionOf(source), out contact.RockCells);
   contact.RockCheckedAt = now;` (pass `now` in). One ray per new contact; `RefreshSources` keeps refreshing it. Also guard
   `UpdateContacts`: a contact whose `RockCheckedAt` is still `-inf` is not judged (defence against a future path).
   This fixes the Endworm, every hidden and frozen contact, and the waterfall's own 0.25 s of unblocked drawing.
2. `HearingModel.cs`, `UpdateContacts` (416-455): compute the on-beam contrast as well (the same `lineDb` / `callDb` times
   the beam gain at `contact.Bearing`); keep `LastHeard` (would show, as now) and add `LastShown` when the on-beam contrast
   passes the thresholds. `HearingModel.Update` (137-143) reads the ring direction from the `Sonar` it already gets.
3. `Contact.cs`: add `LastShown` and `IsShown(now) => now - LastShown < HearingModel.HoldSeconds`.
4. `WaterfallLook.cs`: move `BeamGain` (from `Waterfall.cs` 114-119, taking the beam bearing), the beam constants
   (43, 46) and the two thresholds (`HearingModel.cs` 46, 49) here; `Waterfall` and `HearingModel` both use them.
5. `Waterfall.cs`, `FindBeamContact` (121-135): pick among contacts with `IsShown(now)` and the beam still on the true
   `Bearing` (gain at least 0.5), highest on-beam contrast; drop `IsHeard` and `DisplayBearing` there. The corner text and
   the recognised name (`SonarExpandedConsole.cs` 89-106) then follow automatically.
6. `HearingOverlay.cs` 171: print `rock {RockDb:0} dB ({RockCells} cells)` and the two flags (would show / shows), so the
   debug view cannot be misread again.
7. The debug counters and command of question 8.
8. `tests/client/hidden_groups_heard.json`: its assertion `HIDDEN CONTACTS HEARD: YES` (and `: NO` max 0) most likely only
   passes today through the free pass: every hidden contact in the coordinator's run was behind rock or far (Tigerthresher
   cave 163 m behind 7 cells, Crawlerhusk 388 m at 0.3 dB, Endworm 853 m behind 24 cells). After the fix it will probably
   fail (inferred). The coordinator has to decide: move that assertion to a level or `sub_position` with a hidden group in
   open water within reach, or drop it from that scenario and cover "heard when visible" in the new one.
9. Docs: PLAN "Dot when visible" and "Hidden groups notes" (rock known before a contact is judged; the corner text follows
   the beam's rows), README line 20 unchanged in meaning. Version bump 0.2.1.

After owner decisions: question 2 changes `HearingModel.cs` 448-454 (the call hold); question 3 changes the thresholds or
the ramp (`Waterfall.cs` 39-40, 48-51) and D33/D34 in `DESIGN.md`; question 1 B or C changes `HearingOverlay.cs` 34-37 and
94-97 and D34.

**Must not change:** vanilla passive blips and walls (D18: vanilla's `Ping` with `passive`, and the wall-memory capture in
`SonarPingPatches.cs` 153-167); active sonar and its patches (D24-D27, `SonarPingPatches.cs`); familiarity points
(`Familiarity.Update` reads the character list and sonar range, not hearing); the hidden-groups rule (`HiddenGroups.cs`,
`SyntheticCalls`); own pings (D28) and the noise band (D36); `SoundEvents` recording.

**Effect on the faint cases:** D13 rim ticks and D19 bearing-only smears stay for every contact that would really show on
the waterfall; what disappears is only contacts behind rock (which never showed) and, with question 2 A, the corner text
over an empty beam. With question 3 A, faint ticks and long smears become rarer and start closer.

## 8. How to pin it

**Debug output** (extend `bloat_sonarexpanded_hearingcalls`, client, local; the model counts per frame, the command
prints):

```
[SonarExpanded] TRUTH JUDGED WITH UNKNOWN ROCK: n.     contacts that became heard while RockCheckedAt was -inf
[SonarExpanded] TRUTH LABEL WITHOUT TRACE: n.          frames with a corner text whose contact was not drawn on the beam's rows
                                                       above the threshold in the last 4 s (counted in Waterfall.ComputeRow from
                                                       its own drawn power, not from the model)
[SonarExpanded] TRUTH CONTACT: <species> <dist> m, rock <dB> dB (<cells> cells), would show <yes/no>, shows <yes/no>, marked <yes/no>, labelled <yes/no>.
[SonarExpanded] TRUTH SHOWN, MARKED AND LABELLED: YES|NO   at least one contact had all three at once this round
```

plus an argument `aim <species>` that turns the ring to that contact's true bearing with vanilla's `SetPingDirection`
(local UI state, as the ring drag in `SonarControls.cs` 44 does), so a scenario can point the beam.

**Scenario** `tests/client/waterfall_truth.json` (singleplayer client, BaroRemote 0.8.0): `round` sandbox, Dugong, seed
`cx3`, difficulty 45, `jobs` `["captain"]`, `control: "first"`, `lock_sub`; `refs` the nav terminal by tag `navterminal`;
step `character_order` `interact` on it (opens the panel, so the real panel drives hearing every frame); wait about 40 s
(every hidden group calls at least three times; the Endworm is created and judged at its first call); `aim Endworm`, wait
15 s; `aim <spawned species>`, wait 15 s; report. Asserts: `TRUTH JUDGED WITH UNKNOWN ROCK: 0.` min 1, `TRUTH LABEL WITHOUT
TRACE: 0.` min 1, `TRUTH SHOWN, MARKED AND LABELLED: YES` min 1, no logged error.

- **Fails today** (with the counters, before the fix): every hidden contact's first call is judged with rock 0, so the
  first counter is above 0 within seconds; aiming at the Endworm during its 12 s hold gives a corner text over empty rows.
- **Both kinds in one round:** cx3/45 at the locked start gives the negative kind (abyss Endworm 853 m behind 24 cells;
  cave Tigerthresher 163 m behind 7; ruin, wreck, beacon groups far or behind rock, per the previous unit's result).
  None of its contacts is clearly visible from the start, so the positive kind needs a creature in open water near the
  sub: a `spawns` entry (`world_spawn` `kind: character`, e.g. `crawler` or `hammerhead`, `at` an absolute world
  position about 30 to 50 m from the locked sub). That position (the sub's start on cx3/45 and open water next to it)
  cannot be read from the code; the coordinator finds it once with `game_state` / `world_list` in a client round and
  fixes it in the file (or uses `sub_position`).
- Time scale: 16 should be fine (everything reads `Timing.TotalTime` or the frame's delta time), but the panel path runs
  per drawn frame; if the label counter is flaky, try 4 before suspecting the mod.

## What I could not determine by reading

- The smallest contrast an eye can see on the panel (owner question 3), and how the panel's sprite batch blends alpha.
- That the free pass is what the owner saw: inferred from the numbers and the code order; the counter of question 8 shows it.
- That an Endworm idle clip's first frames stand more than about 22 dB below its peak (then even the free pass would not
  pass); not checked against the clip.
- Whether `tests/client/hidden_groups_heard.json` really fails after the fix (depends on which two hidden contacts were
  "heard at some drive" in that run).
- The world position for the positive contact on cx3/45.
