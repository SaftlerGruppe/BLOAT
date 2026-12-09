using Barotrauma;
using Barotrauma.Items.Components;
using EngineerExpanded.Core;

namespace EngineerExpanded.Simulation;

/// <summary>
/// Discovers and tracks managed Junction Boxes in the loaded world without XML overrides.
/// </summary>
public static class ElectricalDeviceRegistry
{
    private static readonly Identifier JunctionBoxTag = "junctionbox".ToIdentifier();

    private static readonly Dictionary<ushort, ElectricalDeviceState> States = new();

    public static IReadOnlyDictionary<ushort, ElectricalDeviceState> AllStates => States;

    /// <summary>
    /// Returns true if the item is an active in-world Junction Box managed by EngineerExpanded.
    /// </summary>
    public static bool IsManagedElectricalItem(Item? item)
    {
        if (item == null || item.Removed || item.IsHidden || item.NonInteractable)
        {
            return false;
        }

        if (!item.HasTag(JunctionBoxTag))
        {
            return false;
        }

        // The game makes the devices of an outpost indestructible (in multiplayer, unless the server allows
        // destructible outposts). Nobody there repairs them, so they stay plain vanilla boxes. Server and
        // clients both work this out when the outpost loads, before devices are registered.
        if (item.Indestructible)
        {
            return false;
        }

        return item.GetComponent<PowerTransfer>() != null && item.GetComponent<Repairable>() != null;
    }

    public static DeviceArchetype ClassifyArchetype(Item item)
    {
        if (item.GetComponent<Reactor>() != null || item.GetComponent<PowerContainer>() != null)
        {
            return DeviceArchetype.PowerGeneration;
        }

        if (item.GetComponent<PowerTransfer>() != null)
        {
            return DeviceArchetype.PowerDistribution;
        }

        if (item.GetComponent<Sonar>() != null || item.GetComponent<Steering>() != null || item.GetComponent<MiniMap>() != null)
        {
            return DeviceArchetype.ControlAndSensors;
        }

        return DeviceArchetype.ProductionAndUtility;
    }

    public static bool ShouldHaveControlBoard(Item item, DeviceArchetype archetype)
    {
        return archetype != DeviceArchetype.PowerDistribution;
    }

    public static void RefreshAll()
    {
        States.Clear();
        RegisterMissing();
    }

    /// <summary>Registers managed devices that are not tracked yet (spawned mid-round). Returns how many.</summary>
    public static int RegisterMissing()
    {
        int added = 0;
        foreach (Item item in Item.ItemList)
        {
            if (IsManagedElectricalItem(item) && !TryGet(item, out _))
            {
                GetOrRegister(item);
                added++;
            }
        }
        return added;
    }

    public static bool TryGet(Item? item, out ElectricalDeviceState state)
    {
        if (item == null || item.Removed)
        {
            state = null!;
            return false;
        }

        // The id of a removed device may belong to another item by now.
        if (States.TryGetValue(item.ID, out state!) && ReferenceEquals(state.Item, item))
        {
            return true;
        }
        state = null!;
        return false;
    }

    public static bool TryGetById(ushort itemId, out ElectricalDeviceState state)
    {
        if (States.TryGetValue(itemId, out state!) && !state.Item.Removed)
        {
            return true;
        }
        state = null!;
        return false;
    }

    public static ElectricalDeviceState GetOrRegister(Item item)
    {
        if (TryGet(item, out ElectricalDeviceState existing))
        {
            return existing;
        }

        DeviceArchetype archetype = ClassifyArchetype(item);
        bool hasBoard = ShouldHaveControlBoard(item, archetype);
        var created = new ElectricalDeviceState(item, archetype, hasBoard);
        States[item.ID] = created;
        if (GameMain.NetworkMember is not { IsClient: true })
        {
            ElectricalSimulator.AdoptVanillaDamage(item, created);
        }
        return created;
    }

    /// <summary>
    /// Forgets devices whose item is gone, so a reused entity id never inherits their state, and devices
    /// that are no longer to be managed, which get their power back.
    /// </summary>
    public static void RemoveStale()
    {
        List<ushort>? stale = null;
        foreach ((ushort id, ElectricalDeviceState state) in States)
        {
            if (state.Item.Removed)
            {
                (stale ??= new List<ushort>()).Add(id);
            }
            else if (!IsManagedElectricalItem(state.Item))
            {
                (stale ??= new List<ushort>()).Add(id);
                if (state.Item.GetComponent<PowerTransfer>() is { CanTransfer: false } pt) { pt.CanTransfer = true; }
            }
        }
        if (stale == null) { return; }
        foreach (ushort id in stale) { States.Remove(id); }
    }

    public static void Clear()
    {
        States.Clear();
    }
}
