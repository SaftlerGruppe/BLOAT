using Barotrauma;
using CrewExpanded.Core.Settings;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Core;

/// <summary>
/// The idle entry of one of the orders that only gained an idle mode with the settings overhaul (Mine Nearby,
/// Deconstruct items, Recycle, Sort Storage; docs/SETTINGS.md): the job entry it adds and which bots may act on it.
/// </summary>
/// <remarks>
/// <para>
/// Same rules as idle restocking, cleaning and looting: only the players' bots, never at an outpost, and only while the
/// order and its idle mode are both on and the bot's job is preferred (or none of those is free and the fallback is
/// on). Decided whenever the objective looks for work, so a changed setting applies at once.
/// </para>
/// <para>
/// The idle mode is off by default for all four. Before it existed these orders were order-only (docs/MINE_NEARBY.md E1,
/// docs/DECONSTRUCT.md X4, docs/RECYCLE.md R4, docs/SORT_STORAGE.md T3), so with the defaults nothing changes.
/// </para>
/// </remarks>
public sealed class IdleWork
{
    private readonly Func<IdleMode> mode;

    /// <summary>The order the job entry names; the objective factory builds the objective for it.</summary>
    public Identifier OrderIdentifier { get; }
    public Identifier Option { get; }
    /// <summary>
    /// Same for every job. All four sit below idle looting (0.2), the last of the older idle entries, so restocking,
    /// cleaning and looting come first. Above idling, far below orders, emergencies and repairs.
    /// </summary>
    public float PriorityModifier { get; }

    /// <param name="mode">Read lazily: the settings register after the plugin builds these.</param>
    public IdleWork(Func<IdleMode> mode, Identifier orderIdentifier, Identifier option, float priorityModifier)
    {
        this.mode = mode;
        OrderIdentifier = orderIdentifier;
        Option = option;
        PriorityModifier = priorityModifier;
    }

    /// <summary>The order and its idle mode are both switched on (some bot may do it).</summary>
    public bool IsOn => mode().IsOn;

    /// <summary>Adds the idle entry to every job; call when content has loaded and at round start.</summary>
    /// <returns>Whether any job got the entry just now.</returns>
    public bool AddToJobs() => AutonomousObjectives.AddToAllJobs(OrderIdentifier, Option, PriorityModifier, ignoreAtOutpost: true);

    /// <summary>Whether this idle bot may start the work right now.</summary>
    public bool MayWork(Character character)
    {
        if (!IsOn) { return false; }
        // Not at outposts: the entry keeps vanilla from creating the objective there, but one created at sea lives on.
        if (Level.IsLoadedFriendlyOutpost || ItemQueries.IsInOutpost(character)) { return false; }
        // Only the players' crew.
        if (!character.IsBot || !character.IsOnPlayerTeam) { return false; }
        return mode().Allows(character);
    }

    /// <summary>
    /// Whether the job entry the bot got from <see cref="AddToJobs"/> made this order (not a player, and not a job that
    /// had such an entry already).
    /// </summary>
    public bool IsIdleEntry(Order order, Character character)
    {
        return order.OrderGiver == character && AutonomousObjectives.IsAdded(character, OrderIdentifier);
    }

    /// <summary>
    /// The priority of an idle objective: scaled like vanilla's idle loops (AIObjectiveLoop.GetPriority), below every
    /// order; 0 while it has nothing to do.
    /// </summary>
    public static float Priority(float priorityModifier, bool active)
    {
        if (!active) { return 0.0f; }
        float value = MathHelper.Clamp((AIObjectiveManager.RunPriority - 0.5f) * priorityModifier / 100.0f, 0.0f, 1.0f);
        return MathHelper.Lerp(0.0f, AIObjectiveManager.LowestOrderPriority - 1, value);
    }

    /// <summary>Drops cached answers; call when a round ends.</summary>
    public void ClearCache() => mode().ClearCache();
}
