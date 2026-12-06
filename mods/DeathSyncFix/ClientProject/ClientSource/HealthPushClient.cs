using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Networking;
using DeathSyncFix.Core;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace DeathSyncFix.Client;

/// <summary>
/// Client side of the health push: finds out whether the server has the mod, and if it does,
/// shows the health the server sends after every hit instead of the client's own tally.
/// </summary>
/// <remarks>
/// Pushes arrive reliably and in order, but they are not ordered against the game's own health
/// updates, which travel in unreliable packets. Both carry the server's send time on the same
/// clock, so the newest one wins: a push older than what is already shown is dropped, and a
/// game update older than the last push is followed by putting that push back.
/// </remarks>
internal static class HealthPushClient
{
    private sealed class PushState
    {
        /// <summary>Server send time of the newest health shown for the character.</summary>
        public float Time;

        /// <summary>The last pushed health, while no newer game update has replaced it.</summary>
        public byte[]? PushedHealth;
    }

    // Weak keys: an entry goes away with its character, so nothing piles up across rounds.
    private static readonly ConditionalWeakTable<Character, PushState> states = new();

    /// <summary>True while a pushed health block is being read, as opposed to a game update.</summary>
    private static bool readingPush;

    /// <summary>
    /// True once the server has confirmed, for the current round, that it pushes the result of
    /// every hit. Only then does the client stop working out weapon damage by itself.
    /// </summary>
    public static bool ServerPushesHealth { get; private set; }

    public static void Clear()
    {
        ServerPushesHealth = false;
        readingPush = false;
        states.Clear();
    }

    /// <summary>
    /// Runs when a round has started for this client, also after joining one in progress.
    /// A server without the mod never answers, and the client keeps the vanilla behaviour.
    /// </summary>
    public static void OnRoundStarted(GameSession gameSession)
    {
        Clear();
        Services.GameNetwork.Send(NetHeader.Hello, new HelloPacket { ProtocolVersion = NetProtocol.Version });

        // Without this line and the answer below, a failed handshake would look exactly like
        // a working one: the client just keeps the fixes it applies by itself.
        Services.DebugConsole.NewMessage("[DeathSyncFix] Round started: asking the server whether it has the mod.");
    }

    public static void OnRoundEnded(GameSession gameSession) => Clear();

    public static void HandleHelloAck(HelloAckPacket packet)
    {
        ServerPushesHealth = packet.ProtocolVersion == NetProtocol.Version;

        if (ServerPushesHealth)
        {
            Services.DebugConsole.NewMessage(
                "[DeathSyncFix] The server has the mod: showing the server's result of every hit.", Color.Lime);
        }
        else
        {
            Services.DebugConsole.NewMessage(
                $"[DeathSyncFix] The server has another version of the mod (protocol {packet.ProtocolVersion}, " +
                $"this client {NetProtocol.Version}): using the client-only fixes.", Color.Orange);
        }
    }

    public static void HandleHealthPush(HealthPushPacket packet)
    {
        if (packet.Health == null) { return; }
        if (Entity.FindEntityByID(packet.CharacterId) is not Character character) { return; }
        if (character.Removed || character.IsDead) { return; }

        PushState state = states.GetOrCreateValue(character);
        if (packet.SentTime < state.Time) { return; }

        state.Time = packet.SentTime;
        state.PushedHealth = packet.Health;
        Read(character, packet.Health);
    }

    private static void Read(Character character, byte[] health)
    {
        readingPush = true;
        try
        {
            // The block was written by the game's own CharacterHealth.ServerWrite.
            character.CharacterHealth.ClientRead(new ReadWriteMessage(health, 0, health.Length * 8, copyBuf: false));
        }
        finally
        {
            readingPush = false;
        }
    }

    /// <summary>
    /// Keeps the game's own health updates and the pushes in order of their send time.
    /// </summary>
    [HarmonyPatch(typeof(CharacterHealth), nameof(CharacterHealth.ClientRead))]
    private static class GameHealthUpdatePatch
    {
        public static void Postfix(CharacterHealth __instance)
        {
            if (readingPush || !ServerPushesHealth) { return; }
            if (StaleStatusGuard.CurrentSendingTime is not float sendingTime) { return; }

            Character character = __instance.Character;
            PushState state = states.GetOrCreateValue(character);
            if (sendingTime > state.Time)
            {
                // The game's update is the newest health now. Remember its time, so a push
                // that was sent earlier and arrives later is recognized as outdated.
                state.Time = sendingTime;
                state.PushedHealth = null;
            }
            else if (state.PushedHealth != null && !character.IsDead)
            {
                // The update was sent before the last push: it had to be read to consume the
                // message, but what it wrote is out of date. Put the pushed health back.
                Read(character, state.PushedHealth);
            }
        }
    }
}
