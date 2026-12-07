# DistantSpawns — Plan

Status: **Draft, 2026-12-07.** Nothing built yet. "DistantSpawns" is only a working name. Target game version
**1.15.34.1**.

A small companion mod to Sonar Expanded ([`../../SonarExpanded/docs/PLAN.md`](../../SonarExpanded/docs/PLAN.md), Q8).
It makes monsters on the main and side paths spawn **farther ahead** of the submarine, so they don't pop into existence
just outside (or, with Real Sonar, inside) the sonar display. That gives the sonar mod's hydrophones something to hear
before an encounter, and is useful on its own for anyone who dislikes monsters popping in. The sonar mod works without
it and recommends it.

Sources: game source `FakeFishGames/Barotrauma` master at `d0f6921` (matches 1.15.34.1), the installed
`Content/randomevents_campaign.xml`, and the sonar mod's research notes
([`../../SonarExpanded/docs/research/`](../../SonarExpanded/docs/research/)).

---

## 1. Vanilla behaviour (`Shared/Events/MonsterEvent.cs` at `d0f6921`)

- Monster events are run by the server (or singleplayer) `EventManager`. When an event has no spawn position yet,
  `Update` calls `FindSpawnPosition(affectSubImmediately: true)` (`:490-513`).
- For path and side-path monsters, `FindSpawnPosition` (`:287-454`) picks the **nearest** point of interest that is
  at least `GetMinDistanceToSub` from every player sub, preferring points **ahead** (greater X) of the reference sub
  (`:322-363`). `GetMinDistanceToSub` (`:456-469`) = max(sub size, `0.9 × Sonar.DefaultSonarRange` = 90 m), doubled for
  the abyss. If the closest valid point is over 150 m away, it falls back to the closest point overall (`:365-379`).
- Then `spawnPos` and `chosenPosition` are set (`:403-452`) and the monsters spawn on a later `Update` once no player
  sub is within the minimum distance (`:524-535`). Path spawns have no "someone nearby" requirement, so they appear
  right away.
- `Sonar.DefaultSonarRange` is a constant (10000), not the terminal's actual range. With Real Sonar's 12000 nav range,
  monsters can therefore appear inside the display.
- Of ~1050 vanilla campaign monster events, 502 are `mainpath,sidepath`.
- After spawning, a creature farther than its own `DisableDistance` (default 250 m) from all players is frozen.

## 2. Decisions

| # | Decision |
|---|---|
| D1 | Only **main and side path** spawns change. Caves, ruins, wrecks, beacon stations and the abyss stay vanilla. |
| D2 | Minimum spawn distance = **max(vanilla, factor × the largest actual sonar Range among player subs) + extra**, so it follows Real Sonar's longer range automatically. Factor and extra are server settings (proposed defaults: factor 1.5, extra 0 → 150 m vanilla, 180 m with Real Sonar). |
| D3 | Keep vanilla's preference for points **ahead** of the sub and its "nearest valid point" rule; only the minimum distance grows. |
| D4 | If no point meets the larger distance, keep vanilla's choice (never block an event). |
| D5 | Event timing, amounts, intensity and creature AI stay vanilla. |
| D6 | **Server-side only**: `notsyncedinmultiplayer="true"` like DeathSyncFix, so clients don't need it. In singleplayer it runs locally. |

## 3. Implementation

- Official C# plugin (BaseBaroPlugin layout, pinned game version, publicized assemblies), server and shared code only.
- **One Harmony postfix on `MonsterEvent.FindSpawnPosition`** (private, large, so not at risk of being inlined):
  1. Return unless `affectSubImmediately`, the event's `SpawnPosType` is main/side path, and a `spawnPos` was chosen.
  2. If the chosen point is already at least our minimum distance from every player sub, keep it.
  3. Otherwise re-run the same choice on `GetAvailableSpawnPositions()` with our minimum distance (nearest point that
     is far enough, preferring ahead of the reference sub) and set `chosenPosition` and `spawnPos`.
  4. Re-apply vanilla's `offset` handling for path spawns (copied, small).
- Why not patch `GetMinDistanceToSub`: it is small enough to be inlined into its callers, which would silently bypass
  the patch, and it also feeds the "wait until the sub is away" check, which should stay vanilla.
- Settings: factor and extra distance (server authority, editable by players with Manage Round, like BotSwitcher).
- No networking needed.

## 4. Milestones

| M | Content | Done when |
|---|---|---|
| M0 | Skeleton from the BLOAT template; server-only package flag; debug console command that lists pending monster events and their spawn distances | Loads and unloads cleanly in SP and on a dedicated server; clients without the mod can join |
| M1 | The postfix and settings | Path monsters spawn at the new distance in SP and MP, with and without Real Sonar; other spawn types unchanged |
| M2 | Playtest pacing (encounter rate, difficulty), README, Workshop page, Release builds | Ready to publish |

## 5. Open questions

| # | Question |
|---|---|
| Q1 | Default factor and extra distance (proposed 1.5× sonar range, no extra). |
| Q2 | Should the abyss spawn distance (180 m) also scale with sonar range? Proposed: no. |
| Q3 | Verify that a server-only plugin can patch `MonsterEvent` in singleplayer and on dedicated servers, and that clients without the mod see nothing wrong. |
| Q4 | Final mod name. |
