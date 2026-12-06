using Barotrauma;
using Barotrauma.Networking;
using DeathSyncFix.Core;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace DeathSyncFix.Server;

/// <summary>
/// Sends the exact health of every character that was just damaged to the clients that have
/// the mod, so those clients do not have to work the damage out by themselves.
/// </summary>
/// <remarks>
/// The game leaves each client to tally weapon damage from its own simulation and corrects it
/// with a health update every two seconds or so. The clients' hits do not always match the
/// server's, which is where creatures that "die" and get back up come from. With both sides
/// running the mod there is no need to guess: the server knows what every hit did and says so
/// right away, in a message of its own that does not wait for a position update.
/// <br/><br/>
/// Hits on one character within <see cref="FlushInterval"/> are sent as a single message.
/// Plugin messages are delivered reliably and in order, so no hit result is lost.
/// </remarks>
internal static class HealthPushServer
{
    /// <summary>
    /// Shortest time between two pushes, i.e. at most 20 messages per second for a character
    /// that is hit without pause. One server tick at the default tick rate.
    /// </summary>
    private const double FlushInterval = 0.05;

    private static readonly HashSet<Client> moddedClients = new();
    private static readonly HashSet<Character> damagedCharacters = new();
    private static double nextFlushTime;

    public static bool HasMod(Client client) => moddedClients.Contains(client);

    public static void Clear()
    {
        moddedClients.Clear();
        damagedCharacters.Clear();
        nextFlushTime = 0.0;
    }

    public static void HandleHello(HelloPacket packet, Client client)
    {
        // The answer always goes out, so the client can tell "other version" from "no mod".
        Services.GameNetwork.SendToClient(client, NetHeader.HelloAck, new HelloAckPacket { ProtocolVersion = NetProtocol.Version });

        // A client built for another protocol version is treated like one without the mod.
        if (packet.ProtocolVersion != NetProtocol.Version)
        {
            Services.DebugConsole.NewMessage(
                $"[DeathSyncFix] {client.Name} has another version of the mod (protocol {packet.ProtocolVersion}, " +
                $"this server {NetProtocol.Version}): treating them like a player without it.", Color.Orange);
            return;
        }

        // Once per player and round: clients announce themselves again when a round starts.
        if (moddedClients.Add(client))
        {
            Services.DebugConsole.NewMessage(
                $"[DeathSyncFix] {client.Name} has the mod: sending them the result of every hit.", Color.Lime);
        }
    }

    public static void OnClientDisconnected(Client client) => moddedClients.Remove(client);

    /// <summary>
    /// Clients announce themselves again at the start of every round, so the list starts empty.
    /// </summary>
    public static void OnRoundEnded(GameSession gameSession) => Clear();

    public static void OnPostUpdate(float deltaTime)
    {
        if (damagedCharacters.Count == 0 || Timing.TotalTime < nextFlushTime) { return; }
        nextFlushTime = Timing.TotalTime + FlushInterval;

        foreach (Character character in damagedCharacters)
        {
            Push(character);
        }
        damagedCharacters.Clear();
    }

    private static void Push(Character character)
    {
        // A death is sent at once as its own event, and corpses send no health data.
        if (character.Removed || character.IsDead) { return; }

        var healthData = new ReadWriteMessage();
        character.CharacterHealth.ServerWrite(healthData);
        if (healthData.LengthBytes > NetProtocol.MaxHealthBytes) { return; }

        var packet = new HealthPushPacket
        {
            CharacterId = character.ID,
            SentTime = (float)Lidgren.Network.NetTime.Now,
            Health = healthData.Buffer.AsSpan(0, healthData.LengthBytes).ToArray(),
        };

        foreach (Client client in moddedClients)
        {
            // A client that is still catching up may not know the character yet.
            if (!client.InGame || client.NeedsMidRoundSync) { continue; }
            if (!CanSee(client, character)) { continue; }

            Services.GameNetwork.SendToClient(client, NetHeader.HealthPush, packet);
        }
    }

    /// <summary>
    /// Same rule the game uses to decide whether a client gets position updates of a character:
    /// the client's character, what that character is looking through (e.g. a turret
    /// periscope), or the spot a spectator is watching must be within the character's disable
    /// distance. A client that does not get the character's position has no use for its health.
    /// </summary>
    private static bool CanSee(Client client, Character character)
    {
        float maxDistanceSquared = character.Params.DisableDistance * character.Params.DisableDistance;

        if (client.SpectatePos is Vector2 spectatePosition)
        {
            return DistanceSquared(spectatePosition, character) < maxDistanceSquared;
        }

        if (client.Character is not { Removed: false } clientCharacter) { return false; }
        if (clientCharacter == character) { return true; }

        if (DistanceSquared(clientCharacter.WorldPosition, character) < maxDistanceSquared) { return true; }

        return clientCharacter.ViewTarget is { } viewTarget && viewTarget != clientCharacter &&
               DistanceSquared(viewTarget.WorldPosition, character) < maxDistanceSquared;
    }

    private static float DistanceSquared(Vector2 viewPosition, Character character)
    {
        float distanceSquared = Vector2.DistanceSquared(viewPosition, character.WorldPosition);
        if (character.ViewTarget is { } viewTarget && viewTarget != character)
        {
            distanceSquared = Math.Min(distanceSquared, Vector2.DistanceSquared(viewPosition, viewTarget.WorldPosition));
        }
        return distanceSquared;
    }

    [HarmonyPatch(typeof(CharacterHealth), nameof(CharacterHealth.ApplyDamage))]
    private static class DamageAppliedPatch
    {
        public static void Postfix(CharacterHealth __instance)
        {
            if (moddedClients.Count == 0) { return; }
            if (GameMain.NetworkMember is not { IsServer: true }) { return; }

            damagedCharacters.Add(__instance.Character);
        }
    }
}
