using System.Globalization;
using Barotrauma;
using Barotrauma.Items.Components;
using CrewExpanded.Core;
using FarseerPhysics;
using Microsoft.Xna.Framework;

namespace CrewExpanded.Orders.Mine;

/// <summary>
/// Cheat-only console commands for the Mine Nearby tests (docs/MINE_NEARBY.md, section 7).
/// Registered through <see cref="DebugCommands"/>.
/// </summary>
public static class MineDebugCommands
{
    private const string ResourcesCommand = "bloat_crewexpanded_resources";
    private const string SpawnCommand = "bloat_crewexpanded_spawnresources";
    private const string TraceCommand = "bloat_crewexpanded_minetrace";
    private const string FullPhysicsCommand = "bloat_crewexpanded_fullphysics";

    private static readonly string[] OptionNames = ["all", "minerals", "plants"];
    private static readonly string[] KindNames = ["minerals", "plants"];
    private static readonly string[] CountExamples = ["1", "3", "6"];

    private const int MaxSpawnCount = 10;
    /// <summary>
    /// Level generation moves each resource by up to half its <c>RandomOffsetFromWall</c> either way (Level.cs, around
    /// line 3681; 80 for most minerals, so up to 40 px deeper into the wall). The spawn command allows that much.
    /// </summary>
    private const float MaxWallOffset = 50.0f;
    private const int ListedResources = 10;

    public static void Register()
    {
        DebugCommands.Register(ResourcesCommand,
            $"{ResourcesCommand} [all|minerals|plants]: Lists the minerals and plants still attached to the level walls "
            + "within the mining range of your submarine (mod setting), nearest first. For testing the Mine Nearby order.",
            ListResources, getValidArgs: static () => [OptionNames]);

        DebugCommands.Register(SpawnCommand,
            $"{SpawnCommand} [minerals|plants] [count] [offset]: Attaches up to {MaxSpawnCount} minerals or plants (default 3) to "
            + "the level wall nearest to your submarine, within the mining range. Singleplayer or a server without players. For testing the "
            + $"Mine Nearby order without depending on the level. offset (pixels, -{MaxWallOffset:0} to {MaxWallOffset:0}, default 0) "
            + "moves them out of (positive) or into (negative) the wall, as level generation's random offset does.",
            SpawnResources, getValidArgs: static () => [KindNames, CountExamples, ["0", "-40"]]);

        DebugCommands.Register(TraceCommand,
            $"{TraceCommand} [on|off]: Prints what bots with the Mine Nearby order decide (trip states, approach phases, "
            + "picks, why they give up or turn back) to the console. Without an argument it switches the trace on or off. "
            + "In multiplayer the trace goes to the server console.",
            ToggleTrace, getValidArgs: static () => [["on", "off"]]);
        DebugCommands.Register(FullPhysicsCommand,
            $"{FullPhysicsCommand} [on|off]: Keeps every bot out of simple physics, as if a player were next to it. Without an "
            + "argument it switches on or off. For testing on a server without players, where every bot is otherwise in simple "
            + "physics away from the Mine Nearby cut.",
            ToggleFullPhysics, getValidArgs: static () => [["on", "off"]]);
    }

    private static void ToggleFullPhysics(string[] args, Action<string> reply)
    {
        FullPhysics.HoldAllBots = args.Length > 0 ? args[0].Equals("on", StringComparison.OrdinalIgnoreCase) : !FullPhysics.HoldAllBots;
        reply($"Full physics for every bot {(FullPhysics.HoldAllBots ? "on" : "off")}.");
    }

    private static void ToggleTrace(string[] args, Action<string> reply)
    {
        MiningTrace.Enabled = args.Length > 0 ? args[0].Equals("on", StringComparison.OrdinalIgnoreCase) : !MiningTrace.Enabled;
        reply($"Mine Nearby trace {(MiningTrace.Enabled ? "on" : "off")}.");
    }

    private static void ListResources(string[] args, Action<string> reply)
    {
        string optionName = args.Length > 0 ? args[0].ToLowerInvariant() : "all";
        if (!OptionNames.Contains(optionName))
        {
            reply($"Unknown option \"{optionName}\". Use one of: {string.Join(", ", OptionNames)}.");
            return;
        }
        if (ItemQueries.HomeSub(null) is not Submarine sub)
        {
            reply("No submarine is loaded.");
            return;
        }

        float range = ModSettings.Mine.RangeMeters.Value;
        List<Resource> found = MiningTargets.Find(sub.WorldPosition, range, ToOption(optionName));
        int minerals = found.Count(static resource => resource.Kind == ResourceKind.Mineral);
        int plants = found.Count - minerals;
        reply($"{found.Count} resource(s) within {range:0} m of {sub.Info.DisplayName}: {minerals} mineral(s), {plants} plant(s). "
            + $"{MiningTargets.CountAll()} attached in the whole level.");
        foreach (Resource resource in found.Take(ListedResources))
        {
            reply($"  {resource.Item.Name} ({(resource.Kind == ResourceKind.Mineral ? "mineral" : "plant")}): {resource.DistanceMeters:0} m");
        }
        if (found.Count > ListedResources) { reply($"  ... and {found.Count - ListedResources} more."); }
    }

    private static Identifier ToOption(string name) => name switch
    {
        "minerals" => MineOrder.Options.Minerals,
        "plants" => MineOrder.Options.Plants,
        _ => MineOrder.Options.All,
    };

    /// <summary>
    /// Places resources the way level generation does (Level.cs, around line 3678): at a wall point, moved out along
    /// the wall's normal, rotated to face away from it, then attached.
    /// </summary>
    /// <remarks>
    /// Singleplayer only, or a server nobody has joined (automated tests): the spawn reaches clients, but the attached
    /// state doesn't (level generation attaches its resources on every machine itself), so clients would see a loose item.
    /// </remarks>
    private static void SpawnResources(string[] args, Action<string> reply)
    {
        if (!NoClientsToSync())
        {
            reply($"{SpawnCommand} only works in singleplayer or on a server without players.");
            return;
        }
        string kindName = args.Length > 0 ? args[0].ToLowerInvariant() : "minerals";
        if (!KindNames.Contains(kindName))
        {
            reply($"Unknown kind \"{kindName}\". Use one of: {string.Join(", ", KindNames)}.");
            return;
        }
        int count = 3;
        if (args.Length > 1 && !(int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out count)
            && count >= 1 && count <= MaxSpawnCount))
        {
            reply($"\"{args[1]}\" is not a count from 1 to {MaxSpawnCount}.");
            return;
        }
        float offset = 0.0f;
        if (args.Length > 2 && !(float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out offset)
            && Math.Abs(offset) <= MaxWallOffset))
        {
            reply($"\"{args[2]}\" is not an offset from -{MaxWallOffset:0} to {MaxWallOffset:0}.");
            return;
        }
        if (ItemQueries.HomeSub(null) is not Submarine sub || Level.Loaded == null || Entity.Spawner == null)
        {
            reply("No level is loaded.");
            return;
        }

        ResourceKind kind = kindName == "plants" ? ResourceKind.Plant : ResourceKind.Mineral;
        List<ItemPrefab> prefabs = ItemPrefab.Prefabs.Where(prefab => MiningTargets.GetKind(prefab) == kind).ToList();
        if (prefabs.Count == 0)
        {
            reply($"No {kindName} found in the loaded content.");
            return;
        }

        float rangeDisplay = ModSettings.Mine.RangeMeters.Value / Physics.DisplayToRealWorldRatio;
        if (FindNearestWallAngle(sub.WorldPosition, rangeDisplay) is not float baseAngle)
        {
            reply($"No level wall within {ModSettings.Mine.RangeMeters.Value:0} m of the submarine.");
            return;
        }

        int placed = 0;
        for (int i = 0; i < count; i++)
        {
            // Spread along the wall: alternate a few degrees to either side of the nearest direction.
            float angle = baseAngle + MathHelper.ToRadians(3.0f) * ((i + 1) / 2) * (i % 2 == 0 ? 1 : -1);
            if (CastToWall(sub.WorldPosition, angle, rangeDisplay) is not (Vector2 point, Vector2 normal)) { continue; }
            ItemPrefab prefab = prefabs[i % prefabs.Count];
            Entity.Spawner.AddItemToSpawnQueue(prefab, point, onSpawned: item => AttachAt(item, normal, offset));
            placed++;
        }
        reply($"Placed {placed} {kindName} on the wall nearest to {sub.Info.DisplayName}.");
    }

    private static bool NoClientsToSync()
    {
        if (GameMain.NetworkMember == null) { return true; }
#if SERVER
        return GameMain.Server != null && GameMain.Server.ConnectedClients.Count == 0;
#else
        return false;
#endif
    }

    /// <summary>The direction (radians) in which a level wall is closest to <paramref name="center"/>, if any is in range.</summary>
    private static float? FindNearestWallAngle(Vector2 center, float range)
    {
        const int Rays = 64;
        float? bestAngle = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < Rays; i++)
        {
            float angle = MathHelper.TwoPi * i / Rays;
            if (CastToWall(center, angle, range) is not (Vector2 point, _)) { continue; }
            float distance = Vector2.Distance(center, point);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestAngle = angle;
            }
        }
        return bestAngle;
    }

    /// <summary>The first level wall hit in a direction: world position and the wall's normal.</summary>
    private static (Vector2 Point, Vector2 Normal)? CastToWall(Vector2 start, float angle, float range)
    {
        Vector2 end = start + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * range;
        var body = Submarine.PickBody(ConvertUnits.ToSimUnits(start), ConvertUnits.ToSimUnits(end),
            collisionCategory: Physics.CollisionLevel);
        if (body == null) { return null; }
        return (ConvertUnits.ToDisplayUnits(Submarine.LastPickedPosition), Submarine.LastPickedNormal);
    }

    private static void AttachAt(Item item, Vector2 normal, float offset)
    {
        float moveAmount = item.body == null ? item.Rect.Height / 2 : ConvertUnits.ToDisplayUnits(item.body.GetMaxExtent() * 0.7f);
        moveAmount += offset;
        item.Move(normal * moveAmount);
        item.Rotation = MathHelper.ToDegrees(-MathUtils.VectorToAngle(normal) + MathHelper.PiOver2);
        item.GetComponent<Holdable>()?.AttachToWall();
    }
}
