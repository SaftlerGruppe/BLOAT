using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Networking;
using HarmonyLib;

namespace DeathSyncFix.Server;

/// <summary>
/// Makes the server send a character's health to each client a few times per second while
/// the character is taking weapon damage, instead of about once every two seconds.
/// </summary>
/// <remarks>
/// The server attaches a character's health to its position updates on a timer that backs off
/// to <see cref="NetConfig.MaxHealthUpdateInterval"/> (two seconds). Only a death, a stun or
/// the first wound of a kind on a limb sends it at once; more damage on existing wounds, which
/// is most of a sustained burst, waits for the timer. In between, every client works out the
/// damage of the hits it sees by itself, and the clients' hits do not always match the
/// server's. Two seconds of that is enough for a client to show a creature as finished off
/// while the server still has it alive, until the next health update puts it back on its feet.
/// <br/><br/>
/// The game's timer is shared by all clients and expires for a single server tick, so a client
/// whose position update for the character falls on another tick misses that health update.
/// This patch therefore decides per client: when a position update is written for a client
/// that has not been sent the character's health since it was last damaged, the health is
/// attached, at most once every <see cref="MinInterval"/> seconds per client. The game's own
/// timer is put back afterwards, so the vanilla schedule runs unchanged underneath.
/// <br/><br/>
/// Nothing about the message format changes, so clients do not need the mod for this. It is
/// what players without the mod get; players with it get every hit pushed to them instead.
/// </remarks>
[HarmonyPatch(typeof(Character), nameof(Character.ServerWritePosition))]
internal static class FastHealthUpdates
{
    /// <summary>
    /// Shortest time between two health updates this patch sends to one client about one
    /// character. Lower is more accurate for the client and costs more bandwidth during fights:
    /// health data shares the size-limited packets that carry position updates.
    /// </summary>
    private const double MinInterval = 0.25;

    // Per character: when each client was last sent its health (Timing.TotalTime).
    // Weak keys: an entry goes away with its character, so nothing piles up across rounds.
    private static readonly ConditionalWeakTable<Character, Dictionary<Client, double>> lastHealthSent = new();

    public static void Clear() => lastHealthSent.Clear();

    public static void Prefix(Character __instance, Client c, out (bool Forced, float Timer, bool Pending) __state)
    {
        __state = default;

        // Characters that were never damaged are left entirely to the game's own timer.
        if (__instance.LastDamageTime <= 0.0) { return; }

        // The game attaches health to this update when its timer has run out.
        bool gameSendsHealth = __instance.healthUpdateTimer <= 0.0f;
        if (!gameSendsHealth)
        {
            if (!IsDue(__instance, c)) { return; }

            __state = (true, __instance.healthUpdateTimer, __instance.HealthUpdatePending);
            __instance.healthUpdateTimer = 0.0f;
        }

        lastHealthSent.GetOrCreateValue(__instance)[c] = Timing.TotalTime;
    }

    public static void Postfix(Character __instance, (bool Forced, float Timer, bool Pending) __state)
    {
        if (!__state.Forced) { return; }

        // Writing health also clears the game's "update pending" flag. Restore both, so this
        // extra update does not count as the game's scheduled one for the other clients.
        __instance.healthUpdateTimer = __state.Timer;
        __instance.HealthUpdatePending = __state.Pending;
    }

    private static bool IsDue(Character character, Client client)
    {
        // A death is sent at once as its own event, and corpses send no health data.
        if (character.IsDead) { return false; }

        // Clients with the mod are told about every hit directly (see HealthPushServer).
        if (HealthPushServer.HasMod(client)) { return false; }

        double lastSent = 0.0;
        if (lastHealthSent.TryGetValue(character, out Dictionary<Client, double>? sentTimes))
        {
            sentTimes.TryGetValue(client, out lastSent);
        }

        return character.LastDamageTime > lastSent && Timing.TotalTime - lastSent >= MinInterval;
    }
}
