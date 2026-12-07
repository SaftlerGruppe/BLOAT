# Research: vanilla Sonar / Steering code for the Sonar Expanded plugin

Source: `FakeFishGames/Barotrauma`, branch `master`, commit `d0f6921309e3e172ca9e6113bea8335d5bd35324`.
`Barotrauma/BarotraumaShared/changelog.txt` at that commit starts with **v1.15.34.1 (DLC Companion Update)**, so master is the target version.
Vanilla item XML was read from the local install (`the installed game folder\Content\Items\Command\command.xml`), and Real Sonar from Workshop `2936760984`.

Short file aliases used below:

| Alias | Path |
|---|---|
| `SH` | `Barotrauma/BarotraumaShared/SharedSource/Items/Components/Machines/Sonar.cs` (470 lines) |
| `CL` | `Barotrauma/BarotraumaClient/ClientSource/Items/Components/Machines/Sonar.cs` (2153 lines) |
| `STs` | `Barotrauma/BarotraumaShared/SharedSource/Items/Components/Machines/Steering.cs` |
| `STc` | `Barotrauma/BarotraumaClient/ClientSource/Items/Components/Machines/Steering.cs` |
| `STsv` | `Barotrauma/BarotraumaServer/ServerSource/Items/Components/Machines/Steering.cs` |
| `TR` | `Barotrauma/BarotraumaShared/SharedSource/Items/Components/Machines/SonarTransducer.cs` |
| `AIT` | `Barotrauma/BarotraumaShared/SharedSource/Characters/AI/AITarget.cs` |
| `ITc` | `Barotrauma/BarotraumaClient/ClientSource/Items/Item.cs` |
| `ITs` | `Barotrauma/BarotraumaShared/SharedSource/Items/Item.cs` |
| `ICc` | `Barotrauma/BarotraumaClient/ClientSource/Items/Components/ItemComponent.cs` |

There is **no server-side `Sonar.cs`** (404). All server logic is in the shared file, behind `#if SERVER`.

`Sonar` is declared `partial class Sonar : Powered, IServerSerializable, IClientSerializable` with no access modifier, so it is **internal**. So are `SonarBlip` (`CL:2133`) and `SonarTransducer` (`TR:5`). `ActivePing` (`SH:51`) and `ConnectedTransducer` (`SH:23`) are private nested classes. The plugin needs either `UsePublicizedAssemblies=true` (`BaseBaroPlugin/BuildData.props`, commit `19105acb`) or `AccessTools` reflection for nearly everything below.

---

## 0. Plugin APIs that change the approach (read this first)

The v1.15.34.1 plugin API has three services that remove most of the Harmony GUI work:

1. **`ItemExtensions` content file** (`SharedSource/ContentManagement/ContentFile/ItemExtensionsFile.cs`, `SharedSource/Items/ItemExtensionPrefab.cs`). In `filelist.xml` it is `<ItemExtensions file="%ModDir%/...xml"/>` with root `<ItemExtensions>`. Each child has `identifier`, `items="navterminal,shuttlenavterminal"` and/or `tags="navterminal"`, and its child elements are **extra ItemComponent elements added to existing items without overriding them**. They are applied in `ItemPrefab.GetPluginComponentElements()` (`SharedSource/Items/ItemPrefab.cs:664-690`) and instantiated after the item's own XML components (`ITs:1457-1462`). Real Sonar keeps the `navterminal` tag and identifiers, so targeting works with and without it.
2. **`IItemComponentRegistrar`** (`Plugins/Services/Interface/IItemComponentRegistrar.cs`): `RegisterItemComponent<T>()` makes a plugin ItemComponent type loadable by XML name. `AddItemComponentToItem(identifierOrTag, element)` is the code-only equivalent of (1).
3. **`IHarmonyProvider`** (HarmonyX, per-plugin instance, `UnpatchSelf` on unload). Its doc comment warns: *"methods that get inlined by the JIT cannot be reliably patched"*. Also **`IGameNetwork`**, for plugin net messages and custom entity-event handlers.

**Recommendation:** put the listening panel, the hotkey/cooldown, contact state, wall memory and the mod's networking into **one plugin ItemComponent** (for example `BloatSonarConsole`, prefix TBD), attached to the nav terminals via `ItemExtensions`. Give it its own `<GuiFrame>`, `canbeselected="true"`, `allowuioverlap="true"` and `linkuitocomponent="Sonar"`, and implement `IServerSerializable`/`IClientSerializable` so `item.CreateClientEvent(this)` and `item.CreateServerEvent(this)` work (`ITc:2367-2386`; plugin components are ordinary `components` entries). Use Harmony only where vanilla Sonar internals must change: ping reach, zoom, blip persistence and drawing.

---

## 1. Ping lifecycle

### 1.1 Mode and state fields (shared)

- `public const float DefaultSonarRange = 10000.0f` `SH:19`. `PassivePowerConsumption = 0.1f` `SH:21` (also used by `TR:40`).
- `private const float DirectionalPingSector = 30.0f` `SH:37`. `private static readonly float DirectionalPingDotProduct` = cos(15°) `SH:38-43`.
- `private float range` `SH:45`. `private const float PingFrequency = 0.5f` `SH:47`, so one ping takes 2 s (`State` 0 to 1).
- `private Mode currentMode = Mode.Passive` `SH:49`.
- `private class ActivePing { float State; bool IsDirectional; Vector2 Direction; float PrevPingRadius; }` `SH:51-57`. `activePings = new ActivePing[8]`, `activePingsCount`, `currentPingIndex = -1` `SH:59-63`.
- `private const float MinZoom = 1.0f, MaxZoom = 4.0f; private float zoom = 1.0f;` `SH:65-66`.
- `public bool UseDirectionalPing => useDirectionalPing; private bool useDirectionalPing; private Vector2 pingDirection = (1,0);` `SH:69-71`.
- `Range` `SH:83-95`: `[Serialize(DefaultSonarRange, IsPropertySaveable.No)]`, clamped to [0, 100000]. Its setter sets `item.AiTarget.MaxSoundRange = range` **only if MaxSoundRange <= 0**. The `<aitarget>` element precedes `<Sonar>` in XML and is created first (`ITs:1445-1447`). Vanilla navterminal `<aitarget soundrange="8000">` gives MaxSoundRange=8000. Real Sonar nav uses `soundrange="10000"` and Range 12000. **Read `sonar.Range` at runtime.** It is public; Real Sonar's Lua rescales it in singleplayer (`RealSonar/Lua/functions.lua:351`).
- `CurrentMode` setter `SH:151-163`: on the client it resets `prevPassivePingRadius` and calls `UpdateGUIElements()`.

### 1.2 Where pings start: `Sonar.Update` (shared, runs on server **and** every client), `SH:177-256`

```csharp
for (pingIndex...) activePings[pingIndex].State += deltaTime * PingFrequency;   // SH:190-193
if (currentMode == Mode.Active) {
  if (HasPower && (!UseTransducers || connectedTransducers.Count > 0)) {
    if (currentPingIndex != -1 && activePings[currentPingIndex].State > 1.0f) { aiPingCheckPending = true; currentPingIndex = -1; }   // SH:199-207
    if (currentPingIndex == -1 && activePingsCount < activePings.Length) {
      currentPingIndex = activePingsCount++;  ...
      activePings[currentPingIndex].IsDirectional = useDirectionalPing;   // SH:215
      activePings[currentPingIndex].Direction = pingDirection;            // SH:216
      foreach (AITarget aiTarget in GetAITargets()) {
        aiTarget.SectorDegrees = useDirectionalPing ? DirectionalPingSector : 360.0f;   // SH:221
        aiTarget.SectorDir = new Vector2(pingDirection.X, -pingDirection.Y); }           // SH:222
      item.Use(deltaTime);                                                // SH:224
```

- **The ping is fully automatic in Active mode.** A new ping starts as soon as the previous one's `State > 1`, so effectively one is in flight at a time, every 2 s. There is no player trigger.
- **Ping timing is not networked.** Each machine (server and each client) runs its own ping clock. Only the mode, zoom, direction and directional flag are synced (section 4).
- `item.Use(deltaTime)` (`ITs:3730-3770`) calls `Sonar.Use` (`SH:289-292`: `return currentPingIndex != -1 && (character == null || characterUsable);`). On true it plays `<sound type="OnUse">` (client) and applies `OnUse` StatusEffects (`ITs:3763-3767`). That is where the vanilla ping sounds live (`command.xml:30-35`) and where **Real Sonar hooks in**: its Lua prefixes `Barotrauma.Item.Use` and can `PreventExecution` to replace the sound (`RealSonar/Lua/sonarping.lua:3-20`). A mod-triggered ping must still go through this same `Update` → `item.Use` path, or Real Sonar's ping effects will not fire.
- After a ping ends while the mode was flipped to Passive, `currentPingIndex` is **not** reset, because the reset only happens inside the Active branch. It goes stale but is harmless: the next Active tick resets it at `SH:199-206`.
- AITarget "ping loudness", every tick for every active ping, `SH:233-255`:
  `range = InverseLerp(MinSoundRange, MaxSoundRange, Range * State / zoom); SoundRange = max(SoundRange, Lerp(Min, Max, range))`. `InverseLerp` clamps to [0,1] (`Libraries/BarotraumaLibs/BarotraumaCore/Utils/MathUtils.cs:1141-1147`), and the `SoundRange` setter clamps to [Min, MaxSoundRange] (`AIT:34-50`). So creature attraction from a ping = `min(Range*State/zoom, MaxSoundRange)`, inside a 30° sector when directional. Note that **zooming in (zoom 4) makes the ping quieter to monsters**, and zoom < 1 would make it reach MaxSoundRange sooner.
- `GetAITargets()` `SH:258-274`: the item's own AITarget, or the transducers' AITargets when `UseTransducers`.

### 1.3 Directional ping (client UI side)

- The switch `directionalModeSwitch` toggles `useDirectionalPing` in **any** mode (`CL:310-323`).
- Ring drag in `UpdateHUDComponentSpecific`, `CL:754-775`: if `useDirectionalPing` and `MouseInDirectionalPingRing(sonarView.Rect, true)` on mouse down, then while held `SetPingDirection(new Vector2(cos, sin))`. **This works in Passive mode too**; the only condition is `useDirectionalPing`. `SetPingDirection` `CL:373-381` sets the field and `unsentChanges`.
- `MouseInDirectionalPingRing` `CL:863-883` (ring between `rect.Width/2` and minus the button width; "onButton" = within ±15° of `pingDirection`).
- While dragging, the Steering steer radius is shrunk so the drag doesn't steer (`CL:745-752`, `STc:99-110`).
- `pingDirection` uses **screen orientation** (Y down), which is why `SH:222` flips Y for the AITarget sector, and why `CheckBlipVisibility` compares it against a Y-flipped display vector (`CL:1810-1823`).
- Drawing: the ring background and button are drawn whenever `useDirectionalPing` (`CL:894-910`). The 30° sector lines are drawn only when `useDirectionalPing && currentMode == Active`, otherwise `showDirectionalIndicatorTimer` (`CL:965-972`), and **that timer is never set above 0 anywhere** (only decremented at `CL:483`). So in passive mode the ring shows but the sector lines don't: the mod must draw its own listening-beam lines.
- Directional filtering of echoes: `CheckBlipVisibility` `CL:1808-1830` drops blips outside the display circle, or outside `DirectionalPingDotProduct` of the **current** ping's direction (it reads `activePings[currentPingIndex]`, not the ping that made the blip).

### 1.4 How reach is computed (client): the per-frame active ping loop, `CL:777-790`

```csharp
float pingRadius = DisplayRadius * activePing.State / zoom;                                    // CL:781 (display px)
if (disruptionUpdateTimer <= 0.0f) { UpdateDisruptions(transducerCenter, pingRadius / DisplayScale); }   // CL:782
Ping(transducerCenter, transducerCenter, pingRadius, activePing.PrevPingRadius, DisplayScale, range / zoom, passive: false, pingStrength: 2.0f);  // CL:783-784
activePing.PrevPingRadius = pingRadius;
```

`DisplayScale = DisplayRadius / range * zoom` and `DisplayRadius = rect.Width/2 * (1 - 0.2)` are set in `DrawSonar` (`CL:887-890`). The hard-coded `displayBorderSize = 0.2f` ignores XML `displaybordersize`. Working this through:

- **Walls** (`CreateBlipsForLine` `CL:1691-1764`) undo zoom with `DisplayScale / zoom` = `DisplayRadius / range`:
  - The display cutoff `transducerDisplayDiff = transducerDiff * DisplayScale / zoom; if (> DisplayRadius) continue;` (`CL:1706-1708`) means **walls are never drawn beyond 1× Range in world units, at any zoom**. That is good for "circular ping capped at Range when zoomed out", and it is the main blocker for the 2× directional ping.
  - The annulus test (`CL:1711-1714`) puts the wave front at `Range*State/zoom` world units. At zoom 1 the wave front reaches Range at State=1. At zoom 0.5 it reaches 2·Range, but walls are still cut at Range.
  - Fade: `range *= DisplayScale` (`CL:1696`), then `fadeTimer = alpha * (1 - displayPointDist / range)` (`CL:1736`). With the `range/zoom` argument this is `1 - worldDist/Range`. **Beyond 1× Range the fade timer goes negative and is clamped to 0** in the `SonarBlip` constructor (`CL:2147`). The 2× directional ping therefore also needs a different fade formula.
  - Wall cells come from `Level.Loaded.GetCells(pingSource, 7)` (`CL:1582`). That is 7 grid cells of `Level.GridCellSize = 2000` (`SharedSource/Map/Levels/Level.cs:204, 3935-3952`), about 14 000 to 16 000 units. **That is not enough for 2 × 12 000 (Real Sonar nav) = 24 000.** The literal `7` is inlined in `Ping`.
  - Level top and bottom lines: `if (Level.Loaded.Size.Y - pingSource.Y < range)` with `range` = the `range/zoom` argument (`CL:1561-1580`).
- **Items and characters** in `Ping` (`CL:1609-1678`) compare `((pos - pingSource) * displayScale).LengthSquared()` with `pingRadius²` **without** undoing zoom. The world reach is therefore `Range * State / zoom²`, limited by `pointDist > DisplayRadius²` (world `Range/zoom`). This looks like a **vanilla inconsistency**: at zoom 4 creatures are only pinged within Range/16. Verify in game. Consequences for the mod:
  - At zoom 0.5 the **vanilla circular ping would detect creatures and items out to 2·Range (the display edge)**. This must be capped to keep "circular ping unchanged".
  - The mod's own contact/echo logic should use world units: `worldFront = Range * State` (×2 for directional).
- `UpdateDisruptions` gets `pingRadius / DisplayScale` = `Range*State/zoom²` world units (`CL:782`), with the same quirk.
- `nearbyObjects` (disruptors, flow triggers, ballast spores) query `LevelObjectManager.GetAllObjects(transducerCenter, range * zoom)` (`CL:612`; `SharedSource/Map/Levels/LevelObjects/LevelObjectManager.cs:506`), then filter at `range + SonarRadius` (`CL:615`). **At zoom 0.5 the query radius halves** (grid-based, so coarse), so disruptors between R/2 and R could be missed.
- Passive "pings" from noisy AITargets (`CL:832-860`) use world units (`passivePingRadius * Range` and `sonarSoundRange*DisplayScale` with `displayScale` = `DisplayScale`). They are zoom-correct. They are skipped while an active ping is in flight (`CL:827-830`) and throttled by `Rand.Int(sonarBlips.Count) < 500` (`CL:848`).

### 1.5 Blip creation sources (all client, `CL`)

| Source | Lines | Notes |
|---|---|---|
| Active ping → `Ping()` | `1484-1689` | Hull edges (`DetectSubmarineWalls`, handheld sonar) `1491-1518`; other subs' hull vertices (own sub jittered ±500) `1520-1557`; sub walls/doors when inside a sub `CreateBlipsForSubmarineWalls` `1766-1806`; level top/bottom `1559-1580`; Voronoi edges facing the source `1582-1606` (Destructible blip type for destructible cells); `Item.SonarVisibleItems` `1609-1633`; characters (SimplePhysics: whole body; else per limb) `1635-1678`, calls `HintManager.OnSonarSpottedCharacter(Item, c)` `1655/1675`; local `IsVisible` `1680-1688` |
| `CreateBlipsForLine` | `1691-1764` | Step along the line (`lineStep/zoom`), skip if `Rand.Int(sonarBlips.Count) > 500` (`1701`), display cutoff, annulus, **disrupted-direction test** (`1716-1729`), then a trail of blips behind the wall (`z` loop `1733-1762`) with `sonarBlips.RemoveAll(...)` dedupe within `200/zoom` (`1746-1747`) |
| Flow and spore blips | `624-717` | From level triggers, plus the outside-level current |
| Long-range blips | `792-825` | Every 10 s, characters with `Params.DistantSonarRange > 0` **outside the display** produce orange `LongRange` blips at `Range*0.9` moving inward (Charybdis, Endworm, Cyborgworm: 30000) |
| Disruption | `1400-1449` | See section 6 |
| Explosions | `RegisterExplosion` `1451-1482` | Called from `SharedSource/Map/Explosion.cs:327-330` for every `Sonar.SonarList` entry |
| Passive AITarget pings | `832-860` | `Ping(t.WorldPosition, ..., passive: true, needsToBeInSector: t)` + a blip at the target |

### 1.6 Storage: `SonarBlip` (`CL:2133-2152`, internal, top-level class)

```csharp
class SonarBlip { public float FadeTimer; public Vector2 Position; public float Scale; public Vector2 Velocity;
                  public float? Rotation; public Vector2 Size; public Sonar.BlipType BlipType; public float Alpha = 1.0f; ... }
```

- `private List<SonarBlip> sonarBlips` `CL:64`, created in `InitProjSpecific` `CL:162`.
- **`Position` is in WORLD coordinates**, drawn relative to the live transducer position (`GetTransducerPos()` + `DisplayOffset`). So vanilla walls stay perfectly world-locked while the sub moves, which is effectively perfect dead reckoning. The mod's drift means drawing remembered points with an added error offset.
- Aging, every HUD frame `CL:544-551`: `FadeTimer -= deltaTime * Lerp(0.5, 2.0, distort)` (distort = 1 − condition/max); `Position += Velocity * deltaTime`; removed at ≤ 0. Wall blips start at `FadeTimer ≤ ~4` (alpha = 2.0 × Rand(1.5,2) near the source, then `(1 - d/R)`). At full condition the decay is 0.5/s, so **vanilla wall blips live at most about 8 s**, less further out. Draw brightness = `clamp(FadeTimer/2 * signalStrength, 0, 1)` (`CL:947, 1858`). A long `FadeTimer` therefore stays at full brightness until its last 2 units.
- **The global `sonarBlips.Count` throttles** new wall blips (`> 500` → probabilistic skip, `CL:1701`) and passive pings (`CL:848`). Keeping wall blips 60 s inside the vanilla list would starve new pings. **Keep the mod's wall memory in its own list.**
- `BlipType` enum `CL:15-22` (Default, Disruption, Destructible, Door, LongRange). Colour gradients are in `private static readonly Dictionary<BlipType, Color[]> blipColorGradient` `CL:108-130`. The **dictionary instance is mutable**: the mod could register extra gradients under unused enum values (for example `(BlipType)100`) for faint contact smears or edge ticks drawn through vanilla `DrawBlip`. The only check is a `Debug.Assert` at `CL:161`.
- `sonarBlips` is cleared only via `RemoveComponentSpecific` (`SH:385-406`), and only for sprites. The list is per-component and lives only on clients.

### 1.7 Drawing: `DrawSonar(SpriteBatch, Rectangle rect)` `CL:885-1182` (private, via `sonarView`'s lambda `CL:341-342`)

Order:
1. `screenBackground` `892`.
2. Directional ring and button `894-910`.
3. The current ping circle `912-925`: directional sprite scaled to `DisplayRadius * State`, i.e. always the display edge at State 1.
4. Signal strength from transducers `927-935`.
5. **Blips** in an Additive batch via `DrawBlip(spriteBatch, blip, transducerCenter + DisplayOffset, center, FadeTimer/2*signalStrength, blipScale)` `939-952` (`blipScale = 0.08*sqrt(zoom)*(rect.Width/700)`).
6. Docking ports and own sub outline `954-963`.
7. Directional sector lines `965-972`.
8. `screenOverlay` `979`.
9. **Early return when signalStrength ≤ 0.5** `981-991`.
10. AITarget sonar labels `993-1009`.
11. **Early return if `GameSession == null`** `1011`.
12. Outpost, cave and PvP markers, mission labels, mineral scanner, sub markers `1013-1175`.
13. Steering debug `1177-1181`.

- `DrawBlip` `CL:1856-1892`: world→display `(blip.Position - transducerPos) * DisplayScale`, Y flipped; random mirror flips when damaged (`1865-1866`); outside the display it **sets `blip.FadeTimer = 0`** and returns (`1869-1873`).
- `DrawMarker` `CL:1933-2047`: markers outside the display are clamped to the rim at `radius` (0.95-0.975 × DisplayRadius), so the rim already carries icons. Edge ticks must look different.
- Public read-only state the mod can use: `DisplayScale` `CL:73-77`, `DisplayRadius` `CL:136`, `DisplayOffset` `CL:134`, `Zoom` `SH:139-149`, `Range`, `CurrentMode`, `UseDirectionalPing`. Private: `center` `CL:68`, `sonarView` `CL:49`, `pingDirection`, `activePings`, `zoom`, `sonarBlips`, `disruptedDirections`, `connectedSubs`.
- The Steering HUD is drawn *inside* `sonarView`'s draw: `Steering.AttachToSonarHUD` adds `DrawHUD` to `sonarView.OnDraw` (`STc:638-646`), called from `Sonar.OnItemLoaded` (`CL:404-415`). The mod can do the same (`sonarView.OnDraw += ...`). Note that `OnItemLoaded` is not re-run after `CreateGUI` is re-run on a resolution change.

### 1.8 Harmony risk notes for section 1

- **Inlined constants** (literals in IL; changing the field does nothing): `MinZoom`/`MaxZoom`, `PingFrequency`, `DirectionalPingSector`, `DefaultSonarRange`, `DisruptionUpdateInterval`, `LongRangeUpdateInterval`, the `GetCells(..., 7)` depth, the `500` blip throttle, `displayBorderSize = 0.2f`.
- **Static readonly** `DirectionalPingDotProduct` (Tier-1 JIT can treat it as a constant; do not try to rewrite it). `controlBoxSize`/`controlBoxOffset`/`sonarAreaSize` are the same (also used by Steering layout).
- **Small, likely-inlined methods and accessors** (don't patch): `SetPingDirection` (`CL:373`), `UseDirectionalPing`/`Zoom`/`Range`/`DisplayScale` getters, `Range` setter, `GetAITargets` (an iterator, so a state machine; patch-unfriendly), `UpdateGUIElements`. `GetTransducerPos` (`CL:383-401`) is safe to *call* via reflection but not a good patch target.
- **Safe patch targets** (virtual/interface-dispatched, or large private methods called once): `Update` (virtual), `UpdateHUDComponentSpecific` (virtual), `CreateGUI` (virtual), `OnItemLoaded` (virtual), `Use` (virtual), `ClientEventWrite`/`ClientEventRead`/`ServerEventRead`/`ServerEventWrite` (interface), `DrawSonar` (large, called through a closure), `Ping` (large), `CreateBlipsForLine` (large), `UpdateDisruptions` (large), `DrawBlip` (medium-large, called in a loop; inlining unlikely but possible), `RegisterExplosion` (public, large).
- **Lambdas** (`zoomSlider.OnMoved` `CL:289-298`, the switches' `OnClicked`) compile to closure methods with generated names. Don't patch them; replace the delegate on the GUI object instead.

---

## 2. Zoom

- `MinZoom = 1, MaxZoom = 4` (`SH:65`, private const, inlined). The `Zoom` property setter clamps to [1,4] and syncs the slider (`SH:139-149`). No vanilla code outside Sonar writes `Zoom`. Steering reads it (`STc:714, 725, 924, 1059`).
- Slider: `zoomSlider = new GUIScrollBar(..., barSize: 0.15f, isHorizontal: true, style: "DeviceSlider") { OnMoved = (s, scroll) => { zoom = MathHelper.Lerp(MinZoom, MaxZoom, scroll); unsentChanges...; } }` (`CL:284-299`, in `CreateGUI`).
- Mouse wheel over the sonar: `zoomSlider.BarScroll += ScrollWheelSpeed/1000; zoomSlider.OnMoved(zoomSlider, zoomSlider.BarScroll);` (`CL:520-529`). It goes through the delegate, so replacing `OnMoved` covers it.
- Other places that use the 1..4 mapping: `OnItemLoaded` sets `BarScroll = InverseLerp(MinZoom, MaxZoom, zoom)` (`CL:407`). Docking auto-zoom sets `BarScroll = 0.25/0.5` then `zoom = Max(zoom, Lerp(MinZoom, MaxZoom, BarScroll))` (`CL:720-743`). `ClientEventRead` sets `zoom = Lerp(MinZoom, MaxZoom, zoomT)` (`CL:2103-2104`). `ServerEventRead` likewise (`SH:432, 441`).
- What zoom feeds: `DisplayScale = DisplayRadius / range * zoom` (`CL:890`); ping radius `/zoom` (`CL:781`); `Ping(..., range / zoom ...)` (`CL:784`); `CreateBlipsForLine` step, scatter and dedupe sizes `/zoom` (`CL:1694-1695, 1735, 1746, 1750`); `nearbyObjects` radius `range * zoom` (`CL:612`); blip size `sqrt(zoom)` (`CL:941`); docking line widths `zoom * 2.5/5` (`CL:1305-1306`); docking tick spacing (`CL:1358`); AITarget ping loudness `Range * State / zoom` (`SH:237`, **server too**).
- **Network hazard for zoom < 1:** `WriteRangedSingle(zoom, MinZoom, MaxZoom, 8)` (`SH:459`, `CL:2061`) → `MsgWriter.WriteRangedSingle` (`SharedSource/Networking/Primitives/Message/Message.cs:225-236`) computes `unit = (val - min)/range` **without clamping**, then `(UInt32)(maxVal * unit)`. A negative unit gives an out-of-range or garbage value. **Never let vanilla serialize zoom < 1.** Clamp around `ClientEventWrite`/`ServerEventWrite`, and restore the local extended zoom after `ClientEventRead` (the server echoes the sender's state back via `item.CreateServerEvent(this)` at `SH:449-451`; the read is delayed by `correctionTimer`/`StartDelayedCorrection`, `CL:2092-2098`, `ICc:791-815`).
- Leak list for zoom 0.5 (each needs a guard):
  - (a) the network write;
  - (b) `ClientEventRead` overwrites the local zoom;
  - (c) AITarget loudness in `Update` (singleplayer and the client copy);
  - (d) the circular ping detecting creatures and items out to 2·Range (`CL:1644-1647, 1664-1667, 1622-1623`, via the zoom² quirk);
  - (e) the `nearbyObjects` radius `range*zoom`;
  - (f) the docking auto-zoom and the `OnItemLoaded` BarScroll mapping;
  - (g) disruption radius `Range*State/zoom²`.

  Walls are already capped at 1× Range by `CL:1706-1708`.

---

## 3. GUI construction

### 3.1 Item-level layout
- The nav terminal has **two full-size GuiFrames**, Steering (hudlayer -1) and Sonar (hudlayer -2), both `relativesize="0.55,0.59" anchor="Center" relativeoffset="0.14,-0.05" draggable="false"` (`command.xml:10-11, 28-29`). **Real Sonar uses `relativeoffset="0.1,-0.05"`** (`RealSonar/command.xml:12, 58`). Steering has `linkuitocomponent="Sonar"`.
- A third panel, the **CustomInterface** (signal-out buttons): `relativesize="0.15,0.18" anchor="CenterLeft" pivot="TopLeft" relativeoffset="0.214,0.001"` (vanilla) or `0.1125` (Real Sonar). It sits **immediately left of the nav frame, from screen centre downward**. The free space for a listening panel is **left of the nav frame and above the CustomInterface**, but it moves with Real Sonar. Position the panel against `sonar.GuiFrame.Rect` at runtime, not with fixed screen coordinates. The crew list (top-left) and chat box (bottom-left) are the other occupants.
- `Item.UpdateHUD` (`ITc:1654-1773`) collects components with `CanBeSelected` and `ShouldDrawHUD`, sorts by `HudLayer`, calls `ic.UpdateHUD(character, ...)` → `UpdateHUDComponentSpecific(character, ...)` (`ICc:536-550`), and runs `SetHUDLayout` (`ITc:1594-1645`). Components with `AllowUIOverlap` are only clamped to the screen. A component with `LinkUIToComponent` copies the linked one's `ScreenSpaceOffset` (`ITc:1637-1645`). The GUI update list is built in `ITc:1980-2000`.
- Resolution change: `ReloadGuiFrame(); CreateGUI();` (`ICc:834-847`) **re-creates the GuiFrame and all children**. Anything a patch adds must be re-added in a `CreateGUI` postfix (or by the mod component's own `CreateGUI`).

### 3.2 Sonar.CreateGUI (`CL:216-371`)
- `isConnectedToSteering = item.GetComponent<Steering>() != null` (`218`). Steering is before Sonar in both vanilla and Real Sonar XML, so this is true for nav terminals. This runs from `InitProjSpecific` in the **constructor** (`CL:208`, `SH:165-173`), so a CreateGUI postfix runs before `OnItemLoaded` and before plugin components exist.
- `controlContainer` = "ItemUI" frame, size `controlBoxSize (0.33, 0.32)` of GuiFrame (`104, 219-221`). Inside: mode switch + Passive/Active lights (`233-277`), `lowerAreaFrame` with the zoom row (`279-299`), a centre `HorizontalLine` (`301-304`), the directional switch row (`306-326`), and optionally the mineral scanner row (`328-335`, `417-462`, which resizes rows and raises the container via `PreventMineralScannerOverlap` `464-479`).
- `sonarView` = `GUICustomComponent(RectTransform(Vector2.One*0.7f, GuiFrame, Anchor.BottomRight, ScaleBasis.BothHeight), DrawSonar)` (`341-342`). `signalWarningText` is its child (`344-345`).
- Nav-terminal layout (`isConnectedToSteering || RightLayout`) `347-358`: `controlContainer` → **TopRight** with `RelativeOffset = controlBoxOffset (0.025,0)`; `sonarView` → **CenterLeft**, resized to `GUISizeCalculation = One * min(RelativeHorizontalAspectRatio,1) * 1.09` (`138`).
- `GuiFrame.CanBeFocused = false` (`337`). The drag handle is moved into `controlContainer` (`364-370`).

### 3.3 Steering.CreateGUI (`STc:150-603`)
- `ControlContainer` (public): **CenterRight**, size `(controlBoxSize.X, 1 - controlBoxSize.Y*2)` = (0.33, 0.36) (`152`), holding the steering mode switch and autopilot radio buttons (`158-304`).
- `statusContainer` (private): **BottomRight**, `controlBoxSize`, offset `controlBoxOffset` (`307-381`). Descent velocity, velocity, depth.
- `dockingContainer` (private): **BottomRight**, `controlBoxSize`, `ScaleBasis.Smallest`, offset `(0.075,-0.05)` (`386-574`). Docking button and nudge buttons. Visibility toggles against `statusContainer` in `UpdateHUDComponentSpecific` (`835-836, 851-855`).
- `steerArea` = `GUICustomComponent(GUISizeCalculation, CenterLeft)` (`577-579`), the same rect as `sonarView`. It is hidden and drawn through `sonarView` once attached (`638-646`). Its children are the ice-spire and pressure warnings and the tip text (`581-596`).
- So the **right column is full** (top: sonar controls; middle: steering; bottom: status/docking) and the **left part is the sonar circle**. A new panel should go **outside** the GuiFrame (left of it, above the CustomInterface), or replace the bottom-right status block (risky: docking toggles it).
- Input conflicts:
  - Steering steers on left-click anywhere within `steerRadius` of the circle centre (`STc:914-934`).
  - Mouse over `steerArea` sets `Character.DisableControls = true` (`STc:822-828`).
  - Keyboard steering runs when `!AutoPilot && Character.DisableControls && GUI.KeyboardDispatcher.Subscriber == null` (`STc:935`). A focused GUITextBox (the contact-name box) correctly blocks WASD steering.
  - A ping hotkey must not collide with Up/Down/Left/Right/Run, and should be ignored while a textbox has focus.

---

## 4. Networking

- **Client → server** `ClientEventWrite` (`CL:2056-2070`): `bool active`, then only if Active: `zoom` RangedSingle(Min..Max, 8 bits), `bool useDirectionalPing`, (if directional) `angle01` RangedSingle(0..1, 8 bits), `bool UseMineralScanner`.
  Sent from `UpdateHUDComponentSpecific` when `unsentChanges` (at most every 0.1 s) (`CL:484-497`).
- **Server** `ServerEventRead` (`SH:409-452`): reads the same, `if (!item.CanClientAccess(c)) return;`, sets `CurrentMode`, and **only if active** applies zoom, directional flag, direction and scanner. Then `item.CreateServerEvent(this)` (#if SERVER).
- **Server → clients** `ServerEventWrite` (`SH:454-468`): the same layout. **Client** `ClientEventRead` (`CL:2072-2117`): delayed if `correctionTimer > 0`, otherwise applies.
- Consequences:
  - **In Passive mode, `pingDirection`, `useDirectionalPing` and `zoom` are NOT synced.** They stay local to the client that set them, and the server keeps the last values sent while Active. A passive listening bearing is client-local unless the mod syncs it.
  - The server's `zoom` is whatever was last sent while Active.
  - Ping phase is not synced (section 1.2).
- **Client-only:** everything in `CL` (blips, `Ping`, `CreateBlipsForLine`, disruption, markers, mineral clusters, `DrawSonar`, `RegisterExplosion`, flow blips, ring drag). The server holds no blips.
- **Server-side (and singleplayer) logic that depends on Range, zoom and direction:**
  - `Sonar.Update` AITarget `SoundRange` and sector (`SH:219-223, 233-239`), i.e. creature attraction, capped by the AITarget's `MaxSoundRange`.
  - `CrewAIOperate` bot callouts use the `range` field (`SH:296-349`).
  - `Level.CheckBeaconActive` requires `beaconSonar.HasPower && CurrentMode == Active` (`Level.cs:5302-5314`); the server forces beacon sonars Active (`Level.cs:5217-5225`).
  - Real Sonar's Lua damage uses `sonar.Range`, `currentMode`, `UseDirectionalPing` and `pingDirection` (`RealSonar/Lua/functions.lua:2, 105-140`; `sonarping.lua:24-76`).
- **Where a 2× directional range would have to apply server-side:** only if creatures should hear it further. That means `SH:237` (`Range*State/zoom`) and the AITarget's `MaxSoundRange` (public field, `AIT:136`), which caps it (vanilla nav 8000). The design keeps creature AI vanilla, so **do not change server behaviour**. The 2× reach then becomes purely client display, and `Range` must stay untouched so Real Sonar's damage stays the same. (The design notes say the user is fine with Real Sonar damage extending further in the cone. That would need Real Sonar to read something other than `Range`, and its XML fallback uses a fixed Explosion range anyway.)
- A server-authoritative manual ping can reuse vanilla sync. The mod component's client event "request ping" → the server checks cooldown and user, then sets `sonar.CurrentMode = Active` + `item.CreateServerEvent(sonar)`. When that ping's `State > 1` it sets Passive again. Pings in flight finish even after the mode flips (State advances for all active pings regardless of mode, `SH:190-193`; the HUD loop `CL:778` also ignores mode). Alternatively, gate ping creation inside `Update` (section 7).

---

## 5. Skill and user

- **Sonar never reads a skill.** Steering does:
  - `STs:341-346`: autopilot speed uses `user.GetSkillLevel(Tags.HelmSkill)/100` when `user.SelectedItem == item || item.linkedTo.Contains(user.SelectedItem)`.
  - `STs:438-449`: `IncreaseSkillLevel` (helm skill gain while moving).
  - `STc:937` and `STsv:81`: `steeringAdjustSpeed` from helm skill.
- `Tags.HelmSkill = "helm"` (`SharedSource/Tags.cs:148`).
- `Character.GetSkillLevel(Identifier)` (`SharedSource/Characters/Character.cs:2167`) returns 0 when `Info?.Job == null` and respects stat overrides.
- **Current user:**
  - Client HUD: the `character` argument of `UpdateHUDComponentSpecific(Character character, ...)` (= the local controlled character viewing the HUD).
  - Steering's `private Character user` (`STs:63`) is the last character that steered (set on input `STc:932/973`, server `STsv:69` `user = c.Character`). It is not reliable for "who is at the console".
  - Server/generic: `Character.CharacterList.Where(c => c.SelectedItem == item || item.linkedTo.Contains(c.SelectedItem))` (the same test Steering uses).
  - In `ServerEventRead`/custom events, `Client c` → `c.Character`.

---

## 6. Disruption, transducers, sonar monitor, other users

### 6.1 Disruption (`UpdateDisruptions` `CL:1400-1449`)
- Runs every `DisruptionUpdateInterval = 0.2 s` **only while an active ping exists** (`CL:777-790`). With no active pings, passive mode clears `disruptedDirections` (`CL:835`).
- Level objects in `nearbyObjects` with `ActivePrefab.SonarDisruption > 0`:
  - They add `(direction, strength)` to `disruptedDirections` with **no distance check**.
  - They spawn orange `Disruption` blips around themselves.
  - Vanilla: some `CommonLevelObjects.xml` OverrideProperties at 0.7; lava vents at 0.5.
- AITargets within the ping radius: `disruption = Entity is Character c && !c.IsUnconscious ? c.Params.SonarDisruption : aiTarget.SonarDisruption`.
  - **Vanilla quirk:** the direction entry uses `aiTarget.SonarDisruption` (`CL:1428`), which is 0 for characters (character AITargets are built without XML, `Character.cs:1672`). So creature disruption (**Jove 1, Black Moloch 2**) only produces noise blips and **never occludes directions**.
  - Item AITargets do occlude: alien anomaly 1, `fakeexplosion`/`nuclearaftereffectemitter`/pirate items 10, i.e. everything blocked.
- Occlusion test: `dot(dir, disruptPos) > 1 - strength` (0.7 → about ±73°). It is applied in `CreateBlipsForLine` (`CL:1716-1729`) and the mineral scanner (`CL:1130-1140`), **but not** to item or character echoes in `Ping`.
- The mod should apply the same `disruptedDirections` test (private field) to its own echoes and range fixes. It should decide separately what disruption does to hydrophone contacts: vanilla offers no passive disruption model.
- HideInSonar: Black Moloch, Leucocyte, Swarmfeeder, Terminalcell have `hideinsonar="True"`. Vanilla skips `HideInSonar && !IsUnconscious` in `Ping` (`CL:1638`), long-range blips (`CL:798`), passive AITarget pings (`CL:839`) and bot callouts (`SH:307`). Real Sonar's anechoic suit toggles `character.Params.hideInSonar` at runtime (`RealSonar/Lua/anechoicsuit.lua:4-17`).
- `AITarget.InDetectable` skips labels (`CL:995`) and characters in `Ping` (`CL:1639`).

### 6.2 SonarTransducer / `UseTransducers`
- A transducer sends a signal every 0.5 s while powered (`TR:18-31`). `Sonar.ReceiveSignal` on `transducer_in` registers it, with 1 s timeout and signal strength (`SH:361-383`, `177-188`).
- With `UseTransducers`:
  - No pings without connected transducers (`SH:197`).
  - Its HUD update stops early when none are connected (`CL:601-604`).
  - The origin is `GetTransducerPos()`: the transducer's sub `WorldPosition`, or the average transducer position if `CenterOnTransducers` (`CL:383-401`).
  - The ping-loudness AITargets are the transducers' (`SH:258-274`).
  - `signalStrength` (max transducer signal strength) dims blips. At ≤ 0.5 it shows a warning and **stops drawing all markers** (`CL:927-991`).
- Steering's `ControlledSub` follows the transducers' sub (`STs:272-282`). Use it, or the transducer position, as the dead-reckoning reference, not `item.Submarine`.
- Vanilla nav terminals don't use transducers. `sonarmonitor_transducer` does (`command.xml:376-378`). (Real Sonar puts `usetransducers="true"` on the `<Item>` element of navterminal (`RealSonar/command.xml:4`), which is not a Sonar property and is presumably ignored.)

### 6.3 Sonar monitor and other Sonar items
- `sonarmonitor` (`command.xml:195-234`): Sonar only, `rightlayout="true"`, no Steering. `CreateGUI` uses the right layout (`CL:348`) with a 0.46×0.4 control box (`CL:219-226`). The design puts the listening panel only in the nav terminal, so the mod should target `navterminal`/`shuttlenavterminal`, or tag `navterminal` (`Tags.NavTerminal`, `Tags.cs:57`).
- **Handheld sonar** (`Content/Items/Tools/tools.xml:669`: Sonar `range="6000" detectsubmarinewalls="true" hasmineralscanner="true" characterusable="false" drawhudwhenequipped="true"`) and **beacon station sonars** (`Level.cs:5171-5225`) also run all Sonar code. **Every Sonar patch must early-out unless the instance belongs to a mod-enabled terminal** (for example, the item has the mod component, or `item.GetComponent<Steering>() != null`).
- `EnemyAIController` targets items with a Sonar component as `Tags.Sonar` (`EnemyAIController.cs:661-664`).
- `BeaconMission` makes beacon sonars invulnerable (`BeaconMission.cs:104-110`).

### 6.4 Real Sonar interactions (Lua, Workshop 2936760984)
- `MakeFieldAccessible(Sonar, "pingDirection")` (`functions.lua:2`).
- Reads `currentMode`, `UseDirectionalPing`, `Range` and `Voltage` for damage (`functions.lua:105-140`).
- Prefix on `Item.Use` to replace ping sounds with its own effects (`sonarping.lua:3-20`).
- Sets `sonar.Range` per terminal in singleplayer (`functions.lua:350-352`).
- Toggles `currentMode` on the enemy sub's terminal and sends `CreateServerEvent` (`functions.lua:314-332`).
- Harmony and LuaCs patches can coexist on the same methods, but **do not change the meaning of `Range`, `currentMode`, `useDirectionalPing` or `pingDirection` server-side**, or Real Sonar's damage model changes.

---

## 7. Recommended hook points

Legend: P = prefix, Po = postfix, T = transpiler, R = prefix that replaces (return false). Every Sonar patch first checks the instance is a mod-enabled nav terminal.

| # | Target | Kind | Purpose | Risk |
|---|---|---|---|---|
| 1 | *(no patch)* plugin ItemComponent via `ItemExtensions` (`tags="navterminal"`) | — | Listening panel (waterfall, text box, Set gain, name + Save), hotkey/cooldown, contact model, wall memory, own net events, `UpdateHUDComponentSpecific(character)` gives the user for the helm skill | Low. Needs the mod on server and all clients (component index order) |
| 2 | `Sonar.CreateGUI` | Po | Replace `zoomSlider.OnMoved` with a 0.5..4 mapping, add `sonarView.OnDraw +=` for overlay drawing (edge ticks, beam lines, 2× directional wave), set the initial BarScroll. Re-runs on resolution change | Low (virtual) |
| 3 | `Sonar.OnItemLoaded` | Po | Re-sync BarScroll from the extended zoom | Low |
| 4 | `Sonar.ClientEventWrite` / `Sonar.ServerEventWrite` | P+Po | Temporarily clamp `zoom` to ≥ 1 for serialization (vanilla `WriteRangedSingle` does not clamp) | Low (interface) |
| 5 | `Sonar.ClientEventRead` | Po | Restore the local extended zoom (< 1) after the server echo; also keep a locally chosen passive bearing | Low; mind the delayed-correction coroutine path, which calls the same method later |
| 6 | `Sonar.Update` | P+Po | (a) Clamp `zoom` ≥ 1 during Update so ping loudness is vanilla. (b) Ping gate for hotkey/cooldown: when no ping is requested, set the `currentMode` **field** to Passive for the call and restore it in the postfix, which blocks `SH:208-225` without the side effects of the `CurrentMode` property. Or drive vanilla mode from the server (section 4) | Low-medium (virtual, but the method touches private state; mode flipping must not leak to Real Sonar or the beacon check, so restore in the postfix even on exceptions via a finalizer) |
| 7 | `Sonar.UpdateHUDComponentSpecific` | P+Po | Prefix: optionally force `useDirectionalPing = true` while "listening" so the vanilla ring drag works without arming a directional ping (restore in the postfix; `Update`, which reads it at ping creation, is a separate call). Postfix: run the mod's world-unit echo processor over `activePings` (State, IsDirectional, Direction) for the 2× directional reach, range fixes on heard contacts, and the circular cap; re-sync the slider after docking auto-zoom; refresh `nearbyObjects` with radius ≥ Range when zoom < 1 | Medium (big method, private fields; behaviour coupled to vanilla) |
| 8 | `Sonar.CreateBlipsForLine` (private) | R for `passive == false` on mod terminals, else pass through | Own wall-echo sampler in world units: 2× reach inside the directional cone, fade based on the actual reach, writes to the **mod's own wall-memory list** (Helm-scaled lifetime, drift offset, corrected by new pings), keeps the `disruptedDirections` test, avoids the 500-blip throttle. Can still add short-lived vanilla blips for the look | Medium. Large private method, not inlined, 13 params (match the signature exactly). Copying vanilla logic risks drift on updates |
| 9 | `Sonar.Ping` (private) | P (`passive == false`) | Fix `Level.GetCells(pingSource, 7)` depth for 2× reach (T on the `ldc.i4.7`, or call `GetCells` with a larger depth from the mod's own sampler); cap circular-ping character/item echoes at 1× Range when zoom < 1 (the zoom² quirk). Simplest: R for active pings on mod terminals and reimplement walls/items/characters in world units in #7/#8; vanilla passive pings unchanged | Medium-high if reimplemented (about 200 lines of vanilla logic); a T on the literal 7 is small but brittle |
| 10 | `Sonar.DrawSonar` (private, via closure) | P+Po | Prefix: temporarily append the mod's memory and contact blips (as `SonarBlip` copies, drift applied, FadeTimer-driven brightness, optional custom `BlipType` gradients added to `blipColorGradient`) to `sonarBlips` so they draw in vanilla's additive pass under the overlay. Postfix: remove them. **Note** `DrawBlip` zeroes `FadeTimer` of off-screen blips, so only insert copies | Medium. Postfix runs even after the early returns at `CL:986/1011`. Drawing directly in a postfix lands on top of `screenOverlay` |
| 11 | `HintManager.OnSonarSpottedCharacter(Item, Character)` (public static) | Po | Optional cheap "an active echo hit character c" signal for range fixes | Medium-high: small static method, may be inlined; prefer #7/#9 |
| — | Do **not** patch | — | `SetPingDirection`, property getters/setters (`Zoom`, `Range`, `DisplayScale`, `UseDirectionalPing`, `CurrentMode`), `GetAITargets` (iterator), lambdas, constants | Inlining / not patchable |

Server-side patches needed: only #6 (if the ping gate or loudness clamp is done in `Update`), plus the mod component's network handler. Everything else is client-only. Keep `Range` and server AITarget behaviour vanilla, so creature AI and Real Sonar damage are unchanged.

### Side note (build hygiene)
The local game folder at `the installed game folder` has LuaCs installed (`Barotrauma.dll.old`, `LuaCsSetupConfig.xml`, `luacsversion.txt`; `0Harmony.dll` may be vanilla now, since the game ships HarmonyX for plugins), so the `Barotrauma.dll` there may be LuaCs-patched. Make sure the plugin builds against vanilla references (the BaseBaroPlugin reference setup), not that DLL.
