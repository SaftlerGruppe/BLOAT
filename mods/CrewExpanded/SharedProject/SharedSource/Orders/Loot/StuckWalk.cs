using Barotrauma;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Loot;

/// <summary>
/// Frees a bot that walks on the spot inside a sub, by making it plan a new route.
/// </summary>
/// <remarks>
/// A bot without a route steers straight at its target, so it can drop through a platform. If vanilla plans the route
/// during the fall, it starts on the deck above. Once landed, the bot keeps it: vanilla only swaps a route for a cheaper
/// one, or when the next waypoint is out of sight, and through the platform it isn't. The bot then pushes upwards
/// forever. The unmodded game does it too (docs/LOOT_BODIES.md 4.6).
/// </remarks>
public sealed class StuckWalk
{
    /// <summary>Longer than it takes to open a door or to climb onto a ladder.</summary>
    private const float StuckSeconds = 3.0f;
    private const float MinDistance = 25.0f;
    private const float MinSpeed = 0.5f;

    private readonly Character character;
    private Vector2 lastPosition;
    private Submarine? lastSubmarine;
    private float still;

    public StuckWalk(Character character) => this.character = character;

    /// <param name="active">What the bot is doing right now.</param>
    public void Update(AIObjective? active, float deltaTime)
    {
        // Position is relative to the sub, so a moving sub doesn't count as walking.
        bool walking = active is AIObjectiveGoTo && character.Submarine != null
            && character.AnimController.TargetMovement.LengthSquared() > MinSpeed * MinSpeed;
        if (!walking || character.Submarine != lastSubmarine || Vector2.DistanceSquared(character.Position, lastPosition) > MinDistance * MinDistance)
        {
            lastPosition = character.Position;
            lastSubmarine = character.Submarine;
            still = 0.0f;
            return;
        }
        still += deltaTime;
        if (still < StuckSeconds) { return; }
        still = 0.0f;
        LootTrace.Log(character, "walks on the spot, planning a new route");
        (character.AIController as HumanAIController)?.PathSteering?.ResetPath();
    }
}
