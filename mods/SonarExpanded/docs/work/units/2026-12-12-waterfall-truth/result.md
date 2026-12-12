# Result: annotation follows the waterfall (issue 52)

Done: the fix, the debug view, the counters, the command and the scenario are built and compile (all six targets, Debug and
Release, 0 warnings, 0 errors). **Nothing was run in the game, no server, no scenario.** Version 0.2.1.
Head commit: see the last commit on `sonarexpanded/waterfall-truth` (the hash is in the hand-back message).

## Edits (diagnosis section 7 item numbers)

| File | Change | Answers |
|---|---|---|
| `Hearing/HearingModel.cs` | `GetOrCreate` casts the rock ray when a contact is made (new `now` parameter, passed through `RefreshSources` and `ProcessCalls`). `UpdateContacts` judges a contact only if `RockKnown`; otherwise it stays unjudged and `UnknownRockJudged` counts it. Two judgements from one computation: would show (gain 1, `LastHeard`, as before) and shows now (the same contrasts times `WaterfallLook.BeamGain(contact.Bearing, beam)`, `LastShown`). `Update` takes the beam bearing from the `Sonar` it already gets. | 1, 2 |
| `Hearing/Contact.cs` | `RockKnown`, `LastShown`, `IsShown(now)` (4 s hold), `WouldShowNow` / `ShowsNow` / `ShownDb` (this frame, for the debug view and command), `LastDrawnTrace` (set by the drawing, test only). | 3 |
| `Hearing/WaterfallLook.cs` | One place for `FloorOffsetDb`, `ScaleDb`, `Ramp`, `ColourShare`, `VisibleLineDb` (1.5), `VisibleCallDb` (3), `BeamHalfWidth`, `SideLobe`, `UnderBeamGain` (0.5), `BeamBearing(pingDirection)`, `BeamGain(bearing, beam)`. Values unchanged. | 4, brief task 2 |
| `Hearing/Waterfall.cs` | Draws nothing for a contact with unknown rock. `FindBeamContact` picks among `IsShown` contacts with the beam within gain 0.5 of the true `Bearing` (not `DisplayBearing`), showing-now first, then stronger on-beam contrast. Uses `WaterfallLook` for scale, ramp and beam. Test counters: `LabelFrames`, `LabelWithoutTrace`, `ShownMarkedAndLabelled`. | 5, 7 |
| `Hearing/HearingOverlay.cs` | Debug line: `rock <dB> dB (<cells> cells)`, `would show yes/no`, `shows yes/no (<dB> on the beam)`, UNKNOWN if never measured. | 6 |
| `Hearing/HearingCallsCommand.cs` | New argument `aim <species>`; report ends with the `TRUTH` lines. `Drive` unchanged in behaviour: it calls the same `Update`, so a driven contact now has its rock before it is judged (no free pass). | 7 |
| `tests/client/waterfall_truth.json` (new), `tests/client/hidden_groups_heard.json`, `tests/README.md` | See below. | 8 |
| `docs/DESIGN.md` (D39), `docs/PLAN.md` (Waterfall truth notes and two small lines), `README.md` and `ContentPackageBuilder/filelist.xml` (0.2.1) | | 9 |

`BeamGain` is no longer public on `Waterfall`; nothing else used it. `HearingModel.VisibleLineDb` / `VisibleCallDb` moved
to `WaterfallLook`; nothing else used them.

Departures from the diagnosis:

- The "unknown rock" counter is a defence, not the free pass itself: with the ray cast at creation it stays 0 by
  construction. It counts judgements that were due while the rock was unmeasured (and were skipped), so a future code
  path that makes contacts without a ray shows up as a number above 0. It cannot show the old bug, which is gone.
- Own pings in the floor are taken at the contact's bearing for both judgements (the diagnosis did the same); the
  drawing takes them at the beam bearing. The two differ by at most the 10.6 degrees the corner text allows.
- `TraceFloorDb` (1 dB) is a new, deliberately low test constant (see "Counters").

## The four decisions (all to confirm by the owner)

1. Marks for contacts outside the listening beam: kept all round (D34). The mark is now honest: a contact marked is one
   that would show with the ring on it. **To confirm by the owner.**
2. Hold: smear and rim tick unchanged (4 s, or 1.2 x SoundInterval up to 15 s after a heard call); the corner text (size
   label, suggested or recognised name) only while the contact shows on the beam, at most 4 s after it last showed and
   only while the beam is within gain 0.5 of its true bearing. **To confirm by the owner.**
3. Thresholds and colour scale unchanged; moved next to the ramp so a later change is one number. The open point (eye
   test against the ramp, options A/B/C) is in PLAN "Waterfall truth notes". **To confirm by the owner.**
4. Sound: nothing changes. The mod plays no sound for any contact (`SoundEvents` only records; made-up calls for frozen
   and hidden creatures are only added to the record, nothing plays them; `PingSoundGlide` only changes the pitch of our
   own ping sounds). What the player hears is the game's own creature audio, which the game plays within a call's vanilla
   range also through rock; a hidden creature runs no update and makes no sound. The owner's rule mentions hearing, but the
   mod adds no sound, so there is nothing of ours to bring in line. Muting vanilla audio is a different, larger change.
   **To confirm by the owner.**

## The command's new texts

`bloat_sonarexpanded_hearingcalls aim <species>` prints `AIM: <species> <m> m, ring turned to its bearing.` or
`AIM: no contact of species '<x>' on the terminal.` / `AIM: no nav terminal with hydrophones on the main submarine.`
The report ends with (counted lines end with a full stop):

```
TRUTH JUDGED WITH UNKNOWN ROCK: n.
TRUTH LABEL FRAMES: n.
TRUTH LABEL WITHOUT TRACE: n.
TRUTH CONTACT: <species> <m> m, rock <dB> dB (<cells> cells), would show yes/no, shows yes/no, marked yes/no, labelled yes/no.   (one per contact, at most 40)
TRUTH SHOWN, MARKED AND LABELLED: YES | NO
```

**Counters.** `LABEL WITHOUT TRACE` is counted in `Waterfall.ComputeRow`, not from the model's flags: for the contact the
corner names, its own contribution to the row (the power it added, blurred like the picture, over the known background)
is measured on every drawn row; a frame counts when the label has stood for 0.6 s and no row in the last 4.6 s showed
that contribution at or above 1 dB. The Endworm's call at 853 m behind 30 dB of rock draws about 0.08 dB, so it cannot
pass; a real call or swim noise draws several dB. 1 dB is below both thresholds on purpose, so the 0.15 s row spacing
can miss the one frame of a call without making a true label fail. `TRUTH SHOWN, MARKED AND LABELLED` is set when a
contact is named, has a recent drawn trace and `Visibility > 0` (the display marks it) at the same frame.

## What the coordinator runs

In the singleplayer client with BaroRemote 0.8.0 and Sonar Expanded 0.2.1 (code-mod warning approved), time scale 16 is
the plan, try 4 if the label counter is flaky:

1. `tests/client/waterfall_truth.json`. Expected output: `TRUTH JUDGED WITH UNKNOWN ROCK: 0.`, `TRUTH LABEL WITHOUT TRACE: 0.`,
   `TRUTH LABEL FRAMES:` with a number other than 0, `TRUTH SHOWN, MARKED AND LABELLED: YES`, and a `TRUTH CONTACT: Hammerhead ...
   would show yes, shows yes, marked yes, labelled yes.` line; the Endworm line reads `rock 30 dB (24 cells), would show no,
   shows no, marked no, labelled no.`
2. **Check the spawn position first.** `setup.spawns[0].at` is `{ x: 23606, y: 48400 }`: 18 m straight above the helm of the
   locked Dugong (helm about 23606, 46557 on cx3/45). It is the only position value in the file. If the Hammerhead is not
   in clear water (the level's ceiling is near, rock above) or inside the hull, move it: use `world_list` for the helm
   and put the creature 15 to 20 m away where no rock lies between. Without a clear line the TRUTH CONTACT line shows
   `rock` above 0 dB and the positive assertion fails for the right reason.
3. A Hammerhead may attack the submarine during the 70 s. If it drives the player's character away from the terminal, the
   panel closes and the counters stop: use another species (a crawler has idle calls, range 1000) or lower the time scale.
4. `character_order interact` must open the panel and keep it open. If the log shows `TRUTH LABEL FRAMES: 0.` and the
   Hammerhead line shows `shows yes` but `labelled no`, the panel was not open.

**Why it fails without the fix (by reading).** Before: the Endworm contact made by its first call is judged with rock 0,
`LastHeard` is set and the hold is 12 s; aiming at it in that time puts `BeamContact` on it from `IsHeard` and the
waterfall draws about 0.08 dB of it, so `LABEL WITHOUT TRACE` counts frames (the counter reads the drawn rows). With the
fix the Endworm is never `IsShown`, so it is never named. `SHOWN, MARKED AND LABELLED` needs a contact that is shown, so
it is YES only through a real, visible creature. `LABEL FRAMES` above 0 stops the first counter from passing without any
label ever having appeared.

## `hidden_groups_heard.json`

The two `HIDDEN CONTACTS HEARD` assertions are removed (the line is still printed); the description says why: at the locked
start of cx3/45 no hidden group has clear water to the submarine (abyss Endworm behind 24 cells, cave Tigerthresher behind
7, the rest far or behind rock, per the previous unit), and the earlier "heard" came from the rock-0 judgement.
The `drive` argument gives no free pass any more: it runs `HearingModel.Update`, in which a new contact casts its ray in
`GetOrCreate` before `UpdateContacts` judges it.

**Hand check for a hidden group in clear water (coordinator, once):** find a hidden group the report lists (`HIDDEN EVENT:` lines
give its type and spot in metres); start the round with `sub_position` (BaroRemote `round_start`) so the submarine
sits 100 to 300 m from the spot with open water between, run `drive` every 2 s for 60 s and read the report. Expected:
`TRUTH CONTACT:` for that species with `rock 0 dB` (or a few dB), and `HIDDEN CONTACTS HEARD: YES` (the contact is heard when its
call at that range passes the 3 dB threshold at gain 1). With rock in the way (the cx3 start) it reads `would show no`.

## What changes for a player

- A creature behind rock, far away, or one the mod once marked by mistake for a moment (the Endworm in the abyss) is no
  longer marked on the sonar or named in the corner, unless the waterfall would really show it. **Hidden groups behind
  rock are no longer marked.** Because a hidden creature only has its calls, one in clear water at a long range is still
  marked while its calls pass the 3 dB threshold.
- Turning the ring onto a marked contact no longer reads "Large biologic" over an empty waterfall: the name or size label
  appears only while the rows show the contact, and goes about 4 s after it stops (the call ended) or at once when the ring
  turns away by more than about 10.6 degrees. An idle caller is therefore named for a few seconds at each call.
- The smear and rim tick are unchanged for contacts that really show: they hold up to the call hold.
- The debug view reads `rock 30 dB (24 cells)` and shows would show / shows.

## Older problems found (not changed)

- `HearingModel.ProcessCalls` creates a contact (with a ray now) for every call within -20 dB; the ray cast per new
  contact is not bounded by `MaxRaysPerRefresh`. A level with many hidden groups calling in the same frame casts one ray each
  once. Not measured.
- `Waterfall.ComputeRow` copies `hearing.Contacts.ToArray()` for every row (allocation, 6.7 Hz). `Waterfall.cs`.
- `Contact.Visibility` fades with `Hold`, so a contact kept by a long call hold fades only in the second half of up to
  15 s; unchanged.

## Not done, not verified

- Nothing was run: no game, no scenario, no server. Every behaviour claim above is from reading.
- The spawn position of the Hammerhead is not verified (it is the coordinator's number from his round plus 18 m up).
- Whether 1.5 and 3 dB are visible by eye (owner question 3): not touched.
- Whether the panel stays open for 70 s after `character_order interact` with a Hammerhead near: not seen.
- `LABEL WITHOUT TRACE` timing constants (0.6 s grace, 4.6 s window, 1 dB) are by reasoning from the row spacing and the
  hold; they may need one adjustment after the first client round.
- Multiplayer: not touched, and still singleplayer only for hidden groups.

## Repairs after the review

The review found the code fix right. These repairs follow its list (T1 to T8). Compiled again: six targets, Debug and
Release, 0 warnings, 0 errors. Nothing was run in the game.

**What the repairs change in the text above:** the report no longer prints `TRUTH CONTACT` lines; it prints `TRUTH SOURCE`
lines instead (T2). `Waterfall.ShownMarkedAndLabelled` is gone; the last line is read from the records. `aim` prints a new
text (T1). The scenario's terminal, teleport and aiming changed (T3). The older section "The command's new texts" and the
scenario paragraph are superseded by what follows.

| # | Done |
|---|---|
| T1 | `aim <species>` looks among the living creatures of the character list and the hidden creatures with a spot (`HiddenGroups.Spots`, position from `PositionOf`), nearest first, with or without a contact. Prints `AIM: ring turned to <species> at <n> degrees, <m> m, contact yes\|no, hidden yes\|no.`; refuses only with `AIM: no living or hidden creature of species '<x>' in the round.` |
| T2 | `Hearing/TruthRecords.cs`: one `TruthRecord` per source that had a contact (species, last distance, last rock dB and cells, hidden, ever would show / showed / marked / labelled, ever labelled with a trace). Made once per source, at most 64, cleared by `HearingCallsCommand.Reset` (called from `HearingModel.ClearRound`, the round hooks); per frame only field writes and one dictionary lookup. The report prints `TRUTH SOURCE: <species>, last <m> m, rock <dB> dB (<cells> cells), hidden yes\|no, would show yes\|no, showed yes\|no, marked yes\|no, labelled yes\|no.` (replacing `TRUTH CONTACT`). `TRUTH SHOWN, MARKED AND LABELLED` is YES if one record has would show, showed, marked and labelled with a drawn trace. "Marked" is read from the previous frame's smoothed strength. |
| T3 | `waterfall_truth.json`: the terminal ref has `"submarine": "main"`; the character is teleported with `character_order teleport` to (23606, 46556) before `interact`; `aim Hammerhead` is repeated every 2 s for 16 s; the positive assertion is the line tail `hidden no, would show yes, showed yes, marked yes, labelled yes.` The Hammerhead stays 18 m above the helm: the level data I have shows no water 40 to 60 m out, so I cannot argue for another place. |
| T4 | New `tests/client/hidden_group_shows.json` (see below). |
| T5 | The drawn trace is now measured for every contact that is `IsShown` with the beam within gain 0.5, as it is added to the row (the blur and the known background are final before the contact loop now). Cost per measured contact and row: one copy of 160 bands, one blur of 80 columns (about 11 taps) and one pass over them; a few contacts at most, 6.7 rows per second. Not measured. |
| T6 | `Contact.WasHidden`; `UpdateContacts` casts the ray again in the frame `IsHidden` flips (also sets `RockCheckedAt`). |
| T7 | D39 keeps the owner's words and date; the four choices are marked as made by the coordinator for the absent owner, to confirm, with marks-all-round flagged open. The same in PLAN "Waterfall truth notes". |
| T8 | Below. |

### `hidden_group_shows.json`

Same level (cx3, 45), Dugong locked, `control: first`, `sub_position` and the helm teleport as placeholders, the panel
opened with `interact` on the main submarine's terminal, 5 s wait, then `aim Mudraptor` every 2 s for 46 s, then the
report. Asserts: a `TRUTH SOURCE` line ending `hidden yes, would show yes, showed yes, marked yes, labelled yes.`;
`TRUTH LABEL WITHOUT TRACE: 0.`; `TRUTH LABEL FRAMES: 0.` max 0 (the label appeared); `HIDDEN CALLS FAR FROM THEIR SPOT: 0.`;
no `AIM: no`; no `no nav terminal`. A log assertion cannot name the species, so any hidden source that satisfies the line
passes: check in the report that it is the aimed group.

**Why the old code fails it and the new passes (by reading).** Old `FindBeamContact`:
`if (!contact.IsHeard(now) || BeamGain(contact.DisplayBearing) < 0.5f) { continue; }`. A hidden wreck group has only a call
about every 10 s; its call is drawn for the length of the call (1 to 2 s), but `IsHeard` holds for `Hold` = 1.2 x
SoundInterval, up to 15 s (12 s here). With the ring aimed at it the old code names it through the whole hold, so for
about 7 to 10 s per cycle the label stands with no trace drawn in the last 4.6 s: `LabelWithoutTrace` rises (the
counter, which reads the drawn rows, is in this change too). New: `if (!contact.IsShown(now) || BeamGain(contact.Bearing) <
WaterfallLook.UnderBeamGain) { continue; }`: `LastShown` is set only while the on-beam contrast passes the thresholds, so
the label goes at most 4 s (`HoldSeconds`) after the call's last visible frame, inside the 4.6 s window the counter
allows: 0. The same scenario also fails if the group is never heard (no `would show yes`), so it pins D38's positive case.

**Values to find or confirm** (placeholders are marked in the files): `setup.round.sub_position` (first guess 5000 units
west of a wreck spot at about (61000, 7000) world units; spots of the previous unit's run: wreck (602 to 627, 68 to 73) m,
cave (93 to 139, 402 to 405) m); the helm teleport in that file (read the helm from `world_list` after the first start); the
species (Mudraptor was the wreck group of the previous run). In `waterfall_truth.json`: the teleport (23606, 46556) and the
Hammerhead's spawn (23606, 48400).

### What the coordinator runs, in this order

1. `waterfall_truth.json` in the singleplayer client (BaroRemote 0.8.0, Sonar Expanded 0.2.1, code-mod warning approved,
   time scale 16; 4 if the label counter is flaky). Confirm the two positions first (the panel must open: `TRUTH LABEL
   FRAMES` above 0 and the Hammerhead's line `labelled yes`; the Hammerhead must be in clear water: its line shows rock
   0 dB). Expect: `TRUTH JUDGED WITH UNKNOWN ROCK: 0.`, `TRUTH LABEL WITHOUT TRACE: 0.`, `TRUTH LABEL FRAMES:` not 0, a line
   `TRUTH SOURCE: Hammerhead, last <n> m, rock 0 dB (0 cells), hidden no, would show yes, showed yes, marked yes, labelled
   yes.`, `TRUTH SOURCE: Endworm, ..., rock 30 dB (24 cells), hidden yes, would show no, showed no, marked no, labelled no.`
   (if the Endworm was ever made as a contact), `TRUTH SHOWN, MARKED AND LABELLED: YES`, and `AIM: ring turned to endworm
   ... contact no|yes, hidden yes.`
2. Find the position for `hidden_group_shows.json` (a few round starts with `TRUTH SOURCE` lines, rock in dB, as in its
   description), put it in the file, then run it. Expect the assertions above; the group's line reads rock 0 to a few dB.
3. `hidden_groups_heard.json` as before (its two `HIDDEN CONTACTS HEARD` assertions are gone).

### T8 additions

- **Ray cost, corrected:** a contact that is never heard (a hidden creature behind rock) is removed after each call and
  made again at the next, so its rock ray is cast per call, not once. Estimate (reviewer): about one ray per call, a few
  per second on a busy level. Cost per ray not measured.
- **For a player (one line the owner should know):** a contact that shows by its swim noise can be named from a call the
  crew heard from it off the beam up to 120 s earlier (call files are learned from "would show", not from "shows now").
- **Not verified, added:** nothing pins D38's positive case until the coordinator has run `hidden_group_shows.json` with a
  real position. The `TRUTH SOURCE` and `aim` output texts are new and unseen in the game.

## Client runs by the coordinator (2026-12-12)

Facts from the coordinator's runs of head `32e43c3`: game 1.15.38.1, BaroRemote 0.8.0, **Windows client started by hand,
not with `barotest.sh`**, time scale 16 (real simulation speed 4 to 5 times). I did not run anything.

- **The fix behaves correctly in the game.** The scenarios needed rework and one counter had a small fault.
- **My `waterfall_truth.json` failed** on `TRUTH LABEL FRAMES: 0.`; the Hammerhead's line read `would show yes, showed yes,
  marked yes, labelled no`. The Hammerhead spawned 18 m above the helm was in clear water (rock 0 dB) but rammed the hull
  within seconds; the impact threw the player's character 2 to 8 m off the helm and the panel closed, so nothing was
  counted after that. Before the first ram, at time scale 1, the same round showed 970 labelled frames, 0 without a
  trace, and the Hammerhead `labelled yes`. The scenario was fragile, not the fix.
- **Two files replace mine, taken byte for byte from the coordinator** (no machine path in either; checked):
  - `waterfall_truth.json` is now the **negative case only**, at the start position, with nothing spawned. From there every
    hidden group lies behind rock (Endworm about 750 m, 23 cells, 30 dB; the beacon station's husks 340 m behind one cell,
    12 dB; all others 30 dB). Assertions: unknown rock 0, label without trace 0, an Endworm record exists (proves the
    panel was open and the model judged it), no line with `hidden yes, would show yes`, the aim line. Passed 3 of 3.
  - `hidden_group_shows.json` holds **both positive cases**, with the submarine locked at (62000, 16000), 87 m above the
    wreck (helm at 61174, 16013), found with probe rounds. The two hidden Tigerthreshers (87 to 88 m) counted as "would
    show" in every round, the hidden Mudraptors (88 to 94 m) in most, the Crawlers never; all stayed hidden. A pack of three
    Mudraptors and one Mudraptor_veteran is awake about 100 m away in every round there (a main path event): the awake case
    without spawning anything. The scenario aims at the Mudraptor_veteran for 10 s, then at the Tigerthresher every 2 s for
    32 s. Passed 3 of 3 with 1300 to 1900 labelled frames, 0 without a trace, and lines such as `Tigerthresher, last 88 m,
    rock 0 dB (0 cells), hidden yes, would show yes, showed yes, marked yes, labelled yes.` and `Mudraptor_veteran, last 116
    m, rock 0 dB (0 cells), hidden no, would show yes, showed yes, marked yes, labelled yes.`
  - Corrected by this: the earlier statements that the Hammerhead above the helm is the positive case, that the helm
    teleport and spawn position were values to confirm, and that `hidden_group_shows.json` used placeholders and the
    Mudraptor wreck group, no longer hold. The "What the coordinator runs" list above is replaced by the three runs the
    coordinator made.
- The abyss Endworm is not usable as a fixed case at (62000, 16000): its spot differs from round to round there (374 to
  755 m, rock 0 to 24 dB). With clear water (374 to 408 m) it counted as "would show" and was marked, and in one round with
  the ring on it (394 m) it was shown, marked and named. At the start position it was at 750 m behind rock every time.
- `aim` found the hidden Endworm without a contact (`contact no, hidden yes`), as built.

### The counter repair (this commit)

Seen in the client: after the panel had been closed and opened again, `TRUTH LABEL WITHOUT TRACE` went from 0 to 1.
`Waterfall.Update` does not run while the panel is closed, so `labelled` and `labelledSince` kept old values and
`LastDrawnTrace` was older than the 4.6 s window; on the first frame after reopening the contact was the beam contact
again, the grace was long over, and the frame was counted before the first new row was drawn. `Waterfall.Update` now
remembers the time of its last run; a gap above 0.5 s forgets `labelled`, so the 0.6 s grace starts again. Nothing else in
the product code changed. Not run: this repair has only been compiled.

### Findings for the owner (findings, not decisions)

- **How far a sleeping group is heard.** With rock handled correctly, a hidden group of mid-size creatures in clear water
  counts as "would show" only up to roughly 90 to 100 m, and the game wakes cave, wreck and beacon groups at 80 m; husks
  did not count even at 89 m. So D38 gives such groups a narrow band, and at the start of this level no hidden group is
  marked at all. The abyss Endworm was heard from about 400 m in clear water.
- **A creature that rams the hull closes the helmsman's panel** (vanilla behaviour: the impact throws the character). Not a
  fault of the mod, but it is why a ramming creature next to the hull cannot be the positive case of a client scenario.

### Not done, not verified (after the runs)

- A run of the old corner-text logic against `hidden_group_shows.json`: the coordinator does it with a changed copy.
- A rerun of all three client scenarios on the head of this commit; the counter repair is only compiled.
- The owner's look at the thresholds against the colour scale; D39's four choices are still to confirm by the owner.
- Multiplayer; the per-row trace cost and the per-call ray cost are not measured.
- A possible mistake in the coordinator's two scenario files: none found. One note: the assertions on `TRUTH SOURCE` lines
  cannot name a species, so the report has to be read to see that the lines are the Tigerthresher's and the
  Mudraptor_veteran's.

## Coordinator's check (2026-12-12)

Final runs of head `515b58d`: game 1.15.38.1, BaroRemote 0.8.0, **Windows client started by hand, not `barotest.sh`**,
time scale 16 (real simulation speed 4 to 5 times), the code-mod warning confirmed by the coordinator at each start. I ran
nothing; these are the coordinator's facts.

- **All pass:** `waterfall_truth.json`, `hidden_group_shows.json` and `hidden_groups_heard.json` each passed 3 of 3 (9 of 9
  runs), no error lines in the log.
  - `hidden_group_shows.json`: 1300 to 1900 labelled frames per run, 0 without a trace; a hidden Tigerthresher at 87 to
    88 m and the awake Mudraptor_veteran at 106 to 179 m each read `would show yes, showed yes, marked yes, labelled yes`
    in every run.
  - `waterfall_truth.json`: unknown rock 0, no hidden source ever "would show", the Endworm's record present.
  - The counter repair (forget the label after a closed panel) is in this build; no run reopened the panel, so no
    scenario exercises the repair itself.
- **The scenarios fail without the fix** (two changed copies in scratch, never committed):
  - Copy A, the corner text of 0.2.0 in `FindBeamContact` (`IsHeard`, `DisplayBearing`, strongest smoothed level):
    `hidden_group_shows.json` failed 2 of 2 on `TRUTH LABEL WITHOUT TRACE: 0.`, with lines such as a hidden Mudraptor
    `showed no ... labelled yes`; `waterfall_truth.json` passed, as expected (it is about rock).
  - Copy B, a new contact judged with rock damping 0 until the next refresh, as in 0.2.0: `waterfall_truth.json` failed 2
    of 2 on `hidden yes, would show yes` (4 lines each: the Endworm 750 m away behind 23 cells and three Tigerthreshers
    behind 9 to 11 cells were marked). This reproduces the owner's report.
- **Seen by eye at normal speed** above the wreck with the ring on the wreck: the corner read the bearing and "Small
  biologic" while a call's blue band was on the newest rows, fell back to the bearing alone a few seconds after it, and
  came back with the next call; the smears of the wreck's sleeping creatures and of the awake pack stood on the display.
  The blue bands of these calls were clearly visible. Open: the size word. Several sleeping creatures of different sizes
  sit in the same beam there and it was not found out which one was named, so whether "Small" was right is not checked.
- **The abyss Endworm's spot is not fixed at the start position either:** in one round it lay 1425 m away behind 3 cells
  instead of 750 m behind 23. `waterfall_truth.json` does not depend on the distance; it needs the Endworm to have a
  record, which it had in every run. (This corrects "Endworm about 750 m, 23 cells" above: that was one round's spot.)
- **Machine state after the runs:** game closed, the player's configuration equal to its backup, the installed Sonar
  Expanded build restored.

### Not done, not verified (final list, replacing the earlier ones)

- Done now and no longer open: a run of the old corner-text logic (copy A) and of the rock-0 judgement (copy B) against
  the scenarios; a rerun of all three client scenarios on `515b58d`.
- Still open: the owner's four choices in D39 (to confirm) and the owner's own look at the thresholds; multiplayer; the
  cost per ray and per row; a scenario that reopens the panel (the counter repair is compiled and in the passing build, but
  not exercised); whether the size word shown for a mixed group in one beam is the right creature's.
