using Barotrauma;
using Barotrauma.Plugins;
using CrewExpanded.Core;
using CrewExpanded.Core.Fabrication;
using CrewExpanded.Core.Settings;
using CrewExpanded.Orders.Clean;
using CrewExpanded.Orders.Deconstruct;
using CrewExpanded.Orders.Gunnery;
using CrewExpanded.Orders.Helm;
using CrewExpanded.Orders.Loot;
using CrewExpanded.Orders.Mine;
using CrewExpanded.Orders.Recycle;
using CrewExpanded.Orders.Restock;
using CrewExpanded.Orders.Sort;
using Microsoft.Xna.Framework;

namespace CrewExpanded;

public partial class Plugin : IBarotraumaPlugin
{
    /// <summary>The mod's orders, including vanilla's Load Items and Deconstruct which it takes over.</summary>
    /// <remarks>
    /// Vanilla's Cleanup Items, which Loot Bodies extends, is left out on purpose: on unload its orders stay with the
    /// characters (docs/LOOT_BODIES.md 4.5), only our objective for it goes.
    /// </remarks>
    private static readonly Identifier[] OrderIdentifiers = [RestockOrder.Identifier, MineOrder.Identifier, CleanOrder.Identifier, DeconstructOrder.Identifier,
        RecycleOrder.Identifier, LootOrder.IdleIdentifier, SortOrder.Identifier];

    public void Init()
    {
        ModSettings.Register();

        // Takes over vanilla's Load Items order: the game asks plugin factories before its own switch.
        var factory = new OrderObjectiveFactory();
        factory.Register(RestockOrder.Identifier, CreateRestockObjective);
        factory.Register(MineOrder.Identifier, CreateMineObjective);
        factory.Register(CleanOrder.Identifier, CreateCleanObjective);
        factory.Register(DeconstructOrder.Identifier, CreateDeconstructObjective);
        factory.Register(RecycleOrder.Identifier, CreateRecycleObjective);
        // Loot Bodies extends vanilla's Cleanup Items with a subclass (docs/LOOT_BODIES.md L1) and adds a hidden idle order.
        factory.Register(LootOrder.CleanupIdentifier, CreateCleanupObjective);
        factory.Register(LootOrder.IdleIdentifier, CreateLootObjective);
        factory.Register(SortOrder.Identifier, CreateSortObjective);
        Services.AIObjectiveRegistrar.RegisterObjectiveFactory(factory);

        // Lets bots on Mine Nearby trips stay outside; the game removes the patch when the plugin unloads.
        FindSafetyPatch.Apply(Services.HarmonyProvider.GetHarmony());
        // Records every stain for Clean Stains (docs/CLEAN_STAINS.md, S1); removed by the game too.
        StainRegistry.Apply(Services.HarmonyProvider.GetHarmony());

        // The game deregisters hooks itself when the plugin unloads.
        Services.Hooks.RegisterHook<PluginRoundStartedDelegate>(OnRoundStarted);
        Services.Hooks.RegisterHook<PluginRoundEndedDelegate>(OnRoundEnded);
        // Notices dismissed orders, which get no callback from vanilla.
        Services.Hooks.RegisterHook<PluginOnPostUpdateDelegate>(OnPostUpdate);

        CoreDebugCommands.Register();
        RestockDebugCommands.Register();
        MineDebugCommands.Register();
        CleanDebugCommands.Register();
        DeconstructDebugCommands.Register();
        RecycleDebugCommands.Register();
        LootDebugCommands.Register();
        SortDebugCommands.Register();
        CrewDutyDebugCommands.Register();

        InitProjectSpecific();

        Services.DebugConsole.NewMessage("[CrewExpanded] Plugin loaded.", Color.Lime);
    }

    public partial void InitProjectSpecific();

    /// <summary>Client or server cleanup, before the settings give the game its delegates back.</summary>
    public partial void DisposeProjectSpecific();

    public void OnContentLoaded()
    {
        // Jobs are loaded now. Plugin settings are not (they load right after this), which is fine: whether a bot
        // acts on the entry is decided at runtime.
        AutonomousRestock.AddToJobs();
        AutonomousCleaning.AddToJobs();
        AutonomousLooting.AddToJobs();
        foreach (IdleWork idle in IdleEntries) { idle.AddToJobs(); }
    }

    /// <summary>The idle entries of the orders that gained an idle mode with the settings (docs/SETTINGS.md).</summary>
    private static readonly IdleWork[] IdleEntries = [DeconstructOrder.Idle, RecycleOrder.Idle, SortOrder.Idle, MineOrder.Idle];

    /// <summary>
    /// The bot gave itself this order from a job entry, but may never act on it (an outpost NPC, a pirate): the
    /// objective is abandoned right away, so vanilla doesn't add it at all. Only when the team is already known: bots
    /// spawned by console or tool get it after their autonomous objectives are built, and the idle checks see it then.
    /// </summary>
    private static bool NeverRunsIdle(Order order, Character character)
    {
        return order.OrderGiver == character && character.TeamID != CharacterTeamType.None && !character.IsOnPlayerTeam;
    }

    private static AIObjective? CreateRestockObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        // Switched off: vanilla's Load Items, as if the mod weren't there. Only the idle entry the mod added to every job
        // stays ours, or vanilla would build its own idle loading for every job; idle restocking checks the switch itself.
        if (!ModSettings.Restock.Enabled.Value
            && !(order.OrderGiver == character && AutonomousObjectives.IsAdded(character, RestockOrder.Identifier)))
        {
            return null;
        }
        // Autonomous entry (the bot gave itself the order) on a bot that may never restock, e.g. an outpost NPC or a
        // pirate: abandoned right away, so vanilla doesn't add it at all. Never null, or vanilla would build its own.
        // Only when the team is already known: vanilla's spawn command (and BaroRemote's world_spawn) set it after
        // Character.Create, which builds the autonomous objectives while the team is still None. Such a bot keeps the
        // entry, and AutonomousRestock.MayRestock checks the team at runtime. Outpost NPCs and mission humans
        // (pirates) get their team in CharacterInfo before they are created, so they still never get the entry.
        bool neverRuns = order.OrderGiver == character
            && character.TeamID != CharacterTeamType.None
            && !character.IsOnPlayerTeam;
        return new AIObjectiveRestock(character, objectiveManager, order.Option, order.TargetEntity as Item, priorityModifier, neverRuns);
    }

    private static AIObjective CreateMineObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        // An order a player gave; the idle entry stays the real objective and checks the switch whenever it looks for work.
        if (!ModSettings.Mine.Enabled.Value && order.OrderGiver != character)
        {
            return SwitchedOff(objectiveManager, character, priorityModifier, MineOrder.ObjectiveIdentifier);
        }
        return new AIObjectiveMineNearby(character, objectiveManager, order.Option, priorityModifier, idle: order.OrderGiver == character, neverRuns: NeverRunsIdle(order, character));
    }

    private static AIObjective CreateCleanObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        // An order a player gave; the idle entry stays the real objective and checks the switch whenever it looks for work.
        if (!ModSettings.Clean.Enabled.Value && order.OrderGiver != character)
        {
            return SwitchedOff(objectiveManager, character, priorityModifier, CleanOrder.ObjectiveIdentifier);
        }
        // As for restocking: an autonomous entry on a bot that may never clean is abandoned right away. A bot spawned
        // without a team in its CharacterInfo (console or tool spawns) still has team None here and gets its team
        // only after this runs, so None is kept: AutonomousCleaning.MayClean checks the team again on every run.
        bool neverRuns = order.OrderGiver == character && !character.IsOnPlayerTeam
            && character.TeamID != CharacterTeamType.None;
        return new AIObjectiveCleanStains(character, objectiveManager, priorityModifier, neverRuns);
    }

    private static AIObjective CreateLootObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        // Only ever an autonomous entry (the order is hidden). As for cleaning: abandoned right away on a bot that may
        // never loot; team None is kept, AutonomousLooting.MayLoot checks the team again on every run.
        bool neverRuns = !character.IsOnPlayerTeam && character.TeamID != CharacterTeamType.None;
        return new AIObjectiveLootBodies(character, objectiveManager, priorityModifier, neverRuns);
    }

    private static AIObjective? CreateDeconstructObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        // Switched off: vanilla's Deconstruct Items, one item at a time. Only the idle entry the mod added to every job
        // stays ours: vanilla would otherwise put its own objective there, which never works as an idle task and would
        // keep the idle mode from coming back when the order is switched on again. The idle mode checks the switch itself.
        if (!ModSettings.Deconstruct.Enabled.Value && !DeconstructOrder.Idle.IsIdleEntry(order, character)) { return null; }
        return new AIObjectiveDeconstruct(character, objectiveManager, priorityModifier, idle: order.OrderGiver == character, neverRuns: NeverRunsIdle(order, character));
    }

    private static AIObjective CreateRecycleObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        if (!ModSettings.Recycle.Enabled.Value && order.OrderGiver != character)
        {
            return SwitchedOff(objectiveManager, character, priorityModifier, RecycleOrder.Identifier);
        }
        return new AIObjectiveRecycle(character, objectiveManager, order.Option, priorityModifier, idle: order.OrderGiver == character, neverRuns: NeverRunsIdle(order, character));
    }

    private static AIObjective CreateSortObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        if (!ModSettings.Sort.Enabled.Value && order.OrderGiver != character)
        {
            return SwitchedOff(objectiveManager, character, priorityModifier, SortOrder.ObjectiveIdentifier);
        }
        return new AIObjectiveSortStorage(character, objectiveManager, priorityModifier, idle: order.OrderGiver == character, neverRuns: NeverRunsIdle(order, character));
    }

    private static AIObjective? CreateCleanupObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        // Cleanup Items' other options are the Clean Stains and Sort Storage orders under the menu entry they share
        // (LootOrder). Each answers to its own switch; vanilla renames the objective to cleanupitems, which is only a name.
        if (order.Option == LootOrder.StainsOption) { return CreateCleanObjective(objectiveManager, order, character, priorityModifier); }
        if (order.Option == LootOrder.StorageOption) { return CreateSortObjective(objectiveManager, order, character, priorityModifier); }
        if (order.Option == LootOrder.AllOption)
        {
            return new AIObjectiveCleanupAll(character, objectiveManager, priorityModifier,
                extended: ModSettings.Loot.Enabled.Value, sort: ModSettings.Sort.Enabled.Value, clean: ModSettings.Clean.Enabled.Value);
        }
        // Loose items. Switched off: vanilla's Cleanup Items, without looting.
        if (!ModSettings.Loot.Enabled.Value) { return null; }
        return AIObjectiveCleanupAndLoot.Create(objectiveManager, order, character, priorityModifier);
    }

    /// <summary>For one of the mod's own orders while the players have switched it off (see <see cref="AIObjectiveSwitchedOff"/>).</summary>
    private static AIObjective SwitchedOff(AIObjectiveManager objectiveManager, Character character, float priorityModifier, Identifier identifier)
    {
        return new AIObjectiveSwitchedOff(character, objectiveManager, priorityModifier, identifier);
    }

    private static void OnPostUpdate(float deltaTime)
    {
        OrderWatcher.Update(deltaTime);
        MiningSafety.Update();
        FullPhysics.Update(deltaTime);
        // Additions to vanilla's Operate Weapons and Steer, which stay vanilla's objectives (docs/GUNNERY_AND_HELM.md).
        TurretSwitching.Update();
        DockingPilot.Update();
    }

    private static void OnRoundStarted(GameSession gameSession)
    {
        // A round left through the main menu in singleplayer ends without the round-end hook: start clean either way.
        TurretSwitching.Clear();
        DockingPilot.Clear();
        // Jobs loaded after OnContentLoaded (another mod enabled meanwhile) get the entry now. Bots built their
        // autonomous objectives before this hook runs, so idle player bots rebuild theirs.
        // Both run: no short-circuit.
        bool added = AutonomousRestock.AddToJobs() | AutonomousCleaning.AddToJobs() | AutonomousLooting.AddToJobs();
        foreach (IdleWork idle in IdleEntries) { added |= idle.AddToJobs(); }
        if (!added) { return; }
        foreach (Character character in Character.CharacterList)
        {
            if (character.IsDead || !character.IsBot || !character.IsOnPlayerTeam) { continue; }
            if (character.AIController is not HumanAIController ai || ai.ObjectiveManager.HasOrders()) { continue; }
            ai.ObjectiveManager.CreateAutonomousObjectives();
        }
    }

    private static void OnRoundEnded(GameSession gameSession)
    {
        // Removed characters can outlive the round in vanilla's statics; without our objectives they don't keep
        // this assembly alive (plan Q11). Orders stay: the campaign saves them. The watcher goes first, or it would
        // take the removed orders for dismissed ones.
        ClearShared();
        ObjectiveTracker.RemoveAll(OrderIdentifiers, removeOrders: false);
        TargetReservations.Clear();
        AutonomousRestock.ClearCache();
        AutonomousCleaning.ClearCache();
        // A mod enabled between rounds brings new recipes; a debug switch left on shouldn't outlive its round.
        RefillRecipes.ClearCache();
        FabricatorAccess.SimulateMissing = false;
        AutonomousLooting.ClearCache();
        foreach (IdleWork idle in IdleEntries) { idle.ClearCache(); }
    }

    /// <summary>State shared between bots that references characters and items.</summary>
    private static void ClearShared()
    {
        OrderWatcher.Clear();
        LooseItems.Clear();
        MiningSafety.Clear();
        FullPhysics.ReleaseAll();
        AIObjectiveMineNearby.ClearShared();
        TurretSwitching.Clear();
        DockingPilot.Clear();
        // The hulls go with the round; the next round records the stains it loads (Hull.Load) itself.
        StainRegistry.Clear();
    }

    public void Dispose()
    {
        ClearShared();
        ObjectiveTracker.RemoveAll(OrderIdentifiers, removeOrders: true);
        AutonomousObjectives.RemoveAll();
        TargetReservations.Clear();
        AutonomousRestock.ClearCache();
        MiningTargets.ClearCache();
        SprayerTools.ClearCache();
        AutonomousCleaning.ClearCache();
        RefillRecipes.ClearCache();
        FabricatorAccess.Clear();
        AutonomousLooting.ClearCache();
        foreach (IdleWork idle in IdleEntries) { idle.ClearCache(); }
        DisposeProjectSpecific();
        SettingsRegistry.ReleaseGameReferences();
        Services.DebugConsole.NewMessage("[CrewExpanded] Plugin unloaded.", Color.Red);
    }
}
