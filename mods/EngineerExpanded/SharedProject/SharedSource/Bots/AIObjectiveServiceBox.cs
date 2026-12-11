using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;
using EngineerExpanded.Simulation;

namespace EngineerExpanded.Bots;

/// <summary>
/// A bot services one Junction Box the way a careful player would: breaker off, housing open, every fault
/// in turn, housing closed, breaker on. Every step is <see cref="SafetyAndRepair.TryExecuteAction"/>, so it
/// takes the same time, tools and parts as a player's and uses the parts up. A part the bot does not carry
/// it fetches from the submarine; a fault it has no part for it leaves and says so.
/// </summary>
public sealed class AIObjectiveServiceBox : AIObjective
{
    public override Identifier Identifier { get; set; } = "bloat_engineerexpanded_servicebox".ToIdentifier();

    // Above an idle bot and its own-accord chores, below every order that has work to do and below emergencies.
    private const float OrderedPriority = 55.0f;
    private const float OwnAccordPriority = 45.0f;

    /// <summary>A step that fails this often is left, so that nothing can keep a bot at a box for ever.</summary>
    private const int MaxAttemptsPerAction = 3;

    public Item Box { get; }

    /// <summary>Repairs nothing: only closes the housing and switches the breaker on, after an interrupted service.</summary>
    private readonly bool closeUpOnly;

    private readonly HashSet<RepairActionKind> skipped = new();
    private readonly Dictionary<RepairActionKind, int> attempts = new();
    private AIObjectiveGoTo? goTo;
    private AIObjectiveGetItem? getItem;
    private RepairActionKind? working;
    private float workTimer;
    private Identifier missingPart;
    private bool released;

    public AIObjectiveServiceBox(Character character, AIObjectiveManager objectiveManager, Item box, bool closeUpOnly = false)
        : base(character, objectiveManager, priorityModifier: 1.0f)
    {
        Box = box;
        this.closeUpOnly = closeUpOnly;
    }

    public override bool CheckObjectiveState() => IsCompleted;

    public override float GetPriority()
    {
        if (Box.Removed || !ElectricalDeviceRegistry.TryGet(Box, out _) || character.AIController is not HumanAIController ai)
        {
            Abandon = true;
        }
        else if (!closeUpOnly && !BotMaintenance.RepairsElectrical(ai))
        {
            // Taken off repair duty: no waiting time, so the box gets closed up at once if it was left open.
            Abandon = true;
            Release(retry: false);
        }
        if (Abandon || IsCompleted)
        {
            Release(retry: Abandon);
            Priority = 0f;
            return Priority;
        }

        Priority = BotMaintenance.IsOnRepairOrder((HumanAIController)character.AIController) ? OrderedPriority : OwnAccordPriority;
        return Priority;
    }

    public override void Act(float deltaTime)
    {
        if (subObjectives.Any()) { return; }
        if (!ElectricalDeviceRegistry.TryGet(Box, out ElectricalDeviceState state))
        {
            Abandon = true;
            return;
        }

        if (NextAction(state) is not RepairActionKind action)
        {
            Finish(state);
            return;
        }

        if (MissingItem(action) is { IsEmpty: false } needed)
        {
            Fetch(action, needed);
            return;
        }

        if (!character.CanInteractWith(Box, checkLinked: false))
        {
            working = null;
            WalkToBox();
            return;
        }

        (character.AIController as HumanAIController)?.FaceTarget(Box);
        if (working != action)
        {
            working = action;
            workTimer = SafetyAndRepair.GetActionDuration(action, character, Box, state);
        }
        workTimer -= deltaTime;
        if (workTimer > 0f) { return; }

        working = null;
        RepairActionResult result = SafetyAndRepair.TryExecuteAction(Box, character, action);
        Services.DebugConsole.NewMessage($"[EngineerExpanded] {character.Name} on #{Box.ID}: {action} {result.Outcome}");
        if (state.BreakerOff || state.HousingOpen) { BotMaintenance.MarkUnfinished(Box, character); }
        if (result.Outcome != ActionOutcome.Success)
        {
            int tries = attempts.GetValueOrDefault(action) + 1;
            attempts[action] = tries;
            // A refusal will not change by trying again; a shock or a cold joint may.
            if (tries >= MaxAttemptsPerAction || result.Outcome is ActionOutcome.NotApplicable or ActionOutcome.MissingToolOrPart)
            {
                skipped.Add(action);
            }
        }
#if SERVER
        Plugin.BroadcastDirtyStates();
#endif
    }

    /// <summary>
    /// The next step, worked out from the state of the box alone, so a bot that was called away, or another
    /// bot, carries on where the work stopped.
    /// </summary>
    private RepairActionKind? NextAction(ElectricalDeviceState state)
    {
        if (NextRepair(state) is RepairActionKind repair)
        {
            if (!state.BreakerOff && !skipped.Contains(RepairActionKind.ToggleBreaker)) { return RepairActionKind.ToggleBreaker; }
            if (!state.HousingOpen)
            {
                return skipped.Contains(RepairActionKind.OpenHousing) ? null : RepairActionKind.OpenHousing;
            }
            return repair;
        }

        if (state.HousingOpen && !skipped.Contains(RepairActionKind.CloseHousing)) { return RepairActionKind.CloseHousing; }

        // Power back on, unless that would blow the fuse on wet internals.
        if (state.BreakerOff && state.Moisture < Balance.WetFuseMoisture && !skipped.Contains(RepairActionKind.ToggleBreaker))
        {
            return RepairActionKind.ToggleBreaker;
        }
        return null;
    }

    private RepairActionKind? NextRepair(ElectricalDeviceState state)
    {
        if (closeUpOnly) { return null; }
        if (state.Moisture >= 0.01f && Can(RepairActionKind.DryMoisture)) { return RepairActionKind.DryMoisture; }
        if ((state.FuseBlown || state.FuseBypassed) && Can(RepairActionKind.ReplaceFuse)) { return RepairActionKind.ReplaceFuse; }
        // Scrubbing wet contacts wastes the Steel Wool: only once the housing is dry.
        if (state.Corrosion >= 0.05f && state.Moisture < Balance.WetCleaningMoisture && Can(RepairActionKind.CleanCorrosion)) { return RepairActionKind.CleanCorrosion; }
        // One turn of the screwdriver takes off 45 to 100 % depending on skill: it goes on until nothing is left.
        if (state.LooseTerminal > 0.001f && Can(RepairActionKind.TightenTerminal)) { return RepairActionKind.TightenTerminal; }
        if (state.CapacitorDamage >= 0.05f && Can(RepairActionKind.ReplaceCapacitor)) { return RepairActionKind.ReplaceCapacitor; }
        if ((state.InsulationDamage >= 0.01f || state.InsulationTaped) && Can(RepairActionKind.RewireInsulation)) { return RepairActionKind.RewireInsulation; }
        return null;
    }

    private bool Can(RepairActionKind action) => !skipped.Contains(action);

    /// <summary>The first tool or part of an action that the bot does not carry.</summary>
    private Identifier MissingItem(RepairActionKind action)
    {
        foreach (Identifier[] alternatives in RequiredItems(action))
        {
            if (SafetyAndRepair.FindInventoryItem(character, alternatives) == null) { return alternatives[0]; }
        }
        return Identifier.Empty;
    }

    private static readonly Identifier[] AnyScrewdriver = { ItemIds.ScrewdriverTag, ItemIds.Screwdriver, ItemIds.VdeScrewdriver };

    private static IEnumerable<Identifier[]> RequiredItems(RepairActionKind action)
    {
        switch (action)
        {
            case RepairActionKind.OpenHousing:
            case RepairActionKind.CloseHousing:
            case RepairActionKind.TightenTerminal:
                yield return AnyScrewdriver;
                break;
            case RepairActionKind.DryMoisture:
                yield return new[] { ItemIds.DryingSpray };
                break;
            case RepairActionKind.CleanCorrosion:
                yield return new[] { ItemIds.SteelWool };
                break;
            case RepairActionKind.ReplaceFuse:
                yield return new[] { ItemIds.Fuse };
                break;
            case RepairActionKind.ReplaceCapacitor:
                yield return new[] { ItemIds.SolderingIron };
                yield return new[] { ItemIds.Capacitor };
                break;
            case RepairActionKind.RewireInsulation:
                yield return AnyScrewdriver;
                yield return new[] { ItemIds.Wire, ItemIds.Copper };
                break;
        }
    }

    private void Fetch(RepairActionKind action, Identifier needed)
    {
        TryAddSubObjective(ref getItem,
            constructor: () => new AIObjectiveGetItem(character, needed, objectiveManager, equip: false)
            {
                SpeakIfFails = false,
                // "wire" also matches the wires that are part of the submarine: only loose ones are spare.
                ItemFilter = static item => item.GetComponent<Wire>() is not { } wire || wire.Connections.All(static c => c == null),
            },
            onCompleted: () => RemoveSubObjective(ref getItem),
            onAbandon: () =>
            {
                RemoveSubObjective(ref getItem);
                skipped.Add(action);
                if (missingPart.IsEmpty) { missingPart = needed; }
            });
    }

    private void WalkToBox()
    {
        TryAddSubObjective(ref goTo,
            constructor: () => new AIObjectiveGoTo(Box, character, objectiveManager)
            {
                TargetName = Box.Name,
                SpeakIfFails = false,
            },
            onCompleted: () => RemoveSubObjective(ref goTo),
            onAbandon: () =>
            {
                RemoveSubObjective(ref goTo);
                Abandon = true;
            });
    }

    private void Finish(ElectricalDeviceState state)
    {
        bool stillFaulty = BotMaintenance.NeedsService(state);
        Services.DebugConsole.NewMessage(
            $"[EngineerExpanded] {character.Name} serviced #{Box.ID} {Box.Name}: {state.Severity}{(stillFaulty ? " (faults left)" : string.Empty)}");

        if (character.IsOnPlayerTeam)
        {
            if (stillFaulty && !missingPart.IsEmpty)
            {
                string partName = (MapEntityPrefab.FindByIdentifier(missingPart) as ItemPrefab)?.Name.Value ?? missingPart.Value;
                character.Speak(Texts.Get("bot_missing_part", "[item]", partName), null, 0f, "bloat_engineerexpanded_missingpart".ToIdentifier(), 30f);
            }
            else if (!stillFaulty)
            {
                character.Speak(TextManager.GetWithVariable("DialogItemRepaired", "[itemname]", Box.Name, FormatCapitals.Yes).Value,
                    null, 0f, "itemrepaired".ToIdentifier(), 10f);
            }
        }

        IsCompleted = true;
        Release(retry: stillFaulty);
    }

    private void Release(bool retry)
    {
        if (released) { return; }
        released = true;
        BotMaintenance.Release(Box, character, retry ? BotMaintenance.RetryDelay : 0f);
    }

    public override void Reset()
    {
        base.Reset();
        goTo = null;
        getItem = null;
        working = null;
    }
}
