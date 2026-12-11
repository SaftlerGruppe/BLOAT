using System.Linq;
using System.Globalization;
using Barotrauma;
using Microsoft.Xna.Framework;
using Barotrauma.Items.Components;
using Barotrauma.Plugins;
using EngineerExpanded.Simulation;
#if SERVER
using Barotrauma.Networking;
#endif

namespace EngineerExpanded.Core;

/// <summary>
/// Registers cheat-only console commands for inspecting and testing electrical device states.
/// </summary>
public static class DebugCommands
{
    public static void RegisterAll()
    {
        Register("ee_list",
            "ee_list: Lists the Junction Boxes the mod manages, grouped by archetype.",
            ListDevices);

        Register("ee_inspect",
            "ee_inspect <itemId>: Shows full fault state, severity, stress buffers, and Multimeter readings for a managed device.",
            InspectDevice);

        Register("ee_fault",
            "ee_fault <itemId> <fault> [value]: Injects a fault (moisture|corrosion|fuse|bypass|loose|capacitor|insulation|tape|board|open|breaker|invulnerable|indestructible).",
            InjectFault);

        Register("ee_clear",
            "ee_clear <itemId>: Resets a managed device to healthy.",
            ClearDevice);

        Register("ee_stress",
            "ee_stress <itemId> <moisture|impact|overload|emp> <amount>: Injects tolerance stress into a managed device. "
            + "ee_stress <itemId> surge <excessVoltage> <seconds>: holds an overvoltage on it. "
            + "ee_stress <itemId> explosion <itemDamage>: sets off a real explosion at it.",
            InjectStress);

        Register("ee_wear",
            "ee_wear <seconds>: Ages every managed Junction Box by that many powered seconds under way, and counts them by severity.",
            AgeDevices);

        Register("ee_bystander",
            "ee_bystander <itemId> <characterId> <dx> [waterDepth]: Puts a character on the floor dx pixels beside a managed device, and sets the water in that room to a depth in pixels.",
            PlaceBystander);

        Register("ee_traitor",
            "ee_traitor <characterId> <0|1>: Marks a character as a traitor or clears the mark, to test sabotage.",
            static (args, reply) =>
            {
                if (args.Length < 2 || !ushort.TryParse(args[0], out ushort id) || Entity.FindEntityByID(id) is not Character character)
                {
                    reply("Usage: ee_traitor <characterId> <0|1>");
                    return;
                }
                character.IsTraitor = args[1] == "1";
                reply($"[EngineerExpanded] {character.Name}: traitor={character.IsTraitor}");
            });

        Register("ee_rescan",
            "ee_rescan: Starts managing Junction Boxes that appeared after the round started.",
            static (_, reply) => reply($"[EngineerExpanded] Rescan: {ElectricalDeviceRegistry.RegisterMissing()} new device(s)."));

        Register("ee_persist",
            "ee_persist <save|load>: Keeps the state of the crew submarine's devices as a campaign save would, or applies what was kept (also in a later round).",
            static (args, reply) =>
            {
                switch (args.Length > 0 ? args[0].ToLowerInvariant() : string.Empty)
                {
                    case "save":
                        reply($"[EngineerExpanded] Persist: kept {CampaignPersistence.DebugSave()} device(s).");
                        break;
                    case "load":
                        reply($"[EngineerExpanded] Persist: restored {CampaignPersistence.DebugLoad()} device(s), starter kit given to: {string.Join(", ", StarterKit.Supplied)}.");
                        break;
                    default:
                        reply("Usage: ee_persist <save|load>");
                        break;
                }
            });

        Register("ee_action",
            "ee_action <itemId> <action> [characterId]: Executes a RepairActionKind on a managed device.",
            ExecuteAction);

        Register("ee_netcheck",
            "ee_netcheck: Writes every packet the mod sends, with every value of its enums, through the game's packet serializer.",
            CheckPackets);

        Register("ee_kit",
            "ee_kit [new]: Hands out the starter kit as the start of a round would: in the running campaign, which has had its kit, or with 'new' as in a new campaign.",
            static (args, reply) =>
            {
                StarterKit.DebugSupply(newCampaign: args.Length > 0 && args[0].Equals("new", StringComparison.OrdinalIgnoreCase));
                reply($"[EngineerExpanded] Starter kit given to: {string.Join(", ", StarterKit.Supplied)}.");
            });

        Register("ee_manualcheck",
            "ee_manualcheck: Checks that every fault and repair action has a page in the Field Manual, and every page its texts and numbers.",
            CheckManual);

#if CLIENT
        Register("ee_manual",
            "ee_manual [page]: Opens the Field Manual without the book in hand, at a page of ManualPages (for example fix_fuse).",
            static (args, _) => UI.FieldManualReader.Open(needsBook: false, pageId: args.Length > 0 ? args[0] : null));
#endif
    }

    private static void CheckManual(string[] args, Action<string> reply)
    {
        List<string> problems = Manual.ManualCheck.Run(out int textCount);
        foreach (string problem in problems)
        {
            reply($"[EngineerExpanded] Manual check failed: {problem}");
        }
        reply($"[EngineerExpanded] Manual check: {Manual.ManualPages.Pages.Length} pages, {textCount} texts, "
            + $"{Manual.ManualFacts.All.Count} numbers, {problems.Count} problem(s).");
    }

    /// <summary>
    /// The game serializes a plugin packet only for a connected client, so a server without players (the BaroRemote
    /// tests) never runs that code. This runs it for every packet, to catch a field type the serializer can't write.
    /// </summary>
    private static void CheckPackets(string[] args, Action<string> reply)
    {
        var packets = new List<INetSerializableStruct>
        {
            new DeviceStatePacket(1, 0x3F, 255, 128, 64, 32, 16, 8, 4, 42.5f),
        };
        foreach (ElectricalEffectKind kind in Enum.GetValues<ElectricalEffectKind>())
        {
            packets.Add(new ElectricalEffectPacket(1, 2, kind));
        }
        foreach (RepairActionKind action in Enum.GetValues<RepairActionKind>())
        {
            packets.Add(new ActionRequestPacket(1, action));
        }
        foreach (ActionOutcome outcome in Enum.GetValues<ActionOutcome>())
        {
            foreach (ContinuityState continuity in Enum.GetValues<ContinuityState>())
            {
                packets.Add(new ActionResultPacket(1, RepairActionKind.ProbeMultimeter, outcome, "detail", true,
                    100f, 1f, continuity, 0.5f, 2f, 30f, false, true));
            }
        }

        int failed = 0;
        foreach (INetSerializableStruct packet in packets)
        {
            try
            {
                packet.Write(new Barotrauma.Networking.WriteOnlyMessage());
            }
            catch (Exception e)
            {
                failed++;
                reply($"[EngineerExpanded] Netcheck failed: {packet}: {e.GetType().Name}: {e.Message}");
            }
        }
        reply($"[EngineerExpanded] Netcheck: {packets.Count - failed} of {packets.Count} packets written, {failed} failed.");
    }

    private static void Register(string name, string help, Action<string[], Action<string>> run)
    {
        Action<string> replyLocal = static message => Services.DebugConsole.NewMessage(message);
#if SERVER
        Services.DebugConsole.RegisterCommand(name, help, CommandFlags.IsCheat,
            onCommandExecuted: args => run(args, replyLocal),
            onCommandExecutedByClient: (client, _, args) => run(args, message => GameMain.Server?.SendConsoleMessage(message, client)));
#else
        Services.DebugConsole.RegisterCommand(name, help, CommandFlags.IsCheat,
            onCommandExecuted: args => run(args, replyLocal));
#endif
    }

    private static void ListDevices(string[] args, Action<string> reply)
    {
        if (ElectricalDeviceRegistry.AllStates.Count == 0 && Item.ItemList.Count > 0)
        {
            ElectricalDeviceRegistry.RefreshAll();
        }

        var states = ElectricalDeviceRegistry.AllStates.Values.ToList();
        reply($"[EngineerExpanded] Managed electrical devices: {states.Count}");

        foreach (DeviceArchetype archetype in Enum.GetValues<DeviceArchetype>())
        {
            int count = states.Count(s => s.Archetype == archetype);
            reply($"  {archetype}: {count}");
        }

        foreach (ElectricalDeviceState state in states.Take(15))
        {
            Item item = state.Item;
            string name = item.Name;
            string hull = item.CurrentHull?.DisplayName.Value ?? "outside";
            reply($"  #{state.ItemId} {name} [{state.Archetype}] ({hull}) -> {state.Severity}");
        }
    }

    private static void InspectDevice(string[] args, Action<string> reply)
    {
        if (!TryResolveState(args, reply, out Item item, out ElectricalDeviceState state)) { return; }

        float liveVoltage = item.GetComponent<Powered>()?.Voltage ?? 1.0f;
        MultimeterReadings r = state.ComputeReadings(1.0f, liveVoltage);
        bool? canTransfer = item.GetComponent<PowerTransfer>()?.CanTransfer;

        reply($"[EngineerExpanded] #{item.ID} {item.Name} [{state.Archetype}] Severity={state.Severity} Open={state.HousingOpen} BreakerOff={state.BreakerOff} Cond={item.Condition:0.#}/{item.MaxCondition:0.#} CanTransfer={(canTransfer?.ToString() ?? "N/A")}");
        reply($"  Faults: Moisture={state.Moisture:0.00} Corrosion={state.Corrosion:0.00} FuseBlown={state.FuseBlown} FuseBypassed={state.FuseBypassed} Loose={state.LooseTerminal:0.00} Cap={state.CapacitorDamage:0.00} Insul={state.InsulationDamage:0.00} Taped={state.InsulationTaped} BoardFried={state.ControlBoardFried} FineTuned={state.FineTunedBonus:0.00}");
        reply($"  Stress: M={state.MoistureStress:0.00} I={state.ImpactStress:0.00} O={state.OverloadStress:0.00} E={state.EmpStress:0.00} Cutouts={state.IntermittentCutoutCount} Shocks={state.OpenHousingShockCount} Syncs={state.SyncCount}");
        reply($"  Signal: condition_out={item.GetComponent<Repairable>()?.conditionSignal ?? "none"}");
        reply($"  Wear pace: Corrosion x{state.CorrosionWearFactor:0.00} Loose x{state.LooseWearFactor:0.00}");
        reply($"  Meter: V={r.VoltagePercent:0.0}% (±{r.VoltageJitter:0.0}) Cont={r.Continuity} R={r.ResistanceOhms:0.0}Ohm Leak={r.LeakageMilliamps:0}mA Temp={r.TemperatureCelsius:0.0}C Ctrl={(r.HasControlBoard ? (r.ControlSignalOk ? "OK" : "FAULT") : "N/A")}");
    }

    private static void InjectFault(string[] args, Action<string> reply)
    {
        if (args.Length < 2)
        {
            reply("Usage: ee_fault <itemId> <fault> [value]");
            return;
        }
        if (!TryResolveState(args, reply, out Item item, out ElectricalDeviceState state)) { return; }

        string fault = args[1].ToLowerInvariant();
        float value = 0.7f;
        if (args.Length >= 3 && (!float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out value) || value < 0f || value > 1f))
        {
            reply($"Invalid value '{args[2]}': expected 0.0..1.0.");
            return;
        }

        switch (fault)
        {
            case "moisture": state.Moisture = value; break;
            case "corrosion": state.Corrosion = value; state.TemperatureCelsius = Math.Max(state.TemperatureCelsius, 40f + value * 50f); break;
            case "fuse": state.FuseBlown = value > 0f; state.FuseBypassed = false; break;
            case "bypass": state.FuseBlown = false; state.FuseBypassed = value > 0f; break;
            case "loose": state.LooseTerminal = value; break;
            case "capacitor": state.CapacitorDamage = value; break;
            case "insulation": state.InsulationDamage = value; state.TemperatureCelsius = Math.Max(state.TemperatureCelsius, 50f + value * 60f); break;
            case "tape": state.InsulationTaped = value > 0f; break;
            case "board": state.ControlBoardFried = state.HasControlBoard && value > 0f; break;
            case "open": state.HousingOpen = value > 0f; break;
            case "breaker": state.BreakerOff = value > 0f; break;
            // The game's own protection flags, as an outpost and an active beacon station set them.
            case "invulnerable": item.InvulnerableToDamage = value > 0f; break;
            case "indestructible": item.Indestructible = value > 0f; break;
            default:
                reply($"Unknown fault '{fault}'.");
                return;
        }

        state.MarkDirty();
        reply($"[EngineerExpanded] Updated #{item.ID} {item.Name}: Severity={state.Severity}");
    }

    private static void ClearDevice(string[] args, Action<string> reply)
    {
        if (!TryResolveState(args, reply, out Item item, out ElectricalDeviceState state)) { return; }
        state.ResetToHealthy();
        reply($"[EngineerExpanded] Cleared #{item.ID} {item.Name}: Severity={state.Severity}");
    }

    private static void AgeDevices(string[] args, Action<string> reply)
    {
        if (args.Length < 1 || !float.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds) || seconds <= 0f)
        {
            reply("Usage: ee_wear <seconds>");
            return;
        }

        var counts = new int[4];
        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            ElectricalSimulator.ApplyPassiveWear(state, Math.Max(0f, ModSettings.WearRate), seconds);
            state.MarkDirty();
            counts[(int)state.Severity]++;
        }
        reply($"[EngineerExpanded] Wear +{seconds:0} s: Healthy={counts[(int)FaultSeverity.Healthy]} Advisory={counts[(int)FaultSeverity.Advisory]} Degraded={counts[(int)FaultSeverity.Degraded]} Critical={counts[(int)FaultSeverity.Critical]}");
    }

    private static void PlaceBystander(string[] args, Action<string> reply)
    {
        if (args.Length < 3 || !ushort.TryParse(args[1], out ushort characterId)
            || !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float dx))
        {
            reply("Usage: ee_bystander <itemId> <characterId> <dx> [waterDepth]");
            return;
        }
        if (!TryResolveState(args, reply, out Item item, out _)) { return; }

        Hull? hull = item.CurrentHull;
        Character? bystander = Entity.FindEntityByID(characterId) as Character;
        if (hull == null || bystander == null)
        {
            reply("[EngineerExpanded] The device is in no room, or there is no such character.");
            return;
        }

        // Standing height above the floor, so the character does not have to fall there first.
        bystander.TeleportTo(new Vector2(item.WorldPosition.X + dx, hull.WorldRect.Y - hull.Rect.Height + 110f));
        if (args.Length > 3 && float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float depth))
        {
            hull.WaterVolume = Math.Clamp(depth, 0f, hull.Rect.Height) * hull.Rect.Width;
        }
        reply($"[EngineerExpanded] Bystander {bystander.Name} placed {dx:0} px beside #{item.ID}.");
    }

    private static void InjectStress(string[] args, Action<string> reply)
    {
        if (args.Length < 3)
        {
            reply("Usage: ee_stress <itemId> <moisture|impact|overload|emp> <amount>");
            return;
        }
        if (!TryResolveState(args, reply, out Item item, out ElectricalDeviceState state)) { return; }
        if (!float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float amount) || amount < 0f)
        {
            reply($"Invalid amount '{args[2]}'.");
            return;
        }

        string kind = args[1].ToLowerInvariant();
        if (kind == "surge")
        {
            if (args.Length < 4 || !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds) || seconds <= 0f)
            {
                reply("Usage: ee_stress <itemId> surge <excessVoltage> <seconds>");
                return;
            }
            state.DebugSurgeExcess = amount;
            state.DebugSurgeTimer = seconds;
            reply($"[EngineerExpanded] Surge on #{item.ID}: +{amount:0.00} over the overload voltage for {seconds:0.#} s.");
            return;
        }
        if (kind == "explosion")
        {
            // The game's own damage path (Explosion -> Item.Condition), unlike the direct injections above.
            new Explosion(range: 300f, force: 0f, damage: 0f, structureDamage: 0f, itemDamage: amount).Explode(item.WorldPosition, damageSource: null);
            reply($"[EngineerExpanded] Explosion at #{item.ID} (item damage {amount:0.#}): Cond={item.Condition:0.#}/{item.MaxCondition:0.#} Loose={state.LooseTerminal:0.00} Stress I={state.ImpactStress:0.00}");
            return;
        }

        ElectricalSimulator.InjectStress(item, state, kind, amount);
        reply($"[EngineerExpanded] Stressed #{item.ID} ({args[1]}={amount:0.00}): Severity={state.Severity} FuseBlown={state.FuseBlown} Cap={state.CapacitorDamage:0.00} Insul={state.InsulationDamage:0.00} Loose={state.LooseTerminal:0.00}");
    }

    private static void ExecuteAction(string[] args, Action<string> reply)
    {
        if (args.Length < 2)
        {
            reply("Usage: ee_action <itemId> <action> [characterId]");
            return;
        }
        if (!TryResolveState(args, reply, out Item item, out ElectricalDeviceState state)) { return; }
        if (!Enum.TryParse<RepairActionKind>(args[1], ignoreCase: true, out RepairActionKind action))
        {
            reply($"Unknown RepairActionKind '{args[1]}'.");
            return;
        }

        Character? operatorChar = null;
        if (args.Length >= 3 && ushort.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort charId))
        {
            operatorChar = Entity.FindEntityByID(charId) as Character;
        }
        operatorChar ??= Character.Controlled ?? Character.CharacterList.FirstOrDefault(c => c.IsOnPlayerTeam && !c.IsDead);
        if (operatorChar == null)
        {
            reply("No valid operator character found.");
            return;
        }

        RepairActionResult result = SafetyAndRepair.TryExecuteAction(item, operatorChar, action, skipRangeCheck: true);
        // Detail is the text key the clients get; Text is what English.xml (or the host's language) makes of it.
        reply($"[EngineerExpanded] Action={action} Outcome={result.Outcome} Detail={result.Detail} Text=\"{Texts.Get(result.Detail)}\" Severity={state.Severity} FuseBlown={state.FuseBlown}");
        if (result.Readings is MultimeterReadings r)
        {
            reply($"  Meter: V={r.VoltagePercent:0.0}% (±{r.VoltageJitter:0.0}) Cont={r.Continuity} R={r.ResistanceOhms:0.0}Ohm Leak={r.LeakageMilliamps:0}mA Temp={r.TemperatureCelsius:0.0}C");
        }
    }

    private static bool TryResolveState(string[] args, Action<string> reply, out Item item, out ElectricalDeviceState state)
    {
        item = null!;
        state = null!;
        if (args.Length < 1 || !ushort.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort id))
        {
            reply("Provide a valid numeric itemId.");
            return false;
        }

        if (Entity.FindEntityByID(id) is not Item found)
        {
            reply($"Item #{id} not found.");
            return false;
        }

        if (!ElectricalDeviceRegistry.TryGet(found, out state))
        {
            if (!ElectricalDeviceRegistry.IsManagedElectricalItem(found))
            {
                reply($"Item #{id} ({found.Name}) is not a Junction Box the mod manages.");
                return false;
            }
            state = ElectricalDeviceRegistry.GetOrRegister(found);
        }

        item = found;
        return true;
    }
}
