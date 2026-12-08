using System.Reflection;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Core.Fabrication;

/// <summary>
/// Starts a fabricator the way the player's button does (docs/RECYCLE.md, decision R1).
/// </summary>
/// <remarks>
/// <para>
/// Vanilla has no public way to start a fabricator: <c>Fabricator.StartFabricating(FabricationRecipe, Character, bool)</c>
/// is private and only reached from the fabricator's UI (client) or <c>ServerEventRead</c> (server). Calling it keeps
/// time, skill, quality, skill gain, power, the progress bar and multiplayer sync vanilla's. This is the one private
/// call of the mod, an exception to AGENTS.md's reflection rule the user approved on 2026-12-07.
/// </para>
/// <para>
/// The method is looked up once. If a game update renames or changes it, <see cref="IsAvailable"/> turns false, a
/// message says so once, and the orders that need it tell the player instead of failing (no exception escapes).
/// </para>
/// </remarks>
public static class FabricatorAccess
{
    private const string MethodName = "StartFabricating";

    private static MethodInfo? startMethod;
    private static bool lookedUp;
    private static bool reported;

    /// <summary>Test switch (cheat-only command): behave as if the private method were missing.</summary>
    public static bool SimulateMissing { get; set; }

    /// <summary>Whether fabricators can be started: the private method exists and hasn't failed.</summary>
    public static bool IsAvailable => !SimulateMissing && Method != null;

    private static MethodInfo? Method
    {
        get
        {
            if (lookedUp) { return startMethod; }
            lookedUp = true;
            try
            {
                startMethod = AccessTools.Method(typeof(Fabricator), MethodName,
                    [typeof(FabricationRecipe), typeof(Character), typeof(bool)]);
            }
            catch (Exception e)
            {
                startMethod = null;
                Report($"lookup failed: {e.Message}");
            }
            if (startMethod == null) { Report("method not found"); }
            return startMethod;
        }
    }

    /// <summary>
    /// Starts <paramref name="recipe"/> on <paramref name="fabricator"/> for <paramref name="user"/>, with what's in its
    /// input. Returns whether the fabricator is running afterwards.
    /// </summary>
    /// <remarks>
    /// Never on a multiplayer client (the server runs the bots and syncs the state), never on a running fabricator
    /// (vanilla's ServerEventRead checks that, not StartFabricating). StartFabricating returns silently when the output
    /// has no room; the caller must also check again a moment later, because the fabricator cancels on its next update
    /// when an ingredient is missing.
    /// </remarks>
    public static bool TryStart(Fabricator fabricator, FabricationRecipe recipe, Character user)
    {
        if (GameMain.NetworkMember is { IsClient: true }) { return false; }
        if (fabricator.IsActive || !IsAvailable) { return false; }
        try
        {
            startMethod!.Invoke(fabricator, [recipe, user, true]);
        }
        catch (Exception e)
        {
            // A changed signature or a failure inside: switch it off for this session rather than retry every second.
            startMethod = null;
            Report($"call failed: {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}");
            return false;
        }
        return fabricator.IsActive;
    }

    private static void Report(string reason)
    {
        if (reported) { return; }
        reported = true;
        Services.DebugConsole.NewMessage($"[CrewExpanded] Can't start fabricators ({nameof(Fabricator)}.{MethodName}: {reason}); "
            + "the Recycle order won't work with this game version.", Color.Orange);
    }

    /// <summary>Forgets the lookup (plugin unload), so nothing of the game's types is kept.</summary>
    public static void Clear()
    {
        startMethod = null;
        lookedUp = false;
        reported = false;
        SimulateMissing = false;
    }
}
