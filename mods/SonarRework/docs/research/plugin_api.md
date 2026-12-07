# Research: Barotrauma C# plugin API and BLOAT plugin conventions (for the sonar mod plan; SonarRework is a working name)

Read-only research, 2026-12-07. Nothing in the repo was modified, built or committed.

## Sources

- This repository: `mods/DeathSyncFix`, `mods/BotSwitcher`, `mods/CrewExpanded`.
- Game source `FakeFishGames/Barotrauma`, **master = d0f6921309e3e172ca9e6113bea8335d5bd35324** (2026-12-04, "Updated bug report template").
  Checked today: `compare d0f6921...master` = identical, so master has **not** moved since the CrewExpanded plan, which
  treated it as matching 1.15.34.1. All game line numbers below are at that commit.
  Paths are abbreviated: `Shared/` = `Barotrauma/BarotraumaShared/SharedSource/`, `Client/` = `Barotrauma/BarotraumaClient/ClientSource/`,
  `Server/` = `Barotrauma/BarotraumaServer/ServerSource/`, `Plugins/` = `Shared/Plugins/`.
- Official docs `Regalis11/BaroModDoc` `docs/Plugins/` (latest commit touching it: fe25d2f, 2026-11-13).
- The installed game (Content XML only; LuaCs files ignored. Note: `Barotrauma.dll`,
  `Barotrauma.deps.json` there sit next to 2022 `.old` copies, i.e. the installed binaries may be LuaCs-modified, so all
  binary/dependency facts below come from the source csproj files, not from the install).

## Security check (AGENTS.md section 2)

Nothing suspicious in the three plugins' shipped code: no `HttpClient`/`WebClient`/sockets, no `Process.Start`, no
`Assembly.Load`, no `DllImport`, no registry access (grep over `mods/*/{Shared,Client,Server}Project`).

One benign note: `mods/*/PluginToolbox/Dotnet/DotnetCmd.cs:29-50` calls `Process.Start` to run `dotnet build` with fixed
arguments. This is the dev-time release build tool from the official BaseBaroPlugin template (identical in all three mods),
never shipped in the mod package. Not a concern, just flagged for completeness.

---

## 1. How the existing BLOAT plugins are built and how they patch the game

### 1.1 Layout (all three identical apart from code)

Official BaseBaroPlugin layout: `SharedProject/` (shproj + `SharedSource/`), `ClientProject/` and `ServerProject/` (one csproj
per platform, e.g. `ClientProject/WindowsClient.csproj` just sets `PlatformName` and imports `ClientItems.props`),
`ContentPackageBuilder/` (filelist.xml, PluginInfo.xml, `Content/`), `BuildData.props`, `UserBuildData.props.example`,
`References.props`, `CopyOtherFiles.props`, `Directory.Build.props`, `PluginToolbox/`, three `.sln` files, `preview.jpg`.

- `BuildData.props:6-7`: `ModName`, `RepositoryURL`; `:13` `UsePublicizedAssemblies=false` (so only public game API;
  private members are patched by string name, e.g. BotSwitcher `ClientPatches.cs:91,100`, `ServerPatches.cs:55,137`).
- `Directory.Build.props:13-22`: per-project `obj/<ProjectName>/` so the parallel NuGet restores don't collide (BLOAT addition).
- `ClientProject/ClientItems.props:3-8`: net8.0, nullable, `DefineConstants CLIENT`, `BuildTarget Client`; `:17-18`
  `AssemblyName = $(ModName)$(BuildTarget)` (e.g. `DeathSyncFixClient.dll`); `:21-29` copies **only** the plugin's
  `.dll`, `.deps.json`, `.pdb` to `$(ModDeployDir)\$(ModName)\$(PlatformName)\$(BuildTarget)`.
- `ContentPackageBuilder/ContentPackageBuilder.csproj:27-43`: copies `filelist.xml`, `PluginInfo.xml`, `preview.jpg` and
  everything under `Content\**` into the deployed mod and replaces `%ModName%` in filelist/PluginInfo.
- `SharedProject/SharedItems.props` (identical in all three):
  - `:8` `BarotraumaReferenceVersion` **1.15.36.1** (NuGet reference-assembly package version; the comment `:4-6` says the
    package version is not the game version, check the "Detected Barotrauma version" build message against filelist's
    `gameversion`). All filelists say `gameversion="1.15.34.1"`. This mismatch is intentional per the comment; worth
    re-checking for the new mod.
  - `:18-28` NuGet: `Barotrauma.ReferenceAssemblies.Vanilla` (or `.Publicized`), `Barotrauma.ReferenceAssemblies.Libraries`,
    **`HarmonyX` 2.16.0**.
  - `:42-68` stamps `AssemblyMetadata("RepositoryUrl")` and `AssemblyMetadata("GameVersion")`. The game requires
    `GameVersion`, `AssemblyCompany` (Authors), name and version, else `MissingMetadata`
    (`Plugins/Loader/PluginLoader.cs:406-433`). `MinSupportedGameVersion` is currently 0.0.0.0 (`PluginLoader.cs:88`).
- `References.props:4` adds `System.Collections.Immutable` 9.0.0 (template TODO).

### 1.2 Harmony

- **Compile-time:** NuGet `HarmonyX` 2.16.0 (`SharedItems.props:28`).
- **Runtime:** the game itself references `HarmonyX` 2.16.0 (`Barotrauma/BarotraumaClient/WindowsClient.csproj:141`,
  `Barotrauma/BarotraumaServer/WindowsServer.csproj:91`) and ships `0Harmony.dll`. The mods do **not** ship `0Harmony.dll`
  (only the three files in `ClientItems.props:21-29`; `CopyOtherFiles.props` is empty). The plugin load context first asks
  the plugin's `.deps.json` resolver, then falls back to the default (game) context (`Plugins/Loader/PluginLoadContext.cs:28-52`),
  so plugins use the game's Harmony. This matters: `IHarmonyProvider.GetHarmony()` returns a `HarmonyLib.Harmony` from
  the game's copy, so a second shipped copy would cause type mismatches. **Keep not shipping 0Harmony.dll.**
- **Applying:** `Services.HarmonyProvider.PatchAll()` at the end of `Init()` (DeathSyncFix `Plugin.cs:15`, BotSwitcher
  `Plugin.cs:16`), with attribute patches as nested `private static class XPatch` with `[HarmonyPatch(typeof(T), nameof(T.M))]`
  and `Prefix`/`Postfix` (e.g. DeathSyncFix `HealthPushClient.cs:114-138`, `HealthPushServer.cs:145-155`; BotSwitcher
  `ClientPatches.cs:13-129`, `ServerPatches.cs:15-153`). Patch classes in `ClientSource` only exist in the client DLL, so
  `PatchAll` per build applies only that side's patches.
- **Removing:** nothing manual. DeathSyncFix `Plugin.cs:30` comment: "Harmony patches are removed by the game's
  IHarmonyProvider when the plugin unloads". Confirmed: `ImplHarmonyProvider.Dispose()` calls `harmony?.UnpatchSelf()`
  (`Plugins/Services/Implementation/ImplHarmonyProvider.cs:37-41`); the per-plugin instance id is the assembly full name (`:22-30`).
- CrewExpanded uses **no Harmony** (its Services.cs has no HarmonyProvider; PLAN.md 4.4 / 4.6).

### 1.3 Services access pattern

`Core/Services.cs` with `public static readonly` fields from `PluginServiceProvider.GetService<T>()` (DeathSyncFix
`Core/Services.cs:12-18`, BotSwitcher `Core/Services.cs:12-18`, CrewExpanded `Core/Services.cs:12-18`). This matches the
official recommendation (`Plugins/Loader/PluginServiceProvider.cs:105-114`: store the result in a static field; service
instances are per calling assembly and reused, `:51-65`).

### 1.4 Lifecycle in the BLOAT plugins

- `Plugin` is `public partial class Plugin : IBarotraumaPlugin` in shared code with
  `public partial void InitProjectSpecific(); DisposeProjectSpecific();` implemented in `ClientSource/PluginClient.cs` and
  `ServerSource/PluginServer.cs` (DeathSyncFix `Plugin.cs:7-35`, `PluginClient.cs:8-27`, `PluginServer.cs:8-28`).
- Order in `Init()`: settings registration -> `RegisterNetworkHeaders<NetHeader>()` -> `InitProjectSpecific()` (handlers,
  hooks) -> `PatchAll()` -> console message (BotSwitcher `Plugin.cs:9-19`).
- `OnContentLoaded()` is empty in DeathSyncFix/BotSwitcher; BotSwitcher `Plugin.cs:27` notes settings load after it.
  CrewExpanded uses it to edit `JobPrefab.AutonomousObjectives` (`Plugin.cs:33-38`).
- `Dispose()`: `DisposeProjectSpecific()` clears static state, deregisters hooks (DeathSyncFix does this explicitly although
  the game would do it, `PluginClient.cs:19-26`), `ModSettings.ReleaseGameReferences()` restores the game's delegates on
  setting objects so an open settings menu doesn't keep the assembly alive (BotSwitcher `ModSettings.cs:62-73`,
  CrewExpanded `ModSettings.cs:102-115`). CrewExpanded also removes everything it put into game objects
  (`Plugin.cs:70-78`, PLAN.md section 6, Q11).

### 1.5 Networking (NetProtocol.cs pattern)

- `Core/NetProtocol.cs` holds one `public enum NetHeader` plus `[NetworkSerialize] public struct XPacket : INetSerializableStruct`
  (DeathSyncFix `NetProtocol.cs:8-67`, BotSwitcher `NetProtocol.cs:8-73`). Arrays need `[NetworkSerialize(ArrayMaxSize = N)]`
  (DeathSyncFix `:66`, BotSwitcher `:64`). Strings, enums, ushort entity IDs are used directly.
- Register: `RegisterNetworkHeaders<NetHeader>()` in shared `Init`; client registers `RegisterHandler<NetHeader, TPacket>(header, Handler)`
  for server->client headers, server registers its handlers with `(packet, Client client)` signature
  (DeathSyncFix `PluginClient.cs:12-13`, `PluginServer.cs:12`).
- Send: client `Services.GameNetwork.Send(header, packet)` (DeathSyncFix `HealthPushClient.cs:57`); server
  `SendToClient(client, header, packet)` (DeathSyncFix `HealthPushServer.cs:47,107`), `Broadcast` also exists.
- **Version handshake** (DeathSyncFix): client sends `Hello{ProtocolVersion}` on `PluginMultiplayerRoundStartedDelegate`,
  server always answers `HelloAck{ProtocolVersion}` and only treats matching versions as modded
  (`HealthPushClient.cs:54-81`, `HealthPushServer.cs:44-64`). Needed only because DeathSyncFix is `notsyncedinmultiplayer="true"`;
  a server without the mod logs one "plugin ... not loaded" line (DeathSyncFix README:63; source: `Shared/Plugins/PluginData.cs:256-265`).
- **State resync** (BotSwitcher): client requests a snapshot after joining/round init (`StateSyncRequest`), server answers
  with the full state (`NetProtocol.cs:13-17`, `ClientPatches.cs:100-120`). Server sends reason enums, client localizes
  (`SwitchNoticeReason`, `NetProtocol.cs:23-38`).

### 1.6 Settings

`Core/ModSettings.cs`: typed `BooleanSetting`/`StringSetting`/`FloatSetting` with `ShowInUI = true`,
`SyncMode = SettingSyncMode.ServerAuthority`, label/tooltip from `TextManager.Get("bloat_<mod>_setting_<key>")`, and a
custom `IsAllowedToSet` that lets the server and clients with `ManageRound` change them (the game default would let no
client change ServerAuthority settings; `BaseSetting.cs:33-34`). Values are read on demand via properties (no change event).
See BotSwitcher `ModSettings.cs:37-80`, CrewExpanded `ModSettings.cs:47-126` (float slider with `Range`, `StepValue`,
`UseSlider`, custom `LabelFunc`, `:65-74`).

### 1.7 Singleplayer vs multiplayer

- PluginInfo `notsyncedinmultiplayer`: DeathSyncFix `true` (each side optional, `PluginInfo.xml:2-7`); BotSwitcher and
  CrewExpanded `false` (server requires the mod, all clients must subscribe).
- BotSwitcher is MP-only by design: client patches return early with `if (!GameMain.IsMultiplayer || GameMain.Client == null)`
  (`ClientPatches.cs:18,105`), server logic is in `ServerSource`.
- CrewExpanded puts everything in shared code so it runs in SP and on the server; bot AI only runs where the character
  is not remote (PLAN.md 2.1 "Multiplayer", 4.6).
- DeathSyncFix: MP-only logic, triggered by `PluginMultiplayerRoundStartedDelegate` (client) and server hooks.
- Official guidance (docs `Networking.md:13-41`): SP runs only the client build, `#if SERVER` never runs and `Send`/`Broadcast`
  do nothing; put authoritative logic in shared code and skip it when `GameMain.NetworkMember is { IsClient: true }`.

### 1.8 Plan style (mods/CrewExpanded/docs/PLAN.md)

Status line with target version; "Sources used" with game commit; sections: 1 Decisions table (D#), 2 Facts (2.1 checked
in source with file:line, 2.2 from research not re-checked), 3 vanilla baseline and gaps, 4 Design (content XML, code layout
tree, behaviour, settings table, multiplayer), 5 behaviour rules, 6 lifecycle and unloading, 7 milestones with
acceptance tests (SP and dedicated server each), 8 release rules, 9 open questions table (Q#, struck through when answered).

Facts already recorded there that apply here (PLAN.md lines): settings load after `OnContentLoaded` (37-38); settings have
no change event (39-40); clients cannot download plugins (83); package hash covers XML and `modversion` but not DLL bytes,
so bump `modversion` on every DLL change (84-85); unload order Dispose -> registrations cleared -> ALC unloaded (77).

---

## 2. What the official plugin API offers

### 2.1 Lifecycle order (verified)

1. Content package load: **UI style and Text files of the package load first**, then the remaining files with
   `PluginInfoFile` ordered first (`Shared/ContentManagement/ContentPackage/ContentPackage.cs:724-726,769-773`).
   So the mod's own `<Text>` strings are already available in `Init()`, but its items/upgrades/other XML are not.
   (The docs say "Your own mod's XML content isn't loaded yet" in Init, `GettingStarted.md:59`; that is true for everything
   except texts/UI styles. `LocalizedString` is lazy anyway.)
2. `PluginInfoFile.LoadFile()` -> `PluginLoader.TryLoadPlugin`: load DLL, read metadata, instantiate every
   `IBarotraumaPlugin` type, call **`Init()`** (`PluginLoader.cs:315-404`, Init at `:395`; exception -> plugin unloaded, `:397-402`).
3. After all files of **this** package loaded: `FinalizeLoad()` -> **`OnContentLoaded()`** (`PluginLoader.cs:566-581`)
   -> then **`settingsService.Load()`** (`Shared/ContentManagement/ContentFile/PluginInfoFile.cs:100-111`,
   `ContentPackage.cs:731,763-766`). Other packages may load later (CrewExpanded re-applies at round start for that reason).
4. Unload: `Dispose()` on the plugin(s) -> `PluginData.Dispose()` (hooks, extra fields, status effect actions, dynamic types)
   -> `PluginLoadContext.Unload()` -> transient services disposed (Harmony unpatch, network handlers, settings service,
   console commands, item components) (`PluginLoader.cs:98-111,271-303`; docs `PluginUnloading.md:7-16`).
   Unload verifier prints "successfully unloaded" or a warning (`PluginUnloading.md:26`).
- Plugins are unloaded **last** when a package unloads (`ContentPackage.cs:865-871`).

### 2.2 Services (complete list, `Plugins/Loader/PluginServiceProvider.cs:35-49`)

`IDebugConsole`, `IContentFileRegistrar`, `ISimpleHookService`, `IItemComponentRegistrar`, `IEventActionRegistrar`,
`IGameNetwork`, `IHarmonyProvider`, `IGameScreen`, `ISettingsService`, `IStatusEffectService`, `IAIObjectiveRegistrar`,
`IContentPackageRetrievalService`. Relevant ones:

- **`ISettingsService`** (`Plugins/Services/Interface/ISettingsService.cs`):
  - `RegisterSetting`, `RetrieveSetting<T>`, `Load`, `Save` (`:59-82`); `SaveFolder` = a per-plugin folder
    `<SaveUtil.DefaultSaveFolder>/ModData/<sanitized package name>/` (release), created on access
    (`Implementation/SettingsService/SettingsService.cs:23-35`); settings file `<name>Settings.xml` (`:43`), only non-default
    values saved (`BaseSetting.cs:99-102`).
  - Client-only `OverrideUI` delegate replaces the whole auto-generated settings page (`ISettingsService.cs:28-37`;
    used in `Client/Settings/SettingsMenu.cs:1260-1271`).
  - `SettingSyncMode`: `NoSync`, `ClientPermissiveDesync`, `ServerAuthority` (`ISettingsService.cs:85-99`). NoSync is right
    for per-player client preferences (e.g. a hotkey); ServerAuthority for gameplay balance.
  - Built-in types: Boolean, Float, Int, String (`Implementation/SettingsService/SettingTypes/`). `BaseSetting<T>` is
    `public abstract` with `virtual CreateUI()` (client) (`BaseSetting.cs:11,104-122`), so a custom setting type is possible.
  - Networking of settings is automatic (per-setting segments, server validates `IsAllowedToSet`, logs changes)
    (`SettingsServiceNetworking.cs:59-159`). No change event (`BaseSetting.cs:16-27`).
- **`ISimpleHookService`**: `RegisterHook<T>(delegate)` / `DeregisterHook<T>` (`ISimpleHookService.cs:40,57`); hooks are
  cleared on unload (`PluginData.cs:208-216`). Hook delegates (`Shared/Plugins/Services/HookDelegates.cs`):
  - Shared: `PluginOnPreUpdateDelegate`/`PluginOnPostUpdateDelegate` (`:17,22`; invoked every fixed step in
    `Client/GameMain.cs:736-739,1056-1059`, also in menus and while paused), `PluginRoundStartedDelegate` (`:27`),
    `PluginRoundEndedDelegate` (`:32`), **`PluginCampaignLoadDelegate(CampaignMode, Option<XElement>, CampaignSettings)`** (`:40`),
    **`PluginCampaignSaveDelegate(CampaignMode, XElement save)`** (`:50`, doc: "If you want to save custom data add it as a
    child to this element"), `PluginCampaignEndDelegate` (`:57`), `PluginGameModeUpdateDelegate` (`:64`),
    `PluginMultiplayerRoundStartedDelegate` (`:105`), `PluginOnCharacterCreated` (`:170`), campaign/outpost/store hooks.
  - Client-only: `PluginGameModeDrawDelegate(GameMode, SpriteBatch)` (`:219`), `PluginHandleEscapeKeyDelegate` (`:212`),
    `PluginMidRoundSyncReceiveStarted/CompletedDelegate` (`:293,298`), crew/inventory/map draw hooks.
  - Server-only: `PluginClientJoinedRoundDelegate(Client)` (`:306`), `PluginClientDisconnectedDelegate(Client)` (`:311`).
  - Where round start fires: clients/SP in `GameSession.StartRound` (`Shared/GameSession/GameSession.cs:831-837`, `#if CLIENT`),
    server in `GameServer.StartGame` after MP init (`Server/Networking/GameServer.cs:3243-3248`); MP round started on server
    `GameServer.cs:3260-3263`, on client `Client/Networking/GameClient.cs:1911-1914`. Round ended: `GameSession.cs:1448-1451`.
  - **No sonar/nav-terminal/item-component hooks exist.** Changing the Sonar component's behaviour/draw needs Harmony.
- **`IGameNetwork`** (`Plugins/Services/Interface/IGameNetwork.cs`; impl `Implementation/ImplGameNetwork.cs`):
  - `RegisterNetworkHeaders<TEnum>()` once per plugin (`:89`; impl `:20-39`, the enum range defines the ranged-int encoding).
  - Client: `RegisterHandler<TEnum,TData>(header, ClientNetworkHandlerDelegate<TData>)`, `Send` (`IGameNetwork.cs:291,315`).
    Server: `RegisterHandler` with `(data, Client)`, `Broadcast`, `SendToClient` (`:409,433,466`).
  - Attribute-based alternative: `[NetworkHandler<TEnum>(header)]` + `RegisterAllStaticHandlers()`/`RegisterHandlers(obj)` (`:56,95,123`).
  - Entity events: `CreateEntityEvent`, `RegisterCustomEntityEventHandler<TEntity>(ICustomSerializable<TEntity>)`,
    `RegisterEntityClient/ServerRead/Write` (`:140,199,231-263,347-381`) for per-item sync (e.g. per-terminal state).
  - All plugin messages are **reliable** (`ImplGameNetwork.cs:177,226`), header `PLUGIN_CUSTOM`, prefixed by the plugin's
    identifier hash (= content package hash, `PluginLoader.cs:435-439`) (`ImplGameNetwork.cs:230-252`).
  - **Singleplayer:** `Send` / `SendToClient` silently do nothing (`GameMain.Client?` / `GameMain.Server?`, `:177,213,226`).
  - Receiver without the plugin, or without a handler: console error, message dropped (`PluginData.cs:254-290`).
  - Handlers/headers are removed on unload (`ImplGameNetwork.cs:286-306`).
  - Docs: `Networking.md:45-141` (incl. `PluginClientJoinedRoundDelegate` for mid-round joiners, `:127-141`).
- **`IHarmonyProvider`**: see 2.5.
- **`IDebugConsole`**: `NewMessage`, `ThrowError`, `AddWarning`, `RegisterCommand` (server overload has
  `onCommandExecutedByClient`), `CommandFlags.IsCheat`/`DoNotRelayToServer` (`IDebugConsole.cs:8-28,57-210`); commands are
  removed on unload (`ImplDebugConsole.cs:92-96`). CrewExpanded `RestockDebugCommands.cs:45-62` shows the SP/server pattern.
- **`IItemComponentRegistrar`**: register custom `ItemComponent` types usable from item XML; `AddItemComponentToItem(identifierOrTag, element)`
  attaches a component to existing (vanilla) items without overriding their XML (`IItemComponentRegistrar.cs:15-90`,
  impl `ImplItemComponentRegistrar.cs:47-52`, cleared on unload `:54-59`; docs `CreatingItemComponents.md`).
  Could host per-terminal state (hydrophone data) on `navterminal`/`sonarmonitor` without an item override. (Not yet
  verified when `AdditionalItemComponents` is applied, i.e. whether items created before registration get it.)
- **`IContentPackageRetrievalService`**: own `ContentPackage`, `IsDependencyPresent(identifier)` (only for declared
  `<Dependency>` entries, `ImpIContentPackageRetrievalService.cs:22-25`). For detecting Real Sonar without a declared dependency,
  checking `ContentPackageManager.EnabledPackages` directly is the alternative (not verified here).
- **`IGameScreen`**: resolution-change callbacks for custom UI (`IGameScreen.cs:41,52`).
- **Extra fields**: `obj.GetExtraField<T>(key)` / `SetExtraField` store per-object data in a per-plugin
  `ConditionalWeakTable`, cleared on unload (`Plugins/ExtraFields.cs:11-63`, `PluginData.cs:37,212`; docs `ExtraFields.md`,
  `PluginUnloading.md:43`). In-memory only, not saved.

### 2.3 Campaign-wide save data (e.g. the saved noise-signature list)

**There is an official way: the campaign save/load hooks.**

- `PluginCampaignSaveDelegate(CampaignMode mode, XElement save)`: add your own child element to `save`
  (`HookDelegates.cs:43-50`).
  - SP: called at the end of `SinglePlayerCampaign.Save` with the `SinglePlayerCampaign` mode element, after vanilla's
    metadata/map/upgrades were added (`Client/GameSession/GameModes/SinglePlayerCampaign.cs:631-686`, hook `:682-685`).
  - MP: called at the end of the **server's** `MultiPlayerCampaign.Save` with the mode element
    (`Server/GameSession/GameModes/MultiPlayerCampaign.cs:1740-1743`). Clients never save the campaign.
- `PluginCampaignLoadDelegate(CampaignMode mode, Option<XElement> loadElement, CampaignSettings settings)`:
  - SP new campaign: `Option.None` (`SinglePlayerCampaign.cs:104-107`); SP loaded save: `Option.Some(element)` (the mode
    element) (`:158-161`).
  - MP: the constructor calls it with `Option.None` (`Shared/GameSession/GameModes/MultiPlayerCampaign.cs:148-151`),
    `Load(XElement)` again with `Option.Some(element)` (`:276-279`). `LoadNew` (constructor + Load) is used when the
    session is loaded from a save file (`Shared/GameSession/GameSession.cs:262-272`); new campaigns use `StartNew`
    (`GameSession.cs:324`). On MP clients the campaign is created without a save (they get `Option.None`; inferred from
    the code paths, **not tested**).
- The mode element is rebuilt from scratch on every save (`SinglePlayerCampaign.cs:633`), so our child element disappears
  from a save that is written while the mod is disabled; vanilla ignores unknown children on load (the load switches only
  match known names, e.g. `SinglePlayerCampaign.cs:116-143`).
- `PluginCampaignEndDelegate` fires when the campaign loops, before map/metadata reset, on server and clients
  (`HookDelegates.cs:52-57`, `Shared/GameSession/GameModes/CampaignMode.cs:1206`). Decide whether signatures survive a loop.

Consequences for the design:
- Keep the authoritative list in SP on the client and in MP on the **server**; serialize it as e.g.
  `<bloat_sonarrework_signatures><Signature .../></...>` under the mode element.
- MP clients get the list via `IGameNetwork` (send on `PluginClientJoinedRoundDelegate`, `GameServer.cs:1406`, and on
  changes); naming/deleting a signature is a client request validated by the server.

Alternatives (worse):
- `CampaignMetadata` (vanilla, saved in the campaign file, `Shared/GameSession/Data/CampaignMetadata.cs`): flat
  `Identifier -> int/float/bool/string/Identifier` map (`:18-60,146-167`), `SetValue` also notifies achievements (`:66`),
  no networking found in its client part. Usable for small scalars, awkward for a list of signatures.
- `ISettingsService.SaveFolder` files: per-machine, not tied to the save (would not follow save backups or MP hosts).

### 2.4 Localization / text

- Ship `<Text file="%ModDir%/Content/Texts/English.xml" />` (+ translations) in filelist; root
  `<infotexts language="English" nowhitespace="false" translatedname="English">`; keys `bloat_<mod>_...`; get with
  `TextManager.Get("key")` -> `LocalizedString` (BotSwitcher `filelist.xml:4`, `English.xml:2-34`, `ModSettings.cs:80`;
  CrewExpanded `filelist.xml:4-16`). Vanilla texts can be changed with `<Override>` inside a text file (CrewExpanded
  `English.xml` and `Translations/German.xml`). Placeholders like `[player]` are replaced at runtime (BotSwitcher `English.xml:22`).
- Text files load before the plugin's `Init()` (2.1).

### 2.5 Is Harmony officially sanctioned?

Yes. `IHarmonyProvider` is one of the official services (`PluginServiceProvider.cs:43`), documented
(`IHarmonyProvider.cs:7-17`, docs `Services/IHarmonyProvider.md:7-11`) with the guidance "Prefer the plugin services (hooks,
registrars) when they cover what you need, and use Harmony when they don't", plus the caveats that patches can break on
game updates and inlined methods can't be patched reliably. `PluginUnloading.md:43` recommends the service because its
patches are undone automatically; a self-made `Harmony` instance must call `UnpatchSelf()` itself. AGENTS.md allows the
official plugin method, and all BLOAT plugins except CrewExpanded already use it.

---

## 3. Can a plugin mod also ship normal XML content?

Yes, in the same content package; the template is built for it.
- Template: "All mod content (XML files, sounds, textures, etc.) should be placed in `ContentPackageBuilder/Content`" and
  must be listed in `filelist.xml` (docs `GettingStarted.md:83-89`; `ContentPackageBuilder.csproj:31,39` copies `Content\**`).
- CrewExpanded `ContentPackageBuilder/filelist.xml:2-18` ships `PluginInfo` + 13 `Text` files + `<Orders file="%ModDir%/Content/Orders/Orders.xml" />`
  with an `<Override>` of a vanilla order (`Content/Orders/Orders.xml:7-34`; it even points sprites at vanilla textures
  `Content/UI/...`). BotSwitcher ships `PluginInfo` + `Text` (`filelist.xml:2-5`). Both tested in SP and on a dedicated server.
- Plugins load before the package's other XML (except texts) and `OnContentLoaded` runs after it (2.1), so code can rely
  on its own XML in `OnContentLoaded` and later.
- **Upgrade in the "monitors" category:** vanilla filelist has `<UpgradeModules file="Content/Upgrades/UpgradeModules.xml" />`
  (installed `Content/ContentPackages/Vanilla.xml:271`). The category is
  `<UpgradeCategory identifier="monitors" items="sonarmonitor,statusmonitor,navterminal"/>` (installed
  `Content/Upgrades/UpgradeModules.xml:64`); the only vanilla monitors module is `enablemineralscanner`
  (`:253-260`: `categories="monitors"`, `<MaxLevel class=... level="+1"/>`, `<Price .../>`, `<Sonar hasmineralscanner="True"/>`,
  `<Sprite texture=... sourcerect=.../>`). So an own `UpgradeModules` file with
  `<UpgradeModule identifier="bloat_sonarrework_..." categories="monitors" ...><Sonar range="+10%"/></UpgradeModule>` should
  work: `Sonar.Range` is a `[Serialize]` property (`Shared/Items/Components/Machines/Sonar.cs:83-84`).
  - Caveat: upgrade sub-elements only resolve **vanilla** component types (`Type.GetType("Barotrauma.Items.Components.<name>")`
    in `Shared/Upgrades/Upgrade.cs:298-311`), so an upgrade cannot set a property on a plugin-defined ItemComponent. Code can
    read the level directly: `item.GetUpgrade(identifier)` / `HasUpgrade` (`Shared/Map/MapEntity.cs:382-395`).
  - Caveat (relevant to D25/Real Sonar): `+10%` modifies whatever `Range` the item has at that time; how upgrades interact
    with Real Sonar's range overrides needs checking (not done here).
- Sprites/sounds: put files under `Content/` and reference them with `%ModDir%/Content/...` (AGENTS.md section 4). Not
  exercised by any BLOAT mod yet.

---

## 4. Keybinds / hotkeys

- **No official API for a rebindable key.** Vanilla bindings are a fixed `enum InputType` (`Shared/InputType.cs:3-...`)
  stored in `GameSettings.Config.KeyMap.Bindings` (`Shared/Settings/GameSettings.cs:321-386`); a plugin cannot add enum
  members. The plugin settings service offers only Boolean/Float/Int/String types (2.2).
- **None of the BLOAT plugins read keys** (grep for `PlayerInput`, `KeyHit`, `Keys.` found nothing relevant).
- Ways to do it with official means:
  1. Raw keys: `PlayerInput.KeyHit(Keys)`, `KeyDown(Keys)`, `IsShiftDown/IsCtrlDown/IsAltDown`
     (`Client/PlayerInput.cs:441-479`), all gated by `AllowInput` (window focused, `:286-289`). Guard against typing in
     chat/text boxes like vanilla does: `!(GUI.KeyboardDispatcher.Subscriber is GUITextBox)` (`Client/GameSession/GameSession.cs:255,264`).
  2. Make it rebindable through our own setting: a `StringSetting` holding the `Keys` name (parse with `Enum.TryParse`), or a
     custom setting class deriving from the public `BaseSetting<T>` with its own `CreateUI()` key-capture button
     (`BaseSetting.cs:11,121`). `KeyOrMouse` (`Client/PlayerInput.cs:23-150`) does not implement `IEquatable<KeyOrMouse>`,
     so it cannot be `T` directly; store `Keys`/`MouseButton` in a small struct or as a string. Use `SyncMode = NoSync` so
     each player keeps their own binding.
  3. Since the ping hotkey only matters while operating the nav terminal, the check can live in a Harmony postfix on the
     Sonar component's client update (vanilla Sonar already reads mouse/scroll input there, `Client/Items/Components/Machines/Sonar.cs:520-526,749-762`),
     or in a client `PluginOnPostUpdateDelegate` that checks `Character.Controlled?.SelectedItem`.

---

## Uncertain / not verified

- MP clients receive `PluginCampaignLoadDelegate` with `Option.None` only (inferred from code paths, not traced into
  `GameClient`'s campaign setup or tested).
- `AddItemComponentToItem`: when the extra components get attached (only to items created after registration?); not traced.
- Whether a key check inside `PluginOnPostUpdateDelegate` sees `KeyHit` edges reliably (PlayerInput update order within the
  fixed-step loop in `Client/GameMain.cs` was not traced).
- Interaction of a `<Sonar range="+10%"/>` upgrade with Real Sonar's range changes.
- Package-hash matching ignores DLL bytes (taken from CrewExpanded PLAN.md 2.2, not re-checked here).
- The NuGet reference package is 1.15.36.1 while the target game is 1.15.34.1 (`SharedItems.props:8` vs filelists);
  intended per the comment, but the new mod should confirm the "Detected Barotrauma version" build message.
