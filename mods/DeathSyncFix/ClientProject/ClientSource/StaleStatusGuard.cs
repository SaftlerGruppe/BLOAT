using System.Runtime.CompilerServices;
using Barotrauma;
using HarmonyLib;

namespace DeathSyncFix.Client;

/// <summary>
/// Stops a multiplayer client from reviving a character because of a server message that is
/// older than the one that killed it.
/// </summary>
/// <remarks>
/// The server reports a character's status (dead or alive, plus afflictions) through two
/// routes that are not ordered against each other: reliable entity events, and the position
/// updates it sends many times per second. Both travel as unreliable packets, so one sent just
/// before a death can arrive just after the message announcing that death. The game applies
/// whichever status it reads last and calls <see cref="Character.Revive"/> as soon as one says
/// "alive", which brings a freshly killed character back with the health it had a moment
/// before dying, until the next status update kills it again.
/// <br/><br/>
/// Every server message carries the time it was sent, so the guard remembers the send time of
/// the message that killed each character and refuses a revive that comes from an earlier one.
/// A real revive (console command, a reconnecting player's character) is always sent after
/// the death and passes through untouched.
/// </remarks>
internal static class StaleStatusGuard
{
    private sealed class DeathStamp
    {
        public float SendingTime;
    }

    // Weak keys: an entry goes away with its character, so nothing piles up across rounds.
    private static readonly ConditionalWeakTable<Character, DeathStamp> deathStamps = new();

    /// <summary>
    /// Send time of the server message being read right now, or null when a status change does
    /// not come from one (spawn data, console commands, singleplayer).
    /// </summary>
    private static float? currentSendingTime;

    /// <inheritdoc cref="currentSendingTime"/>
    public static float? CurrentSendingTime => currentSendingTime;

    public static void Clear()
    {
        deathStamps.Clear();
        currentSendingTime = null;
    }

    [HarmonyPatch(typeof(Character), nameof(Character.ClientReadPosition))]
    private static class ReadPositionPatch
    {
        public static void Prefix(float sendingTime) => currentSendingTime = sendingTime;

        // A finalizer also runs when reading throws, so the time never leaks into a later read.
        public static void Finalizer() => currentSendingTime = null;
    }

    [HarmonyPatch(typeof(Character), nameof(Character.ClientEventRead))]
    private static class ReadEventPatch
    {
        public static void Prefix(float sendingTime) => currentSendingTime = sendingTime;

        public static void Finalizer() => currentSendingTime = null;
    }

    [HarmonyPatch(typeof(Character), nameof(Character.Kill))]
    private static class KillPatch
    {
        public static void Prefix(Character __instance, out bool __state) => __state = __instance.IsDead;

        public static void Postfix(Character __instance, bool __state)
        {
            bool diedNow = !__state && __instance.IsDead;
            if (!diedNow) { return; }

            if (currentSendingTime is float sendingTime)
            {
                deathStamps.AddOrUpdate(__instance, new DeathStamp { SendingTime = sendingTime });
            }
            else
            {
                deathStamps.Remove(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.Revive))]
    private static class RevivePatch
    {
        public static bool Prefix(Character __instance)
        {
            if (__instance.IsDead &&
                currentSendingTime is float sendingTime &&
                deathStamps.TryGetValue(__instance, out DeathStamp? death) &&
                sendingTime < death.SendingTime)
            {
                // The rest of the outdated status is still read, because the message has to be
                // consumed. It only rewrites the corpse's afflictions, which changes nothing
                // while the character stays dead.
                return false;
            }

            deathStamps.Remove(__instance);
            return true;
        }
    }
}
