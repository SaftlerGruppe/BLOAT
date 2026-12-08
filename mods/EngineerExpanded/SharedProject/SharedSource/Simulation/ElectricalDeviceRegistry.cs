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
        foreach (Item item in Item.ItemList)
        {
            if (IsManagedElectricalItem(item))
            {
                GetOrRegister(item);
            }
        }
    }

    public static bool TryGet(Item? item, out ElectricalDeviceState state)
    {
        if (item == null || item.Removed)
        {
            state = null!;
            return false;
        }

        return States.TryGetValue(item.ID, out state!);
    }

    public static bool TryGetById(ushort itemId, out ElectricalDeviceState state)
    {
        return States.TryGetValue(itemId, out state!);
    }

    public static ElectricalDeviceState GetOrRegister(Item item)
    {
        if (States.TryGetValue(item.ID, out ElectricalDeviceState? existing))
        {
            return existing;
        }

        DeviceArchetype archetype = ClassifyArchetype(item);
        bool hasBoard = ShouldHaveControlBoard(item, archetype);
        var created = new ElectricalDeviceState(item.ID, archetype, hasBoard);
        States[item.ID] = created;
        return created;
    }

    public static void Clear()
    {
        States.Clear();
    }
}
