using Barotrauma;
using BotSwitcher.Core;
using HarmonyLib;

namespace BotSwitcher.Client;

/// <summary>
/// Client-side Harmony patches enabling singleplayer-style crew list clicks in multiplayer
/// and keeping crew list badges/tooltips synchronized with server swap state.
/// </summary>
internal static class ClientPatches
{
    [HarmonyPatch(typeof(CrewManager), nameof(CrewManager.CharacterClicked))]
    private static class CrewManagerCharacterClickedPatch
    {
        public static bool Prefix(CrewManager __instance, object selection, ref bool __result)
        {
            if (!GameMain.IsMultiplayer || GameMain.Client == null)
            {
                return true;
            }

            if (!__instance.AllowCharacterSwitch)
            {
                return true;
            }

            if (selection is not Character target || target.Removed || !target.IsOnPlayerTeam)
            {
                return true;
            }

            // While spectating with no controlled character, preserve vanilla spectator camera focus
            // unless the host explicitly allows switching while dead/incapacitated.
            if (Character.Controlled == null && !ModSettings.AllowWhenIncapacitated && !BotSwitchClient.HasActiveSwap)
            {
                return true;
            }

            // Clicking the character we already control does nothing.
            if (target == Character.Controlled)
            {
                ClearCrewListKeyboardFocus(__instance);
                __result = true;
                return false;
            }

            // Decide whether this click targets a valid switch candidate (own original body, free bot, or locked bot).
            bool isOwnOriginal = BotSwitchClient.IsMyOriginalCharacter(target.ID);
            bool isOtherParkedOriginal = BotSwitchClient.IsOtherPlayersParkedOriginal(target.ID);
            bool isLockedBot = BotSwitchClient.IsBotControlledByOther(target.ID);

            if (isOtherParkedOriginal)
            {
                // Silently ignore clicking another player's parked body.
                return true;
            }

            // Ignore clicking another human player's active character (unless it's actually a bot they took over,
            // in which case we still send the request so the server responds with who controls it).
            if (!isOwnOriginal && !isLockedBot && target.IsPlayer)
            {
                return true;
            }

            BotSwitchClient.RequestSwitch(target);
            ClearCrewListKeyboardFocus(__instance);
            __result = true;
            return false;
        }

        private static void ClearCrewListKeyboardFocus(CrewManager crewManager)
        {
            GUIListBox? crewList = CrewListIndicator.GetCrewList(crewManager);
            if (crewList != null && GUI.KeyboardDispatcher.Subscriber == crewList)
            {
                GUI.KeyboardDispatcher.Subscriber = null;
            }
        }
    }

    [HarmonyPatch(typeof(CrewManager), nameof(CrewManager.AddCharacterToCrewList))]
    private static class AddCharacterToCrewListPatch
    {
        public static void Postfix(GUIComponent? __result)
        {
            CrewListIndicator.UpdateEntryVisuals(__result, refreshTooltip: false);
        }
    }

    [HarmonyPatch(typeof(CrewManager), "SetCharacterComponentTooltip")]
    private static class SetCharacterComponentTooltipPatch
    {
        public static void Postfix(GUIComponent characterComponent)
        {
            CrewListIndicator.AppendTooltipHint(characterComponent);
        }
    }

    [HarmonyPatch(typeof(CrewManager), "UpdateProjectSpecific")]
    private static class CrewManagerUpdatePatch
    {
        public static void Postfix(CrewManager __instance)
        {
            if (!GameMain.IsMultiplayer) { return; }

            BotSwitchClient.RequestInitialSyncIfNeeded();
            CrewListIndicator.RefreshIfDirty(__instance);
        }
    }

    [HarmonyPatch(typeof(CrewManager), nameof(CrewManager.InitRound))]
    private static class CrewManagerInitRoundPatch
    {
        public static void Postfix()
        {
            BotSwitchClient.ClearState();
            BotSwitchClient.MarkNeedsInitialSync();
        }
    }

    [HarmonyPatch(typeof(CrewManager), nameof(CrewManager.Reset))]
    private static class CrewManagerResetPatch
    {
        public static void Postfix()
        {
            BotSwitchClient.ClearState();
        }
    }
}
