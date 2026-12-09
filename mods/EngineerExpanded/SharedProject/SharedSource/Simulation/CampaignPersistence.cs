using System.Globalization;
using System.Xml.Linq;
using Barotrauma;
using Microsoft.Xna.Framework;

namespace EngineerExpanded.Simulation;

/// <summary>
/// Keeps the electrical state of the crew's submarine across campaign rounds, saves and loads, using the
/// official <c>PluginCampaignSaveDelegate</c> and <c>PluginCampaignLoadDelegate</c> hooks.
/// </summary>
/// <remarks>
/// The game saves a campaign after the round has ended, when the devices are no longer tracked, and it also
/// saves with no round at all (right after loading). So the state lives here between rounds: it is taken when
/// a round ends, replaced when a campaign loads, written on every save and applied when the next round starts.
/// A device is recognised by its prefab and its place in its submarine: entity ids are handed out again on
/// every load and do not stay with the device.
/// </remarks>
public static class CampaignPersistence
{
    private const string RootElementName = "bloat_engineerexpanded_devices";

    /// <summary>How far (in pixels) a device may sit from its saved place and still be the same device.</summary>
    private const float PositionTolerance = 2.0f;

    private sealed record SavedDeviceEntry(
        Identifier PrefabId,
        string SubmarineName,
        Vector2 LocalPosition,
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

    private static readonly List<SavedDeviceEntry> StoredEntries = new();

    /// <summary>What "ee_persist save" wrote, so a test can carry it into another round.</summary>
    private static XElement? debugSnapshot;

    private static bool IsAuthority => GameMain.NetworkMember is not { IsClient: true };

    public static void OnRoundEnded(GameSession gameSession)
    {
        if (!IsAuthority) { return; }

        StoredEntries.Clear();
        if (gameSession?.GameMode is CampaignMode)
        {
            StoredEntries.AddRange(Capture());
        }
    }

    public static void OnCampaignSave(CampaignMode mode, XElement saveElement)
    {
        if (!IsAuthority) { return; }

        // Saved during a round: the devices themselves are the truth. Otherwise what the last round left.
        if (ElectricalDeviceRegistry.AllStates.Count > 0)
        {
            StoredEntries.Clear();
            StoredEntries.AddRange(Capture());
        }

        saveElement.Element(RootElementName)?.Remove();
        if (StoredEntries.Count > 0 || StarterKit.Supplied.Count > 0)
        {
            saveElement.Add(WriteAll(StoredEntries));
        }
    }

    public static void OnCampaignLoad(CampaignMode mode, Option<XElement> loadElement, CampaignSettings settings)
    {
        StoredEntries.Clear();
        StarterKit.Supplied.Clear();
        if (!loadElement.TryUnwrap(out XElement? modeElement)) { return; }

        XElement? root = modeElement.Element(RootElementName);
        if (root != null)
        {
            StoredEntries.AddRange(ReadAll(root));
        }
    }

    public static void ApplyAfterRoundStart(GameSession gameSession)
    {
        if (!IsAuthority) { return; }

        if (gameSession?.GameMode is not CampaignMode)
        {
            StoredEntries.Clear();
            return;
        }

        Apply(StoredEntries);
    }

    public static void Clear()
    {
        StoredEntries.Clear();
        StarterKit.Supplied.Clear();
        debugSnapshot = null;
    }

    /// <summary>"ee_persist save": keeps the current state as the save file would hold it. Returns the device count.</summary>
    public static int DebugSave()
    {
        debugSnapshot = WriteAll(Capture());
        return debugSnapshot.Elements("Device").Count();
    }

    /// <summary>"ee_persist load": applies what "ee_persist save" kept. Returns how many devices were found again.</summary>
    public static int DebugLoad()
    {
        return debugSnapshot == null ? 0 : Apply(ReadAll(debugSnapshot));
    }

    /// <summary>The devices plus which submarines have had their starter kit: everything the mod saves.</summary>
    private static XElement WriteAll(IEnumerable<SavedDeviceEntry> entries)
    {
        XElement root = Write(entries);
        foreach (string submarineName in StarterKit.Supplied)
        {
            root.Add(new XElement("StarterKit", new XAttribute("sub", submarineName)));
        }
        return root;
    }

    private static List<SavedDeviceEntry> ReadAll(XElement root)
    {
        StarterKit.Supplied.Clear();
        foreach (XElement kit in root.Elements("StarterKit"))
        {
            StarterKit.Supplied.Add(kit.GetAttributeString("sub", string.Empty));
        }
        return Read(root);
    }

    /// <summary>The non-default devices of the crew's submarine and the submarines docked to it.</summary>
    private static List<SavedDeviceEntry> Capture()
    {
        var entries = new List<SavedDeviceEntry>();
        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            if (state.IsDefaultState) { continue; }

            Item item = state.Item;
            if (item.Removed || item.Submarine == null) { continue; }
            if (Submarine.MainSub == null || !Submarine.MainSub.IsEntityFoundOnThisSub(item, includingConnectedSubs: true))
            {
                continue;
            }

            entries.Add(new SavedDeviceEntry(
                item.Prefab.Identifier,
                GetSubmarineName(item),
                GetLocalPosition(item),
                state.HousingOpen,
                state.BreakerOff,
                state.Moisture,
                state.Corrosion,
                state.FuseBlown,
                state.FuseBypassed,
                state.LooseTerminal,
                state.CapacitorDamage,
                state.InsulationDamage,
                state.InsulationTaped,
                state.ControlBoardFried,
                state.TemperatureCelsius,
                state.FineTunedBonus));
        }
        return entries;
    }

    private static int Apply(IReadOnlyList<SavedDeviceEntry> entries)
    {
        if (entries.Count == 0) { return 0; }

        int applied = 0;
        foreach (ElectricalDeviceState state in ElectricalDeviceRegistry.AllStates.Values)
        {
            Item item = state.Item;
            if (item.Removed || item.Submarine == null) { continue; }

            Vector2 localPosition = GetLocalPosition(item);
            string submarineName = GetSubmarineName(item);
            SavedDeviceEntry? entry = entries.FirstOrDefault(e =>
                e.PrefabId == item.Prefab.Identifier
                && e.SubmarineName == submarineName
                && Math.Abs(e.LocalPosition.X - localPosition.X) <= PositionTolerance
                && Math.Abs(e.LocalPosition.Y - localPosition.Y) <= PositionTolerance);
            if (entry == null) { continue; }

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
            state.ControlBoardFried = state.HasControlBoard && entry.ControlBoardFried;
            state.TemperatureCelsius = entry.TemperatureCelsius;
            state.FineTunedBonus = entry.FineTunedBonus;
            state.MarkDirty();
            applied++;
        }
        return applied;
    }

    /// <summary>The device's place in its own submarine, which stays the same from one round to the next.</summary>
    private static Vector2 GetLocalPosition(Item item)
    {
        return item.Position - (item.Submarine?.HiddenSubPosition ?? Vector2.Zero);
    }

    private static string GetSubmarineName(Item item) => item.Submarine?.Info?.Name ?? string.Empty;

    private static XElement Write(IEnumerable<SavedDeviceEntry> entries)
    {
        var root = new XElement(RootElementName);
        foreach (SavedDeviceEntry entry in entries)
        {
            root.Add(new XElement("Device",
                new XAttribute("prefab", entry.PrefabId.Value),
                new XAttribute("sub", entry.SubmarineName),
                new XAttribute("x", Format(entry.LocalPosition.X, "0.#")),
                new XAttribute("y", Format(entry.LocalPosition.Y, "0.#")),
                new XAttribute("open", entry.HousingOpen),
                new XAttribute("breaker", entry.BreakerOff),
                new XAttribute("moisture", Format(entry.Moisture)),
                new XAttribute("corrosion", Format(entry.Corrosion)),
                new XAttribute("fuseBlown", entry.FuseBlown),
                new XAttribute("fuseBypassed", entry.FuseBypassed),
                new XAttribute("loose", Format(entry.LooseTerminal)),
                new XAttribute("cap", Format(entry.CapacitorDamage)),
                new XAttribute("insul", Format(entry.InsulationDamage)),
                new XAttribute("taped", entry.InsulationTaped),
                new XAttribute("boardFried", entry.ControlBoardFried),
                new XAttribute("temp", Format(entry.TemperatureCelsius, "0.#")),
                new XAttribute("fineTuned", Format(entry.FineTunedBonus))));
        }
        return root;
    }

    private static List<SavedDeviceEntry> Read(XElement root)
    {
        var entries = new List<SavedDeviceEntry>();
        foreach (XElement el in root.Elements("Device"))
        {
            string prefab = el.GetAttributeString("prefab", string.Empty);
            if (string.IsNullOrEmpty(prefab) || el.Attribute("x") == null || el.Attribute("y") == null) { continue; }

            entries.Add(new SavedDeviceEntry(
                PrefabId: prefab.ToIdentifier(),
                SubmarineName: el.GetAttributeString("sub", string.Empty),
                LocalPosition: new Vector2(el.GetAttributeFloat("x", 0f), el.GetAttributeFloat("y", 0f)),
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
        return entries;
    }

    private static string Format(float value, string format = "0.#####") => value.ToString(format, CultureInfo.InvariantCulture);
}
