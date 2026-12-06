using Barotrauma;
using Barotrauma.Plugins;
using CrewExpanded.Core;
using CrewExpanded.Orders.Restock;
using Microsoft.Xna.Framework;

namespace CrewExpanded;

public partial class Plugin : IBarotraumaPlugin
{
    public void Init()
    {
        ModSettings.Register();

        var factory = new OrderObjectiveFactory();
        factory.Register(RestockOrder.Identifier,
            static (objectiveManager, order, character, priorityModifier) =>
                new AIObjectiveRestock(character, objectiveManager, order.Option, priorityModifier));
        Services.AIObjectiveRegistrar.RegisterObjectiveFactory(factory);

        RestockDebugCommands.Register();

        InitProjectSpecific();

        Services.DebugConsole.NewMessage("[CrewExpanded] Plugin loaded.", Color.Lime);
    }

    public partial void InitProjectSpecific();

    public void OnContentLoaded()
    {
        // Our order XML is loaded now, but plugin settings are not (they load right after this),
        // so nothing that depends on a setting value may happen here.
    }

    public void Dispose()
    {
        RemoveOurOrdersAndObjectives();
        TargetReservations.Clear();
        ModSettings.ReleaseGameReferences();
        Services.DebugConsole.NewMessage("[CrewExpanded] Plugin unloaded.", Color.Red);
    }

    /// <summary>
    /// Takes this mod's orders and objectives away from every bot. The game deregisters our factory itself, but
    /// objectives that already exist would keep referencing this assembly and stop it from unloading.
    /// </summary>
    private static void RemoveOurOrdersAndObjectives()
    {
        var ourAssembly = typeof(Plugin).Assembly;
        bool IsOurs(AIObjective? objective) => objective != null && objective.GetType().Assembly == ourAssembly;

        foreach (Character character in Character.CharacterList)
        {
            character.Info?.CurrentOrders.RemoveAll(order => order.Identifier == RestockOrder.Identifier);

            if (character.AIController is not HumanAIController ai) { continue; }

            AIObjectiveManager manager = ai.ObjectiveManager;
            manager.CurrentOrders.RemoveAll(order => order.Identifier == RestockOrder.Identifier || IsOurs(order.Objective));
            manager.Objectives.RemoveAll(IsOurs);
            manager.SortObjectives();
        }
    }
}
