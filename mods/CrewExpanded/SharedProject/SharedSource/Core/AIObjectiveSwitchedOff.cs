using Barotrauma;

namespace CrewExpanded.Core;

/// <summary>
/// What a bot does with one of the mod's own orders while the players have switched that order off in the mod
/// settings: it says so once and goes on idling, like a looping order with nothing to do.
/// </summary>
/// <remarks>
/// The order stays in the order menu: vanilla reads an order's visibility from Orders.xml once, when content loads,
/// and has no way to change it while the game runs. Orders the mod takes over from vanilla (Load Items, Deconstruct
/// Items, Cleanup Items) don't use this: with the switch off, vanilla's own objective runs instead. The switch is read
/// when the order is given; an order already running keeps going.
/// </remarks>
public sealed class AIObjectiveSwitchedOff : AIObjective
{
    private const string SwitchedOffText = "bloat_crewexpanded_order_switchedoff";

    public override Identifier Identifier { get; set; }

    /// <summary>Like vanilla's looping orders it never completes on its own; it stays until dismissed.</summary>
    public override bool CanBeCompleted => !Abandon;

    private bool said;

    public AIObjectiveSwitchedOff(Character character, AIObjectiveManager objectiveManager, float priorityModifier, Identifier identifier)
        : base(character, objectiveManager, priorityModifier)
    {
        Identifier = identifier;
        ObjectiveTracker.Track(objectiveManager, character);
    }

    protected override bool CheckObjectiveState() => false;

    protected override float GetPriority()
    {
        // Said once, only for an order a player gave (not for an idle entry, which stays silent).
        if (!said && objectiveManager.IsOrder(this) && character.IsOnPlayerTeam)
        {
            said = true;
            character.Speak(TextManager.Get(SwitchedOffText).Value, identifier: SwitchedOffText.ToIdentifier(), minDurationBetweenSimilar: 10.0f);
        }
        Priority = 0.0f;
        return Priority;
    }

    protected override void Act(float deltaTime) { }
}
