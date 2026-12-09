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
            _ => (2.5f, 1.2f),
        };

        return MathHelper.Lerp(low, high, skill01) * mult;
    }

    public static bool CanStartAction(Item item, Character character, RepairActionKind action, out string reason)
    {
        reason = string.Empty;
        if (item == null || item.Removed || character == null || character.IsDead || character.IsIncapacitated)
        {
            reason = "Cannot perform action right now.";
            return false;
        }

        if (!ElectricalDeviceRegistry.TryGet(item, out ElectricalDeviceState state))
        {
            reason = "Not an electrical device.";
            return false;
        }

        if (Vector2.DistanceSquared(character.WorldPosition, item.WorldPosition) > MaxActionRange * MaxActionRange)
        {
            reason = "Move closer.";
            return false;
        }

        if (action == RepairActionKind.ToggleBreaker)
        {
            return true;
        }

        if (action == RepairActionKind.OpenHousing)
        {
            if (state.HousingOpen) { reason = "Already open."; return false; }
            if (!TryFindScrewdriver(character, out _, out _)) { reason = "Requires a Screwdriver."; return false; }
            return true;
        }

        if (action == RepairActionKind.CloseHousing)
        {
            if (!state.HousingOpen) { reason = "Already sealed."; return false; }
            if (!TryFindScrewdriver(character, out _, out _)) { reason = "Requires a Screwdriver."; return false; }
            return true;
        }

        if (!state.HousingOpen)
        {
            reason = "Cover is sealed.";
            return false;
        }

        switch (action)
        {
            case RepairActionKind.ProbeMultimeter:
                if (FindInventoryItem(character, ItemIds.Multimeter) == null) { reason = "Requires a Multimeter."; return false; }
                return true;
            case RepairActionKind.DryMoisture:
                if (FindInventoryItem(character, ItemIds.DryingSpray) == null) { reason = "Requires Compressed Air Spray."; return false; }
                if (!NeedsDrying(state)) { reason = NothingToDry; return false; }
                return true;
            case RepairActionKind.CleanCorrosion:
                if (FindInventoryItem(character, ItemIds.SteelWool) == null) { reason = "Requires Steel Wool."; return false; }
                return true;
            case RepairActionKind.ReplaceFuse:
                if (FindInventoryItem(character, ItemIds.Fuse) == null) { reason = "Requires an Electrical Fuse."; return false; }
                if (!NeedsFuse(state)) { reason = FuseIntact; return false; }
                return true;
            case RepairActionKind.BypassFuse:
            case RepairActionKind.RewireInsulation:
                if (action == RepairActionKind.RewireInsulation && !TryFindScrewdriver(character, out _, out _))
                {
                    reason = "Requires a Screwdriver.";
                    return false;
                }
                if (FindInventoryItem(character, ItemIds.Wire, ItemIds.Copper) == null) { reason = "Requires Copper Wire or Wire."; return false; }
                if (action == RepairActionKind.BypassFuse && !state.FuseBlown) { reason = NoBlownFuse; return false; }
                if (action == RepairActionKind.RewireInsulation && !NeedsRewiring(state)) { reason = WiringSound; return false; }
                return true;
            case RepairActionKind.TightenTerminal:
                if (!TryFindScrewdriver(character, out _, out _)) { reason = "Requires a Screwdriver."; return false; }
                return true;
            case RepairActionKind.ReflowSolder:
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null) { reason = "Requires a Soldering Iron."; return false; }
                return true;
            case RepairActionKind.ReplaceCapacitor:
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null) { reason = "Requires a Soldering Iron."; return false; }
                if (FindInventoryItem(character, ItemIds.Capacitor) == null) { reason = "Requires a Capacitor."; return false; }
                return true;
            case RepairActionKind.TapeInsulation:
                if (FindInventoryItem(character, ItemIds.ElectricalTape) == null) { reason = "Requires Electrical Tape."; return false; }
                if (!NeedsTape(state)) { reason = state.InsulationTaped ? AlreadyTaped : WiringSound; return false; }
                return true;
            case RepairActionKind.FineTune:
                if (!state.IsHealthyForTuning) { reason = "Repair all faults first."; return false; }
                if (!TryFindScrewdriver(character, out _, out _) || FindInventoryItem(character, ItemIds.Multimeter) == null)
                {
                    reason = "Requires Screwdriver & Multimeter.";
                    return false;
                }
                bool hasTalent = character.GetStatValue(StatTypes.MaxRepairConditionMultiplierElectrical) > 0f;
                if (character.GetSkillLevel(ItemIds.ElectricalSkill) < 65.0f && !hasTalent)
                {
                    reason = "Requires Electrical skill 65+.";
                    return false;
                }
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
            return new RepairActionResult(ActionOutcome.NotApplicable, "Invalid target or operator.");
        }

        if (!ElectricalDeviceRegistry.TryGet(item, out ElectricalDeviceState state))
        {
            return new RepairActionResult(ActionOutcome.NotApplicable, "Device is not electrically managed.");
        }

        if (!skipRangeCheck && Vector2.DistanceSquared(character.WorldPosition, item.WorldPosition) > MaxActionRange * MaxActionRange)
        {
            return new RepairActionResult(ActionOutcome.OutOfRange, "Move closer to service this device.");
        }

        float skill = character.GetSkillLevel(ItemIds.ElectricalSkill);
        float skill01 = Math.Clamp(skill / 100.0f, 0f, 1f);
        bool live = IsLive(item, state);

        switch (action)
        {
            case RepairActionKind.ToggleBreaker:
                state.BreakerOff = !state.BreakerOff;
                state.MarkDirty();
                if (!state.BreakerOff && state.Moisture >= 0.25f)
                {
                    if (!state.FuseBlown && !state.FuseBypassed)
                    {
                        state.FuseBlown = true;
                        state.MarkDirty();
                        Plugin.EmitElectricalEffect(item, character, ElectricalEffectKind.WetShort);
                        return new RepairActionResult(ActionOutcome.WetFuseReblew, "Breaker closed on wet internals — fuse blew immediately!");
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
                        return new RepairActionResult(ActionOutcome.WetFuseReblew, "Wet short on bypassed fuse damaged wiring!");
                    }
                }
                return new RepairActionResult(ActionOutcome.Success, state.BreakerOff ? "Local breaker switched OFF (isolated)." : "Local breaker switched ON.");

            case RepairActionKind.OpenHousing:
            {
                if (state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.Success, "Housing is already open.");
                }
                if (!TryFindScrewdriver(character, out Item? driver, out bool isVde))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a Screwdriver or Insulated Screwdriver.");
                }
                state.HousingOpen = true;
                state.MarkDirty();
                if (live && MaybeShockOnLiveWork(character, item, isVde, skill01, state.Archetype))
                {
                    return new RepairActionResult(ActionOutcome.Shocked, "Housing opened, but live voltage shocked you!");
                }
                return new RepairActionResult(ActionOutcome.Success, "Housing opened.");
            }

            case RepairActionKind.CloseHousing:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.Success, "Housing is already closed.");
                }
                if (!TryFindScrewdriver(character, out _, out _))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a Screwdriver or Insulated Screwdriver.");
                }
                state.HousingOpen = false;
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Housing secured and sealed.");
            }

            case RepairActionKind.ProbeMultimeter:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing before probing.");
                }
                if (FindInventoryItem(character, ItemIds.Multimeter) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a Multimeter.");
                }
                float liveVoltage = live ? (item.GetComponent<Powered>()?.Voltage ?? 1.0f) : 0f;
                MultimeterReadings readings = state.ComputeReadings(skill01, liveVoltage);
                return new RepairActionResult(ActionOutcome.Success, "Multimeter readings updated.", readings);
            }

            case RepairActionKind.DryMoisture:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                Item? spray = FindInventoryItem(character, ItemIds.DryingSpray);
                if (spray == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires Compressed Air Spray.");
                }
                if (!NeedsDrying(state))
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, NothingToDry);
                }
                state.Moisture = 0f;
                state.MoistureStress = 0f;
                ConsumeUse(spray, 20.0f);
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Internal moisture cleared.");
            }

            case RepairActionKind.CleanCorrosion:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                Item? wool = FindInventoryItem(character, ItemIds.SteelWool);
                if (wool == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires Steel Wool.");
                }
                ConsumeUse(wool, 20.0f);

                if (live)
                {
                    ApplyShock(character, baseBurn: 14.0f, baseStun: 2.0f, sourceItem: item, knockbackStrength: 1.0f);
                    if (!state.FuseBlown && !state.FuseBypassed)
                    {
                        state.FuseBlown = true;
                    }
                    state.MarkDirty();
                    return new RepairActionResult(ActionOutcome.Shocked, "Steel wool shorted live contacts!");
                }

                if (state.Moisture >= 0.20f)
                {
                    state.Corrosion = Math.Max(0f, state.Corrosion - 0.12f);
                    state.MarkDirty();
                    return new RepairActionResult(ActionOutcome.WetContactsIneffective, "Contacts are still wet — dry the housing first or corrosion returns.");
                }

                state.Corrosion = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Contacts scrubbed clean.");
            }

            case RepairActionKind.ReplaceFuse:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                Item? fuse = FindInventoryItem(character, ItemIds.Fuse);
                if (fuse == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires an Electrical Fuse.");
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
                if (!state.BreakerOff && state.Moisture >= 0.25f)
                {
                    state.FuseBlown = true;
                    state.MarkDirty();
                    Plugin.EmitElectricalEffect(item, character, ElectricalEffectKind.WetShort);
                    return new RepairActionResult(ActionOutcome.WetFuseReblew, "Inserted fuse into wet live circuit — blew immediately!");
                }

                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "New fuse installed.");
            }

            case RepairActionKind.BypassFuse:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                Item? wire = FindInventoryItem(character, ItemIds.Wire, ItemIds.Copper);
                if (wire == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires Copper Wire or Wire.");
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
                return new RepairActionResult(ActionOutcome.Success, "Fuse bypassed (PROVISIONAL — no surge protection!).");
            }

            case RepairActionKind.TightenTerminal:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                if (!TryFindScrewdriver(character, out _, out bool isVde))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a Screwdriver or Insulated Screwdriver.");
                }
                if (live && MaybeShockOnLiveWork(character, item, isVde, skill01, state.Archetype))
                {
                    return new RepairActionResult(ActionOutcome.Shocked, "Shocked while tightening live terminals!");
                }

                float reduction = 0.45f + skill01 * 0.55f;
                state.LooseTerminal = Math.Max(0f, state.LooseTerminal - reduction);
                state.ImpactStress = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, state.LooseTerminal > 0.05f
                    ? "Terminal tightened, but solder joint still needs reflowing."
                    : "Terminals tightened.");
            }

            case RepairActionKind.ReflowSolder:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a Soldering Iron.");
                }
                if (live)
                {
                    TriggerArcFlash(character, item, state);
                    return new RepairActionResult(ActionOutcome.ArcFlash, "Arc flash! Soldering a live circuit caused burns and component damage.");
                }

                // Cold solder risk at low Electrical skill (< 35)
                if (skill < 35.0f && Rand.Range(0f, 1f) < ((35.0f - skill) / 35.0f) * 0.30f)
                {
                    state.LooseTerminal = Math.Max(0.25f, state.LooseTerminal * 0.5f);
                    Limb? hand = character.AnimController?.GetLimb(LimbType.RightHand) ?? character.AnimController?.MainLimb;
                    if (hand != null && AfflictionPrefab.Prefabs.TryGet(ItemIds.BurnAffliction, out AfflictionPrefab? bp))
                    {
                        character.CharacterHealth?.ApplyAffliction(hand, bp.Instantiate(4.0f));
                    }
                    AwardElectricalXp(character, 0.35f);
                    state.MarkDirty();
                    return new RepairActionResult(ActionOutcome.Success, "Cold solder joint — needs reflow.");
                }

                state.LooseTerminal = 0f;
                state.ImpactStress = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Solder joints reflowed cleanly.");
            }

            case RepairActionKind.ReplaceCapacitor:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a Soldering Iron.");
                }
                Item? cap = FindInventoryItem(character, ItemIds.Capacitor);
                if (cap == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a replacement Capacitor.");
                }
                if (live)
                {
                    TriggerArcFlash(character, item, state);
                    return new RepairActionResult(ActionOutcome.ArcFlash, "Arc flash! Isolate the breaker before soldering a capacitor.");
                }

                ConsumeSingle(cap);
                state.CapacitorDamage = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Capacitor desoldered and replaced.");
            }

            case RepairActionKind.RewireInsulation:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                if (!TryFindScrewdriver(character, out _, out bool isVde))
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a Screwdriver.");
                }
                Item? wire = FindInventoryItem(character, ItemIds.Wire, ItemIds.Copper);
                if (wire == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires Copper Wire or Wire.");
                }
                if (!NeedsRewiring(state))
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, WiringSound);
                }
                if (live && MaybeShockOnLiveWork(character, item, isVde, skill01, state.Archetype))
                {
                    return new RepairActionResult(ActionOutcome.Shocked, "Shocked while stripping live wiring!");
                }

                ConsumeSingle(wire);
                state.InsulationDamage = 0f;
                state.InsulationTaped = false;
                state.FireHeatTimer = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Damaged leads rewired cleanly.");
            }

            case RepairActionKind.TapeInsulation:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                Item? tape = FindInventoryItem(character, ItemIds.ElectricalTape);
                if (tape == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires Electrical Tape.");
                }
                if (!NeedsTape(state))
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, state.InsulationTaped ? AlreadyTaped : WiringSound);
                }
                ConsumeUse(tape, 25.0f);
                state.InsulationTaped = true;
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Scorched wiring wrapped with Electrical Tape (PROVISIONAL).");
            }

            case RepairActionKind.ReplaceControlBoard:
            {
                if (!state.HasControlBoard)
                {
                    return new RepairActionResult(ActionOutcome.NotApplicable, "This device does not contain a control board.");
                }
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                if (FindInventoryItem(character, ItemIds.SolderingIron) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires a Soldering Iron.");
                }
                Item? fpga = FindInventoryItem(character, ItemIds.FpgaCircuit);
                if (fpga == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Requires an FPGA Circuit.");
                }
                ConsumeSingle(fpga);
                if (live)
                {
                    TriggerArcFlash(character, item, state);
                    return new RepairActionResult(ActionOutcome.ArcFlash, "Arc flash destroyed the replacement FPGA circuit! Turn off the breaker first.");
                }

                state.ControlBoardFried = false;
                state.EmpStress = 0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Control board replaced.");
            }

            case RepairActionKind.FineTune:
            {
                if (!state.HousingOpen)
                {
                    return new RepairActionResult(ActionOutcome.HousingMustBeOpen, "Open the housing first.");
                }
                if (!state.IsHealthyForTuning)
                {
                    return new RepairActionResult(ActionOutcome.NotHealthyForTuning, "Repair all faults and jury-rigs before fine-tuning.");
                }
                if (!TryFindScrewdriver(character, out _, out _) || FindInventoryItem(character, ItemIds.Multimeter) == null)
                {
                    return new RepairActionResult(ActionOutcome.MissingToolOrPart, "Fine-tuning requires both a Screwdriver and a Multimeter.");
                }
                bool hasTalent = character.GetStatValue(StatTypes.MaxRepairConditionMultiplierElectrical) > 0f;
                if (skill < 65.0f && !hasTalent)
                {
                    return new RepairActionResult(ActionOutcome.SkillTooLow, "Requires Electrical skill 65+ or an Overclocking talent.");
                }

                state.FineTunedBonus = 1.0f;
                AwardElectricalXp(character);
                state.MarkDirty();
                return new RepairActionResult(ActionOutcome.Success, "Device calibrated and fine-tuned for peak efficiency.");
            }

            default:
                return new RepairActionResult(ActionOutcome.NotApplicable, "Unknown maintenance action.");
        }
    }

    // A repair with nothing to repair is refused before it uses up a part. Only for faults that are plain to
    // see in the open housing: swapping a capacitor or scrubbing contacts on a guess still costs the part.
    private const string NothingToDry = "The housing is dry.";
    private const string FuseIntact = "The fuse is intact.";
    private const string NoBlownFuse = "No blown fuse to bridge.";
    private const string WiringSound = "The wiring is not scorched.";
    private const string AlreadyTaped = "Already taped.";

    private static bool NeedsDrying(ElectricalDeviceState state) => state.Moisture >= 0.01f;

    /// <summary>A fuse goes into a blown slot or replaces a wire bridge.</summary>
    private static bool NeedsFuse(ElectricalDeviceState state) => state.FuseBlown || state.FuseBypassed;

    private static bool NeedsRewiring(ElectricalDeviceState state) => state.InsulationDamage >= 0.01f || state.InsulationTaped;

    private static bool NeedsTape(ElectricalDeviceState state) => state.InsulationDamage >= 0.05f && !state.InsulationTaped;

    private static bool MaybeShockOnLiveWork(Character character, Item item, bool usingVde, float skill01, DeviceArchetype archetype)
    {
        float protection = CalculateLiveShockProtection(character, item, usingVde, skill01);
        float baseRisk = archetype == DeviceArchetype.PowerGeneration ? 0.75f : 0.45f;
        if (character.InWater || item.InWater)
        {
            baseRisk = 0.95f;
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
        if (usingVde) { protection += 0.50f; }
        protection += skill01 * 0.25f;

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
            return 0.35f;
        }
        if (id.Contains("engineer", StringComparison.OrdinalIgnoreCase) || id.Contains("safetyharness", StringComparison.OrdinalIgnoreCase))
        {
            return 0.25f;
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
        state.CapacitorDamage = Math.Min(1f, state.CapacitorDamage + 0.25f);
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

    private static bool TryFindScrewdriver(Character character, out Item? screwdriver, out bool isVde)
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

    private static Item? FindInventoryItem(Character character, params Identifier[] idsOrTags)
    {
        foreach (Item held in character.HeldItems)
        {
            if (MatchesAny(held, idsOrTags)) { return held; }
        }

        if (character.Inventory != null)
        {
            foreach (Item invItem in character.Inventory.AllItems)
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
