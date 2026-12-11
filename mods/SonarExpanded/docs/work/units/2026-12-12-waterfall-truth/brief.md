# Sonar Expanded: annotation follows the waterfall (issue 52)

Type: bug fix with a behaviour change (client code of Sonar Expanded)
Agent: builder (Sonnet)
Area: `mods/SonarExpanded/`
Allowed paths: `mods/SonarExpanded/ClientProject/ClientSource/Hearing/`,
`mods/SonarExpanded/ClientProject/ClientSource/Components/SonarExpandedConsole.cs` (only if the corner text needs it),
`mods/SonarExpanded/ContentPackageBuilder/filelist.xml` (version), `mods/SonarExpanded/README.md`,
`mods/SonarExpanded/docs/DESIGN.md` (one new row), `mods/SonarExpanded/docs/PLAN.md` (notes),
`mods/SonarExpanded/tests/`, `mods/SonarExpanded/docs/work/units/2026-12-12-waterfall-truth/result.md`
Start point: the commit below this brief on `sonarexpanded/waterfall-truth`
Branch: `sonarexpanded/waterfall-truth`
Issue: SaftlerGruppe/BLOAT#52

## Goal

The owner's rule (2026-12-11): "i only want annotations if the waterfall shows something. Similarly, i should only
hear things when the waterfall shows something." The waterfall is the single source of truth for what the mod marks
and labels.

The diagnosis of this unit, `docs/work/units/2026-12-12-waterfall-truth/diagnosis.md`, found the cause and lists the
edits. **Read it in full before anything else; this brief only decides and orders, the diagnosis explains.** In
short: a contact created by a call is judged once with rock damping 0 before its rock ray is cast (the bug), and the
corner text names a held contact the ring points at although the beam's rows show nothing of it.

## Decisions (by the coordinator for the absent owner; each is to be listed in the result as "to confirm")

The diagnosis put four questions to the owner. The owner is away; these choices keep the existing design rows and
are the diagnosis's recommendations. Build exactly these:

1. **Marks for contacts outside the listening beam: keep D34 all round.** The smear and the rim tick appear for a
   contact that would show on the waterfall if the ring pointed at it. The fix makes that true (rock known).
2. **Hold: unchanged for the smear and the rim tick; the corner text (size label, suggested or recognised name) only
   while the contact shows on the beam's rows**, held for at most the short hold (4 s) after it last showed and only
   while the beam is still on its true bearing.
3. **Thresholds and colour scale: unchanged.** The owner looks at the fixed build first. But the two thresholds and
   the beam constants move to one place next to the colour ramp, so a later change is one number.
4. **Sound: nothing changes.** The mod plays no sound for a contact; the game's own creature audio is left alone.
   Say this plainly in the result, with the diagnosis's finding, because the owner's rule mentions hearing.

## Task

Follow the edit list of the diagnosis, section 7, items 1 to 7 and 9, with these additions:

1. **Rock is known before a contact is judged** (item 1). A contact is never marked heard, and the waterfall never
   draws its call, while its rock is unknown. Cast the ray when the contact is created, and guard the judging path.
   Make sure the waterfall's own drawing uses the same guard, so it cannot draw 0.25 s of an unblocked call either.
2. **Two states, one computation** (items 2 to 4): "would show" (gain 1; feeds smear, rim tick, range guess, ping
   fix, learning of call files, as today) and "shows now" (beam gain at the true bearing; feeds the corner text and
   the name). The beam gain, the beam constants and the two thresholds live in one place that both the drawing and
   the judging use.
3. **The corner text follows "shows now"** (item 5).
4. **Debug view** (item 6): rock in dB and in cells, and the two flags.
5. **Debug counters, command and scenarios** (items 7 and 8, diagnosis section 8):
   - Extend `bloat_sonarexpanded_hearingcalls` with the `TRUTH` lines of the diagnosis and the argument
     `aim <species>`. The counter `TRUTH LABEL WITHOUT TRACE` must be counted from what the waterfall really drew on
     the beam's rows, not from the model's own flags, or it cannot fail. Every counted line ends with a full stop so
     that `: 0.` matches only zero.
   - New client scenario `tests/client/waterfall_truth.json` as the diagnosis describes: seed `cx3`, difficulty 45,
     Dugong, `lock_sub`, `control: "first"`, the player character opens the nav terminal with `character_order`
     `interact` (the real panel then drives the hearing every frame; the coordinator has seen this work in BaroRemote
     0.8.0 when the character stands at the terminal), a wait, `aim` at the abyss creature, `aim` at a creature in
     open water. Asserts as in the diagnosis.
   - **The positive contact.** In the coordinator's client round on this level the helm of the locked Dugong was at
     world position about (23606, 46557) and the nav terminal at (23630, 46578). Spawn one creature in the water
     close to the submarine where no level rock can lie between it and the submarine (for example straight above
     the hull, about 15 to 20 m from the helm), with whatever BaroRemote's scenario format offers; if the format can
     place it relative to the submarine or a reference, prefer that over absolute numbers. The coordinator confirms
     or moves the position in the client run: write the position as one clearly marked value and say in the result
     how to move it. Pick a species with idle calls and a body large enough to be tracked.
   - `tests/client/hidden_groups_heard.json`: remove the two `HIDDEN CONTACTS HEARD` assertions (keep the line
     printed) and say in its description why: at the locked start of this level no hidden group has clear water to
     the submarine, and the earlier "heard" came from the bug. "A contact that shows is marked and labelled" is
     pinned by the new scenario with a real creature; a hidden group in clear water is a hand check for the
     coordinator (write it into the result: which group, where to put the submarine with `sub_position`, what to
     expect). The `drive` argument must not give any contact a free pass either: check its path against edit 1.
6. **Documents and version.** `docs/DESIGN.md`: one new row after D38 (owner, 2026-12-11: the waterfall is the
   source of truth; marks follow "would show", the corner text and names follow "shows now"; rock is known before a
   contact is judged; the mod plays no sound for contacts). `docs/PLAN.md`: notes as the diagnosis item 9 says, and
   the open point that the owner still has to judge the thresholds against the colour scale by eye (diagnosis owner
   question 3, with its three options). `README.md` only if a sentence becomes wrong. `modversion` 0.2.1.

Not in scope, and must not change (diagnosis section 7): vanilla passive (D18), active sonar and its patches
(D24 to D27), familiarity points, the hidden-groups rule and its made-up calls, own pings (D28), the noise band
(D36), the recording of calls, the thresholds' values, the colour ramp, the hold of the smear and rim tick.

## Rules of the role

- Stay inside the allowed paths. A change elsewhere is a new unit: one line in the report.
- No species name, no mod name and no check for another mod in product code (species names in tests and in debug
  output taken from the game's data are fine).
- Only the official plugin API and the publicized assembly. No reflection, no new Harmony patch.
- AGENTS.md at the repository root binds you.
- **You start no game, no server and no test run.** You compile; the coordinator runs the game client. Do not
  deploy into the game's `LocalMods`.
- Commit small and often on your branch. Do not push, do not open a pull request. End each commit message with the
  attribution line the start prompt gives.
- An older problem you find: do not repair it; one line (what, where, evidence).
- No machine path, user name or other personal detail in any committed file: the repository is public.

## Runs

Compile all six targets in Debug and in Release with the deploy folder in the scratch folder the start prompt
names: 0 warnings, 0 errors. Nothing else; say plainly that nothing was run in the game.

## Stop rules

Stop and report, options and recommendation first, when: the diagnosis turns out wrong in a point the fix rests on
(say which line); the fix needs a change outside the allowed paths or to a design row other than the new one; the
corner text cannot follow "shows now" without changing how the waterfall draws; a Harmony patch would be needed.

## Report

Write `result.md` in the unit's folder and give the same in your last message:

- "Done: <outcome>" or "Not ready: <why>". The head commit.
- Each edit: file, what changed, and which line of the diagnosis it answers. Where you departed from the diagnosis,
  why.
- The four decisions above, marked "to confirm by the owner".
- The command's new texts; the scenarios: what the coordinator runs, what output pins the fix, and why it fails
  without the fix (by reading; nothing was run).
- What changes for a player, in plain words, including that hidden groups behind rock are no longer marked.
- Older problems, one line each. Not done, and not verified.
