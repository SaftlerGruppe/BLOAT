using System.Text.Json.Nodes;
using Barotrauma;
using BaroRemote.Core;

namespace BaroRemote.Tools;

/// <summary>
/// Read-only view of the round's random events. Monster events create their monsters when the round starts and
/// keep them hidden (outside <c>Character.CharacterList</c>) until they place them, so <c>world_list</c> cannot
/// see them; this tool can.
/// </summary>
public static class EventTools
{
    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "events_list",
            "Lists the random events the event manager holds for the running round, with totals. For monster events " +
            "it reports species, how many monsters the event created, where it spawns them (spawn_type), whether they " +
            "have been placed yet, and the conditions of the event set the event belongs to. Monsters that an event " +
            "has created but not placed are hidden from world_list; they are counted here. Also returns the level's " +
            "size, difficulty, biome and the number of caves, wrecks and ruins, and the round's missions with what belongs " +
            "to them (a monster mission's monsters, a nest's position and items, a mineral mission's resources, the beacon " +
            "station, salvage targets, sonar markers). Pass \"detail\": true for one row per " +
            "event (can be several hundred with large monster mods); the default returns totals only.",
            """
            {"type":"object","properties":{
              "detail":{"type":"boolean","default":false,"description":"Also return one row per event."},
              "max":{"type":"integer","default":300,"minimum":1,"maximum":2000,"description":"Most rows to return with detail."}
            },"additionalProperties":false}
            """,
            List),
    ];

    private static JsonObject List(JsonObject args)
    {
        if (!GameState.RoundRunning || GameMain.GameSession?.EventManager is not { } manager)
        {
            throw new ToolException("No round is running. Start one with round_start.");
        }

        bool detail = Args.Bool(args, "detail") ?? false;
        int max = Args.Int(args, "max", 300);

        // An event is in selectedEvents (per event set) from the start of the round. Once its set triggers it is
        // also in activeEvents. Events started by missions or scripts are only in activeEvents.
        var rows = new List<(Event Event, EventSet? Set, string State)>();
        var seen = new HashSet<Event>();
        foreach ((EventSet set, List<Event> events) in manager.selectedEvents)
        {
            bool pending = manager.pendingEventSets.Contains(set);
            foreach (Event ev in events)
            {
                if (!seen.Add(ev)) { continue; }
                rows.Add((ev, set, StateOf(manager, ev, pending)));
            }
        }
        foreach (Event ev in manager.activeEvents)
        {
            if (!seen.Add(ev)) { continue; }
            rows.Add((ev, ev.ParentSet, StateOf(manager, ev, setPending: false)));
        }

        var bySpawnType = new SortedDictionary<string, (int Events, int Monsters, int Placed)>(StringComparer.Ordinal);
        var bySpecies = new Dictionary<string, int>(StringComparer.Ordinal);
        var byState = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int monsterEvents = 0, monsters = 0, placed = 0;
        var detailRows = new JsonArray();

        foreach ((Event ev, EventSet? set, string state) in rows)
        {
            byState[state] = byState.GetValueOrDefault(state) + 1;

            JsonObject? row = detail && detailRows.Count < max
                ? new JsonObject
                {
                    ["type"] = ev.GetType().Name,
                    ["prefab"] = ev.Prefab?.Identifier.Value,
                    ["state"] = state,
                }
                : null;

            if (ev is MonsterEvent monsterEvent)
            {
                monsterEvents++;
                int count = monsterEvent.Monsters.Count;
                // Placed = taken out of the hidden state by the event.
                int placedCount = monsterEvent.Monsters.Count(m => !m.Removed && !m.DisabledByEvent);
                monsters += count;
                placed += placedCount;

                string spawnType = monsterEvent.SpawnPosType.ToString();
                (int Events, int Monsters, int Placed) sum = bySpawnType.GetValueOrDefault(spawnType);
                bySpawnType[spawnType] = (sum.Events + 1, sum.Monsters + count, sum.Placed + placedCount);

                string species = monsterEvent.SpeciesName.Value;
                bySpecies[species] = bySpecies.GetValueOrDefault(species) + count;

                if (row != null)
                {
                    row["species"] = species;
                    row["spawn_type"] = spawnType;
                    row["min_amount"] = monsterEvent.MinAmount;
                    row["max_amount"] = monsterEvent.MaxAmount;
                    row["monsters"] = count;
                    row["placed"] = placedCount;
                    row["alive"] = monsterEvent.Monsters.Count(m => !m.Removed && !m.IsDead);
                    row["spawn_pending"] = monsterEvent.SpawnPending;
                    if (monsterEvent.SpawnPos is { } pos)
                    {
                        row["spawn_pos"] = new JsonArray(JsonUtil.R(pos.X, 0), JsonUtil.R(pos.Y, 0));
                    }
                }
            }

            if (row != null)
            {
                if (set != null) { row["set"] = SetInfo(set); }
                detailRows.Add(row);
            }
        }

        var spawnTypes = new JsonObject();
        foreach ((string spawnType, (int Events, int Monsters, int Placed) sum) in bySpawnType)
        {
            spawnTypes[spawnType] = new JsonObject
            {
                ["events"] = sum.Events,
                ["monsters"] = sum.Monsters,
                ["placed"] = sum.Placed,
            };
        }

        var species30 = new JsonObject();
        foreach ((string species, int count) in bySpecies.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(30))
        {
            species30[species] = count;
        }

        var states = new JsonObject();
        foreach ((string state, int count) in byState) { states[state] = count; }

        var result = new JsonObject
        {
            ["level"] = LevelInfo(),
            ["missions"] = new JsonArray(MissionInfo.Current.Select(m => (JsonNode)MissionInfo.Detail(m)).ToArray()),
            ["events"] = rows.Count,
            ["events_by_state"] = states,
            ["monster_events"] = monsterEvents,
            ["monsters_created"] = monsters,
            ["monsters_placed"] = placed,
            ["characters_in_list"] = Character.CharacterList.Count,
            ["by_spawn_type"] = spawnTypes,
            ["species_count"] = bySpecies.Count,
            ["top_species"] = species30,
            ["intensity"] = JsonUtil.R(manager.CurrentIntensity, 3),
            ["event_threshold"] = JsonUtil.R(manager.eventThreshold, 3),
            ["event_cooldown"] = JsonUtil.R(manager.eventCoolDown, 1),
            ["distance_traveled"] = JsonUtil.R(manager.distanceTraveled, 3),
            ["round_duration"] = JsonUtil.R(manager.roundDuration, 1),
        };
        if (detail)
        {
            result["rows"] = detailRows;
            if (rows.Count > detailRows.Count) { result["rows_truncated"] = rows.Count - detailRows.Count; }
        }
        return result;
    }

    private static string StateOf(EventManager manager, Event ev, bool setPending)
    {
        if (ev.IsFinished || manager.finishedEvents.Contains(ev)) { return "finished"; }
        if (manager.activeEvents.Contains(ev)) { return "active"; }
        return setPending ? "waiting_for_set" : "selected";
    }

    private static JsonObject SetInfo(EventSet set) => new()
    {
        ["identifier"] = set.Identifier.Value,
        ["min_distance_traveled"] = JsonUtil.R(set.MinDistanceTraveled, 3),
        ["min_mission_time"] = JsonUtil.R(set.MinMissionTime, 1),
        ["allow_at_start"] = set.AllowAtStart,
        ["ignore_cooldown"] = set.IgnoreCoolDown,
        ["per_cave"] = set.PerCave,
        ["per_wreck"] = set.PerWreck,
        ["per_ruin"] = set.PerRuin,
        ["reset_time"] = JsonUtil.R(set.ResetTime, 1),
    };

    private static JsonObject LevelInfo()
    {
        if (Level.Loaded is not { } level) { return new JsonObject(); }
        return new JsonObject
        {
            ["seed"] = level.Seed,
            ["biome"] = level.LevelData?.Biome?.Identifier.Value,
            ["difficulty"] = JsonUtil.R(level.Difficulty, 1),
            ["width"] = level.Size.X,
            ["height"] = level.Size.Y,
            ["caves"] = level.Caves.Count,
            ["wrecks"] = level.Wrecks.Count,
            ["ruins"] = level.Ruins.Count,
            ["beacon_station"] = level.BeaconStation != null,
        };
    }
}
