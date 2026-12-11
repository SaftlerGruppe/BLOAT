using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.Simulation;

public enum ActionOutcome
{
    Success = 0,
    Shocked = 1,
    ArcFlash = 2,
    WetFuseReblew = 3,
    WetContactsIneffective = 4,
    MissingToolOrPart = 5,
    HousingMustBeOpen = 6,
    HousingMustBeClosed = 7,
    NotApplicable = 8,
    SkillTooLow = 9,
    NotHealthyForTuning = 10,
    OutOfRange = 11,
}

/// <param name="Detail">A text key for <see cref="Texts.Get"/>: the server sends the key, every client shows it in its own language.</param>
public readonly record struct RepairActionResult(
    ActionOutcome Outcome,
    string Detail,
    MultimeterReadings? Readings = null);

/// <summary>
/// Authoritative safety checks, tool/part consumption, skill scaling, and mistake consequences
/// for all electrical maintenance and emergency triage actions.
/// </summary>
public static class SafetyAndRepair
{
    private const float MaxActionRange = 220.0f;

    public static bool IsLive(Item item, ElectricalDeviceState state)
    {
        if (state.BreakerOff || state.FuseBlown || (state.HasControlBoard && state.ControlBoardFried))
        {
            return false;
        }

        if (item.GetComponent<Reactor>() is Reactor reactor)
        {
            return reactor.PowerOn;
        }

        if (item.GetComponent<PowerContainer>() is PowerContainer pc)
        {
            return pc.Charge > 0.1f || pc.Voltage > 0.1f;
        }

        return (item.GetComponent<Powered>()?.Voltage ?? 0f) > 0.1f;
    }

    public static float GetActionDuration(
        RepairActionKind action,
        Character character,
        Item? item = null,
        ElectricalDeviceState? state = null)
    {
        if (action is RepairActionKind.ToggleBreaker or RepairActionKind.ProbeMultimeter)
        {
            return 0f;
        }

        if (state != null && item != null && IsLive(item, state)
            && action is RepairActionKind.CleanCorrosion or RepairActionKind.ReflowSolder or RepairActionKind.ReplaceCapacitor)
        {
            return 0.35f;
        }

        float skill01 = Math.Clamp(character.GetSkillLevel(ItemIds.ElectricalSkill) / 100.0f, 0f, 1f);
        float mult = Math.Clamp(ModSettings.RepairDuration, 0.25f, 3.0f);

        (float low, float high) = action switch
        {
            RepairActionKind.OpenHousing or RepairActionKind.CloseHousing => (3.2f, 1.3f),
            RepairActionKind.ReplaceFuse or RepairActionKind.BypassFuse or RepairActionKind.TapeInsulation => (2.8f, 1.1f),
            RepairActionKind.DryMoisture => (4.8f, 2.2f),
            RepairActionKind.CleanCorrosion or RepairActionKind.TightenTerminal => (6.0f, 2.6f),
            RepairActionKind.ReflowSolder => (5.5f, 2.4f),
            RepairActionKind.ReplaceCapacitor or RepairActionKind.RewireInsulation => (8.0f, 3.6f),
            RepairActionKind.FineTune => (5.0f, 2.5f),
            RepairActionKind.Sabotage => (8.0f, 3.6f),
            _ => (2.5f, 1.2f),
        };

        return MathHelper.Lerp(low, high, skill01) * mult;
    }

    /// <param name="reason">A text key for <see cref="Texts.Get"/>, empty when the action may start.</param>
    public static bool CanStartAction(Item item, Character character, RepairActionKind action, out string reason)
    {
        reason = string.Empty;
        if (item == null || item.Removed || character == null || character.IsDead || character.IsIncapacitated)
        {
            reason = "msg_cannot_act";
            return false;
        }

        if (!ElectricalDeviceRegistry.TryGet(item, out ElectricalDeviceState state))
        {
            reason = "msg_not_managed";
            return false;
        }

        if (Vector2.DistanceSquared(character.WorldPosition, item.WorldPosition) > MaxActionRange * MaxActionRange)
        {
            reason = "msg_move_closer";
            return false;
        }

        if (action == RepairActionKind.ToggleBreaker)
        {
            return true;
        }

        if (action == RepairActionKind.OpenHousing)
        {
            if (state.HousingOpen) { reason = "msg_already_open"; return false; }
            if (!TryFindScrewdriver(character, out _, out _)) { reason = "msg_requires_screwdriver"; return false; }
            return true;
        }

        if (action == RepairActionKind.CloseHousing)
        {
            if (!state.HousingOpen) { reason = "msg_already_sealed"; return false; }
            if (!TryFindScrewdriver(character, out _, out _)) { reason = "msg_requires_screwdriver"; return false; }
            return true;
        }

        if (!state.HousingOpen)
        {
            reason = "msg_cover_sealed";
            return false;
        }

        switch (action)
        {
            case RepairActionKind.ProbeMultimeter:
                if (FindInventoryItem(character, ItemIds.Multimeter) == null) { reason = "msg_requires_multimeter"; return false; }
                return true;
            case RepairActionKind.DryMoisture:
                if (FindInventoryItem(character, ItemIds.DryingSpray) == null) { reason = "msg_requires_spray"; return false; }
                if (!NeedsDrying(state)) { reason = NothingToDry; return false; }
                return true;
            case RepairActionKind.CleanCorrosion:
                if (FindInventoryItem(character, ItemIds.SteelWool) == null) { reason = "msg_requires_steelwool"; return false; }
                return true;
            case RepairActionKind.ReplaceFuse:
                if (FindInventoryItem(character, ItemIds.Fuse) == null) { reason = "msg_requires_fuse"; return false; }
                if (!NeedsFuse(state)) { reason = FuseIntact; return false; }
                return true;
            case RepairActionKind.BypassFuse:
            case RepairActionKind.RewireInsulation:
                if (action == RepairActionKind.RewireInsulation && !TryFindScrewdriver(character, out _, out _))
                {
                    reason = "msg_requires_screwdriver";
                    return false;
                }
                if (FindInventoryItem(character, ItemIds.Wire, ItemIds.Copper) == null) { reason = "msg_requires_wire"; return false; }
                if (action == RepairActionKind.BypassFuse && !state.FuseBlown) { reason = NoBlownFuse; return false; }
                if (action == RepairActionKind.RewireInsulation && !NeedsRewiring(state)) { reason = WiringSound; return false; }
                return true;
            case RepairActionKind.TightenTerminal:
                if (!TryFindScrewdriver(character, out _, out _)) { reason = "msg_requires_screwdriver"; return false; }
                return true;
            case RepairActionKind.ReflowSolder:
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null) { reason = "msg_requires_solderingiron"; return false; }
                return true;
            case RepairActionKind.ReplaceCapacitor:
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null) { reason = "msg_requires_solderingiron"; return false; }
                if (FindInventoryItem(character, ItemIds.Capacitor) == null) { reason = "msg_requires_capacitor"; return false; }
                return true;
            case RepairActionKind.TapeInsulation:
                if (FindInventoryItem(character, ItemIds.ElectricalTape) == null) { reason = "msg_requires_tape"; return false; }
                if (!NeedsTape(state)) { reason = state.InsulationTaped ? AlreadyTaped : WiringSound; return false; }
                return true;
            case RepairActionKind.FineTune:
                if (!state.IsHealthyForTuning) { reason = "msg_tuning_needs_healthy"; return false; }
                if (!TryFindScrewdriver(character, out _, out _) || FindInventoryItem(character, ItemIds.Multimeter) == null)
                {
                    reason = "msg_tuning_needs_tools";
                    return false;
                }
                bool hasTalent = character.GetStatValue(StatTypes.MaxRepairConditionMultiplierElectrical) > 0f;
                if (character.GetSkillLevel(ItemIds.ElectricalSkill) < Balance.FineTuneSkill && !hasTalent)
                {
                    reason = "msg_tuning_needs_skill";
                    return false;
                }
                return true;
            case RepairActionKind.Sabotage:
                if (!character.IsTraitor) { reason = "msg_not_traitor"; return false; }
                if (!TryFindScrewdriver(character, out _, out _)) { reason = "msg_requires_screwdriver"; return false; }
                if (IsSabotaged(state)) { reason = "msg_already_sabotaged"; return false; }
                return true;
            default:
                return false;
        }
    }

    public static RepairActionResult TryExecuteAction(
        Item item,
        Character character,
        RepairActionKind action,
        bool skipRangeCheck = false)
    {
        if (item == null || item.Removed || character == null || character.IsDead || character.IsIncapacitated)
        {
            return new RepairActionResult(ActionOutcome.NotApplicable, "msg_cannot_act");
        }

        if (!ElectricalDeviceRegistry.TryGet(item, out ElectricalDeviceState state))
        {
            return new RepairActionResult(ActionOutcome.NotApplicable, "msg_not_managed");
        }

        if (!skipRangeCheck && Vector2.DistanceSquared(character.WorldPosition, item.WorldPosition) > MaxActionRange * MaxActionRange)
        {
            return new RepairActionResult(ActionOutcome.OutOfRange, "msg_move_closer");
        }

        float skill = character.GetSkillLevel(ItemIds.ElectricalSkill);
        float skill01 = Math.Clamp(skill / 100.0f, 0f, 1f);
        bool live = IsLive(item, state);

        switch (action)
        {
            case RepairActionKind.ToggleBreaker:
                state.BreakerOff = !state.BreakerOff;
                state.MarkDirty();
                if (!state.BreakerOff && state.Moisture >= Balance.WetFuseMoisture)
                {
                    if (!state.FuseBlown && !state.FuseBypassed)
                    {
                        state.FuseBlown = true;
                        state.MarkDirty();
                        Plugin.EmitElectricalEffect(item, character, ElectricalEffectKind.WetShort);
                        return new RepairActionResult(ActionOutcome.WetFuseReblew, "msg_breaker_wet_fuse_blew");
                    }
                    if (state.FuseBypassed)
                    {
                        state.InsulationDamage = Math.Min(1f, state.InsulationDamage + 0.35f);
                        state.TemperatureCelsius = Math.Min(130f, state.TemperatureCelsius + 40f);
                        if (!item.InWater && item.CurrentHull != null)
                        {
                            new FireSource(item.WorldPosition);
                        }
                        state.MarkDirty();
                        Plugin.EmitElectricalEffect(item, character, ElectricalEffectKind.WetShort);
                        return new RepairActionResult(ActionOutcome.WetFuseReblew, "msg_breaker_wet_bypass");
                    }
                }
                return new RepairActionResult(ActionOutcome.Success, state.BreakerOff ? "msg_breaker_off" : "msg_breaker_on");

            case RepairActionKind.OpenHousing:
            {
                if (state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.Success, "msg_already_open");
                }
                if (!TryFindScrewdriver(character, out Item? driver, out bool isVde))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_screwdriver");
                }
                state.HousingOpen = true;
                state.MarkDirty();
                if (live && MaybeShockOnLiveWork(character, item, isVde, skill01, state.Archetype))
                {
                    return new RepairActionResult(ActionOutcome.Shocked, "msg_opened_shocked");
                }
                return new RepairActionResult(ActionOutcome.Success, "msg_opened");
            }

            case RepairActionKind.CloseHousing:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.Success, "msg_already_sealed");
                }
                if (!TryFindScrewdriver(character, out _, out _))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_screwdriver");
                }
                state.HousingOpen = false;
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_closed");
            }

            case RepairActionKind.ProbeMultimeter:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                if (FindInventoryItem(character, ItemIds.Multimeter) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_multimeter");
                }
                float liveVoltage = live ? (item.GetComponent<Powered>()?.Voltage ?? 1.0f) : 0f;
                MultimeterReadings readings = state.ComputeReadings(skill01, liveVoltage);
                return new RepairActionResult(ActionOutcome.Success, "msg_probed", readings);
            }

            case RepairActionKind.DryMoisture:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                Item? spray = FindInventoryItem(character, ItemIds.DryingSpray);
                if (spray == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_spray");
                }
                if (!NeedsDrying(state))
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, NothingToDry);
                }
                state.Moisture = 0f;
                state.MoistureStress = 0f;
                ConsumeUse(spray, Balance.SprayUseCost);
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_dried");
            }

            case RepairActionKind.CleanCorrosion:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                Item? wool = FindInventoryItem(character, ItemIds.SteelWool);
                if (wool == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_steelwool");
                }
                ConsumeUse(wool, Balance.SteelWoolUseCost);

                if (live)
                {
                    ApplyShock(character, baseBurn: 14.0f, baseStun: 2.0f, sourceItem: item, knockbackStrength: 1.0f);
                    if (!state.FuseBlown && !state.FuseBypassed)
                    {
                        state.FuseBlown = true;
                    }
                    state.MarkDirty();
                    return new RepairActionResult(ActionOutcome.Shocked, "msg_steelwool_live");
                }

                if (state.Moisture >= Balance.WetCleaningMoisture)
                {
                    state.Corrosion = Math.Max(0f, state.Corrosion - Balance.WetCleaningEffect);
                    state.MarkDirty();
                    return new RepairActionResult(ActionOutcome.WetContactsIneffective, "msg_clean_wet");
                }

                state.Corrosion = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_cleaned");
            }

            case RepairActionKind.ReplaceFuse:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                Item? fuse = FindInventoryItem(character, ItemIds.Fuse);
                if (fuse == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_fuse");
                }
                if (!NeedsFuse(state))
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, FuseIntact);
                }
                ConsumeSingle(fuse);
                state.FuseBlown = false;
                state.FuseBypassed = false;
                state.OverloadStress = 0f;

                // Decided by the breaker like closing it on wet internals: a box whose fuse was out is cut off
                // from the grid and reads 0 V, so it never counts as live at this moment.
                if (!state.BreakerOff && state.Moisture >= Balance.WetFuseMoisture)
                {
                    state.FuseBlown = true;
                    state.MarkDirty();
                    Plugin.EmitElectricalEffect(item, character, ElectricalEffectKind.WetShort);
                    return new RepairActionResult(ActionOutcome.WetFuseReblew, "msg_fuse_wet_blew");
                }

                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_fuse_replaced");
            }

            case RepairActionKind.BypassFuse:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                Item? wire = FindInventoryItem(character, ItemIds.Wire, ItemIds.Copper);
                if (wire == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_wire");
                }
                if (!state.FuseBlown)
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, NoBlownFuse);
                }
                ConsumeSingle(wire);
                state.FuseBlown = false;
                state.FuseBypassed = true;
                state.OverloadStress = 0f;
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_fuse_bypassed");
            }

            case RepairActionKind.TightenTerminal:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                if (!TryFindScrewdriver(character, out _, out bool isVde))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_screwdriver");
                }
                if (live && MaybeShockOnLiveWork(character, item, isVde, skill01, state.Archetype))
                {
                    return new RepairActionResult(ActionOutcome.Shocked, "msg_tighten_shocked");
                }

                float reduction = Balance.TightenMinEffect + skill01 * (1.0f - Balance.TightenMinEffect);
                state.LooseTerminal = Math.Max(0f, state.LooseTerminal - reduction);
                state.ImpactStress = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, state.LooseTerminal > 0.05f
                    ? "msg_tightened_partly"
                    : "msg_tightened");
            }

            case RepairActionKind.ReflowSolder:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_solderingiron");
                }
                if (live)
                {
                    TriggerArcFlash(character, item, state);
                    return new RepairActionResult(ActionOutcome.ArcFlash, "msg_solder_arcflash");
                }

                // Cold solder risk at low Electrical skill
                if (skill < Balance.ColdSolderSkill && Rand.Range(0f, 1f) < ((Balance.ColdSolderSkill - skill) / Balance.ColdSolderSkill) * 0.30f)
                {
                    state.LooseTerminal = Math.Max(0.25f, state.LooseTerminal * 0.5f);
                    Limb? hand = character.AnimController?.GetLimb(LimbType.RightHand) ?? character.AnimController?.MainLimb;
                    if (hand != null && AfflictionPrefab.Prefabs.TryGet(ItemIds.BurnAffliction, out AfflictionPrefab? bp))
                    {
                        character.CharacterHealth?.ApplyAffliction(hand, bp.Instantiate(4.0f));
                    }
                    AwardElectricalXp(character, 0.35f);
                    state.MarkDirty();
                    return new RepairActionResult(ActionOutcome.Success, "msg_solder_cold");
                }

                state.LooseTerminal = 0f;
                state.ImpactStress = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_soldered");
            }

            case RepairActionKind.ReplaceCapacitor:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_solderingiron");
                }
                Item? cap = FindInventoryItem(character, ItemIds.Capacitor);
                if (cap == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_capacitor");
                }
                if (live)
                {
                    TriggerArcFlash(character, item, state);
                    return new RepairActionResult(ActionOutcome.ArcFlash, "msg_capacitor_arcflash");
                }

                ConsumeSingle(cap);
                state.CapacitorDamage = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_capacitor_replaced");
            }

            case RepairActionKind.RewireInsulation:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                if (!TryFindScrewdriver(character, out _, out bool isVde))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_screwdriver");
                }
                Item? wire = FindInventoryItem(character, ItemIds.Wire, ItemIds.Copper);
                if (wire == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_wire");
                }
                if (!NeedsRewiring(state))
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, WiringSound);
                }
                if (live && MaybeShockOnLiveWork(character, item, isVde, skill01, state.Archetype))
                {
                    return new RepairActionResult(ActionOutcome.Shocked, "msg_rewire_shocked");
                }

                ConsumeSingle(wire);
                state.InsulationDamage = 0f;
                state.InsulationTaped = false;
                state.FireHeatTimer = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_rewired");
            }

            case RepairActionKind.TapeInsulation:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                Item? tape = FindInventoryItem(character, ItemIds.ElectricalTape);
                if (tape == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_tape");
                }
                if (!NeedsTape(state))
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, state.InsulationTaped ? AlreadyTaped : WiringSound);
                }
                ConsumeUse(tape, Balance.TapeUseCost);
                state.InsulationTaped = true;
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_taped");
            }

            case RepairActionKind.ReplaceControlBoard:
            {
                if (!state.HasControlBoard)
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, "msg_no_control_board");
                }
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_solderingiron");
                }
                Item? fpga = FindInventoryItem(character, ItemIds.FpgaCircuit);
                if (fpga == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_fpga");
                }
                ConsumeSingle(fpga);
                if (live)
                {
                    TriggerArcFlash(character, item, state);
                    return new RepairActionResult(ActionOutcome.ArcFlash, "msg_board_arcflash");
                }

                state.ControlBoardFried = false;
                state.EmpStress = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_board_replaced");
            }

            case RepairActionKind.FineTune:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                if (!state.IsHealthyForTuning)
                {
                    return new RepairActionResult(ActionOutcome.NotHealthyForTuning, "msg_tuning_needs_healthy");
                }
                if (!TryFindScrewdriver(character, out _, out _) || FindInventoryItem(character, ItemIds.Multimeter) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_tuning_needs_tools");
                }
                bool hasTalent = character.GetStatValue(StatTypes.MaxRepairConditionMultiplierElectrical) > 0f;
                if (skill < Balance.FineTuneSkill && !hasTalent)
                {
                    return new RepairActionResult(ActionOutcome.SkillTooLow, "msg_tuning_needs_skill");
                }

                state.FineTunedBonus = 1.0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_tuned");
            }

            case RepairActionKind.Sabotage:
            {
                // Checked here and not only in the interface: the server runs whatever action a client asks for.
                if (!character.IsTraitor)
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, "msg_not_traitor");
                }
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "msg_open_first");
                }
                if (!TryFindScrewdriver(character, out _, out bool isVde))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "msg_requires_screwdriver");
                }
                if (IsSabotaged(state))
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, "msg_already_sabotaged");
                }
                if (live && MaybeShockOnLiveWork(character, item, isVde, skill01, state.Archetype))
                {
                    return new RepairActionResult(ActionOutcome.Shocked, "msg_sabotage_shocked");
                }

                // Nothing breaks on the spot: the box starts cutting out and runs hot, and looks worn rather
                // than tampered with. Both faults are repaired the usual way.
                state.LooseTerminal = Math.Max(state.LooseTerminal, Balance.SabotageLooseTerminal);
                state.InsulationDamage = Math.Max(state.InsulationDamage, Balance.SabotageInsulationDamage);
                state.FineTunedBonus = 0f;
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "msg_sabotaged");
            }

            default:
                return new RepairActionResult(ActionOutcome.NotApplicable, "msg_cannot_act");
        }
    }

    private static bool IsSabotaged(ElectricalDeviceState state) =>
        state.LooseTerminal >= Balance.SabotageLooseTerminal && state.InsulationDamage >= Balance.SabotageInsulationDamage;

    // A repair with nothing to repair is refused before it uses up a part. Only for faults that are plain to
    // see in the open housing: swapping a capacitor or scrubbing contacts on a guess still costs the part.
    private const string NothingToDry = "msg_nothing_to_dry";
    private const string FuseIntact = "msg_fuse_intact";
    private const string NoBlownFuse = "msg_no_blown_fuse";
    private const string WiringSound = "msg_wiring_sound";
    private const string AlreadyTaped = "msg_already_taped";

    private static bool NeedsDrying(ElectricalDeviceState state) => state.Moisture >= 0.01f;

    /// <summary>A fuse goes into a blown slot or replaces a wire bridge.</summary>
    private static bool NeedsFuse(ElectricalDeviceState state) => state.FuseBlown || state.FuseBypassed;

    private static bool NeedsRewiring(ElectricalDeviceState state) => state.InsulationDamage >= 0.01f || state.InsulationTaped;

    private static bool NeedsTape(ElectricalDeviceState state) => state.InsulationDamage >= 0.05f && !state.InsulationTaped;

    private static bool MaybeShockOnLiveWork(Character character, Item item, bool usingVde, float skill01, DeviceArchetype archetype)
    {
        float protection = CalculateLiveShockProtection(character, item, usingVde, skill01);
        float baseRisk = archetype == DeviceArchetype.PowerGeneration ? 0.75f : Balance.LiveShockChance;
        if (character.InWater || item.InWater)
        {
            baseRisk = Balance.LiveShockChanceWet;
        }

        float shockChance = Math.Clamp(baseRisk * (1.0f - protection), 0.02f, 0.95f);
        if (Rand.Range(0f, 1f) < shockChance)
        {
            float baseBurn = archetype == DeviceArchetype.PowerGeneration ? 18.0f : 10.0f;
            ApplyShock(character, baseBurn, baseStun: 1.5f, sourceItem: item, knockbackStrength: 0.95f);
            return true;
        }
        return false;
    }

    private static float CalculateLiveShockProtection(Character character, Item item, bool usingVde, float skill01)
    {
        float protection = 0f;
        if (usingVde) { protection += Balance.VdeProtection; }
        protection += skill01 * Balance.SkillProtection;

        if (character.Inventory != null)
        {
            Item? inner = character.Inventory.GetItemInLimbSlot(InvSlotType.InnerClothes);
            Item? outer = character.Inventory.GetItemInLimbSlot(InvSlotType.OuterClothes);
            protection += GetClothingInsulation(inner) + GetClothingInsulation(outer);
        }

        protection = Math.Clamp(protection, 0f, 0.92f);
        if (character.InWater || item.InWater)
        {
            protection *= 0.25f;
        }
        return protection;
    }

    private static float GetClothingInsulation(Item? garment)
    {
        if (garment == null || garment.Removed) { return 0f; }
        string id = garment.Prefab.Identifier.Value;
        if (id.Contains("pucs", StringComparison.OrdinalIgnoreCase) || id.Contains("hazmat", StringComparison.OrdinalIgnoreCase))
        {
            return Balance.SuitProtection;
        }
        if (id.Contains("engineer", StringComparison.OrdinalIgnoreCase) || id.Contains("safetyharness", StringComparison.OrdinalIgnoreCase))
        {
            return Balance.WorkwearProtection;
        }
        return 0f;
    }

    private static void TriggerArcFlash(Character character, Item item, ElectricalDeviceState state)
    {
        ApplyShock(character, baseBurn: 24.0f, baseStun: 3.0f, sourceItem: item, knockbackStrength: 1.35f, isArcFlash: true);
        if (!state.FuseBlown && !state.FuseBypassed)
        {
            state.FuseBlown = true;
        }
        state.CapacitorDamage = Math.Min(1f, state.CapacitorDamage + Balance.ArcFlashCapacitorDamage);
        state.MarkDirty();
    }

    public static void ApplyShock(
        Character character,
        float baseBurn,
        float baseStun,
        Item? sourceItem = null,
        float knockbackStrength = 1.0f,
        bool isArcFlash = false)
    {
        float mult = Math.Max(0f, ModSettings.ShockDamage) * (character.InWater ? 1.6f : 1.0f);
        if (mult > 0f)
        {
            Limb? limb = character.AnimController?.MainLimb ?? character.AnimController?.Limbs.FirstOrDefault();
            if (limb != null && AfflictionPrefab.Prefabs.TryGet(ItemIds.BurnAffliction, out AfflictionPrefab? burnPrefab))
            {
                character.CharacterHealth?.ApplyAffliction(limb, burnPrefab.Instantiate(baseBurn * mult));
            }
            if (limb != null && AfflictionPrefab.Prefabs.TryGet(ItemIds.ElectricShockAffliction, out AfflictionPrefab? shockPrefab))
            {
                character.CharacterHealth?.ApplyAffliction(limb, shockPrefab.Instantiate((isArcFlash ? 65.0f : 42.0f) * mult));
            }

            character.SetStun(baseStun * mult);
        }

        // Physical knockback launching the engineer backward across the room
        if (character.AnimController != null)
        {
            Vector2 pushDir = sourceItem != null
                ? (character.WorldPosition - sourceItem.WorldPosition)
                : Vector2.Zero;

            if (pushDir.LengthSquared() < 4.0f)
            {
                pushDir = new Vector2(character.AnimController.Dir > 0 ? -1.0f : 1.0f, 0.35f);
            }
            else
            {
                pushDir.Normalize();
                pushDir.Y = Math.Max(pushDir.Y, 0.32f);
                pushDir.Normalize();
            }

            float impulseMag = (isArcFlash ? 24.0f : 16.0f) * knockbackStrength * (character.InWater ? 1.25f : 1.0f);
            Vector2 impulse = pushDir * impulseMag;

            character.AnimController.Collider?.ApplyLinearImpulse(impulse * 1.4f, maxVelocity: 15.0f);
            character.AnimController.MainLimb?.body?.ApplyLinearImpulse(impulse, maxVelocity: 15.0f);

            foreach (Limb bodyLimb in character.AnimController.Limbs)
            {
                if (bodyLimb?.body == null || bodyLimb.Removed || bodyLimb == character.AnimController.MainLimb) { continue; }
                bodyLimb.body.ApplyLinearImpulse(impulse * 0.25f, maxVelocity: 15.0f);
            }
        }

        Plugin.EmitElectricalEffect(sourceItem, character, isArcFlash ? ElectricalEffectKind.ArcFlash : ElectricalEffectKind.Shock);
    }

    internal static bool TryFindScrewdriver(Character character, out Item? screwdriver, out bool isVde)
    {
        Item? vde = FindInventoryItem(character, ItemIds.VdeScrewdriver);
        if (vde != null)
        {
            screwdriver = vde;
            isVde = true;
            return true;
        }

        Item? plain = FindInventoryItem(character, ItemIds.Screwdriver, ItemIds.ScrewdriverTag);
        if (plain != null)
        {
            screwdriver = plain;
            isVde = false;
            return true;
        }

        screwdriver = null;
        isVde = false;
        return false;
    }

    internal static Item? FindInventoryItem(Character character, params Identifier[] idsOrTags)
    {
        foreach (Item held in character.HeldItems)
        {
            if (MatchesAny(held, idsOrTags)) { return held; }
        }

        if (character.Inventory != null)
        {
            // Also what is inside a toolbelt or a toolbox the character carries.
            foreach (Item invItem in character.Inventory.FindAllItems(recursive: true))
            {
                if (MatchesAny(invItem, idsOrTags)) { return invItem; }
            }
        }

        return null;
    }

    private static bool MatchesAny(Item item, Identifier[] idsOrTags)
    {
        if (item == null || item.Removed || item.Condition <= 0f) { return false; }
        foreach (Identifier key in idsOrTags)
        {
            if (item.Prefab.Identifier == key || item.HasTag(key))
            {
                return true;
            }
        }
        return false;
    }

    private static void ConsumeUse(Item item, float conditionCost)
    {
        item.Condition -= conditionCost;
        if (item.Condition <= 0.01f)
        {
            ConsumeSingle(item);
        }
    }

    private static void ConsumeSingle(Item item)
    {
        if (Entity.Spawner != null)
        {
            Entity.Spawner.AddItemToRemoveQueue(item);
        }
        else
        {
            item.Remove();
        }
    }

    private static void AwardElectricalXp(Character character, float amount = 0.65f)
    {
        character.Info?.ApplySkillGain(ItemIds.ElectricalSkill, amount);
    }
}
