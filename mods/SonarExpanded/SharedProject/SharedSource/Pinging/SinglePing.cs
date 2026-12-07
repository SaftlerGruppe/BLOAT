using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Networking;
using HarmonyLib;
using Microsoft.Xna.Framework;
using SonarExpanded.Components;
using SonarExpanded.Core;

namespace SonarExpanded.Pinging;

/// <summary>A single ping queued on a terminal, run by the next <see cref="Sonar.Update"/>.</summary>
/// <param name="Directional">A 30° cone instead of a circle.</param>
/// <param name="Direction">Vanilla's <c>pingDirection</c> for this ping (screen orientation, Y down).</param>
/// <param name="ExpiresAt">Dropped if it cannot run by then (Timing.TotalTime).</param>
internal readonly record struct PendingPing(bool Directional, Vector2 Direction, double ExpiresAt);

/// <summary>
/// D2 and Q1 (M5): one ping on demand while the lever is on Passive, next to vanilla's auto-ping lever.
/// </summary>
/// <remarks>
/// <para>The ping runs through vanilla's own ping cycle: for one <see cref="Sonar.Update"/> the sonar is put in
/// Active mode with the requested shape and direction, so vanilla starts the ping exactly as an auto-ping (the
/// display, the creatures it attracts, and <c>item.Use</c>, which fires Real Sonar's <c>OnUse</c> effects once).</para>
/// <para>Multiplayer: the client asks the server, the server checks it and tells everyone (itself included) to run
/// the ping. Singleplayer queues it directly.</para>
/// <para>Cooldown: vanilla's ping takes 2 s and runs one at a time, so a single ping is allowed when none is in
/// flight and 2 s have passed. It never pings faster than the auto-ping.</para>
/// </remarks>
internal static class SinglePing
{
    public const float CooldownSeconds = 2.0f;

    /// <summary>A ping that cannot start in time (no power, the lever's last ping still in flight) is dropped.</summary>
    private const double PendingTimeout = 3.0;

    public static bool IsPingInFlight(Sonar sonar)
    {
        for (int i = 0; i < sonar.activePingsCount; i++)
        {
            if (sonar.activePings[i] is Sonar.ActivePing ping && ping.State < 1.0f) { return true; }
        }
        return false;
    }

    /// <summary>Queues the ping on this machine's copy of the terminal.</summary>
    public static void Queue(SonarExpandedConsole console, bool directional, float angle)
    {
        double now = Timing.TotalTime;
        console.PendingPing = new PendingPing(directional, new Vector2(MathF.Cos(angle), MathF.Sin(angle)), now + PendingTimeout);
        console.LastPingTime = now;
    }

    private static bool TryGetTerminal(ushort itemId, out Item item, out Sonar sonar, out SonarExpandedConsole console)
    {
        item = (Entity.FindEntityByID(itemId) as Item)!;
        sonar = item?.GetComponent<Sonar>()!;
        console = item?.GetComponent<SonarExpandedConsole>()!;
        return item != null && !item.Removed && sonar != null && console != null;
    }

#if SERVER
    /// <summary>
    /// A player asks for a ping. Only the player at the terminal may ping it, only while it is on Passive, and only
    /// once the cooldown has passed (a little slack for frame timing).
    /// </summary>
    public static void OnRequest(PingPacket packet, Client client)
    {
        if (!TryGetTerminal(packet.ItemId, out Item item, out Sonar sonar, out SonarExpandedConsole console)) { return; }
        if (client.Character is not { IsDead: false, IsIncapacitated: false } character || character.SelectedItem != item) { return; }
        if (sonar.currentMode != Sonar.Mode.Passive) { return; }
        if (Timing.TotalTime - console.LastPingTime < CooldownSeconds - 0.25) { return; }

        Queue(console, packet.Directional, packet.Angle);
        Services.GameNetwork.Broadcast(NetHeader.PingNow, packet);
    }
#endif

#if CLIENT
    /// <summary>Whether the PING button and hotkey are usable now.</summary>
    public static bool CanRequest(Sonar sonar, SonarExpandedConsole console) =>
        sonar.currentMode == Sonar.Mode.Passive &&
        console.PendingPing == null &&
        !IsPingInFlight(sonar) &&
        Timing.TotalTime - console.LastRequestTime >= CooldownSeconds;

    /// <summary>Asks for one ping with the shape and direction the terminal is set to.</summary>
    public static void Request(Sonar sonar, SonarExpandedConsole console)
    {
        if (!CanRequest(sonar, console)) { return; }
        console.LastRequestTime = Timing.TotalTime;
        float angle = MathF.Atan2(sonar.pingDirection.Y, sonar.pingDirection.X);
        if (GameMain.NetworkMember == null)
        {
            Queue(console, sonar.useDirectionalPing, angle);
        }
        else
        {
            Services.GameNetwork.Send(NetHeader.PingRequest, new PingPacket(sonar.Item.ID, sonar.useDirectionalPing, angle));
        }
    }

    /// <summary>The server says a terminal pings now.</summary>
    public static void OnPingNow(PingPacket packet)
    {
        if (!TryGetTerminal(packet.ItemId, out _, out _, out SonarExpandedConsole console)) { return; }
        Queue(console, packet.Directional, packet.Angle);
    }
#endif

    /// <summary>Runs a queued ping inside vanilla's update, as described above. Server and clients.</summary>
    [HarmonyPatch(typeof(Sonar), nameof(Sonar.Update))]
    private static class SonarUpdatePatch
    {
        public struct State
        {
            public SonarExpandedConsole? Console;
            public bool SavedDirectional;
            public Vector2 SavedDirection;
        }

        private static void Prefix(Sonar __instance, out State __state)
        {
            __state = default;
            SonarExpandedConsole? console = __instance.Item.GetComponent<SonarExpandedConsole>();
            if (console?.PendingPing is not PendingPing ping) { return; }

            // The lever went to Active (it pings by itself), or the ping could not start in time.
            if (__instance.currentMode != Sonar.Mode.Passive || Timing.TotalTime > ping.ExpiresAt)
            {
                console.PendingPing = null;
                return;
            }

            __state.Console = console;
            __state.SavedDirectional = __instance.useDirectionalPing;
            __state.SavedDirection = __instance.pingDirection;
            // The fields, not the CurrentMode property: the property also updates the lever's GUI.
            __instance.currentMode = Sonar.Mode.Active;
            __instance.useDirectionalPing = ping.Directional;
            __instance.pingDirection = ping.Direction;
        }

        // A finalizer also runs when Update throws, so the terminal never stays in Active mode.
        private static void Finalizer(Sonar __instance, State __state)
        {
            if (__state.Console == null) { return; }
            __instance.currentMode = Sonar.Mode.Passive;
            __instance.useDirectionalPing = __state.SavedDirectional;
            __instance.pingDirection = __state.SavedDirection;

            // Vanilla starts a new ping at state 0 in this update, unless one is still in flight or there is no power;
            // then try again next frame until the request expires.
            int index = __instance.currentPingIndex;
            if (index >= 0 && __instance.activePings[index] is Sonar.ActivePing ping && ping.State == 0.0f)
            {
                __state.Console.PendingPing = null;
            }
        }
    }
}
