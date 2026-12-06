using Barotrauma;
using Barotrauma.Networking;
using BotSwitcher.Core;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace BotSwitcher.Server;

/// <summary>
/// Server-side Harmony patches that keep parked original characters idle and guarantee every
/// swapped client is restored before any save, disconnect, level transition, or round end.
/// </summary>
internal static class ServerPatches
{
    [HarmonyPatch(typeof(GameServer), nameof(GameServer.Update))]
    private static class GameServerUpdatePatch
    {
        public static void Postfix()
        {
            BotSwitchServer.Update();
        }
    }

    [HarmonyPatch(typeof(HumanAIController), nameof(HumanAIController.Update))]
    private static class HumanAIControllerUpdatePatch
    {
        public static bool Prefix(HumanAIController __instance)
        {
            if (!BotSwitchServer.IsParkedCharacter(__instance.Character))
            {
                return true;
            }

            // Parked player character must stand still and perform no AI actions.
            __instance.Character.ClearInputs();
            if (__instance.Character.AnimController != null)
            {
                __instance.Character.AnimController.TargetMovement = Vector2.Zero;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.DisconnectClient), new[] { typeof(Client), typeof(PeerDisconnectPacket) })]
    private static class DisconnectClientPatch
    {
        public static void Prefix(Client client)
        {
            // Restore before Barotrauma marks client.Character as ClientDisconnected,
            // so the player's own body (not the bot) is marked disconnected.
            BotSwitchServer.RestoreClient(client, SwitchNoticeReason.None, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(GameServer), "ReadTakeOverBotMessage")]
    private static class ReadTakeOverBotMessagePatch
    {
        public static void Prefix(Client sender)
        {
            // If a player triggers vanilla permanent bot takeover while swapped, detach our temporary swap first.
            BotSwitchServer.RestoreClient(sender, SwitchNoticeReason.None, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.SaveAndQuitRound))]
    private static class SaveAndQuitRoundPatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.EndGame))]
    private static class EndGamePatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(GameServer), nameof(GameServer.TrySwitchSubmarine))]
    private static class TrySwitchSubmarinePatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(GameSession), nameof(GameSession.EndRound))]
    private static class GameSessionEndRoundPatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(GameSession), nameof(GameSession.Save))]
    private static class GameSessionSavePatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(MultiPlayerCampaign), nameof(MultiPlayerCampaign.SavePlayers))]
    private static class MultiPlayerCampaignSavePlayersPatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(MultiPlayerCampaign), nameof(MultiPlayerCampaign.Save))]
    private static class MultiPlayerCampaignSavePatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(MultiPlayerCampaign), nameof(MultiPlayerCampaign.End))]
    private static class MultiPlayerCampaignEndPatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(MultiPlayerCampaign), "DoLevelTransition")]
    private static class MultiPlayerCampaignLevelTransitionPatch
    {
        public static void Prefix()
        {
            BotSwitchServer.RestoreAllSwappedClients(SwitchNoticeReason.ReturnedRoundTransition, broadcast: true);
        }
    }

    [HarmonyPatch(typeof(CrewManager), nameof(CrewManager.InitRound))]
    private static class CrewManagerInitRoundPatch
    {
        public static void Postfix()
        {
            BotSwitchServer.ClearAllState();
        }
    }
}
