using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SonarExpanded.Components;
using SonarExpanded.Controls;
using SonarExpanded.Hearing;
using Voronoi2;

namespace SonarExpanded.Display;

/// <summary>
/// M1 and M2 changes to how the nav terminal's active pings are processed and drawn. Client only: vanilla runs
/// all of this on each client, and nothing here is synced or seen by creatures.
/// </summary>
/// <remarks>
/// <para>
/// How vanilla works (client Sonar.cs at 1.15.34.1): every HUD frame, each ping in flight calls <c>Ping</c> with
/// the band its wave front swept since the last frame, in display pixels. <c>Ping</c> turns the band into world
/// units with <c>DisplayScale / zoom</c>, lights up walls in it through <c>CreateBlipsForLine</c>, and adds blips
/// for creatures and items. Walls are cut off at the display edge at zoom 1, which is the terminal's range.
/// </para>
/// <para>
/// Our changes, only for nav terminals that carry <see cref="SonarExpandedConsole"/>:
/// <list type="bullet">
/// <item>Zoomed out below 1, the HUD update runs at zoom 1, so the circular ping does exactly what it does in
/// vanilla at zoom 1 and its reach stays the terminal's range (D27).</item>
/// <item>A directional ping is processed as if the range were twice as long, so its wave, walls, creatures and
/// items reach 2x the range (D26). Only the display changes: the terminal's <c>Range</c>, creature loudness and
/// Real Sonar's damage stay vanilla. Vanilla only looks up wall cells about 14 km around the sub, so the extra
/// distance gets its own wall pass.</item>
/// <item>The ping circle is drawn to match the real reach at the current zoom.</item>
/// <item>Wall echoes of active pings, and of the "passive pings" where vanilla lets a noise source (such as our own
/// sub) light up the walls around it, go into the terminal's <see cref="WallMemory"/> (M2), which draws them back in.</item>
/// </list>
/// </para>
/// </remarks>
internal static class SonarPingPatches
{
    /// <summary>Vanilla's wall cell search depth in <c>Ping</c> (grid cells of <see cref="Level.GridCellSize"/>).</summary>
    private const int VanillaCellDepth = 7;

    /// <summary>The far wall pass also takes edges that are a little outside the sector, as vanilla's per-blip test is exact.</summary>
    private static readonly float FarPassConeDot = MathF.Cos(MathHelper.ToRadians(20.0f));

    private sealed class PingScope
    {
        public required Sonar Sonar;
        public required WallMemory Memory;
        public int PingId;
        public bool Passive;
        public float SavedZoom;
        public float SavedDisplayScale;
        public bool Normalized;
        public bool Directional;
        public Vector2 WorldDirection;
        public float Reach;
    }

    // The ping being processed right now. Everything here runs on the main thread, one ping at a time.
    private static PingScope? current;

    // Marks where a CreateBlipsForLine call started adding blips. Never matches the dedupe test inside
    // (NaN position, maximum fade timer), so vanilla never removes it.
    private static readonly SonarBlip Sentinel = new(new Vector2(float.NaN), float.MaxValue, 0.0f);
    private static bool sentinelPlaced;

    private static readonly HashSet<VoronoiCell> nearCells = new();

    public static void Reset()
    {
        current = null;
        sentinelPlaced = false;
        nearCells.Clear();
    }

    private static Sonar.ActivePing? FindPing(Sonar sonar, float pingRadius, float displayRadius, float zoom)
    {
        // Vanilla passes DisplayRadius * State / zoom for each ping in flight.
        for (int i = 0; i < sonar.activePingsCount; i++)
        {
            Sonar.ActivePing ping = sonar.activePings[i];
            if (ping != null && Math.Abs(displayRadius * ping.State / zoom - pingRadius) <= 0.001f * displayRadius)
            {
                return ping;
            }
        }
        return null;
    }

    [HarmonyPatch(typeof(Sonar), nameof(Sonar.UpdateHUDComponentSpecific))]
    private static class UpdateHudPatch
    {
        public struct State
        {
            public SonarExpandedConsole? Console;
            public bool Clamped;
            public float SavedZoom;
            public float SavedDisplayScale;
        }

        private static void Prefix(Sonar __instance, Character character, out State __state)
        {
            __state = default;
            SonarExpandedConsole? console = SonarDisplay.GetConsole(__instance);
            if (console == null) { return; }

            __state.Console = console;
            console.Memory.HelmSkill = character == null ? 0.0f : character.GetSkillLevel(Tags.HelmSkill) / 100.0f;
            ExtendedZoom.ZoomChangedByPlayer = false;

            if (__instance.zoom < 1.0f && __instance.DisplayRadius > 0.0f && __instance.Range > 0.0f)
            {
                __state.Clamped = true;
                __state.SavedZoom = __instance.zoom;
                __state.SavedDisplayScale = __instance.DisplayScale;
                __instance.zoom = 1.0f;
                __instance.DisplayScale = __instance.DisplayRadius / __instance.Range;
            }
        }

        private static void Finalizer(Sonar __instance, State __state)
        {
            if (__state.Console == null) { return; }

            if (__state.Clamped)
            {
                // Keep a zoom the player or the docking auto-zoom set during the update; otherwise restore ours.
                if (!ExtendedZoom.ZoomChangedByPlayer && __instance.zoom == 1.0f) { __instance.zoom = __state.SavedZoom; }
                __instance.DisplayScale = __state.SavedDisplayScale;
            }
            ExtendedZoom.SyncSlider(__instance);
            __state.Console.Memory.Update(SonarDisplay.DamageFadeFactor(__instance.Item));
        }
    }

    [HarmonyPatch(typeof(Sonar), nameof(Sonar.Ping))]
    private static class PingPatch
    {
        private static void Prefix(Sonar __instance, Vector2 pingSource, ref float pingRadius, ref float prevPingRadius,
            ref float displayScale, ref float range, bool passive, out PingScope? __state)
        {
            __state = null;
            if (current != null) { return; }

            SonarExpandedConsole? console = SonarDisplay.GetConsole(__instance);
            float displayRadius = __instance.DisplayRadius;
            if (console == null || displayRadius <= 0.0f || __instance.Range <= 0.0f) { return; }

            float zoom = __instance.zoom;

            if (passive)
            {
                // A noise source (our own sub, a creature, another sub) lighting up the walls around it. Vanilla
                // repeats this about once a second while the source is within range. Its echoes refresh the
                // outlines right next to them (see WallMemory.Capture) and stay once the sub has moved on.
                current = __state = new PingScope
                {
                    Sonar = __instance,
                    Memory = console.Memory,
                    PingId = console.Memory.BeginPassivePing(),
                    Passive = true,
                    SavedZoom = zoom,
                    SavedDisplayScale = __instance.DisplayScale
                };
                return;
            }

            Sonar.ActivePing? ping = FindPing(__instance, pingRadius, displayRadius, zoom);
            if (ping == null) { return; }

            var scope = new PingScope
            {
                Sonar = __instance,
                Memory = console.Memory,
                PingId = console.Memory.BeginPing(ping),
                SavedZoom = zoom,
                SavedDisplayScale = __instance.DisplayScale,
                Directional = ping.IsDirectional,
                // The ping direction is in screen orientation (Y down).
                WorldDirection = Vector2.Normalize(new Vector2(ping.Direction.X, -ping.Direction.Y))
            };

            if (ping.IsDirectional)
            {
                // Run vanilla's logic at zoom 1 with a display scale for twice the range: the wave front then
                // moves through 2x the range in the same time, and walls, creatures and items are found out to it.
                float reach = __instance.Range * SonarDisplay.DirectionalReach;
                pingRadius *= zoom;
                prevPingRadius *= zoom;
                __instance.zoom = 1.0f;
                __instance.DisplayScale = displayRadius / reach;
                displayScale = __instance.DisplayScale;
                range = reach;
                scope.Normalized = true;
            }

            // World units per display pixel, as vanilla's wall code uses it.
            float worldPerPixel = __instance.zoom / __instance.DisplayScale;
            scope.Reach = displayRadius * worldPerPixel;
            console.Memory.ClearSwept(pingSource, prevPingRadius * worldPerPixel, pingRadius * worldPerPixel,
                scope.Directional, scope.WorldDirection, scope.PingId);
            // D29: heard contacts the wave passes get a measured range.
            console.Hearing.AddPingSweep(pingSource, prevPingRadius * worldPerPixel, pingRadius * worldPerPixel,
                scope.Directional, scope.WorldDirection);

            current = scope;
            __state = scope;
        }

        private static void Postfix(Sonar __instance, Vector2 pingSource, Vector2 transducerPos, float pingRadius,
            float prevPingRadius, float range, float pingStrength, PingScope? __state)
        {
            if (__state is not { Directional: true }) { return; }
            AddFarWalls(__instance, __state, pingSource, transducerPos, pingRadius, prevPingRadius, range, pingStrength);
        }

        private static void Finalizer(Sonar __instance, PingScope? __state)
        {
            if (__state == null) { return; }
            current = null;
            if (__state.Normalized)
            {
                __instance.zoom = __state.SavedZoom;
                __instance.DisplayScale = __state.SavedDisplayScale;
            }
        }
    }

    /// <summary>
    /// Vanilla's wall pass, for the level cells beyond its 7-cell search, so a directional ping can show walls out
    /// to 2x the range. Same per-edge rules as vanilla; edges outside the swept band or the sector are skipped early.
    /// </summary>
    private static void AddFarWalls(Sonar sonar, PingScope scope, Vector2 pingSource, Vector2 transducerPos,
        float pingRadius, float prevPingRadius, float range, float pingStrength)
    {
        Level? level = Level.Loaded;
        if (level == null) { return; }
        if (sonar.Item.CurrentHull != null && sonar.DetectSubmarineWalls) { return; }

        int depth = (int)MathF.Ceiling(scope.Reach / Level.GridCellSize) + 1;
        if (depth <= VanillaCellDepth) { return; }

        float worldPerPixel = sonar.zoom / sonar.DisplayScale;
        float front = pingRadius * worldPerPixel;
        float previousFront = prevPingRadius * worldPerPixel;
        if (front <= previousFront) { return; }

        // GetCells returns the same reused list each call, so copy the vanilla set before asking for the larger one.
        nearCells.Clear();
        foreach (VoronoiCell cell in level.GetCells(pingSource, VanillaCellDepth)) { nearCells.Add(cell); }

        foreach (VoronoiCell cell in level.GetCells(pingSource, depth))
        {
            if (nearCells.Contains(cell)) { continue; }
            foreach (GraphEdge edge in cell.Edges)
            {
                if (!edge.IsSolid) { continue; }

                Vector2 point1 = edge.Point1 + cell.Translation;
                Vector2 point2 = edge.Point2 + cell.Translation;
                if (!SegmentTouchesBand(pingSource, point1, point2, previousFront, front)) { continue; }
                if (!SegmentInSector(transducerPos, point1, point2, scope.WorldDirection)) { continue; }

                // The normal of the edge must point toward the ping source to be visible (vanilla rule).
                float cellDot = Vector2.Dot(edge.Center + cell.Translation - pingSource, edge.GetNormal(cell));
                if (cellDot > 0) { continue; }

                float facingDot = Vector2.Dot(
                    Vector2.Normalize(edge.Point1 - edge.Point2),
                    Vector2.Normalize(cell.Center - pingSource));

                sonar.CreateBlipsForLine(point1, point2, pingSource, transducerPos,
                    pingRadius, prevPingRadius,
                    350.0f, 3.0f * (Math.Abs(facingDot) + 1.0f), range, pingStrength, passive: false,
                    blipType: cell.IsDestructible ? Sonar.BlipType.Destructible : Sonar.BlipType.Default);
            }
        }
    }

    private static bool SegmentTouchesBand(Vector2 source, Vector2 a, Vector2 b, float innerRadius, float outerRadius)
    {
        const float Margin = 100.0f;
        float far = Math.Max(Vector2.Distance(source, a), Vector2.Distance(source, b));
        if (far < innerRadius - Margin) { return false; }

        Vector2 ab = b - a;
        float lengthSqr = ab.LengthSquared();
        float t = lengthSqr > 0.0f ? MathHelper.Clamp(Vector2.Dot(source - a, ab) / lengthSqr, 0.0f, 1.0f) : 0.0f;
        float near = Vector2.Distance(source, a + ab * t);
        return near <= outerRadius + Margin;
    }

    private static bool SegmentInSector(Vector2 source, Vector2 a, Vector2 b, Vector2 direction)
    {
        return InSector(a) || InSector(b) || InSector((a + b) / 2.0f);

        bool InSector(Vector2 point)
        {
            Vector2 diff = point - source;
            float length = diff.Length();
            return length > 0.0f && Vector2.Dot(diff / length, direction) >= FarPassConeDot;
        }
    }

    /// <summary>Moves the wall echoes of our pings (active and passive) out of vanilla's blip list into the wall memory.</summary>
    [HarmonyPatch(typeof(Sonar), nameof(Sonar.CreateBlipsForLine))]
    private static class CreateBlipsForLinePatch
    {
        private static void Prefix(Sonar __instance)
        {
            if (sentinelPlaced || current == null || current.Sonar != __instance) { return; }
            __instance.sonarBlips.Add(Sentinel);
            sentinelPlaced = true;
        }

        private static void Postfix(Sonar __instance)
        {
            if (!sentinelPlaced || current == null || current.Sonar != __instance) { return; }
            sentinelPlaced = false;

            List<SonarBlip> blips = __instance.sonarBlips;
            int start = blips.LastIndexOf(Sentinel);
            if (start < 0) { return; }

            float keepChance = current.Memory.KeepChance(start);
            // Vanilla's dedupe distance: 200 units at zoom 1 (the HUD update runs at zoom 1 when zoomed out further).
            float dedupeDistance = current.Passive ? 200.0f / Math.Max(__instance.zoom, 1.0f) : 0.0f;
            for (int i = start + 1; i < blips.Count; i++)
            {
                if (keepChance >= 1.0f || Rand.Range(0.0f, 1.0f) < keepChance)
                {
                    current.Memory.Capture(blips[i], current.PingId, dedupeDistance);
                }
            }
            blips.RemoveRange(start, blips.Count - start);
        }

        // Only does anything when the original threw before the postfix could tidy up.
        private static void Finalizer(Sonar __instance)
        {
            if (!sentinelPlaced) { return; }
            sentinelPlaced = false;
            __instance.sonarBlips.Remove(Sentinel);
        }
    }

    [HarmonyPatch(typeof(Sonar), nameof(Sonar.DrawSonar))]
    private static class DrawSonarPatch
    {
        public struct State
        {
            public Sonar.ActivePing? Ping;
            public float SavedPingState;
            public int MemoryStart;
            public int MemoryCount;
        }

        private static void Prefix(Sonar __instance, out State __state)
        {
            __state = default;
            SonarExpandedConsole? console = SonarDisplay.GetConsole(__instance);
            if (console == null) { return; }

            // Vanilla draws the current ping's circle so that it reaches the display edge when the ping ends.
            // Scale it to the real reach: half way out for the circular ping at zoom 0.5, 2x the range for a
            // directional one (it fades out as it leaves the display).
            int index = __instance.currentPingIndex;
            if (index >= 0 && index < __instance.activePings.Length && __instance.activePings[index] is Sonar.ActivePing ping
                && ping.State <= 1.0f)
            {
                float zoom = __instance.zoom;
                float scale = ping.IsDirectional ? SonarDisplay.DirectionalReach * zoom : Math.Min(zoom, 1.0f);
                if (scale != 1.0f)
                {
                    __state.Ping = ping;
                    __state.SavedPingState = ping.State;
                    ping.State = Math.Min(ping.State * scale, 1.0f);
                }
            }

            // Draw the remembered walls and the hydrophone contacts (M3) with vanilla's blip drawing, under the
            // screen overlay.
            List<SonarBlip> blips = __instance.sonarBlips;
            __state.MemoryStart = blips.Count;
            console.Memory.AppendForDrawing(blips, SonarDisplay.DamageFadeFactor(__instance.Item));
            HearingOverlay.AppendBlips(console, __instance, blips);
            __state.MemoryCount = blips.Count - __state.MemoryStart;
        }

        private static void Postfix(Sonar __instance, SpriteBatch spriteBatch, Rectangle rect)
        {
            SonarExpandedConsole? console = SonarDisplay.GetConsole(__instance);
            if (console == null) { return; }
            SonarControls.DrawRing(spriteBatch, __instance, console, rect);
            HearingOverlay.Draw(spriteBatch, console, __instance);
        }

        private static void Finalizer(Sonar __instance, State __state)
        {
            if (__state.Ping != null) { __state.Ping.State = __state.SavedPingState; }
            if (__state.MemoryCount > 0)
            {
                __instance.sonarBlips.RemoveRange(__state.MemoryStart, __state.MemoryCount);
            }
        }
    }
}
