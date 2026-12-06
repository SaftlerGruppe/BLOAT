using Barotrauma;

namespace BotSwitcher.Core;

/// <summary>
/// Network message headers registered with <see cref="Barotrauma.Plugins.IGameNetwork"/>.
/// </summary>
public enum NetHeader
{
    /// <summary>Client -> Server: request to switch control to a crew bot or back to own character.</summary>
    SwitchRequest,

    /// <summary>Client -> Server: request the latest active swap snapshot (e.g. after joining mid-round).</summary>
    StateSyncRequest,

    /// <summary>Server -> Client(s): authoritative snapshot of all currently active bot swaps.</summary>
    SwapStateSnapshot,

    /// <summary>Server -> Client: localized status/rejection notice for a switch action.</summary>
    SwitchNotice
}

/// <summary>
/// Reason codes sent by the server so clients can display localized notices in the player's language.
/// </summary>
public enum SwitchNoticeReason
{
    None,
    DisabledByHost,
    NoPermission,
    OwnCharacterDeadOrIncapacitated,
    TargetNotSwitchable,
    TargetDeadOrIncapacitated,
    TargetLockedByOtherPlayer,
    ReturnedBotIncapacitated,
    ReturnedOwnCharacterDied,
    ReturnedRoundTransition
}

[NetworkSerialize]
public struct SwitchRequestPacket : INetSerializableStruct
{
    public ushort TargetCharacterId;
}

[NetworkSerialize]
public struct StateSyncRequestPacket : INetSerializableStruct
{
    public byte Unused;
}

[NetworkSerialize]
public struct ActiveSwapEntry : INetSerializableStruct
{
    public byte ClientSessionId;
    public string ClientName;
    public ushort OriginalCharacterId;
    public ushort ControlledBotId;
}

[NetworkSerialize]
public struct SwapStateSnapshotPacket : INetSerializableStruct
{
    [NetworkSerialize(ArrayMaxSize = 64)]
    public ActiveSwapEntry[] Swaps;
}

[NetworkSerialize]
public struct SwitchNoticePacket : INetSerializableStruct
{
    public SwitchNoticeReason Reason;
    public string ExtraName;
}
