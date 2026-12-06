using Barotrauma;
using Barotrauma.Networking;
using BotSwitcher.Core;
using Microsoft.Xna.Framework;

namespace BotSwitcher.Client;

/// <summary>
/// Client-side state mirror and network interface for multiplayer bot switching.
/// </summary>
public static class BotSwitchClient
{
    private static readonly Dictionary<ushort, ActiveSwapEntry> swapByBotId = new();
    private static readonly Dictionary<ushort, ActiveSwapEntry> swapByOriginalId = new();

    private static ActiveSwapEntry? myActiveSwap;
    private static int stateVersion;
    private static bool needsInitialSync = true;

    /// <summary>Monotonically increasing counter incremented whenever swap state changes.</summary>
    public static int StateVersion => stateVersion;

    public static bool HasActiveSwap => myActiveSwap.HasValue;

    public static bool IsMyOriginalCharacter(ushort characterId)
    {
        return myActiveSwap.HasValue && myActiveSwap.Value.OriginalCharacterId == characterId;
    }

    public static bool IsMyControlledBot(ushort characterId)
    {
        return myActiveSwap.HasValue && myActiveSwap.Value.ControlledBotId == characterId;
    }

    public static bool TryGetBotController(ushort botId, out ActiveSwapEntry entry)
    {
        return swapByBotId.TryGetValue(botId, out entry);
    }

    public static bool TryGetParkedOwner(ushort originalCharId, out ActiveSwapEntry entry)
    {
        return swapByOriginalId.TryGetValue(originalCharId, out entry);
    }

    public static bool IsOtherPlayersParkedOriginal(ushort characterId)
    {
        return swapByOriginalId.TryGetValue(characterId, out ActiveSwapEntry entry) &&
               !IsLocalSession(entry.ClientSessionId);
    }

    public static bool IsBotControlledByOther(ushort characterId)
    {
        return swapByBotId.TryGetValue(characterId, out ActiveSwapEntry entry) &&
               !IsLocalSession(entry.ClientSessionId);
    }

    public static bool IsLocalSession(byte sessionId)
    {
        GameClient? client = GameMain.Client;
        return client != null && client.SessionId == sessionId;
    }

    /// <summary>
    /// Requests the server to switch control to <paramref name="target"/> (a crew bot or our parked original character).
    /// </summary>
    public static void RequestSwitch(Character target)
    {
        if (!GameMain.IsMultiplayer || GameMain.Client == null || target.Removed) { return; }

        Services.GameNetwork.Send(NetHeader.SwitchRequest, new SwitchRequestPacket
        {
            TargetCharacterId = target.ID
        });
    }

    /// <summary>
    /// Requests the current active swap snapshot from the server once per round/join.
    /// </summary>
    public static void RequestInitialSyncIfNeeded()
    {
        if (!needsInitialSync || !GameMain.IsMultiplayer || GameMain.Client == null) { return; }
        if (GameMain.GameSession?.IsRunning != true) { return; }

        needsInitialSync = false;
        Services.GameNetwork.Send(NetHeader.StateSyncRequest, new StateSyncRequestPacket { Unused = 0 });
    }

    public static void MarkNeedsInitialSync()
    {
        needsInitialSync = true;
    }

    public static void ClearState()
    {
        swapByBotId.Clear();
        swapByOriginalId.Clear();
        myActiveSwap = null;
        stateVersion++;
        needsInitialSync = true;
    }

    public static void HandleSwapStateSnapshot(SwapStateSnapshotPacket packet)
    {
        swapByBotId.Clear();
        swapByOriginalId.Clear();
        myActiveSwap = null;

        byte localSessionId = GameMain.Client?.SessionId ?? 0;

        if (packet.Swaps != null)
        {
            foreach (ActiveSwapEntry entry in packet.Swaps)
            {
                swapByBotId[entry.ControlledBotId] = entry;
                swapByOriginalId[entry.OriginalCharacterId] = entry;
                if (GameMain.Client != null && entry.ClientSessionId == localSessionId)
                {
                    myActiveSwap = entry;
                }
            }
        }

        stateVersion++;
    }

    public static void HandleSwitchNotice(SwitchNoticePacket packet)
    {
        if (GameMain.Client == null || packet.Reason == SwitchNoticeReason.None) { return; }

        LocalizedString message = FormatNotice(packet.Reason, packet.ExtraName);
        if (string.IsNullOrEmpty(message.Value)) { return; }

        Color color = packet.Reason switch
        {
            SwitchNoticeReason.ReturnedBotIncapacitated or
            SwitchNoticeReason.ReturnedOwnCharacterDied or
            SwitchNoticeReason.ReturnedRoundTransition => Color.LightSkyBlue,
            _ => Color.Orange
        };

        ChatMessage chatMsg = ChatMessage.Create(
            senderName: string.Empty,
            text: message.Value,
            type: ChatMessageType.Server,
            sender: null,
            textColor: color);

        GameMain.Client.AddChatMessage(chatMsg);
    }

    private static LocalizedString FormatNotice(SwitchNoticeReason reason, string extraName)
    {
        return reason switch
        {
            SwitchNoticeReason.DisabledByHost =>
                TextManager.Get("bloat_botswitcher_notice_disabled"),
            SwitchNoticeReason.NoPermission =>
                TextManager.Get("bloat_botswitcher_notice_no_permission"),
            SwitchNoticeReason.OwnCharacterDeadOrIncapacitated =>
                TextManager.Get("bloat_botswitcher_notice_own_incapacitated"),
            SwitchNoticeReason.TargetNotSwitchable =>
                TextManager.Get("bloat_botswitcher_notice_target_not_switchable"),
            SwitchNoticeReason.TargetDeadOrIncapacitated =>
                TextManager.Get("bloat_botswitcher_notice_target_incapacitated"),
            SwitchNoticeReason.TargetLockedByOtherPlayer =>
                TextManager.GetWithVariable("bloat_botswitcher_notice_target_locked", "[player]", extraName),
            SwitchNoticeReason.ReturnedBotIncapacitated =>
                TextManager.GetWithVariable("bloat_botswitcher_notice_returned_bot_incapacitated", "[bot]", extraName),
            SwitchNoticeReason.ReturnedOwnCharacterDied =>
                TextManager.Get("bloat_botswitcher_notice_returned_own_died"),
            SwitchNoticeReason.ReturnedRoundTransition =>
                TextManager.Get("bloat_botswitcher_notice_returned_transition"),
            _ => LocalizedString.EmptyString
        };
    }
}
