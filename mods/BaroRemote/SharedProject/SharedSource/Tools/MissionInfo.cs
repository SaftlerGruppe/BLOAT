using System.Text.Json.Nodes;
using Barotrauma;

namespace BaroRemote.Tools;

/// <summary>
/// Describes the missions of the running round: a short form for game_state and round_start, and one with the
/// creatures, items and places that belong to each mission for events_list. Main thread only.
/// </summary>
public static class MissionInfo
{
    public static IEnumerable<Mission> Current => GameMain.GameSession?.GameMode?.Missions ?? [];

    public static JsonArray Summaries() => new(Current.Select(m => (JsonNode)Summary(m)).ToArray());

    /// <summary>
    /// Prefab, type and progress. <c>State</c> is the mission's own progress counter (what it means differs per mission
    /// class: a monster mission sets 1 once its monsters are dead); completed and failed are only decided at round end.
    /// </summary>
    public static JsonObject Summary(Mission mission) => new()
    {
        ["prefab"] = mission.Prefab.Identifier.Value,
        ["type"] = mission.Prefab.Type.Value,
        ["class"] = mission.GetType().Name,
        ["state"] = mission.State,
        ["completed"] = mission.Completed,
        ["failed"] = mission.Failed,
    };

    /// <summary>
    /// The summary plus what the mission placed in the level. The lists live in private fields of each mission class
    /// (the build uses the publicized game assemblies); for other classes the sonar markers give the places.
    /// </summary>
    public static JsonObject Detail(Mission mission)
    {
        JsonObject json = Summary(mission);
        switch (mission)
        {
            case MonsterMission monsterMission:
                json["monsters"] = Characters(monsterMission.allMonsters);
                break;

            case NestMission nestMission:
                json["nest_position"] = JsonUtil.Vec(nestMission.nestPosition);
                json["items"] = Items(nestMission.items);
                break;

            case MineralMission mineralMission:
                json["resources"] = Items(mineralMission.spawnedResources.Values.SelectMany(list => list));
                json["caves"] = mineralMission.caves.Count;
                break;

            case BeaconMission:
                if (Level.Loaded?.BeaconStation is { } beacon)
                {
                    json["beacon_station"] = new JsonObject { ["id"] = (int)beacon.ID, ["position"] = JsonUtil.Vec(beacon.WorldPosition) };
                }
                break;

            case SalvageMission salvageMission:
                json["items"] = Items(salvageMission.targets.Select(t => t.Item).OfType<Item>());
                break;

            case EliminateTargetsMission eliminateMission:
                json["targets"] = new JsonArray(eliminateMission.allTargets.Where(e => !e.Removed).Take(50).Select(e => (JsonNode)Entities.Summary(e)).ToArray());
                break;
        }

        if (mission.characters.Count > 0) { json["characters"] = Characters(mission.characters); }

        var sonar = new JsonArray();
        foreach ((LocalizedString _, Microsoft.Xna.Framework.Vector2 position) in mission.SonarLabels.Take(20))
        {
            sonar.Add(JsonUtil.Vec(position));
        }
        if (sonar.Count > 0) { json["sonar_positions"] = sonar; }
        return json;
    }

    private static JsonArray Characters(IEnumerable<Character> characters)
        => new(characters.Take(50).Select(c => (JsonNode)new JsonObject
        {
            ["id"] = (int)c.ID,
            ["species"] = c.SpeciesName.Value,
            ["dead"] = c.IsDead,
            ["removed"] = c.Removed,
            ["position"] = JsonUtil.Vec(c.WorldPosition),
        }).ToArray());

    private static JsonArray Items(IEnumerable<Item> items)
        => new(items.Take(50).Select(i => (JsonNode)new JsonObject
        {
            ["id"] = (int)i.ID,
            ["prefab"] = i.Prefab.Identifier.Value,
            ["removed"] = i.Removed,
            ["position"] = JsonUtil.Vec(i.WorldPosition),
        }).ToArray());
}
