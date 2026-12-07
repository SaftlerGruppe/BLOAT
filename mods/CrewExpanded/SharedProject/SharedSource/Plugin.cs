using Barotrauma;
using Barotrauma.Plugins;
using CrewExpanded.Core;
using CrewExpanded.Orders.Mine;
using CrewExpanded.Orders.Restock;
using Microsoft.Xna.Framework;

namespace CrewExpanded;

public partial class Plugin : IBarotraumaPlugin
{
    /// <summary>The mod's orders, including vanilla's Load Items which it takes over.</summary>
    private static readonly Identifier[] OrderIdentifiers = [RestockOrder.Identifier, MineOrder.Identifier];

    public void Init()
    {
        ModSettings.Register();

        // Takes over vanilla's Load Items order: the game asks plugin factories before its own switch.
        var factory = new OrderObjectiveFactory();
        factory.Register(RestockOrder.Identifier, CreateRestockObjective);
        factory.Register(MineOrder.Identifier, CreateMineObjective);
        Services.AIObjectiveRegistrar.RegisterObjectiveFactory(factory);

        // Lets bots on Mine Nearby trips stay outside; the game removes the patch when the plugin unloads.
        FindSafetyPatch.Apply(Services.HarmonyProvider.GetHarmony());

        // The game deregisters hooks itself when the plugin unloads.
        Services.Hooks.RegisterHook<PluginRoundStartedDelegate>(OnRoundStarted);
        Services.Hooks.RegisterHook<PluginRoundEndedDelegate>(OnRoundEnded);
        // Notices dismissed orders, which get no callback from vanilla.
        Services.Hooks.RegisterHook<PluginOnPostUpdateDelegate>(OnPostUpdate);

        CoreDebugCommands.Register();
        RestockDebugCommands.Register();
        MineDebugCommands.Register();

        InitProjectSpecific();

        Services.DebugConsole.NewMessage("[CrewExpanded] Plugin loaded.", Color.Lime);
    }

    public partial void InitProjectSpecific();

    public void OnContentLoaded()
    {
        // Jobs are loaded now. Plugin settings are not (they load right after this), which is fine: whether a bot
        // acts on the entry is decided at runtime.
        AutonomousRestock.AddToJobs();
    }

    private static AIObjective CreateRestockObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        // Autonomous entry (the bot gave itself the order) on a bot that may never restock, e.g. an outpost NPC or a
        // pirate: abandoned right away, so vanilla doesn't add it at all. Never null, or vanilla would build its own.
        bool neverRuns = order.OrderGiver == character && !character.IsOnPlayerTeam;
        return new AIObjectiveRestock(character, objectiveManager, order.Option, order.TargetEntity as Item, priorityModifier, neverRuns);
    }

    private static AIObjective CreateMineObjective(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        return new AIObjectiveMineNearby(character, objectiveManager, order.Option, priorityModifier);
    }

    private static void OnPostUpdate(float deltaTime)
    {
        OrderWatcher.Update(deltaTime);
        MiningSafety.Update();
        FullPhysics.Update(deltaTime);
    }

    private static void OnRoundStarted(GameSession gameSession)
    {
        // Jobs loaded after OnContentLoaded (another mod enabled meanwhile) get the entry now. Bots built their
        // autonomous objectives before this hook runs, so idle player bots rebuild theirs.
        if (!AutonomousRestock.AddToJobs()) { return; }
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
    }

    /// <summary>State shared between bots that references characters and items.</summary>
    private static void ClearShared()
    {
        OrderWatcher.Clear();
        MiningSafety.Clear();
        FullPhysics.ReleaseAll();
        AIObjectiveMineNearby.ClearShared();
    }

    public void Dispose()
    {
        ClearShared();
        ObjectiveTracker.RemoveAll(OrderIdentifiers, removeOrders: true);
        AutonomousObjectives.RemoveAll();
        TargetReservations.Clear();
        AutonomousRestock.ClearCache();
        MiningTargets.ClearCache();
        ModSettings.ReleaseGameReferences();
        Services.DebugConsole.NewMessage("[CrewExpanded] Plugin unloaded.", Color.Red);
    }
}
