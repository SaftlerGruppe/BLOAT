using System.Text.Json.Nodes;
using System.Xml.Linq;
using Barotrauma;
using BaroRemote.Core;

namespace BaroRemote.Tools;

/// <summary>
/// Read-only snapshot of the running level, in the form round_start takes back ("level_data", "mirror",
/// "sub_position"). The level itself is rebuilt from these parameters; nothing of the round is saved.
/// </summary>
public static class LevelTools
{
    public static ToolDef[] Create() =>
    [
        ToolDef.Sync(
            "level_snapshot",
            "Returns what is needed to build the running round's level again on another instance, for example a level " +
            "found in a campaign on a client, rebuilt on a dedicated server for a test: level_data (the <Level> element " +
            "the game stores in campaign saves: seed, biome, type, difficulty, size, generation parameters, initial " +
            "depth), mirror, and the main submarine's world position. Pass them to round_start as \"level_data\", " +
            "\"mirror\" and \"sub_position\" (with lock_sub). Only the level is rebuilt: the same walls, caves and " +
            "resources when the same content packages are enabled. Items, characters, damage and monsters are not part " +
            "of it.",
            """{"type":"object","properties":{},"additionalProperties":false}""",
            Snapshot),
    ];

    private static JsonObject Snapshot(JsonObject args)
    {
        if (!GameState.RoundRunning || Level.Loaded is not { LevelData: { } levelData } level)
        {
            throw new ToolException("No level is loaded. Start a round first.");
        }

        // LevelData.Save adds the <Level> element to the parent it is given.
        var parent = new XElement("snapshot");
        levelData.Save(parent);
        XElement element = parent.Elements().First();

        var result = new JsonObject
        {
            ["level_data"] = element.ToString(SaveOptions.DisableFormatting),
            ["mirror"] = level.Mirrored,
            ["seed"] = levelData.Seed,
            ["biome"] = levelData.Biome?.Identifier.Value,
            ["difficulty"] = JsonUtil.R(levelData.Difficulty, 2),
            ["generation_params"] = levelData.GenerationParams?.Identifier.Value,
        };
        if (Submarine.MainSub is { } sub)
        {
            result["submarine"] = sub.Info.Name;
            result["sub_position"] = JsonUtil.Vec(sub.WorldPosition);
        }
        result["packages"] = new JsonArray(ContentPackageManager.EnabledPackages.All
            .Select(p => (JsonNode?)JsonValue.Create(p.Name)).ToArray());
        return result;
    }
}
