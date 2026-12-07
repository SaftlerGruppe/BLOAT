using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using Microsoft.Xna.Framework;
using SonarExpanded.Components;
using SonarExpanded.Core;

namespace SonarExpanded.Naming;

/// <summary>
/// M6, reworked 2026-12-07 (D37, replaces manual naming): the crew learns to recognise each creature species by
/// meeting it. Every species gathers familiarity points for the whole campaign: about 1 per minute it spends within
/// sonar range of a player sub, and 3 for each one the crew kills. Bigger, more distinct creatures need fewer points
/// than small ones (<see cref="Need"/>); a better navigator needs fewer (Helm 100 halves it). From half the points the
/// hydrophones suggest the species by name (<c>Hammerhead?</c>), from all of them they name it outright.
/// </summary>
/// <remarks>
/// <para>Counted where the game is decided: the server in multiplayer (it saves the book with the campaign and sends
/// it to every client when it changes and to a client that joins), this machine in singleplayer. Display names come
/// from the game's own texts, so creature mods work too.</para>
/// <para>Recognition still needs a call (D8); see the nav terminal's corner text.</para>
/// </remarks>
internal static class Familiarity
{
    public const float PointsPerMinute = 1.0f;
    public const float PointsPerKill = 3.0f;

    /// <summary>A suggestion (with "?") from this share of the needed points; the full name from all of them.</summary>
    public const float SuggestShare = 0.5f;

    private const float TickSeconds = 1.0f;

    /// <summary>Changes are sent to clients at most this often.</summary>
    private const double SyncSeconds = 5.0;

    private const string SaveElementName = "bloat_sonarexpanded_familiarity";

    private sealed class Entry
    {
        public float Points;
        public float Mass;
    }

    private static readonly Dictionary<Identifier, Entry> species = new();

    // Creatures already counted as killed, so each death counts once.
    private static readonly HashSet<Character> countedDeaths = new();

    // Terminals that exist on this machine; the ranges come from their sonars.
    private static readonly List<SonarExpandedConsole> consoles = new();

    private static double nextTick;
#if SERVER
    // Changed since the last broadcast to clients.
    private static bool dirty;
    private static double nextSync;
#endif

    /// <summary>Bumped on every change, so the panel can tell when to refresh.</summary>
    public static int Version { get; private set; }

    public static void Register(SonarExpandedConsole console)
    {
        if (!consoles.Contains(console)) { consoles.Add(console); }
    }

    public static void Unregister(SonarExpandedConsole console) => consoles.Remove(console);

    public static void Clear()
    {
        species.Clear();
        countedDeaths.Clear();
        consoles.Clear();
        Version++;
    }

    /// <summary>
    /// Familiarity points a species needs to be named outright: 4 for a big creature (250 kg and more, one or two
    /// kills), rising for smaller ones up to 16 (five or six kills), and up to half that at Helm 100.
    /// </summary>
    public static float Need(float mass, float helmSkill)
    {
        float bySize = Math.Clamp(4.0f * MathF.Pow(250.0f / Math.Max(mass, 1.0f), 0.4f), 4.0f, 16.0f);
        return bySize * MathHelper.Lerp(1.0f, 0.5f, Math.Clamp(helmSkill, 0.0f, 1.0f));
    }

    /// <summary>How well the crew knows a species: points over the points needed (0 = unknown, 1 = named).</summary>
    public static float Progress(Identifier speciesName, float helmSkill)
    {
        if (!species.TryGetValue(speciesName, out Entry? entry) || entry.Points <= 0.0f) { return 0.0f; }
        return entry.Points / Need(entry.Mass, helmSkill);
    }

    /// <summary>The game's display name of a species (works for modded creatures with their own texts).</summary>
    public static string DisplayName(Identifier speciesName) =>
        TextManager.Get($"Character.{speciesName}").Fallback(speciesName.Value).Value;

    /// <summary>Counts time and kills. Called every frame by each terminal; does the work once a second.</summary>
    public static void Update()
    {
#if CLIENT
        // In multiplayer the server counts and sends the book.
        if (GameMain.Client != null) { return; }
#endif
        double now = Timing.TotalTime;
        if (now < nextTick) { return; }
        nextTick = now + TickSeconds;

        foreach (Character character in Character.CharacterList)
        {
            if (character.Removed || character.IsHuman || character.AIController is not EnemyAIController) { continue; }

            if (character.IsDead)
            {
                if (countedDeaths.Add(character) && IsCrew(character.CauseOfDeath?.Killer))
                {
                    AddPoints(character, PointsPerKill);
                }
                continue;
            }
            if (InSonarRange(character.WorldPosition))
            {
                AddPoints(character, PointsPerMinute * TickSeconds / 60.0f);
            }
        }
        countedDeaths.RemoveWhere(c => c.Removed);

#if SERVER
        if (dirty && now >= nextSync && GameMain.Server != null)
        {
            nextSync = now + SyncSeconds;
            dirty = false;
            Services.GameNetwork.Broadcast(NetHeader.FamiliarityBook, new FamiliarityBookPacket(Serialize()));
        }
#endif
    }

    private static bool IsCrew(Character? killer) =>
        killer != null && killer.TeamID is CharacterTeamType.Team1 or CharacterTeamType.Team2;

    private static bool InSonarRange(Vector2 position)
    {
        foreach (SonarExpandedConsole console in consoles)
        {
            Item item = console.Item;
            if (item.Removed || item.Submarine is not Submarine sub || !Submarine.MainSubs.Contains(sub)) { continue; }
            float range = item.GetComponent<Sonar>()?.Range ?? 0.0f;
            if (range > 0.0f && Vector2.DistanceSquared(item.WorldPosition, position) <= range * range) { return true; }
        }
        return false;
    }

    private static void AddPoints(Character character, float points)
    {
        if (!species.TryGetValue(character.SpeciesName, out Entry? entry))
        {
            entry = new Entry();
            species.Add(character.SpeciesName, entry);
        }
        entry.Points += points;
        entry.Mass = Math.Max(entry.Mass, character.Mass);
#if SERVER
        dirty = true;
#endif
        Version++;
    }

    // --- Text form, for the network: one species per line, "species|points|mass". ---

    private static string Serialize()
    {
        var builder = new StringBuilder();
        foreach ((Identifier name, Entry entry) in species)
        {
            builder.Append(name.Value).Append('|')
                .Append(entry.Points.ToString("0.###", CultureInfo.InvariantCulture)).Append('|')
                .Append(entry.Mass.ToString("0.#", CultureInfo.InvariantCulture)).Append('\n');
        }
        return builder.ToString();
    }

    private static void ReplaceFrom(string data)
    {
        species.Clear();
        foreach (string line in data.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('|');
            if (parts.Length < 3 || string.IsNullOrWhiteSpace(parts[0])) { continue; }
            if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float points)) { continue; }
            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float mass);
            species[parts[0].ToIdentifier()] = new Entry { Points = Math.Max(points, 0.0f), Mass = Math.Max(mass, 0.0f) };
        }
        Version++;
    }

    // --- Campaign save (singleplayer on the client, multiplayer on the server). ---

    public static void OnCampaignSave(CampaignMode mode, XElement save)
    {
#if CLIENT
        if (GameMain.Client != null) { return; }
#endif
        var element = new XElement(SaveElementName);
        foreach ((Identifier name, Entry entry) in species)
        {
            element.Add(new XElement("species",
                new XAttribute("name", name.Value),
                new XAttribute("points", entry.Points.ToString("0.###", CultureInfo.InvariantCulture)),
                new XAttribute("mass", entry.Mass.ToString("0.#", CultureInfo.InvariantCulture))));
        }
        save.Add(element);
    }

    public static void OnCampaignLoad(CampaignMode mode, Option<XElement> loadElement, CampaignSettings settings)
    {
#if CLIENT
        if (GameMain.Client != null) { return; }
#endif
        // A new campaign, or one saved before the mod was added, starts knowing nothing.
        species.Clear();
        countedDeaths.Clear();
        if (loadElement.TryUnwrap(out XElement? root) && root != null)
        {
            XElement? element = root.Name.LocalName == SaveElementName ? root : root.Descendants(SaveElementName).FirstOrDefault();
            foreach (XElement entry in element?.Elements("species") ?? Enumerable.Empty<XElement>())
            {
                string? name = entry.Attribute("name")?.Value;
                if (string.IsNullOrWhiteSpace(name)) { continue; }
                float.TryParse(entry.Attribute("points")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float points);
                float.TryParse(entry.Attribute("mass")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float mass);
                species[name.ToIdentifier()] = new Entry { Points = Math.Max(points, 0.0f), Mass = Math.Max(mass, 0.0f) };
            }
        }
        Version++;
#if SERVER
        dirty = true;
        nextSync = 0.0;
#endif
    }

#if SERVER
    public static void SendBook(Client client) =>
        Services.GameNetwork.SendToClient(client, NetHeader.FamiliarityBook, new FamiliarityBookPacket(Serialize()));
#endif

#if CLIENT
    /// <summary>The server's book replaces ours.</summary>
    public static void OnBookReceived(FamiliarityBookPacket packet) => ReplaceFrom(packet.Data ?? string.Empty);
#endif
}
