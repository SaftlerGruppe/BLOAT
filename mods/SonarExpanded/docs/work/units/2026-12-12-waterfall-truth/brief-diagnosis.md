# Sonar Expanded: diagnosis of issue 52, annotation and sound must follow the waterfall

Type: diagnosis (read only; no code change)
Agent: diagnosis (Opus)
Area: `mods/SonarExpanded/`
Allowed paths: `mods/SonarExpanded/docs/work/units/2026-12-12-waterfall-truth/diagnosis.md` (new)
Start point: `main` at the commit below this brief
Branch: `sonarexpanded/waterfall-truth`
Issue: SaftlerGruppe/BLOAT#52

## Goal

The owner's rule (2026-12-11, after watching a singleplayer round of Sonar Expanded 0.2.0): "i only want annotations
if the waterfall shows something. Similarly, i should only hear things when the waterfall shows something."

So the waterfall is the single source of truth: every label, mark, corner text and sound for a contact must follow
what the waterfall draws for it, never the other way round. This unit finds out why that does not hold today and
what the smallest correct change is. It builds nothing.

## What was seen

Game 1.15.38.1, singleplayer, level seed `cx3` at difficulty 45, submarine held at the start, only BaroRemote 0.8.0
and Sonar Expanded 0.2.0 loaded.

- The owner: an Endworm that the game holds hidden in the abyss "showed up as visible on the sonar at one point,
  including a 'Large Biological' label" (the mod's text is "Large biologic",
  `bloat_sonarexpanded_contact_large`). "However, i turned the circular disk to it and couldnt see anything" on the
  waterfall.
- The coordinator, in the same round, with `bloat_sonarexpanded_hearingdebug` on: the debug view listed 4 to 9
  contacts. Most distant ones read `contrast 0.0 dB` with rock damping of 11 to 32 dB (the Endworm: `853 m ...
  rock 24`); one near one read `contrast 0.9 dB, rock 0`. The waterfall showed no clear trace for any of them.
  The debug command of the hidden-groups unit counted hidden contacts as "heard" at some updates.
- The Endworm was heard through the rule for hidden groups (D38), which only adds call sources. Design row D34
  ("a dot when it would be visible on the waterfall") already asks for part of the owner's rule, so either D34 is
  not built as written, or the label and the sound use another condition than the dot, or the waterfall's own
  drawing is fainter than the condition assumes.

## Questions to answer

1. **Inventory.** Every way Sonar Expanded shows or plays something for a contact: the dot or smear on the sonar
   display, edge ticks (D13), the size label ("Small biologic", "Biologic", "Large biologic"), the corner text of
   the waterfall (D5), a suggested or recognised name (D7, D37), range guesses, any highlight, and every sound the
   player hears because of a contact (the calls themselves, a passthrough, a cue). For each: the file and line, the
   exact condition under which it appears, which value of the contact it reads, and how long it stays after the
   condition ends (holds, fades).
2. **The waterfall.** What the waterfall draws for a contact, from the call or noise to the pixel: the level
   computation, the listening beam (what turning the disc changes, its width, what is drawn outside the beam), the
   bands, the gain or per-column adaptation (D4, D33), the noise floor, and the smallest contrast at which a trace
   can be told from noise by eye. Say for the Endworm case, with numbers as far as the code gives them, why nothing
   was visible.
3. **The mismatch.** Which conditions of question 1 are true for a contact that the waterfall does not show, and
   why. Is it specific to made-up calls (frozen and hidden creatures), or the same for a real distant creature? Is
   it one threshold that differs, a different quantity (heard vs visible), a hold time, or the beam direction
   (annotated although the beam points elsewhere)? Name the first wrong line.
4. **Was the owner's label on the sonar display or in the waterfall corner?** Find every place the "Large biologic"
   text can be drawn and say which one fits "showed up as visible on the sonar ... including a label". If D5 ("no
   labels on the sonar map") is contradicted by the code, say so.
5. **Sound.** What exactly does the player hear from a contact, and through which path: does the mod play, filter
   or mute the game's creature sounds, and does it play anything for made-up calls (a hidden creature has no
   running sound in the game)? Under which condition, compared with the waterfall's?
6. **One predicate.** Propose one definition of "the waterfall shows something for this contact" that the code can
   compute cheaply and that annotation and sound can all use, and say where it should live. Say whether it should
   depend on where the listening beam points (the owner turned the disc to the contact and saw nothing; decide from
   the design rows what an annotation for a contact outside the beam should do, and if the design does not decide
   it, make it an owner question with options and a recommendation).
7. **The smallest change.** List the edits (file, function, what changes) that make every item of question 1 follow
   the predicate. Name what must not change: vanilla passive (D18), the active sonar (D24), familiarity and
   recognition unless they annotate, and the hidden-groups rule itself. Say what the change does to the cases the
   design wants audible but faint (D13 edge ticks, D19 bearing only).
8. **How to pin it.** A debug output and a client scenario (singleplayer client, BaroRemote 0.8.0; with
   `control: "first"`, `character_order` `interact` on the nav terminal opens its panel, so the real panel can drive
   the hearing) that fails today and passes after the fix: for example, per contact "visible on the waterfall
   yes/no, annotated yes/no, audible yes/no", with the assertion that no contact is annotated or audible while not
   visible, and that at least one contact is visible, annotated and audible. Say which level and setup give both
   kinds of contact in the same round, from the events the hidden-groups unit listed in its result file.

## Rules of the role

- Read only. No code change, no build, no game, no server, no test run. Another check may use the game folder.
- Game source: `FakeFishGames/Barotrauma` at commit `de22774ea7` (1.15.38.1); local copies are named in the start
  prompt. Assume your memory of the game's code is outdated; mark each statement about the game as read (file and
  line) or inferred.
- AGENTS.md at the repository root binds you. If you see anything suspicious in the sense of its section 2, stop
  and say so first, with file and line.
- No machine path, user name or other personal detail in the committed file: the repository is public.
- Commit only the diagnosis file, on the branch above. Do not push. End the commit message with the attribution
  line from the start prompt.

## Stop rules

Stop and report at once, options and recommendation first, when the rule cannot be met without changing what a
design row decides (name the row), or when the cause lies outside Sonar Expanded.

## Report

Write `diagnosis.md` in the unit's folder and give the same in your last message: the cause in three sentences at
most; the answers to the eight questions, each short, with file and line; owner questions with options and your
recommendation; the list of edits for the builder; what you could not determine by reading.
