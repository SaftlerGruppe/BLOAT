using Barotrauma;
using Barotrauma.Plugins;

namespace CrewExpanded.Core;

/// <summary>
/// Creates the bot objective for each of this mod's orders. Registered once with the game's
/// <see cref="IAIObjectiveRegistrar"/>; the game removes the registration when the plugin unloads.
/// </summary>
/// <remarks>
/// Runs on the server and on clients (clients also create objectives when an order is set), so it lives in
/// shared code. It returns <c>null</c> for every order that isn't ours, which leaves vanilla orders untouched.
/// </remarks>
public sealed class OrderObjectiveFactory : IOrderObjectiveFactory
{
    /// <summary>Builds the objective, or returns <c>null</c> to leave the order to vanilla.</summary>
    public delegate AIObjective? ObjectiveConstructor(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier);

    private readonly Dictionary<Identifier, ObjectiveConstructor> constructors = new();

    public void Register(Identifier orderIdentifier, ObjectiveConstructor constructor)
    {
        constructors.Add(orderIdentifier, constructor);
    }

    public AIObjective? CreateObjectiveFromOrder(AIObjectiveManager objectiveManager, Order order, Character character, float priorityModifier)
    {
        return constructors.TryGetValue(order.Identifier, out ObjectiveConstructor? constructor)
            ? constructor(objectiveManager, order, character, priorityModifier)
            : null;
    }
}
