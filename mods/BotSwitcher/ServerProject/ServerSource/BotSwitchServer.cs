using Barotrauma;
using Barotrauma.Networking;
using BotSwitcher.Core;
using Microsoft.Xna.Framework;

namespace BotSwitcher.Server;

/// <summary>
/// Server-authoritative state machine for multiplayer bot switching.
/// Tracks each swapped client's original character so campaign saves, round transitions,
/// disconnects, and deaths always restore the player cleanly without corrupting
/// <see cref="Client.CharacterInfo"/> or bot ownership.
/// </summary>
public static class BotSwitchServer
{
    private sealed class ActiveSwap
    {
        public required Client Client { get; init; }
        public required Character OriginalCharacter { get; init; }
        public required CharacterInfo? OriginalCharacterInfo { get; init; }
        public required bool OriginalAiWasEnabled { get; init; }
        public required Character ControlledBot { get; set; }
    }

    private static readonly Dictionary<byte, ActiveSwap> activeSwapsBySessionId = new();
    private static readonly Dictionary<ushort, ActiveSwap> activeSwapsByBotId = new();
    private static readonly HashSet<ushort> parkedOriginalCharacterIds = new();

    private static bool isRestoring;

    /// <summary>
    /// Returns true while <paramref name="character"/> is a player's parked original character
    /// (the player is currently controlling a bot).
    /// </summary>
    public static bool IsParkedCharacter(Character? character)
    {
        return character != null && parkedOriginalCharacterIds.Contains(character.ID);
    }

    /// <summary>
    /// Handles a client's request to switch into a crew bot or return to their original character.
    /// </summary>
    public static void HandleSwitchRequest(SwitchRequestPacket packet, Client client)
    {
        if (client == null || GameMain.Server == null) { return; }

        GameSession? session = GameMain.GameSession;
        if (session == null || !session.IsRunning || session.RoundEnding) { return; }

        activeSwapsBySessionId.TryGetValue(client.SessionId, out ActiveSwap? existingSwap);

        // Explicit return request (ID 0) or clicking own parked original character is always allowed.
        if (packet.TargetCharacterId == 0)
        {
            if (existingSwap != null)
            {
                RestoreClient(client, SwitchNoticeReason.None, broadcast: true);
            }
            return;
        }

        if (Entity.FindEntityByID(packet.TargetCharacterId) is not Character target || target.Removed)
        {
            return;
        }

        if (existingSwap != null && target == existingSwap.OriginalCharacter)
        {
            RestoreClient(client, SwitchNoticeReason.None, broadcast: true);
            return;
        }

        // Switching into a bot: enforce host rules, permissions, and ownership locks.
        if (!ModSettings.Enabled)
        {
            SendNotice(client, SwitchNoticeReason.DisabledByHost);
            return;
        }

        if (ModSettings.AdminsOnly && !HasSwitchPermission(client))
        {
            SendNotice(client, SwitchNoticeReason.NoPermission);
            return;
        }

        // Already controlling this exact character.
        if (client.Character == target) { return; }

        Character? originalCharacter = existingSwap?.OriginalCharacter ?? client.Character;

        if (!ModSettings.AllowWhenIncapacitated)
        {
            if (originalCharacter == null || originalCharacter.Removed ||
                originalCharacter.IsDead || originalCharacter.IsUnconscious || originalCharacter.IsIncapacitated)
            {
                SendNotice(client, SwitchNoticeReason.OwnCharacterDeadOrIncapacitated);
                return;
            }
        }
        else if (originalCharacter == null || originalCharacter.Removed)
        {
            // Even when AllowWhenIncapacitated is enabled, we require a spawned original character
            // to avoid hijacking lobby spectators who have not joined the round.
            SendNotice(client, SwitchNoticeReason.OwnCharacterDeadOrIncapacitated);
            return;
        }

        // Check if another player is already controlling this bot.
        if (activeSwapsByBotId.TryGetValue(target.ID, out ActiveSwap? controllingSwap) &&
            controllingSwap.Client != client)
        {
            SendNotice(client, SwitchNoticeReason.TargetLockedByOtherPlayer, controllingSwap.Client.Name);
            return;
        }

        // Never allow taking over another player's parked original body or active player character.
        if (parkedOriginalCharacterIds.Contains(target.ID) || IsControlledByAnotherClient(target, client))
        {
            SendNotice(client, SwitchNoticeReason.TargetNotSwitchable);
            return;
        }

        // Target must be a real crew bot on the player's team (never outpost NPCs, merchants, or enemies).
        if (!IsValidCrewBot(target, client, originalCharacter))
        {
            SendNotice(client, SwitchNoticeReason.TargetNotSwitchable);
            return;
        }

        if (target.IsDead || target.IsUnconscious || target.IsIncapacitated)
        {
            SendNotice(client, SwitchNoticeReason.TargetDeadOrIncapacitated);
            return;
        }

        SwitchClientToBot(client, originalCharacter, existingSwap, target);
    }

    /// <summary>
    /// Sends the current active swap snapshot to a single requesting client (e.g. on mid-round join).
    /// </summary>
    public static void HandleStateSyncRequest(StateSyncRequestPacket _, Client client)
    {
        if (client == null) { return; }
        SendSnapshotToClient(client);
    }

    /// <summary>
    /// Runs every server tick to keep parked characters completely idle and enforce automatic
    /// returns when a controlled bot dies/incapacitates or when host settings change.
    /// </summary>
    public static void Update()
    {
        if (activeSwapsBySessionId.Count == 0 || isRestoring) { return; }

        if (!ModSettings.Enabled)
        {
            RestoreAllSwappedClients(SwitchNoticeReason.DisabledByHost, broadcast: true);
            return;
        }

        List<ActiveSwap>? toRestore = null;
        Dictionary<byte, SwitchNoticeReason>? restoreReasons = null;
        List<ActiveSwap>? toDetachExternal = null;

        foreach (ActiveSwap swap in activeSwapsBySessionId.Values)
        {
            // Keep the player's own original character completely still with no AI activity.
            if (!swap.OriginalCharacter.Removed)
            {
                FreezeParkedCharacter(swap.OriginalCharacter);
            }

            // Detect if vanilla (e.g. admin setclientcharacter or respawn) changed this client's character externally.
            if (swap.Client.Character != swap.ControlledBot)
            {
                toDetachExternal ??= new List<ActiveSwap>();
                toDetachExternal.Add(swap);
                continue;
            }

            // Auto-return if the controlled bot dies, falls unconscious, becomes incapacitated, or is removed.
            bool botLost = swap.ControlledBot.Removed ||
                swap.ControlledBot.IsDead ||
                swap.ControlledBot.IsUnconscious ||
                swap.ControlledBot.IsIncapacitated;

            if (botLost && (ModSettings.AutoReturnOnBotIncapacitated || swap.ControlledBot.Removed || swap.ControlledBot.IsDead))
            {
                toRestore ??= new List<ActiveSwap>();
                restoreReasons ??= new Dictionary<byte, SwitchNoticeReason>();
                toRestore.Add(swap);
                restoreReasons[swap.Client.SessionId] = SwitchNoticeReason.ReturnedBotIncapacitated;
                continue;
            }

            // Prevent staying permanently in a bot as a free respawn if the player's own character dies
            // while AllowWhenIncapacitated is disabled.
            if (!ModSettings.AllowWhenIncapacitated &&
                (swap.OriginalCharacter.Removed || swap.OriginalCharacter.IsDead))
            {
                toRestore ??= new List<ActiveSwap>();
                restoreReasons ??= new Dictionary<byte, SwitchNoticeReason>();
                toRestore.Add(swap);
                restoreReasons[swap.Client.SessionId] = SwitchNoticeReason.ReturnedOwnCharacterDied;
            }
        }

        bool stateChanged = false;

        if (toDetachExternal != null)
        {
            foreach (ActiveSwap swap in toDetachExternal)
            {
                DetachExternalSwap(swap);
                stateChanged = true;
            }
        }

        if (toRestore != null)
        {
            foreach (ActiveSwap swap in toRestore)
            {
                SwitchNoticeReason reason = restoreReasons != null &&
                    restoreReasons.TryGetValue(swap.Client.SessionId, out SwitchNoticeReason r)
                    ? r
                    : SwitchNoticeReason.None;
                RestoreClient(swap.Client, reason, broadcast: false);
                stateChanged = true;
            }
        }

        if (stateChanged)
        {
            BroadcastSnapshot();
        }
    }

    /// <summary>
    /// Restores a single client from their controlled bot back to their original character.
    /// </summary>
    public static void RestoreClient(Client? client, SwitchNoticeReason noticeReason = SwitchNoticeReason.None, bool broadcast = true)
    {
        if (client == null) { return; }
        if (!activeSwapsBySessionId.TryGetValue(client.SessionId, out ActiveSwap? swap)) { return; }

        bool prevRestoring = isRestoring;
        isRestoring = true;
        try
        {
            activeSwapsBySessionId.Remove(client.SessionId);
            activeSwapsByBotId.Remove(swap.ControlledBot.ID);
            parkedOriginalCharacterIds.Remove(swap.OriginalCharacter.ID);

            ReleaseBotBackToAI(swap.ControlledBot);
            RestoreOriginalCharacterAiFlag(swap);

            GameServer? server = GameMain.Server;
            if (server != null)
            {
                if (!swap.OriginalCharacter.Removed && !swap.OriginalCharacter.IsDead)
                {
                    server.SetClientCharacter(client, swap.OriginalCharacter);
                }
                else
                {
                    // Original character is dead or removed: detach client from the bot first so the bot
                    // cleanly returns to AI control and the client clears Character.Controlled, then
                    // restore client.Character / CharacterInfo so campaign saving preserves the player's data.
                    server.SetClientCharacter(client, null);
                    if (!swap.OriginalCharacter.Removed)
                    {
                        client.Character = swap.OriginalCharacter;
                        swap.OriginalCharacter.SetOwnerClient(client);
                    }
                    if (swap.OriginalCharacterInfo != null)
                    {
                        client.CharacterInfo = swap.OriginalCharacterInfo;
                    }
                }
            }

            if (noticeReason != SwitchNoticeReason.None)
            {
                SendNotice(client, noticeReason, swap.ControlledBot.Name);
            }

            if (broadcast)
            {
                BroadcastSnapshot();
            }
        }
        finally
        {
            isRestoring = prevRestoring;
        }
    }

    /// <summary>
    /// Restores every currently swapped client back to their original character.
    /// Called before campaign saving, level transitions, round end, submarine switches, and unload.
    /// </summary>
    public static void RestoreAllSwappedClients(SwitchNoticeReason noticeReason = SwitchNoticeReason.None, bool broadcast = true)
    {
        if (activeSwapsBySessionId.Count == 0 || isRestoring) { return; }

        List<Client> clientsToRestore = activeSwapsBySessionId.Values.Select(static s => s.Client).ToList();
        foreach (Client client in clientsToRestore)
        {
            RestoreClient(client, noticeReason, broadcast: false);
        }

        if (broadcast)
        {
            BroadcastSnapshot();
        }
    }

    /// <summary>
    /// Clears all tracking structures (used on round start and plugin unload).
    /// </summary>
    public static void ClearAllState()
    {
        activeSwapsBySessionId.Clear();
        activeSwapsByBotId.Clear();
        parkedOriginalCharacterIds.Clear();
    }

    private static void SwitchClientToBot(Client client, Character originalCharacter, ActiveSwap? existingSwap, Character targetBot)
    {
        GameServer? server = GameMain.Server;
        if (server == null) { return; }

        if (existingSwap != null)
        {
            // Switching directly from one bot to another: release the previous bot back to AI.
            Character previousBot = existingSwap.ControlledBot;
            activeSwapsByBotId.Remove(previousBot.ID);
            ReleaseBotBackToAI(previousBot);

            existingSwap.ControlledBot = targetBot;
            activeSwapsByBotId[targetBot.ID] = existingSwap;
        }
        else
        {
            // First switch away from the player's original character: park and freeze it.
            bool originalAiWasEnabled = originalCharacter.AIController?.Enabled ?? false;

            var swap = new ActiveSwap
            {
                Client = client,
                OriginalCharacter = originalCharacter,
                OriginalCharacterInfo = client.CharacterInfo ?? originalCharacter.Info,
                OriginalAiWasEnabled = originalAiWasEnabled,
                ControlledBot = targetBot
            };

            activeSwapsBySessionId[client.SessionId] = swap;
            activeSwapsByBotId[targetBot.ID] = swap;
            parkedOriginalCharacterIds.Add(originalCharacter.ID);

            FreezeParkedCharacter(originalCharacter);
        }

        // Clear any leftover AI movement/inputs on the target bot before handing control to the player.
        targetBot.ClearInputs();
        targetBot.AIController?.Reset();
        if (targetBot.AnimController != null)
        {
            targetBot.AnimController.TargetMovement = Vector2.Zero;
        }

        server.SetClientCharacter(client, targetBot);

        // Re-apply freeze right after SetClientCharacter in case ownership change touched any state.
        FreezeParkedCharacter(originalCharacter);

        BroadcastSnapshot();
    }

    private static void FreezeParkedCharacter(Character character)
    {
        character.ClientDisconnected = false;
        character.KillDisconnectedTimer = 0f;
        character.ClearInputs();

        if (character.AIController is { } ai)
        {
            ai.Enabled = false;
        }

        if (character.AnimController != null)
        {
            character.AnimController.TargetMovement = Vector2.Zero;
        }
    }

    private static void ReleaseBotBackToAI(Character bot)
    {
        if (bot.Removed) { return; }

        bot.ClearInputs();
        if (bot.AnimController != null)
        {
            bot.AnimController.TargetMovement = Vector2.Zero;
        }

        if (bot.AIController is { } botAi)
        {
            botAi.Reset();
            botAi.Enabled = true;
        }
    }

    private static void RestoreOriginalCharacterAiFlag(ActiveSwap swap)
    {
        if (swap.OriginalCharacter.Removed) { return; }

        if (swap.OriginalCharacter.AIController is { } origAi)
        {
            origAi.Enabled = swap.OriginalAiWasEnabled;
        }
    }

    private static void DetachExternalSwap(ActiveSwap swap)
    {
        activeSwapsBySessionId.Remove(swap.Client.SessionId);
        activeSwapsByBotId.Remove(swap.ControlledBot.ID);
        parkedOriginalCharacterIds.Remove(swap.OriginalCharacter.ID);

        if (!swap.ControlledBot.Removed && swap.Client.Character != swap.ControlledBot)
        {
            ReleaseBotBackToAI(swap.ControlledBot);
        }

        RestoreOriginalCharacterAiFlag(swap);
    }

    private static bool IsValidCrewBot(Character target, Client client, Character originalCharacter)
    {
        if (!target.IsHuman || !target.IsOnPlayerTeam || !target.IsBot)
        {
            return false;
        }

        // Must be on the same team as the requesting player (important in PvP).
        CharacterTeamType expectedTeam = originalCharacter.TeamID != CharacterTeamType.None
            ? originalCharacter.TeamID
            : client.TeamID;
        if (expectedTeam != CharacterTeamType.None && target.TeamID != expectedTeam)
        {
            return false;
        }

        // Restrict to actual crew bots (never outpost NPCs, guards, merchants, or mission VIPs).
        return GameSession.GetSessionCrewCharacters(CharacterType.Bot).Contains(target);
    }

    private static bool IsControlledByAnotherClient(Character target, Client requester)
    {
        GameServer? server = GameMain.Server;
        if (server == null) { return false; }

        foreach (Client other in server.ConnectedClients)
        {
            if (other != requester && other.Character == target)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasSwitchPermission(Client client)
    {
        return client.Permissions.HasFlag(ClientPermissions.ManageRound) ||
               client.Permissions.HasFlag(ClientPermissions.ConsoleCommands);
    }

    private static SwapStateSnapshotPacket BuildSnapshot()
    {
        ActiveSwapEntry[] entries = new ActiveSwapEntry[activeSwapsBySessionId.Count];
        int i = 0;
        foreach (ActiveSwap swap in activeSwapsBySessionId.Values)
        {
            entries[i++] = new ActiveSwapEntry
            {
                ClientSessionId = swap.Client.SessionId,
                ClientName = swap.Client.Name ?? string.Empty,
                OriginalCharacterId = swap.OriginalCharacter.ID,
                ControlledBotId = swap.ControlledBot.ID
            };
        }

        return new SwapStateSnapshotPacket { Swaps = entries };
    }

    private static void BroadcastSnapshot()
    {
        if (GameMain.Server == null) { return; }
        Services.GameNetwork.Broadcast(NetHeader.SwapStateSnapshot, BuildSnapshot());
    }

    private static void SendSnapshotToClient(Client client)
    {
        if (GameMain.Server == null) { return; }
        Services.GameNetwork.SendToClient(client, NetHeader.SwapStateSnapshot, BuildSnapshot());
    }

    private static void SendNotice(Client client, SwitchNoticeReason reason, string? extraName = null)
    {
        if (GameMain.Server == null || reason == SwitchNoticeReason.None) { return; }
        Services.GameNetwork.SendToClient(client, NetHeader.SwitchNotice, new SwitchNoticePacket
        {
            Reason = reason,
            ExtraName = extraName ?? string.Empty
        });
    }
}
