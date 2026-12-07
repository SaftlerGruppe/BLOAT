# Hydrophone / waterfall research: game audio, noise sources, LOS, biome, upgrades

Source: FakeFishGames/Barotrauma `master` @ `d0f6921309e3e172ca9e6113bea8335d5bd35324`.
Paths are relative to `Barotrauma/` (e.g. `BarotraumaClient/ClientSource/...`). Line numbers refer to that sha.
Target is 1.15.34.1 (installed `Content/ContentPackages/Vanilla.xml` gameversion="1.15.34.1"). master may be slightly ahead.
I grep-checked the installed `Barotrauma.dll`: it contains `IBarotraumaPlugin`, `IHarmonyProvider`, `IItemComponentRegistrar`,
`PluginCampaignSaveDelegate`, `PluginOnCharacterCreated` and `GetAmplitudeAtPlaybackPos`, so the APIs below exist in the installed build.
Items marked **[UNCERTAIN]** have not been verified against the 1.15.34.1 binary or at runtime.

Environment note (not a code finding): the local install at the installed game folder has LuaCs artifacts
(`LuaCsSetupConfig.xml`, `LuaCs.Temp/`, `MoonSharp.Interpreter.dll`, `Sigil.dll`, `Mono.Cecil*.dll`). That folder is not a clean
vanilla install, so do compatibility tests with LuaCs disabled or uninstalled. The mod must not depend on LuaCs (AGENTS.md).

---

## 0. Plugin plumbing that matters for this feature

- Official services (all in `BarotraumaShared/SharedSource/Plugins/Services/Interface/`):
  - `IHarmonyProvider` (IHarmonyProvider.cs:47). Each plugin gets one Harmony instance, which is unpatched automatically on unload (lines 10-14).
    The doc warns: "methods that get inlined by the JIT cannot be reliably patched" (lines 16-17).
  - `ISimpleHookService` (ISimpleHookService.cs:14). Delegates are in `Plugins/Services/HookDelegates.cs`. Relevant ones:
    `PluginOnPreUpdateDelegate`/`PluginOnPostUpdateDelegate` (17/22), `PluginRoundStartedDelegate`/`Ended` (27/32),
    `PluginCampaignLoadDelegate` (40), `PluginCampaignSaveDelegate` (50), `PluginOnCharacterCreated` (170).
  - `IItemComponentRegistrar` (IItemComponentRegistrar.cs:15) can register a custom `ItemComponent` subclass with `[Serialize]` properties.
    That is the clean route for an upgradeable `Hydrophone` component (see section 8).
- BaseBaroPlugin (`SharedProject/SharedItems.props`) references `Barotrauma.ReferenceAssemblies.Vanilla` (or `.Publicized` when
  `UsePublicizedAssemblies=true` in `BuildData.props`), `Barotrauma.ReferenceAssemblies.Libraries`, and `HarmonyX 2.16.0`.
  All three use `Version="*"`. NuGet has 1.15.33.2 and 1.15.36.1 but no 1.15.34.1, so `*` floats to 1.15.36.1, which is newer than the target.
  **Pin to 1.15.33.2, or verify against 1.15.34.1.**
- `PluginLoadContext.cs:27-52` resolves an assembly in this order: the plugin's own deps first, then the default ALC (the game's assemblies), then other plugins.

---

## 1. Sound data access on the client (PCM, amplitude, NVorbis)

### What the game keeps in memory
`BarotraumaClient/ClientSource/Sounds/OggSound.cs` (internal `sealed class OggSound : Sound`, line 9):
- Constructor (24-56) opens `new VorbisReader(Filename)` (NVorbis). If `stream==false`, it decodes the whole file on a TaskPool task
  (`LoadSamples`, 63-94) into:
  - `private short[] sampleBuffer` (18). Full PCM, interleaved, int16.
  - `private short[] muffleBuffer` (19). The same audio low-passed at `SoundPlayer.MuffleFilterFrequency = 600` Hz
    (SoundPlayer.cs:18; OggSound.cs:127-131). This is the game's own "muffled" version, which could serve as a reference for the hull-muffled own-sub noise.
  - `private List<float> playbackAmplitude` (15). Max |sample| per 100 ms bin (`AMPLITUDE_SAMPLE_COUNT = 4410`, line 16; computed at 75-85).
  - `Loading` stays `true` until the task callback assigns the buffers (38-55). Check `Sound.Loading` (Sound.cs:30) before using it.
- Streamed sounds keep `streamReader` open (32-35) and decode on demand in `FillStreamBuffer` (106-125). No creature sound in vanilla
  sets `stream="true"` (grep of Content/Characters found none). Music and biome noise loops are streamed.

Public surface on the abstract `Sound` (Sound.cs, `public abstract class Sound`, line 7). No reflection is needed for these:
- `Filename` (17, full path), `SampleRate` (53), `ALFormat` (47, mono/stereo16), `DurationSeconds` (28; OggSound 22), `Stream` (21), `Loading` (30).
- `public abstract float GetAmplitudeAtPlaybackPos(int playbackPos)` (154; impl OggSound.cs:96-103). This gives the 100 ms
  peak envelope for free: call `GetAmplitudeAtPlaybackPos(k * 4410)` for k = 0..N. It assumes 44.1 kHz, and the files are 44.1 kHz mono.
- `BaseGain/BaseNear/BaseFar` (64-66). `SoundManager.LoadSound(ContentXElement)` sets them from `volume`/`range` (SoundManager.cs:378-401).

Live playback amplitude:
- `SoundChannel.CurrentAmplitude` (SoundChannel.cs:370-399) reads the AL source sample offset and looks up the envelope above.
  It only works for a channel that is actually playing on this client, and hydrophone contacts are mostly out of audible range, so it is of little use here.
- `SoundManager.PlaybackAmplitude` (SoundManager.cs:117-143) is the aggregate of everything audible. That fits a "self-noise from what the listener hears" mode, but it is not per-bearing.

Getting the PCM itself:
- Option A, no private access: decode yourself with NVorbis from `sound.Filename` on a background thread
  (`new VorbisReader(path)`, `.Channels`, `.SampleRate`, `.TotalSamples`, `.ReadSamples(float[],int,int)`, which are exactly the members the game uses at OggSound.cs:27-30, 65-73).
- Option B, reuse the already-decoded buffer: `sampleBuffer` is private on an internal class. Read it with `UsePublicizedAssemblies=true`
  (officially supported by the template's BuildData.props) or with `AccessTools.Field("Barotrauma.Sounds.OggSound:sampleBuffer")`.
  There is zero decode cost, because the game has already decoded it when the character spawned.
  AGENTS.md discourages "unnecessary reflection", so prefer publicized assemblies if you take this route.

### NVorbis availability
- The game references `NVorbis 0.8.6` (`BarotraumaClient/WindowsClient.csproj:144`). The installed game ships `NVorbis.dll`
  (Barotrauma.deps.json: "NVorbis/0.8.6"). It is **not** inside the `Barotrauma.ReferenceAssemblies.Libraries` NuGet package
  (I checked 1.15.36.1: it contains only Concentus, Facepunch, Farseer, Lidgren, MonoGame, SharpFont and XNATypes).
- To use it: add `<PackageReference Include="NVorbis" Version="0.8.6" ExcludeAssets="runtime" />` (or `Private="false"`) in
  `References.props`. The plugin then does not ship its own copy and resolves the game's copy through the default ALC (PluginLoadContext.cs:27-31).
  **[UNCERTAIN]**: I have not verified at runtime that a deps.json entry without a shipped DLL falls through cleanly.
  `ExcludeAssets="runtime"` should keep it out of deps.json, so test it once.
- HarmonyX 0Harmony.dll is shipped by the game and referenced by the template.

### Cheapest fingerprint strategy (recommendation)
- **When:** lazily, on first sight of a `Sound` (keyed by `Sound.Filename`), once `!sound.Loading`. Cache it in a static
  `Dictionary<string, Fingerprint>` that survives rounds, because the file content never changes.
  Optionally pre-warm per species via `PluginOnCharacterCreated` (HookDelegates.cs:170). Character sounds are loaded in the client Character ctor
  (`BarotraumaClient/ClientSource/Characters/Character.cs:263-266` → `new CharacterSound` → `RoundSound.Load`, RoundSound.cs:151-212).
- **How:** on a worker thread (not the main thread), from PCM (A or B). Mono-mix, then STFT (1024 or 2048-point FFT, hop 512), then fold into
  ~32-64 log-spaced bands per frame, then store as a `byte[frames, bands]` dB "mini-spectrogram" plus a per-band mean spectrum
  (the "signature"). A 2 s clip at 44.1 kHz with an FFT of 1024 and hop 512 gives about 170 frames, which is well under 1 ms of CPU.
  For something cheaper with no FFT, run a bank of the game's public `BiQuad` filters (`Sounds/SoundFilters.cs`:
  `BandpassFilter` 228, `LowpassFilter` 168, `HighpassFilter` 198, all `public sealed`) and take RMS per 20-50 ms.
- **Size of the whole vanilla creature set:** Content/Characters has 979 `<sound>` elements and 449 unique files
  (states: 135 Idle, 112 Attack, 121 Damage, 83 Die, 8 Happy, 6 Unhappy), 533 .ogg files, about 39 MB total, 44.1 kHz mono at ~240 kbps nominal.
  That is roughly 20-30 min of audio. A full pre-decode with managed NVorbis is several CPU-seconds **[UNCERTAIN; ~100-300x realtime]**,
  so do it lazily or in the background and never on content load on the main thread.
- At runtime the waterfall shouldn't decode anything. It replays the cached band-energy frames for each "emission event" (section 2), scaled by received level.

---

## 2. Creature sounds: definition, triggers, and observing them

Data:
- `CharacterParams.SoundParams` (`BarotraumaShared/SharedSource/Characters/Params/CharacterParams.cs:484-520`) has `File`,
  `State` (client-only, `SoundType`, 491-493), `Range` (default 1000, 496-497), `Volume` (499-500) and `Tags`. The list is `CharacterParams.Sounds` (195), loaded at 367-368.
- `CharacterParams.SoundInterval` (156-157, default 10 s): "How frequent the recurring idle and attack sounds are".
  `Noise` (98-99, default 100) is movement noise. `HideInSonar` (128-129). `DistantSonarRange` (138-139). `DisableDistance` (141-142, default 25000).
- `CharacterSound` (`BarotraumaClient/ClientSource/Characters/CharacterSound.cs`): `enum SoundType { Idle, Attack, Die, Damage, Happy, Unhappy }` (8-11),
  plus `Type`, `Volume`, `Range`, `Sound`, `IgnoreMuffling` (16-22).
- Vanilla examples: Crawler idle range 1000, attack/die/damage range 2000. Charybdis death range 30000. Some creatures also have state-less
  `<sound>` loops in status effects, e.g. `MONSTER_farLayer.ogg` range 25000 and `CHARYBDIS_IdleLoop.ogg` range 20000 (both `dontmuffle`).
  Those play through StatusEffect, not CharacterSound.

Runtime triggers (client only):
- `Character.UpdateProjSpecific` (client Character.cs:784). After `if (!enabled) return;` (803), when not incapacitated:
  `soundTimer -= dt` (807-810). When it expires and `AIController is EnemyAIController`, it switches on `enemyAI.State` (811-842):
  Attack → 50% Attack / 50% Idle; PlayDead/Freeze/Hiding → silent; otherwise Unhappy (pets) or Idle.
  Human-AI non-humans (e.g. cyborgs) follow at 843-853.
- `Character.PlaySound(SoundType, float soundIntervalFactor=1, float maxInterval=0)` (client Character.cs:1306-1326):
  - Gates: the character is not removed and has sounds; the previous `soundChannel` is not playing; the SoundManager is enabled; the interval checks pass (1308-1313).
  - Picks a random matching sound by Type and Tags (1314-1322). Calls `SoundPlayer.PlaySound(selectedSound.Sound, AnimController.WorldPosition,
    selectedSound.Volume, selectedSound.Range, hullGuess: CurrentHull, ignoreMuffling: ...)` (1324). Sets `soundTimer = Params.SoundInterval` (1325).
    **The timer is reset even when SoundPlayer culls the sound for distance.**
  - Other callers: Damage (536, `maxInterval: 2`), Die (572), EnemyAIController attack (`EnemyAIController.cs:2915`) and state change to Attack (4646-4651, `#if CLIENT`).
- On MP clients the AI does not run (`AICharacter.cs:122`, `if (... !IsServer) return;`), but `EnemyAIController.State` is synced from the server
  (client `CharacterNetworking.cs:288-291`), so the idle/attack timer logic above still runs client-side.
- `HideInSonar` is **not** consulted anywhere in `PlaySound`. Hidden creatures still emit sound events. Only vanilla sonar skips them
  (Sonar.cs client 798, 839, 1638). Vanilla creatures with HideInSonar=true: Leucocyte, Molochblack, Swarmfeeder, Terminalcell.

The chokepoint, and how to observe "creature X played sound Y at time T":
- `SoundPlayer.PlaySound(Sound sound, Vector2 position, float? volume, float? range, float? freqMult, Hull hullGuess, bool ignoreMuffling, bool muteBackgroundMusic)`
  (`BarotraumaClient/ClientSource/Sounds/SoundPlayer.cs:506-528`, public static). The **listener-distance cull happens inside it** (515-519,
  `DistanceSquared(listener, pos) > far*far → return null`), so a **prefix** sees every attempt, including ones far beyond vanilla audibility. That is exactly what a 10x-range hydrophone needs.
  The same method is reached from:
  - `Character.PlaySound` (Character.cs:1324)
  - attack sounds (`Attack.cs:51` → `PlaySound(RoundSound,...)` SoundPlayer.cs:493-504)
  - StatusEffect sounds, including creature loops and explosions (`StatusEffects/StatusEffect.cs:270`)
  - tag sounds and footsteps (`SoundPlayer.cs:487-491`; `Ragdoll.cs:397/403`)
- **Recommended patch set:**
  1. `Character.PlaySound` **Prefix** sets a `[ThreadStatic] static Character currentEmitter = __instance`. The **Postfix/Finalizer** clears it.
  2. `SoundPlayer.PlaySound(Sound, Vector2, float?, float?, float?, Hull, bool, bool)` **Prefix** (never skip the original). If `currentEmitter != null`,
     record `(emitter, sound, position, volume ?? sound.BaseGain, range ?? sound.BaseFar, Timing.TotalTime)`. That gives the exact
     chosen clip and its vanilla range. Optionally record non-character emissions too (explosions, StatusEffect loops) with emitter = null.
  - Why not a Postfix on `Character.PlaySound` alone: the selected sound is a local variable and the method returns void.
    You could compare `soundTimer` before and after (`protected float soundTimer`, client Character.cs:23), but you would not know which clip played.
  - Optional attribution of StatusEffect sounds to an entity: Prefix on the private `StatusEffect.PlaySound(Entity entity, Hull hull, Vector2 worldPosition)`
    (`StatusEffects/StatusEffect.cs:177`) with the same ThreadStatic trick. Looping StatusEffect sounds whose channel is null re-call
    `SoundPlayer.PlaySound` **every frame** while out of listener range (182, 263-270), so dedupe by `(entity, sound)` with a cooldown about equal to the clip duration.
  - Item sounds (turrets, machinery) do **not** go through `SoundPlayer.PlaySound`. `ItemComponent.PlaySound(ItemSound, Vector2)` (private,
    client ItemComponent.cs:400-) culls by `itemSound.Range` first and then calls `Sound.Play` directly; looping item sounds go through 323-355.
    Hook that private method if other subs' items should be heard. For the own sub, model from state instead (section 6).
- **Limitation: character enable distance.** `Character.UpdateAll` disables AI characters beyond `Params.DisableDistance` (default 25000 px) from the
  main sub and the controlled character in SP (shared Character.cs:3718-3744), and from all players on a server (3702-3716).
  Disabled characters return before the sound timer (client Character.cs:803), so **no sound events beyond ~25000 px**.
  At 10x range, Crawler (2000 → 20000) is fine, but long-range sounds (Charybdis 30000 → 300000) will never be observed beyond the disable distance.
  On MP clients a character is also disabled after 3.5 s without position updates (client CharacterNetworking.cs:28-38; `NetConfig.cs:29-30`).
  Monsters held back by MonsterEvents are removed from `CharacterList`/`AITarget.List` entirely (shared Character.cs:108-124).
  - Mitigation: for disabled (but existing) characters, synthesize events plugin-side every `Params.SoundInterval` using the same Idle/Attack choice
    (frozen AI state) and `Params.Sounds`. The design says far contacts give "bearing only", so a coarse synthetic emission is acceptable.

---

## 3. Noise sources and ranges (AITarget, items, hull) and vanilla passive sonar

- `AITarget` (`BarotraumaShared/SharedSource/Characters/AI/AITarget.cs`):
  - `public static List<AITarget> List` (10). `Entity` (13-20, null if removed). `SoundRange`/`SightRange` (34-50/59-75, clamped to Min/Max).
  - `SoundRangeOnSonarMultiplier` (57). `SonarDisruption` (101). `SonarLabel` (107). `InDetectable` (117-132). `ShouldBeIgnored()` (197-207).
    `WorldPosition` (156-173). `Type` (147). `IsWithinSector` (291-296).
  - XML ctor (209-233) reads `soundrange`, `minsoundrange`, `maxsoundrange`, `fadeouttime`, `static`/`staticsound`, `SoundRangeOnSonarMultiplier`.
    `Reset()` (304-317): non-static targets start at `MinSoundRange` (usually 0) and must be kept alive by code.
    `Update` (241-264) fades ranges down with `MaxSoundRange/FadeOutTime` per second.
- Character movement noise: `Character.UpdateSoundRange` (shared Character.cs:4397-4446), called each update while enabled (3819-3820).
  - `targetRange = min(sqrt(Mass/10) * |collider velocity| * 2 * Noise, 20000)` (4409-4410), smoothed (4439).
  - Text and VoIP chat also raise it (4412-4433). `StatTypes.SoundRangeMultiplier` applies (4435). This runs on clients too.
  - **This is the swim-noise proxy.** Use `aiTarget.SoundRange` or recompute from mass and speed for "size + creature-vs-machine" classification.
  - `Character.Noise` (615-618) wraps `Params.Noise` (Human `Noise="150"`; most monsters 100; a few 200-2000).
- Engine: `Engine.Update` (shared Engine.cs:175-230) computes `noise = |currForce| * Lerp(1.5, 1, condition)` (204; a broken engine is louder) and calls
  `UpdateAITargets(noise)` (267-277). That sets `item.AiTarget.SoundRange = Lerp(Min, Max, noise/100)` **and pushes the hull's AITarget**
  `SoundRange = max(hull, engine)` (272-276). XML: engine.xml aitarget `soundrange` 6000/7000/5000, `fadeouttime=5` (lines 13/80/151).
- Turret firing: `item.AiTarget.SoundRange = MaxSoundRange` on launch (shared Turret.cs:1013-1016). XML `maxsoundrange` 8000 (chaingun,
  coilgun, flak, pulse laser) and 10000 (railgun, depth charges).
- Reactor: reactor.xml `<aitarget sightrange="500" soundrange="4000" />` (line 14). I found **no code that keeps it alive**: no AiTarget use in
  shared Reactor.cs, and the XML has no `fadeouttime` or `static`. After `Reset()` it sits at MinSoundRange = 0.
  **[UNCERTAIN: likely inert in vanilla]**. Model the reactor from `FissionRate` instead (section 6).
- Pumps: no AITarget in pump.xml. They are audible only via the looping item sound (`Pump.ogg`, range 800/500, `volumeproperty="CurrFlow"`, pump.xml:20/77).
- Generic: `Item.SoundRange` is a serializable property (shared Item.cs:735-740), so StatusEffects can set it (e.g. depth charge `soundrange="10000"`,
  sonar beacon 7000 with `SoundRangeOnSonarMultiplier="7.0"`, tools.xml:735/740).
- Hull AITarget (the sub's "body noise"): created only for non-wreck subs with Min/Max sight 1000/5000 and SoundRange 0 (shared Hull.cs:510-517).
  Each update it sets sight from sub speed and **decays SoundRange by 1000/s** (942-946). Engines (and anything else) push it up.
  `max(hull.AiTarget.SoundRange)` over `sub.GetHulls` is a cheap "how loud is this sub to monsters" value.
- Sonar: an active ping raises the sonar's AITarget SoundRange (shared Sonar.cs:230-240; `MaxSoundRange` defaults to the sonar range, 88-93),
  so your own active pings are a self-noise source and a "counter-detection" event.
- Vanilla **passive** sonar (client Sonar.cs:827-861): once per second a radius sweep runs. For each `AITarget` in `AITarget.List`:
  skip `HideInSonar` conscious characters (839); skip `SoundRange<=0` (840); `sonarSoundRange = SoundRange * SoundRangeOnSonarMultiplier` (842);
  accept if `dist^2 <= 2 * sonarSoundRange^2` (844-845); emit a passive "ping" from the target position and add a blip (848-857).
  **No occlusion check**: `CheckBlipVisibility` (1808-1831) is only display radius and directional cone.
  Labelled targets (e.g. beacons) are drawn as markers when within `sonarSoundRange` (993-1007).
- AI hearing for comparison (`EnemyAIController.CanPerceive`, shared EnemyAIController.cs:4664-4727): `dist <= target.SoundRange * Hearing`.
  When there is no line of sight it uses half the hearing range (4709-4724). This is a neat precedent for "occluded = heavily damped".

---

## 4. Line-of-sight / rock check

- Level geometry: **one static Farseer `Body`** with `CollisionCategories = Physics.CollisionLevel` (shared CaveGenerator.cs:431-436) holding
  triangle `Fixture`s per Voronoi cell, `fixture.UserData = cell` (497-507). `body.UserData` is set to a cell (488).
  Extra walls (ice spires, destructible walls, sea floor) are in `Level.ExtraWalls` (shared Level.cs:339). `Physics.CollisionLevel = Category.Cat8`,
  `CollisionWall = Cat1` (shared Physics/Physics.cs:26, 33).
- APIs (all take **sim units**; use `ConvertUnits.ToSimUnits(worldPos)`):
  - `Submarine.PickBody(rayStart, rayEnd, ignoredBodies, collisionCategory, ignoreSensors, customPredicate, allowInsideFixture)`
    (shared Submarine.cs:916-976) returns the closest body and sets `Submarine.LastPickedPosition/Fraction/Fixture/Normal` (126-141).
    Vanilla level-only pattern: `PickBody(..., collisionCategory: Physics.CollisionLevel | Physics.CollisionWall)?.UserData is VoronoiCell`
    (shared Level.cs:3732-3736). For rock only, pass `Physics.CollisionLevel`, which skips sub walls.
  - `Submarine.PickBodies(...)` (989-) returns all bodies along the ray sorted by distance. All level fixtures share one body, so it is **not useful for counting cells**.
  - `Submarine.CheckVisibility(rayStart, rayEnd, ignoreLevel, ignoreSubs, ...)` (1092-1146) also blocks on sub walls (CollisionWall/RepairableWall).
    Use `ignoreSubs: true` if you take it. It is closest-hit only.
  - Rock **thickness** (for graded damping rather than a boolean): call `GameMain.World.RayCast(callback, a, b, Physics.CollisionLevel)` directly,
    return `1` from the callback to visit all fixtures, and collect `fraction` per distinct `fixture.UserData as VoronoiCell`. Cast A→B and B→A;
    the entry/exit fractions bound the solid spans. Or, more simply, count distinct cells crossed. Cells are of order `Level.GridCellSize = 2000` px (Level.cs:204).
  - Cell-grid alternative without physics: `Level.GetCells(worldPos, searchDepth)` (Level.cs:3935-) plus `VoronoiCell.IsPointInside`
    (used by `Level.IsPositionInsideWall`, 3856-3860). You could sample points along the segment every ~500 px. That is O(samples × cells in the neighbourhood)
    and allocates via `tempCells`, so it is less attractive than a raycast.
- Cost: Farseer `World.RayCast` walks the dynamic AABB tree (proxy per fixture). A 20-50k px ray (200-500 sim units) crosses many leaves,
  but each test is cheap. Expect roughly 10-100 µs per ray **[UNCERTAIN: not measured]**. For dozens of contacts, **cache the result per contact
  and refresh at 2-4 Hz, staggered** (e.g. 5-10 rays per frame max). That gives under 1 ms per second, which is negligible.
  - Must run on the **main thread**: the physics world is not thread-safe, and `PickBody` writes static `lastPicked*` fields.
  - Skip the cast when the contact is within the same open cave region and the sub's bounding box (cheap early out), or when its received level is already below the noise floor.
  - The ray starts at the hydrophone (sub hull) position. With `CollisionLevel` only, the sub's own hull is not hit.

---

## 5. Biome and ambient noise

- Biome id: `Level.Loaded.LevelData.Biome.Identifier` (`LevelData.Biome`, shared LevelData.cs:27; `Biome : PrefabWithUintIdentifier`,
  Biome.cs:9; `IsEndBiome` 17). Vanilla ids from Content/Map/Biomes/Biomes.xml: `coldcaverns`, `europanridge`, `theaphoticplateau`,
  `thegreatsea` (old `thegreatvoid`), `hydrothermalwastes`, `endzone`, `outpostlevel`. The level also has `LevelData.Difficulty` (25), `Level.Loaded.IsEndBiome` (Level.cs:463), `Level.AbyssStart`
  (217) and `GetRealWorldDepth` (5491). `Level.Loaded.GenerationParams.Identifier` identifies the level variant (e.g. cave-heavy).
- Existing ambience systems (all client, `SoundPlayer.cs`):
  - Water ambience (137-225): three looping clips (`waterambiencein/out/moving`, sounds.xml:235-237). Volumes depend on sub speed
    (`movementFactor = |sub.Velocity|/10`, clamped, 146-147) and on `Level.Loaded.GenerationParams.WaterAmbienceVolume` (190;
    `LevelGenerationParams.cs:657-662`, default 1.0; EndBiome has one param set at 0.05).
  - Flow sounds (227-320): gap flow near the listener. That is the listener's own hull leaks, not a level property.
  - Random ambient one-shots every 20-40 s (39-40, 415-430; sounds.xml:309-323 `Ambient1..11`, `DistantPod1..3`, `GlacialMovement`).
    These go through `PlaySound(string tag...)` → `SoundPlayer.PlaySound(Sound,...)`, so the same prefix can catch them. They make nice "biologics" for the waterfall.
  - **Biome noise loop**: music track `noiseLoopIndex` selected by biome id (621-650). Clips are in sounds.xml:69-74:
    `Biome Noise Loop - <Biome>.ogg`, `type="<biomeid>"`, volume 0.25 (endzone: `Waves of Jupiter.ogg` volume 5). These are streamed.
    Fingerprint each once with NVorbis to get a **per-biome background spectrum shape** for the noise floor. They are the game's own "sound of this biome".
- Recommendation for the noise floor: `floor(band) = biomeShape[biome][band] * k_biome + selfNoise(band)`, where `k_biome` is a small table
  keyed by biome id (deeper or abyss means quieter or louder per design), optionally scaled by `GenerationParams.WaterAmbienceVolume`.

---

## 6. Own-sub state (self-noise inputs)

- `Submarine.MainSub` (Submarine.cs:71). `Velocity` (323-331, physics velocity in **sim units/s**; vanilla treats `|v|/10` as "full speed" for ambience).
  `GetItems(bool alsoFromConnectedSubs)` (1623). `GetConnectedSubs()` (551).
- Engine (shared Engine.cs): `Force` (96), `CurrentVolume => CurrentStress` (102; `|force/100| * voltage factor`, 116), `CurrentBrokenVolume` (104-110),
  `IsOperating` (121). Its loop `Engine.ogg` has `volumeproperty="CurrentVolume"` and ranges 5000/7500/3000; `EngineBroken.ogg` ranges 10000/15000/6000 (engine.xml:18-19, 85-86, 155-156).
- Reactor (shared Reactor.cs): `FissionRate` (62-71), `TurbineOutput` (73-82), `Temperature` (51). Its loop `Reactor.ogg` has `volumeproperty="FissionRate"`, volume 0.02, range 2000 (reactor.xml:48).
- Pump (shared Pump.cs): `FlowPercentage` (47), `CurrFlow` (93), `IsOn`/`IsActive` (83-86), `CurrentBrokenVolume` (35-45), `HasPower` (97).
  Its loop has `volumeproperty="CurrFlow"`, range 800 (pump.xml:20).
- Generic approach (one code path for every machine, including modded ones): for each item in `MainSub.GetItems(true)` and each component with looping
  `OnActive`/`Always` sounds, the target gain is `RoundSound.GetSoundVolume(component)` (public, RoundSound.cs:85-146; it evaluates `volumeproperty`).
  That is the same value vanilla uses for the loop gain (client ItemComponent.cs:291). However, `ItemSound` (client ItemComponent.cs:22, internal) and
  `sounds` (60, private) are not public, so you need publicized assemblies or reflection. The simpler route is to hard-map Engine/Reactor/Pump by type.
  Either way, use the loop's `.ogg` fingerprint (engine/reactor/pump) as the **spectral shape** of the self-noise and the volume property as gain.
- Flow noise by speed: `|Velocity|` (and/or the water-ambience-moving gain formula, SoundPlayer.cs:146-147, 223). Use the `WaterAmbienceMoving.ogg` fingerprint as the shape.
- Crew noise: there are no discrete "crew sound events" except footsteps (`Ragdoll.cs:397`, tag `footstep_water`/`HitSoundTag`) and tool loops.
  Recommended sources:
  - Each crew `Character.AiTarget.SoundRange` (movement-based, section 3). Sample it, sum over crew in `MainSub`, and route to the low band only (muffled by hull).
  - Repairs: `Repairable.CurrentFixer != null` (shared Repairable.cs:185) and `CurrentFixerAction` (211) give "someone is repairing X".
    Welding and cutting tools have AITargets with soundrange 500-1000 (tools.xml:108-634).
  - Hull AITarget SoundRange (section 3) as an aggregate cross-check.

---

## 7. Campaign-wide storage

- `CampaignMetadata` (shared `GameSession/Data/CampaignMetadata.cs`): `SetValue(Identifier, object)` (62-75), `GetFloat/GetInt/GetBoolean/GetString` (99-117),
  `HasKey` (119), `Save` (146-167). Values are stored as `ToString()` plus the type name, so stick to primitives and strings.
  Access it via `GameMain.GameSession.Campaign.CampaignMetadata` (`CampaignMode.CampaignMetadata`, CampaignMode.cs:67). UpgradeManager stores upgrade levels there (UpgradeManager.cs:88, 769, 785).
- A richer option: the official hooks `PluginCampaignSaveDelegate(CampaignMode, XElement save)` and `PluginCampaignLoadDelegate(CampaignMode, Option<XElement>, CampaignSettings)`
  (HookDelegates.cs:40, 50) let you write a custom child XML element (e.g. `<bloat_sonarexpanded_signatures>`).
- **MP caveat:** `MultiPlayerCampaign.Save` is a no-op on clients ("the clients get the save files from the server", client MultiPlayerCampaign.cs:1205-1208).
  Clients load state from the server-sent save (1210-1225). Persisting signatures in MP therefore needs the **server** plugin to own the data,
  plus a sync path (the `IGameNetwork` service exists) **[UNCERTAIN: networking API not inspected]**.

---

## 8. Upgrade system (monitors category, level at runtime)

- XML (Content/Upgrades/UpgradeModules.xml): category `<UpgradeCategory identifier="monitors" items="sonarmonitor,statusmonitor,navterminal"/>` (64).
  `items` matches item **tag or identifier** (`UpgradeCategory.CanBeApplied`, shared UpgradePrefab.cs:169-189). The mineral scanner module (253-259):
  `<UpgradeModule identifier="enablemineralscanner" maxlevel="0" categories="monitors" increaseontooltip="100">` with `<MaxLevel class="scout" level="+1"/>`,
  `<MaxLevel class="transport" level="+1"/>`, `<Price baseprice="2000" increaselow="+0%" increasehigh="+200%"/>`, and `<Sonar hasmineralscanner="True" />` (it sets a component property).
  Leveled example: `increasefabricationspeed` maxlevel 3, `<MaxLevel tier="1" level="1"/>`, and `<Fabricator fabricationspeed="+30%" .../>` (82-90).
  The comment block (3-48) documents `allowedupgrades=""` on items and says categories cannot be overridden but new ones can be defined.
- How modifications apply: `Upgrade` ctor (shared Upgrade.cs:178-240). A child element named after an **ItemComponent** (`FindItemComponent(item, name)`)
  gets its attributes applied as `PropertyReference`s (e.g. `+10%` per level, `PropertyReference.CalculateUpgrade`, 41-101). `price`/`sprite`/`decorativesprite` are skipped.
- Reading the level at runtime:
  - Per item: `MapEntity.GetUpgrade(Identifier)?.Level ?? 0` (shared MapEntity.cs:387-390; `Upgrade.Level`, Upgrade.cs:172), or `HasUpgrade` (382).
  - Per campaign: `campaign.UpgradeManager.GetUpgradeLevel(prefab, category)` (UpgradeManager.cs:750-761, includes pending and clamped to the sub's max) or `GetRealUpgradeLevel` (767-770).
  - Outside campaign (sandbox, mission mode) there are no upgrades, so treat that as level 0.
- **Recommended design:**
  - (a) Register a plugin `ItemComponent` named e.g. `BloatHydrophone` via `IItemComponentRegistrar` (IItemComponentRegistrar.cs:35) with
    `[Serialize(1.0f, IsPropertySaveable.No)] public float RangeMultiplier`. Add it to `navterminal` via an XML item override, and define
    `<UpgradeModule identifier="bloat_sonarexpanded_hydrophonerange" categories="monitors" maxlevel="5" ...><BloatHydrophone rangemultiplier="+10%"/></UpgradeModule>`.
    The game then scales the property itself, exactly like vanilla does. **[UNCERTAIN]** ItemComponent name matching for plugin-registered types,
    and whether overriding `navterminal` conflicts with other mods (a full-item override is required).
  - (b) Zero-XML-override fallback: an UpgradeModule in `monitors` with no component child (only Price/Sprite/MaxLevel; the ctor skips these, so `TargetComponents` is empty
    and the upgrade is harmless), and at runtime `range *= 1 + 0.1 * navTerminal.GetUpgrade("bloat_sonarexpanded_hydrophonerange").Level`.
    Note that `monitors` also targets sonarmonitor and statusmonitor, so the upgrade shows up on those items too. You can restrict it with a custom category (`items="navterminal"`).

---

## Performance summary

- Fingerprinting: once per unique clip, lazily, on a worker thread. Less than 1 ms per clip from PCM; NVorbis decode is a few ms per clip.
  Cache by `Sound.Filename` for the session. Do not decode at OnContentLoaded on the main thread.
- Event capture: two Harmony prefixes. `SoundPlayer.PlaySound` is hot (looping StatusEffect sounds re-fire every frame when out of range),
  so keep the prefix allocation-free: a null check on the ThreadStatic, then push a struct into a ring buffer.
- Contact model: iterate `Character.CharacterList` (shared Character.cs:35) at 2-4 Hz, not per frame, to get position, `AiTarget.SoundRange`, mass and speed.
  Raycast for rock per contact at 2-4 Hz, staggered and on the main thread.
- Waterfall render: per-bearing band energies accumulate into a ring-buffer texture (e.g. 360 bearings × 64 bands or 128 rows of history).
  Update one row per 0.1-0.25 s. Mixing cost is O(contacts × bands) per row.
