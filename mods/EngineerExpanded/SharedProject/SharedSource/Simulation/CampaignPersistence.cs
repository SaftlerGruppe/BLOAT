using System.Globalization;
using System.Xml.Linq;
using Barotrauma;

namespace EngineerExpanded.Simulation;

/// <summary>
/// Persists non-default electrical device states across campaign saves and loads using the official
/// <c>PluginCampaignSaveDelegate</c> and <c>PluginCampaignLoadDelegate</c> hooks.
/// </summary>
public static class CampaignPersistence
{
    private const string RootElementName = "bloat_engineerexpanded_devices";

    private sealed record SavedDeviceEntry(
        ushort ItemId,
        Identifier PrefabId,
        bool HousingOpen,
        bool BreakerOff,
        float Moisture,
        float Corrosion,
        bool FuseBlown,
        bool FuseBypassed,
        float LooseTerminal,
        float CapacitorDamage,
        float InsulationDamage,
        bool InsulationTaped,
        bool ControlBoardFried,
        float TemperatureCelsius,
        float FineTunedBonus);

    private static readonly List<SavedDeviceEntry> PendingEntries = new();

    public static void OnCampaignSave(CampaignMode mode, XElement saveElement)
    {
        if (GameMain.NetworkMember is { IsClient: true }) { return; }

        saveElement.Element(RootElementName)?.Remove();

        var root = new XElement(RootElementName);
        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (state.IsDefaultState) { continue; }
            if (Entity.FindEntityByID(state.ItemId) is not Item item || item.Removed) { continue; }
            if (Submarine.MainSub != null && !Submarine.MainSub.IsEntityFoundOnThisSub(item, includingConnectedSubs: true))
            {
                continue;
            }

            root.Add(new XElement("Device",
                new XAttribute("id", state.ItemId),
                new XAttribute("prefab", item.Prefab.Identifier.Value),
                new XAttribute("open", state.HousingOpen),
                new XAttribute("breaker", state.BreakerOff),
                new XAttribute("moisture", state.Moisture.ToString("0.###", CultureInfo.InvariantCulture)),
                new XAttribute("corrosion", state.Corrosion.ToString("0.###", CultureInfo.InvariantCulture)),
                new XAttribute("fuseBlown", state.FuseBlown),
                new XAttribute("fuseBypassed", state.FuseBypassed),
                new XAttribute("loose", state.LooseTerminal.ToString("0.###", CultureInfo.InvariantCulture)),
                new XAttribute("cap", state.CapacitorDamage.ToString("0.###", CultureInfo.InvariantCulture)),
                new XAttribute("insul", state.InsulationDamage.ToString("0.###", CultureInfo.InvariantCulture)),
                new XAttribute("taped", state.InsulationTaped),
                new XAttribute("boardFried", state.ControlBoardFried),
                new XAttribute("temp", state.TemperatureCelsius.ToString("0.#", CultureInfo.InvariantCulture)),
                new XAttribute("fineTuned", state.FineTunedBonus.ToString("0.###", CultureInfo.InvariantCulture))));
        }

        if (root.HasElements)
        {
            saveElement.Add(root);
        }
    }

    public static void OnCampaignLoad(CampaignMode mode, Option<XElement> loadElement, CampaignSettings settings)
    {
        PendingEntries.Clear();
        if (!loadElement.TryUnwrap(out XElement? modeElement)) { return; }

        XElement? root = modeElement.Element(RootElementName);
        if (root == null) { return; }

        foreach (XElement el in root.Elements("Device"))
        {
            ushort id = (ushort)el.GetAttributeInt("id", 0);
            string prefab = el.GetAttributeString("prefab", string.Empty);
            if (id == 0 || string.IsNullOrEmpty(prefab)) { continue; }

            PendingEntries.Add(new SavedDeviceEntry(
                ItemId: id,
                PrefabId: prefab.ToIdentifier(),
                HousingOpen: el.GetAttributeBool("open", false),
                BreakerOff: el.GetAttributeBool("breaker", false),
                Moisture: el.GetAttributeFloat("moisture", 0f),
                Corrosion: el.GetAttributeFloat("corrosion", 0f),
                FuseBlown: el.GetAttributeBool("fuseBlown", false),
                FuseBypassed: el.GetAttributeBool("fuseBypassed", false),
                LooseTerminal: el.GetAttributeFloat("loose", 0f),
                CapacitorDamage: el.GetAttributeFloat("cap", 0f),
                InsulationDamage: el.GetAttributeFloat("insul", 0f),
                InsulationTaped: el.GetAttributeBool("taped", false),
                ControlBoardFried: el.GetAttributeBool("boardFried", false),
                TemperatureCelsius: el.GetAttributeFloat("temp", ElectricalDeviceState.AmbientTemperatureCelsius),
                FineTunedBonus: el.GetAttributeFloat("fineTuned", 0f)));
        }
    }

    public static void ApplyPendingAfterRoundStart()
    {
        if (PendingEntries.Count == 0) { return; }

        foreach (SavedDeviceEntry entry in PendingEntries)
        {
            if (!ElectricalDeviceRegistry.TryGetById(entry.ItemId, out ElectricalDeviceState state)) { continue; }
            if (Entity.FindEntityByID(entry.ItemId) is not Item item || item.Prefab.Identifier != entry.PrefabId) { continue; }

            state.HousingOpen = entry.HousingOpen;
            state.BreakerOff = entry.BreakerOff;
            state.Moisture = entry.Moisture;
            state.Corrosion = entry.Corrosion;
            state.FuseBlown = entry.FuseBlown;
            state.FuseBypassed = entry.FuseBypassed;
            state.LooseTerminal = entry.LooseTerminal;
            state.CapacitorDamage = entry.CapacitorDamage;
            state.InsulationDamage = entry.InsulationDamage;
            state.InsulationTaped = entry.InsulationTaped;
            state.ControlBoardFried = entry.ControlBoardFried;
            state.TemperatureCelsius = entry.TemperatureCelsius;
            state.FineTunedBonus = entry.FineTunedBonus;
            state.MarkDirty();
        }

        PendingEntries.Clear();
    }

    public static void Clear()
    {
        PendingEntries.Clear();
    }
}
