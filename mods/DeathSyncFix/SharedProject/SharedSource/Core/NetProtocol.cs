using Barotrauma;

namespace DeathSyncFix.Core;

/// <summary>
/// Network message headers registered with <see cref="Barotrauma.Plugins.IGameNetwork"/>.
/// </summary>
public enum NetHeader
{
    /// <summary>Client -> Server: "I have the mod", sent once when a round starts for the client.</summary>
    Hello,

    /// <summary>
    /// Server -> Client: "so do I", with the server's protocol version. Health pushes follow
    /// when the versions match.
    /// </summary>
    HelloAck,

    /// <summary>Server -> Client: the exact health of a character that was just damaged.</summary>
    HealthPush
}

public static class NetProtocol
{
    /// <summary>
    /// Bumped whenever a packet changes. Client and server only use the health push when their
    /// versions match, and otherwise both behave as if the other side did not have the mod.
    /// </summary>
    public const byte Version = 1;

    /// <summary>
    /// Largest health block that is pushed. A bigger one is left to the game's own health
    /// updates, which keeps every push well inside a single network packet.
    /// </summary>
    public const int MaxHealthBytes = 1000;
}

[NetworkSerialize]
public struct HelloPacket : INetSerializableStruct
{
    public byte ProtocolVersion;
}

[NetworkSerialize]
public struct HelloAckPacket : INetSerializableStruct
{
    public byte ProtocolVersion;
}

[NetworkSerialize]
public struct HealthPushPacket : INetSerializableStruct
{
    public ushort CharacterId;

    /// <summary>
    /// Server network time when the push was sent: the same clock the game stamps its own
    /// updates with, so a client can tell which of two health values is the newer one.
    /// </summary>
    public float SentTime;

    /// <summary>
    /// The character's afflictions exactly as the game writes them into its own health updates
    /// (<c>CharacterHealth.ServerWrite</c>), so the client can read them with the game's own
    /// reader.
    /// </summary>
    [NetworkSerialize(ArrayMaxSize = NetProtocol.MaxHealthBytes)]
    public byte[] Health;
}
