using Barotrauma;

namespace SonarExpanded.Core;

/// <summary>The mod's network messages. Registered once in <see cref="Plugin.Init"/>.</summary>
/// <remarks>
/// The mod is synced in multiplayer (PluginInfo.xml), so the server and every player run the same version and no
/// version handshake is needed.
/// </remarks>
public enum NetHeader
{
    /// <summary>Client to server: the player at a nav terminal asks for one ping (M5, D2).</summary>
    PingRequest,

    /// <summary>Server to all clients: run one ping on this terminal now.</summary>
    PingNow,

    /// <summary>Server to clients: how familiar the crew is with each species, on change and on joining (M6, D37).</summary>
    FamiliarityBook
}

/// <summary>One ping of a nav terminal's sonar.</summary>
/// <param name="ItemId">The nav terminal.</param>
/// <param name="Directional">A 30° cone instead of a circle.</param>
/// <param name="Angle">Direction of a directional ping, in radians, screen orientation (Y down) like vanilla's
/// <c>pingDirection</c>.</param>
[NetworkSerialize]
public readonly record struct PingPacket(ushort ItemId, bool Directional, float Angle) : INetSerializableStruct;

/// <summary>The whole familiarity book in its text form (see <see cref="Naming.Familiarity"/>).</summary>
[NetworkSerialize]
public readonly record struct FamiliarityBookPacket(string Data) : INetSerializableStruct;
