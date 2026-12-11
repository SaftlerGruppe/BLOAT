using Barotrauma;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.Bots;

/// <summary>
/// Sends bots to faulty Junction Boxes. The game's own repair objective never sees a managed box, because
/// it goes by the condition, which the mod keeps at full. A bot is sent only if it would repair electrical
/// devices in the vanilla game too: on a repair order, or of its own accord as engineers do.
/// </summary>
public static class BotMaintenance
{
    private const float AssignInterval = 2.0f;

    /// <summary>How long a box is left alone after a bot gave it up (no way there, parts missing).</summary>
    public const float RetryDelay = Balance.BotRetryDelay;

    private static readonly Identifier ElectricalSkill = "electrical".ToIdentifier();
    private static readonly Dictionary<ushort, Character> Claims = new();
    private static readonly Dictionary<ushort, double> RetryAt = new();

    // Boxes a bot switched off or opened and has not closed up again, with the bot that did it.
    private static readonly Dictionary<ushort, Character> Unfinished = new();
    private static float assignTimer;

    public static void Reset()
    {
        Claims.Clear();
        RetryAt.Clear();
        Unfinished.Clear();
        assignTimer = 0f;
    }

    /// <summary>Takes the mod's objectives out of every bot, for when the mod is unloaded.</summary>
    public static void RemoveObjectives()
    {
        foreach (Character character in Character.CharacterList)
        {
            if (character.AIController is not HumanAIController ai) { continue; }
            AIObjectiveManager manager = ai.ObjectiveManager;
            manager.Objectives.RemoveAll(static objective => objective is AIObjectiveServiceBox);
        }
        Reset();
    }

    public static void Update(float deltaTime)
    {
        if (GameMain.NetworkMember is { IsClient: true }) { return; }
        if (GameMain.GameSession == null || !GameMain.GameSession.IsRunning) { return; }

        assignTimer -= deltaTime;
        if (assignTimer > 0f) { return; }
        assignTimer = AssignInterval;

        ReleaseLostClaims();

        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            Item box = state.Item;
            if (box.Removed || box.Submarine == null || Claims.ContainsKey(box.ID)) { continue; }

            // Closed and switched on again, by a bot or by a player who took over: nothing is left half done.
            if (!state.HousingOpen && !state.BreakerOff) { Unfinished.Remove(box.ID); }
            bool leftHalfDone = Unfinished.TryGetValue(box.ID, out Character? lastWorker);

            if (!NeedsService(state) && !leftHalfDone) { continue; }
            if (RetryAt.TryGetValue(box.ID, out double retryAt) && ElectricalSimulator.SimulatedTime < retryAt) { continue; }

            // A bot that was called away in the middle left the box open and dead. Another bot on repair
            // duty carries on; if there is none, the one that left it goes back just to close up.
            Character? bot = FindBot(box);
            bool closeUpOnly = false;
            if (bot == null && leftHalfDone && lastWorker != null && CanWorkOn(lastWorker, box))
            {
                bot = lastWorker;
                closeUpOnly = true;
            }
            if (bot?.AIController is not HumanAIController ai) { continue; }

            ai.ObjectiveManager.AddObjective(new AIObjectiveServiceBox(bot, ai.ObjectiveManager, box, closeUpOnly));
            Claims[box.ID] = bot;
        }
    }

    /// <summary>
    /// A fault a bot goes out for: the ones that make a box orange or red on the Status Monitor. Once it is
    /// there it also sees to the smaller ones. An open breaker alone is nothing to repair: someone isolated
    /// the box on purpose.
    /// </summary>
    public static bool NeedsService(ElectricalDeviceState state)
    {
        return state.FuseBlown
            || state.Moisture >= 0.25f || state.Corrosion >= 0.35f || state.LooseTerminal >= 0.35f
            || state.CapacitorDamage >= 0.40f || state.InsulationDamage >= 0.20f;
    }

    /// <summary>A bot switched the box off or opened it: it must be closed up again, by this bot or another.</summary>
    public static void MarkUnfinished(Item box, Character bot) => Unfinished[box.ID] = bot;

    /// <summary>A bot is done with a box. With a delay, the box is left alone for that long.</summary>
    public static void Release(Item box, Character bot, float retryDelay = 0f)
    {
        if (Claims.TryGetValue(box.ID, out Character? claimant) && claimant == bot)
        {
            Claims.Remove(box.ID);
        }
        if (retryDelay > 0f)
        {
            RetryAt[box.ID] = ElectricalSimulator.SimulatedTime + retryDelay;
        }
    }

    /// <summary>
    /// The game rebuilds a bot's objectives now and then (a new order, a job change) and drops ours with the
    /// rest. The box is then free again and gets a bot at the next round of assignments.
    /// </summary>
    private static void ReleaseLostClaims()
    {
        List<ushort>? lost = null;
        foreach ((ushort boxId, Character bot) in Claims)
        {
            bool held = !bot.Removed && !bot.IsDead && bot.AIController is HumanAIController ai
                && ai.ObjectiveManager.Objectives.Any(objective => objective is AIObjectiveServiceBox service && service.Box.ID == boxId && !service.Abandon && !service.IsCompleted);
            if (!held) { (lost ??= new List<ushort>()).Add(boxId); }
        }
        if (lost == null) { return; }
        foreach (ushort boxId in lost) { Claims.Remove(boxId); }
    }

    private static Character? FindBot(Item box)
    {
        Character? best = null;
        float bestDistance = float.MaxValue;
        foreach (Character character in Character.CharacterList)
        {
            if (!CanWorkOn(character, box) || !RepairsElectrical((HumanAIController)character.AIController)) { continue; }

            float distance = Vector2.DistanceSquared(character.WorldPosition, box.WorldPosition);
            if (distance < bestDistance)
            {
                best = character;
                bestDistance = distance;
            }
        }
        return best;
    }

    /// <summary>A living bot of the crew that can reach the box and is not servicing another one.</summary>
    private static bool CanWorkOn(Character character, Item box)
    {
        if (!character.IsBot || character.IsDead || character.Removed || character.IsIncapacitated) { return false; }
        if (character.AIController is not HumanAIController ai) { return false; }
        // The players' crew on its own submarines only: not the survivor in a wreck, not outpost staff.
        if (!character.IsOnPlayerTeam || character.Submarine == null || character.TeamID != box.Submarine.TeamID) { return false; }
        if (character.Submarine != box.Submarine && !character.Submarine.IsConnectedTo(box.Submarine)) { return false; }
        if (box.IgnoreByAI(character)) { return false; }
        return !ai.ObjectiveManager.Objectives.Any(static objective => objective is AIObjectiveServiceBox);
    }

    /// <summary>On a repair order that covers electrical devices, or repairing them of its own accord.</summary>
    public static bool RepairsElectrical(HumanAIController ai)
    {
        return ai.ObjectiveManager.Objectives.Any(IsElectricalRepair)
            || ai.ObjectiveManager.HasOrder<AIObjectiveRepairItems>(IsElectricalRepair);
    }

    public static bool IsOnRepairOrder(HumanAIController ai) => ai.ObjectiveManager.HasOrder<AIObjectiveRepairItems>(IsElectricalRepair);

    private static bool IsElectricalRepair(AIObjective objective)
    {
        return objective is AIObjectiveRepairItems repair && (repair.RelevantSkill.IsEmpty || repair.RelevantSkill == ElectricalSkill);
    }
}
