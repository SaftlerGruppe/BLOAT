using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Core;
using BaroRemote.Tools;
using HarmonyLib;

namespace BaroRemote.Testing;

public sealed record GameEvent(long Cursor, string Type, double SimTime, double RoundTime, JsonObject Data);

/// <summary>
/// A ring buffer of game events (round started or ended, character created or died, players
/// joining and leaving), so a test can assert that something happened without polling for it.
/// </summary>
/// <remarks>
/// Fed by the plugin hooks, on the main thread. Deaths have no hook, so <see cref="KillPatch"/>
/// adds a Harmony postfix to <c>Character.Kill</c>; the game removes it when the plugin unloads.
/// </remarks>
public static class GameEvents
{
    private const int Capacity = 2000;

    private static readonly Queue<GameEvent> Events = new();
    private static long nextCursor = 1;

    private static readonly PluginRoundStartedDelegate OnRoundStarted = _ => Add("round_started", RoundInfo());
    private static readonly PluginRoundEndedDelegate OnRoundEnded = _ => Add("round_ended", RoundInfo());
    private static readonly PluginOnCharacterCreated OnCharacterCreated = character => Add("character_created", CharacterInfo(character));
#if SERVER
    private static readonly PluginClientJoinedRoundDelegate OnClientJoined = client => Add("client_joined", new JsonObject { ["name"] = client.Name });
    private static readonly PluginClientDisconnectedDelegate OnClientLeft = client => Add("client_left", new JsonObject { ["name"] = client.Name });
#else
    private static readonly PluginCrewChangedDelegate OnCrewChanged = (character, isAdded) =>
    {
        JsonObject data = CharacterInfo(character);
        data["added"] = isAdded;
        Add("crew_changed", data);
    };
#endif

    public static readonly string[] Types =
    [
        "round_started", "round_ended", "character_created", "character_died", "mods_changed",
#if SERVER
        "client_joined", "client_left",
#else
        "crew_changed",
#endif
    ];

    public static long NextCursor => nextCursor;

    public static void Start()
    {
        Events.Clear();
        nextCursor = 1;

        Services.Hooks.RegisterHook(OnRoundStarted);
        Services.Hooks.RegisterHook(OnRoundEnded);
        Services.Hooks.RegisterHook(OnCharacterCreated);
#if SERVER
        Services.Hooks.RegisterHook(OnClientJoined);
        Services.Hooks.RegisterHook(OnClientLeft);
#else
        Services.Hooks.RegisterHook(OnCrewChanged);
#endif
    }

    public static void Stop()
    {
        Services.Hooks.DeregisterHook(OnRoundStarted);
        Services.Hooks.DeregisterHook(OnRoundEnded);
        Services.Hooks.DeregisterHook(OnCharacterCreated);
#if SERVER
        Services.Hooks.DeregisterHook(OnClientJoined);
        Services.Hooks.DeregisterHook(OnClientLeft);
#else
        Services.Hooks.DeregisterHook(OnCrewChanged);
#endif
        Events.Clear();
    }

    public static void Add(string type, JsonObject data)
    {
        // Characters are also created on worker threads while a level loads. Those cannot be
        // recorded safely and are not what a test waits for, so they are skipped.
        if (Thread.CurrentThread != GameMain.MainThread) { return; }

        double roundTime = GameMain.GameSession is { IsRunning: true } session ? session.RoundDuration : 0;
        Events.Enqueue(new GameEvent(nextCursor++, type, JsonUtil.R(MainThread.SimTime), JsonUtil.R(roundTime), data));
        while (Events.Count > Capacity) { Events.Dequeue(); }
    }

    public static IEnumerable<GameEvent> Since(long cursor) => Events.Where(e => e.Cursor >= cursor);

    public static long OldestCursor => Events.Count > 0 ? Events.Peek().Cursor : nextCursor;

    public static JsonObject ToJson(GameEvent e) => new()
    {
        ["cursor"] = e.Cursor,
        ["type"] = e.Type,
        ["sim_time"] = e.SimTime,
        ["round_time"] = e.RoundTime,
        ["data"] = e.Data.DeepClone(),
    };

    private static JsonObject RoundInfo() => new()
    {
        ["mode"] = GameMain.GameSession?.GameMode?.Preset?.Identifier.Value,
        ["submarine"] = GameMain.GameSession?.SubmarineInfo?.Name,
        ["level_seed"] = Level.Loaded?.Seed,
    };

    private static JsonObject CharacterInfo(Character character) => new()
    {
        ["id"] = (int)character.ID,
        ["species"] = character.SpeciesName.Value,
        ["name"] = character.Name,
        ["team"] = character.TeamID.ToString(),
        ["job"] = character.Info?.Job?.Prefab?.Identifier.Value,
    };

    [HarmonyPatch(typeof(Character), nameof(Character.Kill), typeof(CauseOfDeathType), typeof(Affliction), typeof(bool), typeof(bool))]
    private static class KillPatch
    {
        // Kill() returns early for characters that are already dead or cannot die, so compare before and after.
        private static void Prefix(Character __instance, out bool __state) => __state = __instance.IsDead;

        private static void Postfix(Character __instance, bool __state, CauseOfDeathType causeOfDeath, Affliction causeOfDeathAffliction)
        {
            if (__state || !__instance.IsDead) { return; }

            JsonObject data = CharacterInfo(__instance);
            data["cause"] = causeOfDeath.ToString();
            data["affliction"] = causeOfDeathAffliction?.Prefab?.Identifier.Value;
            Add("character_died", data);
        }
    }
}
